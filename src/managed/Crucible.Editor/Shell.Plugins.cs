using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.Loader;
using Crucible.Assets;
using Crucible.Hosting;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// Plugins (ADR 0118): what's wrong with the project's, its compiled ones
/// loaded once (their extensions started) and kept across the game's
/// reloads, compiled plugins' assets kept as they are, and Build Plugins.
/// Source plugins build and reload with the game (GameBuilder, Shell.Play).
/// </summary>
internal sealed partial class Shell
{
    private LoadedPlugins? _compiledPlugins;
    // The official plugins (ADR 0123): loaded once when the editor starts and
    // kept until it quits; each project's list says whose extensions start.
    private LoadedPlugins? _officialPlugins;
    private readonly Dictionary<string, Assembly> _officialEditors = new(StringComparer.Ordinal);
    private readonly List<OfficialPluginChecks> _officialChecks = [];
    // The compiled plugins as loaded: names and their assemblies' hashes, to
    // tell when Plugins/ changed under them.
    private string _compiledLoaded = "";
    private AssetWatcher? _pluginsWatcher;
    // The plugins File > Build Plugins… is choosing a folder for.
    private IReadOnlyList<Plugin>? _buildingPlugins;

    /// <summary>The compiled plugins loaded now, for the game's context and theirs to share (Dependencies).</summary>
    internal static LoadedPlugins? CompiledPlugins { get; private set; }

    /// <summary>The official plugins, loaded once (ADR 0123), for the game's context to share (Dependencies).</summary>
    internal static LoadedPlugins? OfficialPluginsLoaded { get; private set; }

