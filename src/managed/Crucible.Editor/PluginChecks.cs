using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Hosting;
using Crucible.Loop;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// Plugins checking themselves (ADR 0118), for CTest's launcher.jit.plugins:
/// run with the Walker's project and <c>--game-arg check-plugins=&lt;folder&gt;</c>.
/// On a copy of the project, a source plugin (a component, a system, an
/// editor extension, an asset) built, loaded, run, and reloaded with the
/// game, packaged without its editor code, and built to share; then a
/// second copy using the compiled build, loaded once and kept across the
/// game's reloads, its assets left as they are, and a plugin built for
/// another Crucible refused. The second copy is left for the package tests.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class PluginChecks : GameSystem
{
    private const string JitOnly = "The editor runs JIT only (ADR 0016); the game's assemblies are loaded, not trimmed.";
    private const string ChainPath = "Waypoints:Paths/Loop.crchain";

    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";
    private readonly List<string> _logged = [];

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-plugins", out string? folder))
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
        Console.WriteLine(_failures == 0
            ? $"PluginChecks: all {_checks} checks passed"
            : $"PluginChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        shell.Logged += _logged.Add;
        string folder = Path.GetFullPath(_folder);

        // A source plugin in a copy of the Walker, and game code using it.
        string copy = Path.Combine(folder, "plugins-project");
        AssetChecks.OpenCopy(shell, copy, null, withoutEditorCode: true);
        Project first = shell.Project!;
        // Its file leaves the official plugins out (ADR 0123), but for those
        // the engine's parts moved into (ADR 0156): no map mode.
        Check(first.Official.SequenceEqual(Project.MovedIntoPlugins) &&
              first.OfficialPlugins.All(official => Project.MovedIntoPlugins.Contains(official.Name)) &&
              !shell.RunCreateItem("2D/Tilemap", Entity.Null) &&
              !_logged.Any(line => line.StartsWith("Official plugins:", StringComparison.Ordinal) && line.Contains("Tilemaps", StringComparison.Ordinal)),
            "a project leaving the official plugins out has none of theirs", Logged());
        // Nor their runtime (ADR 0138): Tilemaps' module isn't the project's, so it's not packaged or run with it.
        Check(!shell.NativeModules.Any(module => module.LibraryName == "Tilemaps.Native") &&
              first.Plugins.All(plugin => plugin.Name != "Tilemaps"),
            "nor their runtime: no Tilemaps module or assembly", string.Join(", ", shell.NativeModules.Select(module => module.LibraryName)));
        string plugin = Path.Combine(first.PluginsFolder, "Waypoints");
        WritePlugin(plugin, version: 1);
        File.WriteAllText(Path.Combine(first.CodeFolder, "UsesWaypoints.cs"), UsesWaypoints("1"));
        _logged.Clear();
        shell.OpenProject(first.ProjectFilePath);
        yield return 3;
        first = shell.Project!;
        Check(_logged.Contains("Plugins: Waypoints 1.0.0 (source)"), "the project's plugins listed", Logged());
        // Loaded again: the copy's game was loaded when it first opened.
        Check(_logged.Any(line => line.StartsWith("Reloaded Waypoints.dll, Walker.dll, Waypoints.Editor.dll", StringComparison.Ordinal)),
            "the plugin built and loaded with the game, its editor assembly too", Logged());
        (bool inGame, bool compiled) = Where(shell);
        Check(inGame && !compiled, "a source plugin is in the game's context");
        Check(SavedComponents.Find("Waypoints.Waypoint") is not null, "its component registered, and saved by scenes");
        Check(Run(shell, "Waypoints.Version") && _logged.Contains("Waypoints v1"), "its editor extension started", Logged());
        Check(shell.Main.MenuBar.Menus.FirstOrDefault(menu => menu.Title == "Tools")?.Items.OfType<MenuItem>()
                  .Any(item => item.Title == "Waypoints") == true, "its command under Tools > Waypoints");
        Check(shell.Database?.Find(ChainPath) is { } chain && shell.Database.ImportedFile(chain.Id) is not null,
            "its asset found by its plugin's name, and imported");
        foreach (int wait in InAssets(shell, plugin, first.ProjectFilePath))
        {
            yield return wait;
        }
        first = shell.Project!;

        // Its system runs with the game's.
        shell.Commands.Find("Play.Toggle")!.Execute();
        yield return 5;
        Check(StaticOf(shell, "Waypoints.WaypointSystem", "Started") is int started && started > 0, "its system runs in Play");
        shell.Commands.Find("Play.Toggle")!.Execute();
        yield return 2;

        // Changed, it rebuilds and reloads with the game, the old version unloaded.
        WritePlugin(plugin, version: 2);
        _logged.Clear();
        Check(shell.BuildCode(), "a changed plugin builds", Logged());
        Check(_logged.Any(line => line.StartsWith("Reloaded Waypoints.dll", StringComparison.Ordinal)) &&
              !_logged.Any(line => line.Contains("didn't unload", StringComparison.Ordinal)), "and reloads, the old one unloaded", Logged());
        Check(Run(shell, "Waypoints.Version") && _logged.Contains("Waypoints v2"), "its new extension running");
        yield return 2;

        // A package has its runtime assembly, not its editor assembly.
        first.Build.Configuration = PackageConfiguration.Development;
        first.Build.Runtime = PackageRuntime.Jit;
        first.Build.ReadyToRun = false;
        string package = Path.Combine(folder, "plugins-package");
        PackageResult? packaged = shell.Build(package);
        Check(packaged is { Succeeded: true }, "the project packages", string.Join(" | ", packaged?.Errors ?? []));
        string data = Path.Combine(Project.PackageRoot(package, Project.ThisPlatform), "Data");
        Check(File.Exists(Path.Combine(data, "Waypoints.dll")) && !File.Exists(Path.Combine(data, "Waypoints.Editor.dll")),
            "the package has the plugin and none of its editor code");

        // Built to share: its assemblies, assets, and manifest stamped with this Crucible.
        Plugin source = first.PluginNamed("Waypoints")!;
        _logged.Clear();
        Check(!shell.BuildPlugin(source, first.PluginsFolder) &&
              _logged.Contains("Build Plugins: Waypoints can't be built into its own folder"), "not into its own folder", Logged());
        string shared = Path.Combine(folder, "plugins-shared");
        Check(shell.BuildPlugin(source, shared), "Build Plugins builds it", Logged());
        string built = Path.Combine(shared, "Waypoints");
        Check(File.Exists(Path.Combine(built, "Waypoints.dll")) && File.Exists(Path.Combine(built, "Waypoints.Editor.dll")) &&
              File.Exists(Path.Combine(built, "Assets", "Paths", "Loop.crchain")) && !Directory.Exists(Path.Combine(built, "Code")),
            "with its assemblies and assets, and no source");
        JsonObject? manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(built, "Waypoints.crplugin"))) as JsonObject;
        Check(manifest?["Crucible"]?.GetValue<string>() == CrucibleVersion.Text && manifest["Version"]?.GetValue<string>() == "1.0.0",
            "its manifest names this Crucible", manifest?.ToJsonString() ?? "");
        Check(manifest?["SharedAssets"] is JsonArray { Count: 1 } shares && shares[0]!.GetValue<string>() == "Paths",
            "and the folder it shares", manifest?.ToJsonString() ?? "");
        Check(shell.BuildPlugin(source, shared), "built again over its last build");
        yield return 2;

        // Another copy using the compiled build, and one built for another Crucible.
        string second = Path.Combine(folder, "plugins-compiled-project");
        if (Directory.Exists(second))
        {
            Directory.Delete(second, recursive: true);
        }
        AssetChecks.CopyProject(first.Root, second, withCache: true);
        string secondPlugins = Path.Combine(second, "Plugins");
        Directory.Delete(Path.Combine(secondPlugins, "Waypoints"), recursive: true);
        AssetChecks.CopyProject(built, Path.Combine(secondPlugins, "Waypoints"));
        Directory.CreateDirectory(Path.Combine(secondPlugins, "Old"));
        File.WriteAllText(Path.Combine(secondPlugins, "Old", "Old.crplugin"), """{ "Name": "Old", "Crucible": "0.0.1" }""");
        _logged.Clear();
        shell.OpenProject(Path.Combine(second, Path.GetFileName(first.ProjectFilePath)));
        yield return 3;
        Project project = shell.Project!;
        string line = CrucibleVersion.Line;
        Check(_logged.Contains($"Old was built for Crucible 0.0; this is {line}. Rebuild it for {line}"),
            "a plugin built for another Crucible refused, and why", Logged());
        Check(_logged.Contains("Plugins: Waypoints 1.0.0 (compiled)"), "the compiled plugin listed", Logged());
        (inGame, compiled) = Where(shell);
        Check(!inGame && compiled, "a compiled plugin is in its own context, shared with the game's");
        Check(Run(shell, "Waypoints.Version") && _logged.Contains("Waypoints v2"), "its editor extension started");
        WeakReference loaded = PluginAssembly(shell);

        // The game reloads; the compiled plugin stays.
        File.WriteAllText(Path.Combine(project.CodeFolder, "UsesWaypoints.cs"), UsesWaypoints("2"));
        _logged.Clear();
        Check(shell.BuildCode(), "game code using the compiled plugin builds", Logged());
        Check(PluginAssembly(shell).Target is { } after && after == loaded.Target, "and the plugin isn't loaded again");
        Check(Run(shell, "Waypoints.Version") && _logged.Count(entry => entry == "Waypoints v2") == 1, "its extension kept running");
        shell.Commands.Find("Play.Toggle")!.Execute();
        yield return 5;
        Check(StaticOf(shell, "Waypoints.WaypointSystem", "Started") is int runs && runs > 0, "its system runs in Play");
        shell.Commands.Find("Play.Toggle")!.Execute();
        yield return 2;

        // Its assets are as it was built with.
        _logged.Clear();
        Check(shell.Database?.Find(ChainPath) is not null, "its asset found");
        Check(!shell.CanChange(ChainPath) &&
              _logged.Contains("Waypoints is a compiled plugin; its assets can't be changed here"), "and can't be changed", Logged());
        AssetsPanel assets = Assets(shell);
        Check(assets.RootFolders.SequenceEqual(["", "Waypoints:"]) && !AssetsPanel.Visible(shell, "Waypoints:Hidden") &&
              AssetsPanel.Visible(shell, "Waypoints:Paths", files: true), "whoever uses it sees the folder it shares", string.Join(", ", assets.RootFolders));
        Check(!shell.WriteExtensionFile("Waypoints:Notes.txt", [1], "Note"), "an extension can't write there either");

        // The package tests cook its asset with the level.
        project.SaveBuild(new BuildSettings { Scenes = [.. project.Build.Scenes], Include = ["Waypoints:Paths"] });
        shell.Logged -= _logged.Add;
    }

    private static AssetsPanel Assets(Shell shell) => shell.Main.DockSpace.Panels.OfType<AssetsPanel>().Single();

    // What of a plugin the Assets panel shows (ADR 0190): nothing, all of it
    // once Show in Assets is ticked, or the folders it shares.
    private IEnumerable<int> InAssets(Shell shell, string plugin, string projectFile)
    {
        AssetsPanel assets = Assets(shell);
        Check(assets.RootFolders.SequenceEqual([""]), "a plugin doesn't show in the Assets panel", string.Join(", ", assets.RootFolders));
        PluginsDialog? dialog = shell.ShowPlugins();
        yield return 2;
        Check(dialog is not null && dialog.Shown.Keys.SequenceEqual(["Waypoints"]) && !dialog.Shown["Waypoints"].IsOn,
            "the Plugins window has Show in Assets for the project's own, not ticked");
        dialog!.Shown["Waypoints"].IsOn = true;
        dialog.Answer(true);
        yield return 3;
        assets = Assets(shell);
        Check(assets.RootFolders.SequenceEqual(["", "Waypoints:"]) && AssetsPanel.CanMakeIn(shell, "Waypoints:"),
            "ticked, it shows, and things can be made in it", string.Join(", ", assets.RootFolders));
        Check(shell.Settings.ShownPlugins.Values.Any(names => names.SequenceEqual(["Waypoints"])), "the tick is in the person's settings");
        // With no Assets folder, it's made.
        string files = Path.Combine(plugin, "Assets"), aside = files + "-aside";
        Directory.Move(files, aside);
        shell.SetShownPlugins(["Waypoints"]);
        Check(Directory.Exists(files), "one ticked with no Assets folder gets it");
        Directory.Delete(files);
        Directory.Move(aside, files);
        dialog = shell.ShowPlugins();
        yield return 2;
        Check(dialog!.Shown["Waypoints"].IsOn, "ticked when it opens again");
        assets.ShowFolder("Waypoints:Paths");
        dialog.Shown["Waypoints"].IsOn = false;
        dialog.Answer(true);
        yield return 3;
        Check(assets.RootFolders.SequenceEqual([""]) && assets.Folder.Length == 0, "unticked, it's gone, and the panel is back at Assets", assets.Folder);

        // Sharing only what isn't there: no row, for the plugin or a folder on the way.
        Plugin sharing = shell.Project!.PluginNamed("Waypoints")!;
        sharing.Manifest.SharedAssets.Add("Paths/Missing");
        shell.RefreshAssets();
        yield return 2;
        Check(assets.RootFolders.SequenceEqual([""]) && !AssetsPanel.Visible(shell, "Waypoints:Paths"),
            "a plugin sharing only folders it doesn't have has no row", string.Join(", ", assets.RootFolders));
        sharing.Manifest.SharedAssets.Clear();

        // Sharing Paths/Inner, and a folder that isn't there.
        Directory.CreateDirectory(Path.Combine(files, "Paths", "Inner", "Deep"));
        Directory.CreateDirectory(Path.Combine(files, "Hidden"));
        File.WriteAllText(Path.Combine(files, "Paths", "Inner", "Notes.txt"), "Notes");
        File.WriteAllText(Path.Combine(plugin, "Waypoints.crplugin"),
            """{ "Name": "Waypoints", "Version": "1.0.0", "Uses": [], "SharedAssets": ["Paths/Inner", "paths"] }""");
        _logged.Clear();
        shell.OpenProject(projectFile);
        yield return 3;
        Check(_logged.Contains("Waypoints shares the folder paths, which isn't in its Assets") &&
              !_logged.Any(line => line.Contains("shares the folder Paths/Inner", StringComparison.Ordinal)),
            "a shared folder it doesn't have is warned about, its name letter for letter", Logged());
        assets = Assets(shell);
        Check(assets.RootFolders.SequenceEqual(["", "Waypoints:"]), "a plugin sharing a folder shows", string.Join(", ", assets.RootFolders));
        assets.ShowFolder("Waypoints:");
        yield return 2;
        Check(Shown() == "Waypoints:Paths", "only the way to what it shares in it", Shown());
        assets.ShowFolder("Waypoints:Paths");
        yield return 2;
        Check(Shown() == "Waypoints:Paths/Inner", "nor the files on the way", Shown());
        Check(!Enabled(assets.ShowFolderMenu("Waypoints:Paths", default, assets.Folders), "Rename", "Delete", "Create").Any(on => on),
            "nothing is made, renamed, or deleted there");
        Check(Enabled(assets.ShowFolderMenu("Waypoints:Paths/Inner", default, assets.Folders), "Rename", "Delete", "Create").SequenceEqual([false, false, true]),
            "a shared folder can be made in, not renamed or deleted");
        Check(Enabled(assets.ShowFolderMenu("Waypoints:Paths/Inner/Deep", default, assets.Folders), "Rename", "Delete", "Create").All(on => on),
            "and all of it done to a folder inside");
        AssetTile inner = assets.Tiles.Single();
        Check(!Enabled(assets.ShowMenu(inner, default), "Rename", "Delete").Any(on => on), "nor from its tile");
        Menu.CloseAll(shell.Main.Root);
        // Files dragged over where they can't go: the note says why, and nothing comes in.
        string dropped = Path.Combine(_folder, "Dropped.txt");
        File.WriteAllText(dropped, "Dropped");
        DropChecks.Move(shell, DropChecks.Center(assets) + new System.Numerics.Vector2(assets.ActualSize.X / 2 - 24, assets.ActualSize.Y / 2 - 12));
        yield return 2;
        Check(shell.DropNote == "Waypoints shows only its shared folders: drop into one of them" && !assets.Classes.Contains("drop-over"),
            "files over the rest of it: why they can't go there", shell.DropNote);
        DropChecks.Drop(shell, DropChecks.Center(assets) + new System.Numerics.Vector2(assets.ActualSize.X / 2 - 24, assets.ActualSize.Y / 2 - 12), dropped);
        yield return 2;
        Check(!shell.Dropping && !File.Exists(Path.Combine(files, "Paths", "Dropped.txt")), "and they don't");
        // The viewport imports into the panel's folder, so not there either.
        SceneView view = shell.Main.DockSpace.Panels.OfType<ViewportPanel>().Single().View;
        DropChecks.Move(shell, DropChecks.Center(view));
        yield return 2;
        Check(shell.DropNote == "Waypoints shows only its shared folders: drop into one of them", "over the viewport, the same", shell.DropNote);
        DropChecks.Drop(shell, DropChecks.Center(view), dropped);
        yield return 2;
        Check(!shell.Dropping && !File.Exists(Path.Combine(files, "Paths", "Dropped.txt")), "and nothing comes in from there");
        assets.ShowFolder("Waypoints:Paths/Inner");
        yield return 2;
        Check(Shown() == "Waypoints:Paths/Inner/Deep, Waypoints:Paths/Inner/Notes.txt", "all of what's shared shows", Shown());
        Check(!AssetsPanel.Visible(shell, "Waypoints:Paths", files: true) && AssetsPanel.Visible(shell, "Waypoints:Paths/Inner", files: true),
            "Show Prefab in Assets is for what shows");
        assets.ShowFolder("");
        Directory.Delete(Path.Combine(files, "Paths", "Inner"), recursive: true); // Paths is packaged with the project later

        string Shown() => string.Join(", ", assets.Tiles.Select(tile => tile.Path));
        static IEnumerable<bool> Enabled(Menu menu, params string[] titles) => titles.Select(title =>
            (menu.Items.OfType<MenuItem>().Single(item => item.Title == title).State & UIState.Disabled) == 0).ToArray();
    }

    private static void WritePlugin(string folder, int version)
    {
        Directory.CreateDirectory(Path.Combine(folder, "Code", "Editor"));
        Directory.CreateDirectory(Path.Combine(folder, "Assets", "Paths"));
        File.WriteAllText(Path.Combine(folder, "Waypoints.crplugin"), version == 1
            ? """{ "Name": "Waypoints", "Version": "1.0.0", "Uses": [] }"""
            : """{ "Name": "Waypoints", "Version": "1.0.0", "Uses": [], "SharedAssets": ["Paths"] }""");
        File.WriteAllText(Path.Combine(folder, "Code", "Waypoint.cs"), """
            using Crucible.Diagnostics;
            using Crucible.Ecs;
            using Crucible.Loop;
            using Crucible.Serialization;

            namespace Waypoints;

            [Component, Serialized]
            public partial struct Waypoint
            {
                public float Radius;
            }

            [System(Phases.Update)]
            public sealed class WaypointSystem : GameSystem
            {
                public static int Started;

                public override void Start(FrameContext context)
                {
                    ++Started;
                    Log.Info("Waypoints: the plugin's system started");
                }

                public override void Run(FrameContext context)
                {
                }
            }
            """);
        File.WriteAllText(Path.Combine(folder, "Code", "Editor", "WaypointTools.cs"), $$"""
            using Crucible.Editor;
            using Crucible.UI;

            namespace Waypoints.Tools;

            public sealed class WaypointTools : EditorExtension
            {
                public override void Start(EditorContext editor) =>
                    editor.Commands.Add(new Command("Waypoints.Version", "Version", () => editor.Log("Waypoints v{{version}}")), "Tools/Waypoints");
            }
            """);
        string chain = Path.Combine(folder, "Assets", "Paths", "Loop.crchain");
        if (!File.Exists(chain))
        {
            File.WriteAllText(chain, $$"""
                {
                  "$guid": "{{AssetId.New()}}",
                  "Points": [[1, 0], [0, 1], [-1, 0]],
                  "Loop": true
                }
                """);
        }
    }

    private static string UsesWaypoints(string version) => $$"""
        namespace Walker;

        // Game code using a plugin's types (ADR 0118).
        public static class UsesWaypoints
        {
            public static System.Type Type => typeof(Waypoints.Waypoint);
            public const string Version = "{{version}}";
        }
        """;

    private static bool Run(Shell shell, string command) => shell.Commands.Find(command)?.Execute() == true;

    // Whether the game's Waypoints plugin is in the game's context, or the compiled plugins'.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (bool InGame, bool Compiled) Where(Shell shell)
    {
        Assembly? plugin = shell.Game?.Plugins.FirstOrDefault(assembly => assembly.GetName().Name == "Waypoints");
        AssemblyLoadContext? context = plugin is null ? null : AssemblyLoadContext.GetLoadContext(plugin);
        AssemblyLoadContext? game = shell.Game?.Plugins.Count > 0 && shell.Game.EditorAssembly is { } editor
            ? AssemblyLoadContext.GetLoadContext(editor)
            : null;
        bool compiled = plugin is not null && Shell.CompiledPlugins?.Assemblies.Contains(plugin) == true;
        return (context is not null && context == game, compiled);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference PluginAssembly(Shell shell) =>
        new(shell.Game?.Plugins.FirstOrDefault(assembly => assembly.GetName().Name == "Waypoints"));

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = JitOnly)]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = JitOnly)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object? StaticOf(Shell shell, string type, string field) =>
        shell.Game?.Plugins.Select(assembly => assembly.GetType(type)).OfType<Type>().FirstOrDefault()
            ?.GetField(field, BindingFlags.Public | BindingFlags.Static)?.GetValue(null);

    private string Logged() => string.Join(" | ", _logged);

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"PluginChecks: FAILED: {what}{(detail.Length > 0 ? $" ({detail})" : "")}");
        }
    }
}
