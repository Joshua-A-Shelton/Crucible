using System.Text;
using Crucible.Assets;
using Crucible.Mods;
using Crucible.Serialization;
using A = Crucible.Tests.GameArchivesTests;

namespace Crucible.Tests;

// Players' mods (ADR 0144), under JIT and NativeAOT: found in their
// folder, put in the player's order and after what they name, refused when
// they don't fit the game, and their archives layered over the game's.
[NotInParallel("asset-source")]
public class ModLoaderTests
{
    private static string Mod(string mods, string name, string game = "Walker", string gameVersion = "1.2.0",
        string[]? requires = null, string[]? after = null, bool code = false, params (int Id, string Text)[] assets)
    {
        string folder = Path.Combine(mods, name);
        Directory.CreateDirectory(folder);
        ModManifest manifest = new()
        {
            Name = name,
            Game = game,
            GameVersion = gameVersion,
            Crucible = CrucibleVersion.Text,
            Requires = [.. requires ?? []],
            After = [.. after ?? []],
            HasCode = code,
        };
        File.WriteAllBytes(Path.Combine(folder, name + ModLoader.ManifestExtension), Json.Serialize(manifest));
        if (assets.Length > 0)
        {
            A.Write(Path.Combine(folder, name + ".crpak"), ArchiveRole.Mod, new Version(1, 0, 0), Guid.NewGuid(), Guid.Empty, assets);
        }
        return folder;
    }

    private static string Problem(string name) => ModLoader.Installed.Single(mod => mod.Name == name).Problem;