    // The importers the project's plugins bring (ADR 0138), found by type
    // in their editor assemblies loaded now (the official ones it uses, and
    // its compiled ones): each concrete Importer with a constructor taking
    // nothing. Before the asset database opens, so first imports have them.
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = JitOnly)]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = JitOnly)]
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = JitOnly)]
    private List<Importer> PluginImporters(Project project) => ImportersIn(
    [
        .. project.OfficialPlugins.Select(plugin => _officialEditors.GetValueOrDefault(plugin.Name)).OfType<Assembly>(),
        .. _compiledPlugins?.EditorAssemblies ?? [],
    ], LogError);

    // The plugins' import extensions (ADR 0156), found as their importers are.
    private List<ImportExtension> PluginImportExtensions(Project project) => ImportExtensionsIn(
    [
        .. project.OfficialPlugins.Select(plugin => _officialEditors.GetValueOrDefault(plugin.Name)).OfType<Assembly>(),
        .. _compiledPlugins?.EditorAssemblies ?? [],
    ], LogError);

    /// <summary>The importers in assemblies: each concrete Importer with a constructor taking nothing.</summary>
    internal static List<Importer> ImportersIn(IEnumerable<Assembly> assemblies, Action<string> logError) =>
        MadeIn<Importer>(assemblies, "importer", logError);

    /// <summary>The import extensions in assemblies (ADR 0156), found as importers are.</summary>
    internal static List<ImportExtension> ImportExtensionsIn(IEnumerable<Assembly> assemblies, Action<string> logError) =>
        MadeIn<ImportExtension>(assemblies, "import extension", logError);

    // Each concrete T in the assemblies with a constructor taking nothing, made.
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = JitOnly)]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = JitOnly)]
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = JitOnly)]
    private static List<T> MadeIn<T>(IEnumerable<Assembly> assemblies, string what, Action<string> logError) where T : class
    {
        List<T> made = [];
        foreach (Type type in assemblies.SelectMany(TypesOf)
                     .Where(type => type is { IsClass: true, IsAbstract: false } && type.IsSubclassOf(typeof(T)) &&
                                    type.GetConstructor(Type.EmptyTypes) is not null))
        {
            try
            {
                made.Add((T)Activator.CreateInstance(type)!);
            }
            catch (TargetInvocationException exception)
            {
                logError($"The {what} {type.Name} can't be made: {exception.InnerException?.Message}");
            }
        }
        return made;
    }

    // Starting: every official plugin beside the editor loaded (its runtime
    // and editor assemblies, and its checks' where they're built), its
    // checks made.
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = JitOnly)]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = JitOnly)]
    private void LoadOfficialPlugins()
    {
        List<string> problems = [];
        Plugin[] official = [.. Crucible.Assets.OfficialPlugins.Read(Crucible.Assets.OfficialPlugins.Folder, [Crucible.Assets.OfficialPlugins.All], problems)
            .Where(plugin => plugin.HasEditorAssembly)];
        foreach (string problem in problems)
        {
            LogWarning(problem);
        }
        if (official.Length == 0)
        {
            return;
        }
        string[] checks = [.. official.Select(plugin => Path.Combine(plugin.Folder, plugin.Name + ".Editor.Checks.dll")).Where(File.Exists)];
        // Its runtime assembly first (ADR 0138), which its editor assembly
        // uses. A damaged one is left out, and the rest are there.
        HashSet<int> missing = [];
        _officialPlugins = GameLoader.LoadPlugins([.. official.Select(plugin => (plugin.HasCode ? plugin.Assembly : null, (string?)plugin.EditorAssembly)),
            .. checks.Select(path => ((string?)null, (string?)path))], (at, exception) =>
        {
            missing.Add(at);
            string name = at < official.Length ? official[at].Name : Path.GetFileNameWithoutExtension(checks[at - official.Length]);
            LogError($"The official plugin {name} can't be loaded: {exception.Message}");
        });
        OfficialPluginsLoaded = _officialPlugins;
        Plugin[] loaded = [.. official.Where((_, at) => !missing.Contains(at))];
        for (int i = 0; i < loaded.Length; ++i)
        {
            _officialEditors[loaded[i].Name] = _officialPlugins.EditorAssemblies[i];
        }
        foreach (Assembly assembly in _officialPlugins.EditorAssemblies.Skip(loaded.Length))
        {
            foreach (Type type in TypesOf(assembly).Where(type => type is { IsClass: true, IsAbstract: false } &&
                                                                     type.IsSubclassOf(typeof(OfficialPluginChecks))))
            {
                _officialChecks.Add((OfficialPluginChecks)Activator.CreateInstance(type, nonPublic: true)!);
            }
        }
        foreach (OfficialPluginChecks check in _officialChecks)
        {
            check.Start(this, _context);
        }
    }

    // Each frame: the official plugins' checks, if they're running.
    internal void RunOfficialChecks()
    {
        foreach (OfficialPluginChecks check in _officialChecks)
        {
            check.Run(this, _context);
        }
    }

    /// <summary>
    /// Whether the editor may change an asset path (ADR 0118): not in a
    /// compiled plugin, whose assets are as it was built with; says so if not.
    /// </summary>
    public bool CanChange(string assetPath)
    {
        if (Project is not { } project || !project.IsReadOnly(assetPath))
        {
            return true;
        }
        LogWarning(project.IsMod && AssetPaths.PluginOf(assetPath) == "Game"
            ? $"{assetPath} is the game's: Replace in Mod (its menu in Assets) to change it"
            : $"{AssetPaths.PluginOf(assetPath)} is a compiled plugin; its assets can't be changed here");
        return false;
    }

    /// <summary>Whether Show in Assets is ticked for a plugin (ADR 0190), so the Assets panel shows it whole.</summary>
    internal bool ShowsAll(Plugin plugin) =>
        !plugin.IsOfficial && Project is { } project &&
        Settings.ShownPlugins.TryGetValue(Path.GetFullPath(project.ProjectFilePath), out IReadOnlyList<string>? shown) && shown.Contains(plugin.Name);

    /// <summary>
    /// The Plugins window's Show in Assets ticks. One without an Assets
    /// folder gets it, to add files to.
    /// </summary>
    internal void SetShownPlugins(IReadOnlyList<string> names)
    {
        if (Project is not { } project)
        {
            return;
        }
        Settings.SetShownPlugins(project.ProjectFilePath, names);
        SaveSettings();
        foreach (Plugin plugin in project.Plugins.Where(plugin => ShowsAll(plugin) && !Directory.Exists(plugin.AssetsFolder)))
        {
            try
            {
                Directory.CreateDirectory(plugin.AssetsFolder);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                LogError($"{plugin.AssetsFolder}: {exception.Message}");
            }
        }
        RefreshAssets();
    }

    // By the names on disk, letter for letter, whatever this system's file names allow.
    internal static bool IsFolderIn(string root, string folder)
    {
        string at = root;
        string[] parts = folder.Replace('\\', '/').Trim('/').Split('/');
        foreach (string part in parts)
        {
            if (!Directory.Exists(at) || !Directory.EnumerateDirectories(at).Any(child => Path.GetFileName(child) == part))
            {
                return false;
            }
            at = Path.Combine(at, part);
        }
        return true;
    }

    /// <summary>As <see cref="CanChange"/>, for a file by its full path.</summary>
    public bool CanChangeFile(string file) => Project?.AssetPathOf(file) is not { } path || CanChange(path);

    // Opening a project: what's wrong with its plugins, and its compiled ones loaded.
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = JitOnly)]
    private void OpenProjectPlugins(Project project)
    {
        ClosePlugins();
        foreach (string problem in project.PluginProblems)
        {
            LogWarning(problem);
        }
        foreach (Plugin plugin in project.Plugins)
        {
            foreach (string folder in plugin.Manifest.SharedAssets.Where(folder => !IsFolderIn(plugin.AssetsFolder, folder)))
            {
                LogWarning($"{plugin.Name} shares the folder {folder}, which isn't in its Assets");
            }
        }
        static string Named(Plugin plugin) => plugin.Name + (plugin.Manifest.Version.Length > 0 ? " " + plugin.Manifest.Version : "");
        if (project.Plugins.Any(plugin => !plugin.IsOfficial))
        {
            Log("Plugins: " + string.Join(", ", project.Plugins.Where(plugin => !plugin.IsOfficial).Select(plugin =>
                $"{Named(plugin)} ({(plugin.IsCompiled ? "compiled" : "source")})")));
        }
        if (project.OfficialPlugins.Any())
        {
            Log("Official plugins: " + string.Join(", ", project.OfficialPlugins.Select(Named)));
        }
        // The official ones (ADR 0123) the project uses: their extensions
        // started; they're loaded already.
        foreach (Plugin plugin in project.OfficialPlugins)
        {
            if (_officialEditors.TryGetValue(plugin.Name, out Assembly? editor))
            {
                StartExtensions(editor, kept: true, plugin.Name);
            }
        }
        // Their panels and workspaces the layout kept for an official plugin
        // this project leaves out: dropped, as they'd never come.
        HashSet<string> used = [.. project.OfficialPlugins.Select(plugin => plugin.Name)];
        foreach (PendingPanel pending in _open.Values.OfType<PendingPanel>().ToArray())
        {
            if (pending.OfficialPlugin is { } official && !used.Contains(official))
            {
                ClosePanel(pending);
            }
        }
        Plugin[] compiled = [.. project.Plugins.Where(plugin => plugin.IsCompiled && !plugin.IsOfficial && plugin.HasCode)];
        _compiledLoaded = CompiledSignature(project);
        if (compiled.Length > 0)
        {
            try
            {
                _compiledPlugins = GameLoader.LoadPlugins([.. compiled.Select(plugin =>
                    ((string?)plugin.Assembly, plugin.HasEditorAssembly ? plugin.EditorAssembly : null))]);
                CompiledPlugins = _compiledPlugins;
            }
            catch (Exception exception) when (exception is IOException or BadImageFormatException or FileLoadException)
            {
                LogError($"The compiled plugins can't be loaded: {exception.Message}");
            }
            foreach (Assembly assembly in _compiledPlugins?.EditorAssemblies ?? [])
            {
                StartExtensions(assembly, kept: true);
            }
        }
        _pluginsWatcher?.Dispose();
        _pluginsWatcher = null;
        if (Directory.Exists(project.PluginsFolder))
        {
            try
            {
                _pluginsWatcher = new AssetWatcher(project.PluginsFolder);
            }
            catch (Exception exception) when (exception is IOException or ArgumentException or PlatformNotSupportedException)
            {
                Log($"Can't watch {project.PluginsFolder} for changes: {exception.Message}");
            }
        }
    }

    // Closing a project (or opening another): its compiled plugins'
    // extensions stopped and the plugins unloaded.
    private void ClosePlugins()
    {
        StopExtensions(keepPanels: false, all: true);
        _pluginsWatcher?.Dispose();
        _pluginsWatcher = null;
        if (_compiledPlugins is not { } loaded)
        {
            return;
        }
        if (loaded.Assemblies.Concat(loaded.EditorAssemblies).FirstOrDefault() is { } any && AssemblyLoadContext.GetLoadContext(any) is { } context)
        {
            Forget(context);
        }
        _compiledPlugins = null;
        CompiledPlugins = null;
        WeakReference unloaded = loaded.Unload();
        // A game still loaded (another project's, until this one's replaces
        // it) holds them until then.
        if (_game is null && !GameLoader.WaitForUnload(unloaded))
        {
            Log("The compiled plugins didn't unload: something still holds on to them");
        }
    }

    // Each frame: a change in Plugins/ reads them again. A source plugin's
    // code and assets follow (a build, a rescan); compiled plugins changed
    // need the project opened again, as they load once.
    private void PollPlugins()
    {
        if (_pluginsWatcher is null || !_pluginsWatcher.TakeSettled(out _, out _) || Project is not { } project)
        {
            return;
        }
        string[] before = [.. project.PluginProblems];
        project.RefreshPlugins();
        foreach (string problem in project.PluginProblems.Except(before))
        {
            LogWarning(problem);
        }
        if (CompiledSignature(project) != _compiledLoaded)
        {
            LogWarning("The compiled plugins changed: open the project again to load them");
        }
        RefreshAssets();
        if (_builder is { HasCode: true } builder && builder.Start())
        {
            Status($"Building {builder.AssemblyName}…");
        }
    }

    internal static string CompiledSignature(Project project) =>
        string.Join("\n", project.Plugins.Where(plugin => plugin.IsCompiled && !plugin.IsOfficial).Select(plugin =>
            $"{plugin.Name} {(File.Exists(plugin.Assembly) ? ContentHash.OfFile(plugin.Assembly) : "")} " +
            (File.Exists(plugin.EditorAssembly) ? ContentHash.OfFile(plugin.EditorAssembly) : "") +
            string.Concat(plugin.HasNative
                ? Directory.EnumerateFiles(plugin.NativeFolder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
                    .Select(file => $" {Path.GetRelativePath(plugin.NativeFolder, file)} {ContentHash.OfFile(file)}")
                : [])));

    // -----------------------------------------------------------------------
    // Build Plugins
    // -----------------------------------------------------------------------

    private void RegisterPluginCommands()
    {
        Commands.Add(new Command("File.BuildPlugins", "Build Plugins…", () => ShowBuildPlugins(),
            () => Project?.Plugins.Any(plugin => !plugin.IsCompiled) == true && !(_builder?.IsBuilding ?? false)));
    }

    /// <summary>The Build Plugins window while it's open, for the checks.</summary>
    internal BuildPluginsDialog? BuildPluginsDialog { get; private set; }

    // Which source plugins, if there's more than one; then where (ADR 0191).
    internal BuildPluginsDialog? ShowBuildPlugins()
    {
        Plugin[] sources = [.. Project?.Plugins.Where(plugin => !plugin.IsCompiled) ?? []];
        if (sources.Length < 2 || BuildPluginsDialog is { IsOpen: true })
        {
            if (sources.Length == 1)
            {
                ChoosePluginFolder(sources);
            }
            return BuildPluginsDialog;
        }
        BuildPluginsDialog dialog = new(this, sources);
        dialog.Closed += _ => BuildPluginsDialog = null;
        BuildPluginsDialog = dialog;
        dialog.Open(Main.Root);
        return dialog;
    }

    internal void ChoosePluginFolder(IReadOnlyList<Plugin> plugins)
    {
        _buildingPlugins = plugins;
        Platform.Api.ShowOpenFolderDialog(Main.Window, Project?.Root ?? "");
    }

    // The folder dialog's answer: the plugins built into it. Cancelled, the
    // Build Plugins window is still there, its ticks kept.
    internal void PluginFolderChosen(string? folder)
    {
        IReadOnlyList<Plugin>? plugins = _buildingPlugins;
        _buildingPlugins = null;
        if (plugins is not null && folder is not null)
        {
            BuildPluginsDialog?.Close();
            BuildPlugins(plugins, folder);
        }
    }

    // Each in turn, one that fails not stopping the rest.
    private void BuildPlugins(IReadOnlyList<Plugin> plugins, string folder)
    {
        string[] failed = [.. plugins.Where(plugin => !BuildPlugin(plugin, folder)).Select(plugin => plugin.Name)];
        if (plugins.Count < 2)
        {
            return; // said already
        }
        int built = plugins.Count - failed.Length;
        string count = $"Built {built} plugin{(built == 1 ? "" : "s")}";
        string without = $"{FoundCppTools.And(failed)} didn't build";
        Status(failed.Length == 0 ? count : built == 0 ? without : $"{count}, {without}");
    }

    /// <summary>
    /// Builds a source plugin into <c>&lt;folder&gt;/&lt;Name&gt;</c> (ADR 0118), ready for
    /// another game's Plugins/: its assemblies, its assets, and its manifest
    /// stamped with this Crucible's version. Waits for the build.
    /// </summary>
    public bool BuildPlugin(Plugin plugin, string folder)
    {
        if (_builder is not { } builder)
        {
            return false;
        }
        Log($"Building the plugin {plugin.Name}…");
        PluginBuild built = builder.BuildPlugin(plugin, folder);
        if (!built.Succeeded)
        {
            foreach (BuildError error in built.Errors)
            {
                LogError($"Build Plugins: {Relative(error)}");
            }
            Status($"{plugin.Name} didn't build");
            return false;
        }
        Log($"Built {plugin.Name} into {built.Folder}{(plugin.HasNative ? ", with its C++ as source" : "")}");
        Status($"Built {plugin.Name}");
        return true;
    }
}
