using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Mods;
using Crucible.Serialization;

namespace Crucible.Editor;

/// <summary>
/// Making and playing a mod checking itself (ADR 0144), for CTest's
/// launcher.jit.mods: run with the Walker's project and
/// <c>--game-arg check-mods=&lt;folder&gt;</c>. On a copy of the project (in
/// the folder), taking mods, version 1.2.0: a JIT Development package built;
/// refused a mod kit until it takes mods; its mod kit built. Then a mod
/// project, BigRocks, made with the kit: the game's assets under Game:,
/// read-only, and its code loaded as compiled plugins; the Level replaced in
/// the mod and given an entity, a game's sound (or texture, or model)
/// replaced from a file, and a system of its own using the game's types; the
/// mod built. Then the package run as a player runs it with the mod in its
/// player data folder: the mod loaded, its system run, and its Level (13
/// entities) played; and with the mod turned off in Mods.json, as released
/// (12).
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class ModChecks : GameSystem
{
    private static readonly AssetId _level = AssetId.Parse("28fe2d80-33ef-4ee4-a409-cc43b935bcc6");

    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";
    private string? _dataVariable;
    private string? _dataBefore;

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-mods", out string? folder))
        {
            Enabled = false;
            return;
        }
        _folder = folder;
        _script = Script().GetEnumerator();
        _wait = 3;
    }

    public override void Run(FrameContext context)
    {
        if (_script is null || _wait-- > 0)
        {
            return;
        }
        try
        {
            if (_script.MoveNext())
            {
                _wait = _script.Current;
                return;
            }
        }
        catch (Exception exception)
        {
            Check(false, "the script ran", exception.ToString());
        }
        _script = null;
        if (_dataVariable is not null)
        {
            Environment.SetEnvironmentVariable(_dataVariable, _dataBefore);
        }
        Console.WriteLine(_failures == 0
            ? $"ModChecks: all {_checks} checks passed"
            : $"ModChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        string source = Path.GetDirectoryName(AssetChecks.SourceProjectFile(shell)) ?? "";
        string folder = Path.GetFullPath(_folder);
        string game = Path.Combine(folder, "mods-game");
        string modFolder = Path.Combine(folder, "mods-mod");
        foreach (string old in (string[])[game, modFolder, Path.Combine(folder, "mods-player")])
        {
            if (Directory.Exists(old))
            {
                Directory.Delete(old, recursive: true);
            }
        }
        AssetChecks.CopyProject(source, game, AssetChecks.IsWarm(shell));
        string projectFile = Path.Combine(game, Path.GetFileName(AssetChecks.SourceProjectFile(shell)));
        // Quick packages: JIT, Development, not precompiled; the Level alone. Not taking mods yet.
        BuildSettings build = new()
        {
            Scenes = [_level],
            Configuration = PackageConfiguration.Development,
            Runtime = PackageRuntime.Jit,
            ReadyToRun = false,
            Version = "1.2.0",
        };
        Project.Open(projectFile).SaveBuild(build);
        shell.OpenProject(projectFile);
        yield return 3;

        // The kit: refused until the game takes mods.
        Check(shell.BuildModKit() is null && Log(shell).Contains("the game doesn't take players' mods", StringComparison.Ordinal),
            "a game that doesn't take mods has no mod kit");
        build.AllowMods = true;
        shell.Project!.SaveBuild(build);
        string package = Path.Combine(folder, "mods-package");
        PackageResult? built = shell.Build(package);
        Check(built is { Succeeded: true }, "the game, taking mods, builds", string.Join("; ", built?.Errors ?? []));
        string? kit = shell.BuildModKit();
        Check(kit == Path.Combine(game, "Build", "ModKit"), "the game's mod kit builds into Build/ModKit", kit ?? Log(shell));
        if (kit is null)
        {
            yield break;
        }
        ModKitFile kitFile = Json.Deserialize<ModKitFile>(File.ReadAllBytes(Path.Combine(kit, ModKit.FileName)));
        Check(kitFile is { Game: "Walker", GameVersion: "1.2.0", TakesCode: true } && kitFile.Crucible == CrucibleVersion.Text,
            "ModKit.json names the game, its version, and this Crucible", $"{kitFile.Game} {kitFile.GameVersion} {kitFile.Crucible}");
        ModCatalog catalog = Json.Deserialize<ModCatalog>(File.ReadAllBytes(Path.Combine(kit, ModKit.CatalogFileName)));
        Check(catalog.Assets.Any(entry => entry.Id == _level && entry.Path == "Scenes/Level.crscene") &&
              File.Exists(Path.Combine(kit, Cooker.ArchiveName)),
            "its Game.crpak and Catalog.json hold the Level, by its path", $"{catalog.Assets.Count} assets");
        Check(File.Exists(Path.Combine(kit, ModKit.AssembliesFolderName, "Walker", "Walker.dll")) &&
              File.Exists(Path.Combine(kit, ModKit.AssembliesFolderName, "Walker", "Walker" + Plugin.Extension)) &&
              File.Exists(Path.Combine(kit, ModKit.AssembliesFolderName, "Characters", "Characters.dll")),
            "its Assemblies hold the game's and its plugin's code, as compiled plugins");

        // The mod project.
        string? modFile = shell.NewModProject(kit, Path.Combine(modFolder, "BigRocks" + Project.Extension));
        yield return 3;
        Project? mod = shell.Project;
        AssetDatabase? database = shell.Database;
        Check(modFile is not null && mod is { IsMod: true, Name: "BigRocks" } && database is not null,
            "New Mod Project makes and opens a mod project", Log(shell));
        if (mod is null || database is null || !mod.IsMod)
        {
            yield break;
        }
        Check(mod.Plugins.Any(plugin => plugin is { Name: "Walker", IsGames: true }) &&
              shell.Game?.Plugins.Any(assembly => assembly.GetName().Name == "Walker") == true,
            "the game's code is loaded, as a compiled plugin the mod's uses",
            string.Join(",", mod.Plugins.Select(plugin => plugin.Name)) + " " + string.Join(", ", mod.PluginProblems));
        AssetEntry? gameLevel = database.Find("Game:Scenes/Level.crscene");
        Check(gameLevel is { IsGames: true } && gameLevel.Id == _level && File.Exists(mod.FileOf(gameLevel.Path)),
            "the game's Level is under Game:, extracted from the kit");
        Check(shell.Main.DockSpace.Panels.OfType<AssetsPanel>().FirstOrDefault() is not { } assets ||
              assets.RootFolders.Count == 2,
            "the Assets window shows Assets and Game (not the plugins', nor the game's code)");
        // Its Plugins window has its own plugins alone (ADR 0190): the official ones are the game's choice.
        PluginsDialog? plugins = shell.ShowPlugins();
        Check(plugins is not null && plugins.Toggles.Count == 0 &&
              plugins.Shown.Keys.SequenceEqual(mod.Plugins.Where(plugin => !plugin.IsGames && !plugin.IsOfficial).Select(plugin => plugin.Name)),
            "a mod's Plugins window has its own, and no official ones");
        plugins?.Answer(true);
        Check(shell.Project == mod, "and OK leaves the project open");
        // Read-only: saving the game's Level is refused.
        shell.OpenScene(mod.FileOf("Game:Scenes/Level.crscene"));
        yield return 2;
        Check(!shell.SaveScene() && Log(shell).Contains("Game:Scenes/Level.crscene is the game's", StringComparison.Ordinal),
            "the game's Level can't be saved: it's read-only");

        // The Level replaced in the mod, with one more entity.
        string? replaced = shell.ReplaceInMod(_level);
        Check(replaced == "Scenes/Level.crscene" && database.Find(_level) is { IsGames: false, Path: "Scenes/Level.crscene" },
            "Replace in Mod copies the Level into Assets, keeping its ID", replaced ?? Log(shell));
        shell.OpenScene(Path.Combine(mod.AssetsFolder, "Scenes", "Level.crscene"));
        yield return 2;
        shell.CreateEmpty(Entity.Null);
        Check(shell.SaveScene(), "the mod's Level saves with one more entity");

        // A cooked asset replaced from a file: the game's own source, the first kind it has.
        AssetEntry? cooked = null;
        foreach (string kind in (string[])[".crsound", ".crtexture", ".crmesh"])
        {
            cooked ??= database.Assets.FirstOrDefault(entry => entry.IsGames && database.KindOf(entry.Id) == kind &&
                File.Exists(Path.Combine(game, "Assets", AssetPaths.WithinRoot(entry.Path))));
        }
        string? replacedFile = cooked is null ? null
            : shell.ReplaceInMod(cooked.Id, Path.Combine(game, "Assets", AssetPaths.WithinRoot(cooked.Path)));
        Check(cooked is not null && replacedFile is not null && database.Find(cooked.Id) is { IsGames: false, Importer.Length: > 0 },
            "a cooked asset is replaced from a file, with the game's asset's ID", cooked?.Path ?? "none to replace");

        // A system of the mod's own, using the game's types.
        File.WriteAllText(Path.Combine(mod.CodeFolder, "Rocks.cs"), """
            using Crucible.Diagnostics;
            using Crucible.Ecs;
            using Crucible.Loop;

            namespace BigRocks;

            [System(Phases.Update)]
            public sealed class RockSystem : GameSystem
            {
                public override void Start(FrameContext context) =>
                    Log.Info($"BigRocks: the mod's system started, beside the game's {typeof(Walker.Waypoint).Name}");

                public override void Run(FrameContext context)
                {
                }
            }

            """);
        string? modBuilt = shell.BuildMod();
        string modOut = Path.Combine(mod.Root, "Build", "Mod", "BigRocks");
        Check(modBuilt == modOut, "Build Mod builds the mod into Build/Mod/BigRocks", modBuilt ?? Log(shell));
        if (modBuilt is null)
        {
            yield break;
        }
        ModManifest manifest = Json.Deserialize<ModManifest>(File.ReadAllBytes(Path.Combine(modOut, "BigRocks" + ModLoader.ManifestExtension)));
        Check(manifest is { Name: "BigRocks", Game: "Walker", GameVersion: "1.2.0", HasCode: true } &&
              File.Exists(Path.Combine(modOut, "BigRocks.dll")),
            "its manifest names the game and its version, and its code is there", $"{manifest.Game} {manifest.GameVersion}");
        byte[] archive = File.ReadAllBytes(Path.Combine(modOut, "BigRocks.crpak"));
        HashSet<AssetId> packed = [.. ArchiveWriter.ReadIndex(archive).Select(entry => entry.Id)];
        Check(ArchiveWriter.ReadHeader(archive).Role == ArchiveRole.Mod && packed.Contains(_level) && cooked is not null &&
              packed.Contains(cooked.Id) && !packed.Contains(RuntimeSettings.Id) &&
              !catalog.Assets.Any(entry => packed.Contains(entry.Id) && entry.Id != _level && entry.Id != cooked.Id && entry.Parent != cooked.Id),
            "its archive, a mod's, holds what it replaces and nothing else of the game's", $"{packed.Count} assets");

        // Played: the mod in the player data folder.
        string player = Path.Combine(folder, "mods-player");
        // macOS's player data is under the home folder's Library (ADR 0181),
        // so there the home moves, put back when the check ends.
        _dataVariable = OperatingSystem.IsWindows() ? "LOCALAPPDATA" : OperatingSystem.IsMacOS() ? "HOME" : "XDG_DATA_HOME";
        _dataBefore = Environment.GetEnvironmentVariable(_dataVariable);
        Environment.SetEnvironmentVariable(_dataVariable, player);
        string installed = Path.Combine(player, OperatingSystem.IsMacOS() ? Path.Combine("Library", "Application Support") : "",
            "Walker", "Mods", "BigRocks");
        Directory.CreateDirectory(installed);
        foreach (string file in Directory.EnumerateFiles(modOut))
        {
            File.Copy(file, Path.Combine(installed, Path.GetFileName(file)));
        }
        foreach (int wait in RunPackage(shell, package))
        {
            yield return wait;
        }
        Check(_run.Contains("Crucible.Mods: loaded BigRocks 1.0.0", StringComparison.Ordinal) &&
              _run.Contains("BigRocks: the mod's system started, beside the game's Waypoint", StringComparison.Ordinal) &&
              _run.Contains(": 13 entities at the top", StringComparison.Ordinal),
            "the game plays with the mod: loaded, its system run, its Level played", Tail(_run));

        // Turned off by the player: as released.
        File.WriteAllBytes(Path.Combine(player, "Walker", ModLoader.ListFile),
            Json.Serialize(new ModList { Mods = [new ModListEntry { Name = "BigRocks", Enabled = false }] }));
        foreach (int wait in RunPackage(shell, package))
        {
            yield return wait;
        }
        Check(!_run.Contains("BigRocks: the mod's system started", StringComparison.Ordinal) &&
              _run.Contains(": 12 entities at the top", StringComparison.Ordinal),
            "with the mod turned off, the game plays as released", Tail(_run));
    }

    private string _run = "";

    // The game's package run as a player runs it, until it ends.
    private IEnumerable<int> RunPackage(Shell shell, string package)
    {
        int ended = Count(Log(shell), "The standalone run ended");
        Check(shell.RunPackageOf("Walker", package, "--headless", "--frames", "30"), "the package starts");
        long started = Environment.TickCount64;
        while (Count(Log(shell), "The standalone run ended") == ended && Environment.TickCount64 - started < 120000)
        {
            yield return 2;
        }
        string[] lines = Log(shell).Split('\n');
        int start = Array.FindLastIndex(lines, line => line.StartsWith("Running ", StringComparison.Ordinal));
        _run = string.Join("\n", lines[Math.Max(start, 0)..]);
    }

    private static string Log(Shell shell) => shell.LogPanel is { } log ? string.Join("\n", log.Lines) : "";

    private static int Count(string log, string text) =>
        log.Split('\n').Count(line => line.Contains(text, StringComparison.Ordinal));

    private static string Tail(string log) => string.Join(" | ", log.Split('\n').TakeLast(10));

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"ModChecks: FAILED: {what} {detail}");
        }
    }
}
