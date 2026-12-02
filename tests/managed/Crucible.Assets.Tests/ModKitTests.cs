using Crucible.Assets;
using Crucible.Serialization;
using L = Crucible.Tests.LayeredArchiveTests;

namespace Crucible.Tests;

// Mod kits and mod projects (ADR 0144): the game's assets cooked into a kit,
// shown read-only under Game: in a mod project, replaced there, and only
// what's replaced or the mod's own cooked into the mod.
public class ModKitTests
{
    private static readonly AssetId _level = AssetId.Parse("28fe2d80-33ef-4ee4-a409-cc43b935bcc6");

    [Test]
    public async Task AModProjectShowsTheGamesAssetsReadOnlyAndCooksOnlyWhatItReplaces()
    {
        Project game = L.CopyWalker();
        string kit = Path.Combine(game.Root, "Build", "ModKit");
        string modRoot = Path.Combine(Path.GetTempPath(), "crucible-mod-" + Guid.NewGuid().ToString("N"));
        try
        {
            AssetDatabase gameDatabase = L.Open(game);
            CookResult cooked = new Cooker(gameDatabase).CookModKit(kit);
            await Assert.That(string.Join("; ", cooked.Errors)).IsEqualTo("");
            File.WriteAllBytes(Path.Combine(kit, ModKit.FileName), Json.Serialize(new ModKitFile
            {
                Game = "Walker",
                GameVersion = "1.0.0",
                Crucible = CrucibleVersion.Text,
                TakesCode = true,
            }));
            AssetId walker = gameDatabase.Find("Models/Walker.gltf")!.Id;
            ModCatalog catalog = Json.Deserialize<ModCatalog>(File.ReadAllBytes(Path.Combine(kit, ModKit.CatalogFileName)));
            // The kit holds the sub-assets the game's cook reached.
            AssetId[] walkerSubs = [.. catalog.Assets.Where(entry => entry.Parent == walker).Select(entry => entry.Id).Order()];
            await Assert.That(walkerSubs.Length).IsGreaterThan(0);
            await Assert.That(walkerSubs.All(id => gameDatabase.Find(id)?.Parent == walker)).IsTrue();

            Project mod = Project.CreateMod(modRoot, "BigRocks", kit);
            await Assert.That(mod.IsMod).IsTrue();
            AssetDatabase database = L.Open(mod);
            AssetEntry level = database.Find("Game:Scenes/Level.crscene")!;
            await Assert.That(level.IsGames).IsTrue();
            await Assert.That(level.Id).IsEqualTo(_level);
            await Assert.That(mod.IsReadOnly(level.Path)).IsTrue();
            await Assert.That(File.ReadAllBytes(mod.FileOf(level.Path)).AsSpan()
                .SequenceEqual(File.ReadAllBytes(Path.Combine(game.AssetsFolder, "Scenes", "Level.crscene")))).IsTrue();
            await Assert.That(mod.AssetPathOf(mod.FileOf(level.Path))).IsEqualTo(level.Path);
            await Assert.That(database.ReferencesOf(_level).Count).IsGreaterThan(0);
            // A model, cooked, with its sub-assets by their IDs.
            await Assert.That(database.KindOf(walker)).IsEqualTo(".crmesh");
            await Assert.That(database.ImportedFile(walker)).IsNotNull();
            await Assert.That(database.SubAssetsOf(walker).Select(sub => sub.Id).Order().SequenceEqual(walkerSubs)).IsTrue();
            // The mod has nothing of its own yet: nothing to cook.
            CookResult empty = new Cooker(database).CookMod(Path.Combine(modRoot, "Out"), "BigRocks");
            await Assert.That(empty.Succeeded && empty.AssetCount == 0).IsTrue();

            // Replaced: the Level copied, the model from a file; each once.
            await Assert.That(database.ReplaceGameAsset(_level)).IsEqualTo("Scenes/Level.crscene");
            string walkerSource = Path.Combine(game.AssetsFolder, "Models", "Walker.gltf");
            await Assert.That(() => database.ReplaceGameAsset(walker)).Throws<ArgumentException>()
                .WithMessageContaining("choose a file");
            await Assert.That(() => database.ReplaceGameAsset(walker, Path.Combine(game.AssetsFolder, "Scenes", "Walk.crscene")))
                .Throws<ArgumentException>().WithMessageContaining("doesn't import as .crmesh");
            // Its buffers beside it, as the glTF names them.
            Directory.CreateDirectory(Path.Combine(modRoot, "Assets", "Models"));
            File.Copy(Path.Combine(game.AssetsFolder, "Models", "Walker.bin"), Path.Combine(modRoot, "Assets", "Models", "Walker.bin"));
            await Assert.That(database.ReplaceGameAsset(walker, walkerSource)).IsEqualTo("Models/Walker.gltf");
            database.Refresh();
            await Assert.That(database.Find(_level)!.IsGames).IsFalse();
            await Assert.That(database.Find(walker)!.Path).IsEqualTo("Models/Walker.gltf");
            await Assert.That(() => database.ReplaceGameAsset(_level)).Throws<ArgumentException>().WithMessageContaining("replaces it already");

            CookResult built = new Cooker(database).CookMod(Path.Combine(modRoot, "Out"), "BigRocks");
            await Assert.That(string.Join("; ", built.Errors)).IsEqualTo("");
            byte[] archive = File.ReadAllBytes(built.ArchivePath);
            await Assert.That(ArchiveWriter.ReadHeader(archive).Role).IsEqualTo(ArchiveRole.Mod);
            HashSet<AssetId> packed = [.. ArchiveWriter.ReadIndex(archive).Select(entry => entry.Id)];
            HashSet<AssetId> replaced = [_level, walker, .. walkerSubs];
            // The replaced model keeps its sub-assets' IDs, by name.
            await Assert.That(walkerSubs.All(id => database.Find(id) is { IsGames: false } sub && sub.Parent == walker)).IsTrue();
            await Assert.That(replaced.All(packed.Contains)).IsTrue();
            await Assert.That(catalog.Assets.Any(entry => packed.Contains(entry.Id) && !replaced.Contains(entry.Id))).IsFalse();

            // A kit from another Crucible line isn't opened.
            File.WriteAllBytes(Path.Combine(kit, ModKit.FileName), Json.Serialize(new ModKitFile { Game = "Walker", Crucible = "99.0.0" }));
            await Assert.That(() => Project.Open(mod.ProjectFilePath)).Throws<InvalidDataException>().WithMessageContaining("built with Crucible");
        }
        finally
        {
            Directory.Delete(game.Root, recursive: true);
            if (Directory.Exists(modRoot))
            {
                Directory.Delete(modRoot, recursive: true);
            }
        }
    }
}