    [Test]
    public async Task ModsLoadInThePlayersOrderAfterWhatTheyNameAndOnlyIfTheyFit()
    {
        string root = Path.Combine(Path.GetTempPath(), "crucible-mods-" + Guid.NewGuid().ToString("N"));
        string game = Path.Combine(root, "Data", "Game.crpak");
        string mods = Path.Combine(root, "Player", "Mods");
        A.Write(game, ArchiveRole.Game, new Version(1, 2, 0), Guid.NewGuid(), Guid.Empty, (1, "rock"), (2, "tree"));
        Mod(mods, "Rocks", assets: [(1, "rock from Rocks"), (10, "pebble")]);
        // Listed first, but loads after Rocks, which it names: its rock wins.
        Mod(mods, "Boulders", after: ["Rocks"], assets: [(1, "rock from Boulders")]);
        Mod(mods, "Older", gameVersion: "1.0.0", assets: [(11, "older")]); // same major, older: loads
        Mod(mods, "Newer", gameVersion: "1.3.0", assets: [(12, "newer")]);
        Mod(mods, "NextMajor", gameVersion: "2.0.0", assets: [(13, "next")]);
        Mod(mods, "PreviousMajor", gameVersion: "0.9.0", assets: [(14, "previous")]);
        Mod(mods, "Elsewhere", game: "Diorama", assets: [(15, "elsewhere")]);
        Mod(mods, "Needy", requires: ["Missing"], assets: [(16, "needy")]);
        Mod(mods, "Leaning", requires: ["Rocks"], assets: [(17, "leaning")]);
        Mod(mods, "Off", assets: [(18, "off")]);
        Mod(mods, "Ping", after: ["Pong"]);
        Mod(mods, "Pong", after: ["Ping"]);
        Mod(mods, "Coded", code: true);
        File.WriteAllText(Path.Combine(Mod(mods, "Damaged"), "Damaged" + ModLoader.ManifestExtension), "{ not json");
        Directory.CreateDirectory(Path.Combine(mods, "NoManifest"));
        File.WriteAllBytes(Path.Combine(root, "Player", ModLoader.ListFile), Json.Serialize(new ModList
        {
            Mods = [new() { Name = "Boulders" }, new() { Name = "Off", Enabled = false }, new() { Name = "Rocks" }],
        }));
        try
        {
            GameArchives.MountGame(Archive.Open(game), game);
            ModLoader.Start(mods, "Walker", new Version(1, 2, 0), jit: false);

            // The list's order, then the rest by name; each after what it names.
            string order = string.Join(",", ModLoader.Installed.Select(mod => mod.Name));
            await Assert.That(order.IndexOf("Rocks", StringComparison.Ordinal)).IsLessThan(order.IndexOf("Boulders", StringComparison.Ordinal));
            await Assert.That(order).StartsWith("Off,Rocks,Boulders,");
            await Assert.That(ModLoader.Installed.Any(mod => mod.Name == "NoManifest")).IsFalse();
            await Assert.That(A.Read(1)).IsEqualTo("rock from Boulders");
            await Assert.That(A.Read(2)).IsEqualTo("tree");
            await Assert.That(A.Read(10)).IsEqualTo("pebble");
            await Assert.That(A.Read(11)).IsEqualTo("older");
            await Assert.That(A.Read(17)).IsEqualTo("leaning");
            await Assert.That(string.Join(",", ModLoader.Loaded.Select(mod => mod.Name)))
                .IsEqualTo("Rocks,Boulders,Leaning,Older");

            // Off, or not fitting, and why.
            await Assert.That(ModLoader.Installed.Single(mod => mod.Name == "Off").IsLoaded).IsFalse();
            await Assert.That(A.Read(18)).IsNull();
            await Assert.That(Problem("Newer")).IsEqualTo("it needs version 1.3.0 of the game; this is 1.2.0");
            await Assert.That(Problem("NextMajor")).IsEqualTo("it needs version 2.0.0 of the game; this is 1.2.0");
            await Assert.That(Problem("PreviousMajor")).Contains("it needs updating");
            await Assert.That(Problem("Elsewhere")).IsEqualTo("it's a mod for Diorama, not Walker");
            await Assert.That(Problem("Needy")).IsEqualTo("it needs Missing, which isn't loaded");
            await Assert.That(Problem("Ping")).Contains("each need to load after the other");
            await Assert.That(Problem("Coded")).Contains("compiled ahead (NativeAOT)");
            await Assert.That(Problem("Damaged")).StartsWith("its manifest can't be read");
            foreach (int refused in new[] { 12, 13, 14, 15, 16 })
            {
                await Assert.That(A.Read(refused)).IsNull();
            }

            // The player's changes, kept for the next start.
            ModLoader.SetEnabled("Off", true);
            ModLoader.Move("Older", 0);
            ModLoader.Save();
            ModList saved = Json.Deserialize<ModList>(File.ReadAllBytes(Path.Combine(root, "Player", ModLoader.ListFile)));
            await Assert.That(saved.Mods[0].Name).IsEqualTo("Older");
            await Assert.That(saved.Mods.Single(entry => entry.Name == "Off").Enabled).IsTrue();
            await Assert.That(saved.Mods.Count).IsEqualTo(ModLoader.Installed.Count);

            ModLoader.Start(mods, "Walker", new Version(1, 2, 0), jit: false);
            await Assert.That(A.Read(18)).IsEqualTo("off");
            await Assert.That(ModLoader.Installed[0].Name).IsEqualTo("Older");
        }
        finally
        {
            ModLoader.Close();
            GameArchives.Close();
            AssetSource.Install(null);
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public async Task AModsCodeThatIsMissingKeepsItOutAltogether()
    {
        string root = Path.Combine(Path.GetTempPath(), "crucible-mods-" + Guid.NewGuid().ToString("N"));
        string mods = Path.Combine(root, "Mods");
        Mod(mods, "Coded", code: true, assets: [(20, "coded")]);
        try
        {
            // Under a JIT, its code is looked for: missing, its archive isn't used either.
            ModLoader.Start(mods, "Walker", new Version(1, 2, 0), jit: true);
            await Assert.That(Problem("Coded")).StartsWith("its code (");
            await Assert.That(A.Read(20)).IsNull();
        }
        finally
        {
            ModLoader.Close();
            AssetSource.Install(null);
            Directory.Delete(root, recursive: true);
        }
    }
}
