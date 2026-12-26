using Crucible.Serialization;

namespace Crucible.Assets;

/// <summary>A project file's contents (ADR 0040).</summary>
[Serialized]
public partial class ProjectFile
{
    public string Name = "";

    /// <summary>The physics layers' names, by layer, up to 32 (ADR 0075); "" for an unnamed layer.</summary>
    public List<string> PhysicsLayers = [];

    /// <summary>What a cook packs (ADR 0098).</summary>
    public BuildSettings Build = new();

    /// <summary>The sorting layers, in drawing order (ADR 0104); "Default" when there are none.</summary>
    public List<SortingLayer> SortingLayers = [];

    /// <summary>
    /// The official plugins it uses (ADR 0123), by name; "*" (the default,
    /// and what a file without the list gets) for all of them.
    /// </summary>
    public List<string> Official = [OfficialPlugins.All];

    /// <summary>
    /// Which of the engine's moves into official plugins the file's
    /// <see cref="Official"/> has been given (ADR 0156, 0159): missing, 1, for a
    /// file from before them; <see cref="Project.PluginsVersion"/> once a
    /// list has gained the plugins.
    /// </summary>
    public int Plugins = 1;

    /// <summary>The game's input actions (ADR 0141), an input asset; none for none.</summary>
    [AssetKind(".crinp")]
    public AssetId Input;

    /// <summary>The game's UI theme (ADR 0167), a style asset; none for the default theme alone.</summary>
    [AssetKind(".crstyle")]
    public AssetId UITheme;

    /// <summary>What plugins' and the game's code declare with <see cref="ProjectSettingsAttribute"/> (ADR 0186).</summary>
    public SettingsValues Settings = new();

    /// <summary>
    /// A mod project's mod kit (ADR 0144): its folder, relative to the
    /// project's or absolute. Empty for a game's own project.
    /// </summary>
    public string ModKit = "";
}

/// <summary>What cooking packs (ADR 0098): the project file's "Build" section.</summary>
[Serialized]
public partial class BuildSettings
{
    /// <summary>The root scenes, by ID; the first is the one the game starts with.</summary>
    public List<AssetId> Scenes = [];

    /// <summary>
    /// Assets, or folders of them, always packed, by their paths inside
    /// <c>Assets/</c>: what game code loads by ID, which no walk sees.
    /// </summary>
    public List<string> Include = [];

    /// <summary>Whether a package's assemblies are precompiled with ReadyToRun (ADR 0001, 0100); JIT only.</summary>
    public bool ReadyToRun = true;

    /// <summary>How a package runs its C# (ADR 0001, 0101): on .NET's JIT, or compiled ahead with NativeAOT.</summary>
    public PackageRuntime Runtime = PackageRuntime.Jit;

    /// <summary>
    /// Whether a package is a Shipping one, information messages compiled
    /// out, from the shipping preset's build, or a Development one, every
    /// message kept, from the editor's own (ADR 0103).
    /// </summary>
    public PackageConfiguration Configuration = PackageConfiguration.Shipping;

    /// <summary>
    /// The game's icon (ADR 0140): an image of the project, square and 256
    /// px or larger is best, as its executable's, its windows', and its
    /// desktop entry's. None: Crucible's.
    /// </summary>
    [AssetKind(".crtexture")]
    public AssetId Icon;

    /// <summary>
    /// The game's version (ADR 0143), major.minor.patch: written into its
    /// archives; a release is kept under it, and a DLC needs at least it.
    /// </summary>
    public string Version = "1.0.0";

    /// <summary>
    /// The release an update patches (ADR 0143), a version kept in
    /// <c>Releases/</c>: the package gets that release's Game.crpak as it
    /// shipped and a Patch.crpak of everything changed since. Empty: a full
    /// build.
    /// </summary>
    public string PatchFrom = "";

    /// <summary>The game's DLC (ADR 0143), each cooked into Data/DLC/&lt;Name&gt;.crpak.</summary>
    public List<DlcBuild> Dlc = [];

    /// <summary>
    /// Whether the game takes players' mods (ADR 0144), from its player data
    /// folder's Mods/. Off: it never looks for any.
    /// </summary>
    public bool AllowMods;

    /// <summary>
    /// The game's Steam app ID (ADR 0145), from Steamworks; 0 when it isn't
    /// on Steam. With the official Steam plugin, packages start Steam with it.
    /// </summary>
    public uint SteamAppId;

    /// <summary>
    /// The platforms Build makes packages for (ADR 0146, 0181): this
    /// machine's here, each other one on its machine (the editor's
    /// settings). Empty: this machine's alone.
    /// </summary>
    public List<PackagePlatform> Platforms = [];

    /// <summary>
    /// The game's bundle identifier on macOS (ADR 0181), reverse DNS like
    /// com.studio.mygame: what macOS keys its preferences and permissions
    /// to. Empty: com.example.&lt;its executable's name&gt;, enough for
    /// ad-hoc signing; Developer ID needs the game's own.
    /// </summary>
    public string BundleIdentifier = "";
}

/// <summary>A package's platform (ADR 0146; macOS, ADR 0181).</summary>
public enum PackagePlatform
{
    Linux,
    Windows,
    MacOS,
}


/// <summary>
/// A DLC (ADR 0143): its scenes and always-included assets, like the game's
/// own. Its archive holds what they reach that the game's doesn't; the
/// game's leaves out what only a DLC reaches.
/// </summary>
[Serialized]
public partial class DlcBuild
{
    /// <summary>Its name, the archive's: letters, digits, '-', and '_'.</summary>
    public string Name = "";

    /// <summary>Its scenes, by ID.</summary>
    public List<AssetId> Scenes = [];

    /// <summary>Assets, or folders of them, always packed, by their paths inside <c>Assets/</c>.</summary>
    public List<string> Include = [];
}

/// <summary>A package's configuration (ADR 0103).</summary>
public enum PackageConfiguration
{
    /// <summary>Information messages compiled out; from the shipping preset's build.</summary>
    Shipping,

    /// <summary>Every message kept; from the editor's own build.</summary>
    Development,
}

/// <summary>A package's runtime (ADR 0001, 0101).</summary>
public enum PackageRuntime
{
    /// <summary>.NET with its JIT, shipped in the package: loads mods.</summary>
    Jit,

    /// <summary>Compiled ahead with NativeAOT into one executable: no mods.</summary>
    NativeAot,
}

/// <summary>
/// A Crucible project (ADR 0040): a folder holding <c>&lt;Name&gt;.crproject</c>,
/// <c>Assets/</c> (content and sidecars), <c>Code/</c> (the game's C#),
/// <c>Plugins/</c>, and <c>Cache/</c> (imported data and the database's own
/// files, never in source control). Names are placeholders (docs/naming.md).
/// </summary>
public sealed class Project
{
    public const string Extension = ".crproject";

    private Project(string projectFile, string name, IReadOnlyList<string>? physicsLayers = null,
        BuildSettings? build = null, IReadOnlyList<SortingLayer>? sortingLayers = null, IReadOnlyList<string>? official = null,
        AssetId input = default, ModKit? modKit = null, AssetId uiTheme = default, SettingsValues? settings = null)
    {
        Input = input;
        UITheme = uiTheme;
        Settings = settings ?? new SettingsValues();
        ModKit = modKit;
        Official = official ?? [Crucible.Assets.OfficialPlugins.All];
        ProjectFilePath = Path.GetFullPath(projectFile);
        Root = Path.GetDirectoryName(ProjectFilePath)!;
        Name = name;
        PhysicsLayers = physicsLayers ?? [];
        Build = build ?? new BuildSettings();
        SortingLayers = LayersOf(sortingLayers);
    }

    private static IReadOnlyList<SortingLayer> LayersOf(IReadOnlyList<SortingLayer>? layers) =>
        layers is { Count: > 0 } ? layers : [new SortingLayer { Name = "Default" }];

    public string Name { get; }

    /// <summary>A mod project's mod kit (ADR 0144): the game it mods; null for a game's own project.</summary>
    public ModKit? ModKit { get; }

    /// <summary>Whether it's a mod project (ADR 0144): made with a mod kit, it builds a mod, not a game.</summary>
    public bool IsMod => ModKit is not null;

    /// <summary>The root of the game's assets' paths in a mod project (ADR 0144): "Game:Models/Walker.gltf".</summary>
    public const string GameRoot = GameRootName + ":";

    internal const string GameRootName = "Game";

    /// <summary>Where a mod project keeps its kit's assets, extracted (ADR 0144): Cache/Game.</summary>
    public string GameAssetsFolder => Path.Combine(CacheFolder, "Game");

    /// <summary>The physics layers' names, by layer (ADR 0075): what layer masks show.</summary>
    public IReadOnlyList<string> PhysicsLayers { get; private set; }

    /// <summary>What a cook packs (ADR 0098); <see cref="SaveBuild"/> changes it.</summary>
    public BuildSettings Build { get; private set; }

    /// <summary>The sorting layers, in drawing order (ADR 0104): "Default" alone when the file lists none.</summary>
    public IReadOnlyList<SortingLayer> SortingLayers { get; private set; }

    /// <summary>The game's input actions (ADR 0141), an input asset; none for none.</summary>
    public AssetId Input { get; private set; }

    /// <summary>The game's UI theme (ADR 0167), a style asset; none for the default theme alone. <see cref="SetUITheme"/> changes it.</summary>
    public AssetId UITheme { get; private set; }

    /// <summary>What plugins' and the game's code declare, as set (ADR 0186).</summary>
    public SettingsValues Settings { get; private set; }

    /// <summary>What a running game needs of the project (ADR 0104, 0141): the sorting layers, the input actions.</summary>
    public RuntimeSettings RuntimeSettings => new()
    {
        SortingLayers = [.. SortingLayers],
        Input = Input,
        UITheme = UITheme,
        AllowMods = Build.AllowMods,
        SteamAppId = Build.SteamAppId,
        Settings = Settings,
    };

    /// <summary>
    /// The folder Build writes the package to (ADR 0100, 0101, 0103):
    /// <c>Build/Linux/JIT</c>, <c>Build/Windows/AOT-Development</c>, and so on
    /// in the project, for the platform it runs on and the build settings'
    /// runtime and configuration.
    /// </summary>
    public string PackageFolder => PackageFolderFor(ThisPlatform);

    /// <summary>The folder Build writes a platform's package to (ADR 0146): <c>Build/&lt;Platform&gt;/JIT</c>, and so on.</summary>
    public string PackageFolderFor(PackagePlatform platform) => Path.Combine(Root, "Build", platform.ToString(),
        (Build.Runtime == PackageRuntime.NativeAot ? "AOT" : "JIT") +
        (Build.Configuration == PackageConfiguration.Development ? "-Development" : ""));

    /// <summary>The platform the editor runs on: the one it packages for itself.</summary>
    public static PackagePlatform ThisPlatform => OperatingSystem.IsWindows() ? PackagePlatform.Windows
        : OperatingSystem.IsMacOS() ? PackagePlatform.MacOS : PackagePlatform.Linux;

    /// <summary>The platforms Build makes packages for: the build settings', or this one.</summary>
    public IReadOnlyList<PackagePlatform> PackagePlatforms => Build.Platforms.Count > 0 ? [.. Build.Platforms.Distinct()] : [ThisPlatform];

    /// <summary>Where a package keeps its archive, assemblies, and runtime: its <c>Data</c> folder.</summary>
    public string PackageDataFolder => Path.Combine(PackageRoot(PackageFolder, ThisPlatform, AppBundleName), "Data");

    /// <summary>
    /// A macOS package's app bundle (ADR 0181): the project's name as it's
    /// typed, "My Game!.app", what Finder and the Dock show; the executable
    /// inside keeps the name the other platforms' have. Only what a file
    /// name can't hold is replaced.
    /// </summary>
    public string AppBundleName
    {
        get
        {
            string name = Name.Replace('/', '-').Replace(':', '-').Trim().TrimStart('.');
            return (name.Length == 0 ? "Game" : name) + ".app";
        }
    }

    /// <summary>
    /// Where a package in <paramref name="folder"/> keeps its files, Data
    /// among them (ADR 0181): the folder itself, or on macOS its app
    /// bundle's <c>Contents/Resources</c>, laid out as on the other
    /// platforms but for the executable (<see cref="PackageExecutable"/>).
    /// The bundle is <paramref name="appBundle"/>, else the one in the folder.
    /// </summary>
    public static string PackageRoot(string folder, PackagePlatform platform, string? appBundle = null)
    {
        if (platform != PackagePlatform.MacOS)
        {
            return folder;
        }
        appBundle ??= Directory.Exists(folder) ? Directory.EnumerateDirectories(folder, "*.app").Select(Path.GetFileName).FirstOrDefault() : null;
        return Path.Combine(folder, appBundle ?? "Game.app", "Contents", "Resources");
    }

    /// <summary>
    /// The executable called <paramref name="name"/> of a package in
    /// <paramref name="folder"/>: beside its files, or alone in its app
    /// bundle's <c>Contents/MacOS</c>, where macOS takes every file for code
    /// that's signed (ADR 0181).
    /// </summary>
    public static string PackageExecutable(string folder, PackagePlatform platform, string name, string? appBundle = null)
    {
        string root = PackageRoot(folder, platform, appBundle);
        return platform == PackagePlatform.MacOS
            ? Path.Combine(Path.GetDirectoryName(root)!, "MacOS", name)
            : Path.Combine(root, platform == PackagePlatform.Windows ? name + ".exe" : name);
    }

    public string ProjectFilePath { get; }
    public string Root { get; }
    public string AssetsFolder => Path.Combine(Root, "Assets");

    /// <summary>The releases kept for patching (ADR 0143): <c>Releases/&lt;Version&gt;/</c>, each its Game.crpak and Release.crrelease.</summary>
    public string ReleasesFolder => Path.Combine(Root, "Releases");
    public string CodeFolder => Path.Combine(Root, "Code");
    public string NativeFolder => Path.Combine(Root, "Native");
    public string PluginsFolder => Path.Combine(Root, "Plugins");
    public string CacheFolder => Path.Combine(Root, "Cache");

    /// <summary>
    /// The plugins in <c>Plugins/</c> that can be used (ADR 0118), in the order
    /// they load; read when the project opens, and by <see cref="RefreshPlugins"/>.
    /// </summary>
    public IReadOnlyList<Plugin> Plugins { get; private set; } = [];

    /// <summary>Why plugins in <c>Plugins/</c> were left out, for the editor to show.</summary>
    public IReadOnlyList<string> PluginProblems { get; private set; } = [];

    /// <summary>The official plugins it uses (ADR 0123), as its file lists them: "*" for all.</summary>
    public IReadOnlyList<string> Official { get; }

    /// <summary>The official plugins it uses, read (ADR 0123): in <see cref="Plugins"/> too.</summary>
    public IEnumerable<Plugin> OfficialPlugins => Plugins.Where(plugin => plugin.IsOfficial);

    /// <summary>Reads <c>Plugins/</c>, and the official plugins it uses, again.</summary>
    public void RefreshPlugins()
    {
        List<string> problems = [];
        IReadOnlyList<Plugin> official = Crucible.Assets.OfficialPlugins.Read(Crucible.Assets.OfficialPlugins.Folder, Official, problems);
        if (ModKit is { } kit)
        {
            // The game's code (ADR 0144), as compiled plugins its own may use.
            (IReadOnlyList<Plugin> games, IReadOnlyList<string> kitProblems) =
                ProjectPlugins.Read(kit.AssembliesFolder, reserved: Name, official, games: true);
            official = games;
            problems.AddRange(kitProblems.Select(problem => "The mod kit: " + problem));
        }
        (IReadOnlyList<Plugin> plugins, IReadOnlyList<string> more) = ProjectPlugins.Read(PluginsFolder, reserved: Name, official);
        // "Game" names the game's assets' root in a mod project.
        Plugins = IsMod ? [.. plugins.Where(plugin => plugin.Name != GameRootName)] : plugins;
        PluginProblems = [.. problems, .. more, .. IsMod && plugins.Any(plugin => plugin.Name == GameRootName)
            ? ["Plugins/Game can't be a plugin in a mod project: Game: is the game's assets"] : Array.Empty<string>()];
    }

    /// <summary>A plugin by name, if it's one that can be used.</summary>
    public Plugin? PluginNamed(string name) => Plugins.FirstOrDefault(plugin => plugin.Name == name);

    /// <summary>
    /// The file or folder an asset path names (ADR 0118): under <c>Assets/</c>
    /// for the game's ("Models/Walker.gltf", "" for the folder itself), under
    /// a plugin's <c>Assets/</c> for one of its ("Dialogue:Icons/Talk.png",
    /// "Dialogue:" for the folder).
    /// </summary>
    public string FileOf(string assetPath)
    {
        string root = AssetPaths.PluginOf(assetPath) is { } plugin
            ? plugin == EditorRootName && EditorAssetsFolder is { } editor ? editor
            : plugin == GameRootName && IsMod ? Path.Combine(GameAssetsFolder, "Assets")
            : PluginNamed(plugin)?.AssetsFolder ?? Path.Combine(PluginsFolder, plugin, "Assets")
            : AssetsFolder;
        string within = AssetPaths.WithinRoot(assetPath);
        return within.Length == 0 ? root : Path.Combine(root, within.Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>The asset path of a file under <c>Assets/</c> or a plugin's, or null for one in neither.</summary>
    /// <remarks>
    /// Also when the project is under a linked folder and the path has the
    /// links followed, as the ones Slang reports do.
    /// </remarks>
    public string? AssetPathOf(string fullPath) =>
        AssetPathOf(Path.GetFullPath(fullPath), Path.GetFullPath) ?? AssetPathOf(RealPath(fullPath), RealPath);

    private string? AssetPathOf(string file, Func<string, string> resolve)
    {
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach ((string root, string prefix) in IsMod ? [.. AssetRoots(), (Path.Combine(GameAssetsFolder, "Assets"), GameRoot)] : AssetRoots())
        {
            string folder = resolve(root);
            if (file.Equals(folder, comparison))
            {
                return prefix;
            }
            if (file.StartsWith(folder + Path.DirectorySeparatorChar, comparison))
            {
                return prefix + Path.GetRelativePath(folder, file).Replace('\\', '/');
            }
        }
        return null;
    }

    // The path with every link in it followed (.NET resolves only the last part).
    private static string RealPath(string path)
    {
        string full = Path.GetFullPath(path);
        string real = Path.GetPathRoot(full)!;
        foreach (string part in full[real.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            string next = Path.Combine(real, part);
            string? target = null;
            try
            {
                target = File.ResolveLinkTarget(next, returnFinalTarget: true)?.FullName;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Not there, or not readable: kept as it's written.
            }
            real = target is null ? next : RealPath(target);
        }
        return real;
    }

    /// <summary>The folders assets are in, with their paths' roots: Assets (""), each plugin's ("Dialogue:"), and the editor's ("Editor:").</summary>
    public IEnumerable<(string Folder, string Root)> AssetRoots() =>
        [(AssetsFolder, ""), .. Plugins.Select(plugin => (plugin.AssetsFolder, plugin.AssetRoot)),
            .. EditorAssetsFolder is { } editor ? [(editor, EditorRoot)] : Array.Empty<(string, string)>()];

    /// <summary>The root of the editor's own assets' paths.</summary>
    public const string EditorRoot = EditorRootName + ":";

    internal const string EditorRootName = "Editor";

    /// <summary>
    /// The editor's own assets (ADR 0132), the sphere materials are shown on:
    /// a folder beside the editor, its paths under <see cref="EditorRoot"/>
    /// ("Editor:Sphere.glb"). Imported like the game's, never changed, shown
    /// in the browser, or built into a game. Null outside the editor.
    /// </summary>
    public string? EditorAssetsFolder { get; set; }

    /// <summary>Whether an asset path is in a compiled plugin, whose assets the editor doesn't change (ADR 0118), or the editor's own.</summary>
    public bool IsReadOnly(string assetPath) =>
        AssetPaths.PluginOf(assetPath) is { } name &&
        (name == EditorRootName || name == GameRootName && IsMod || PluginNamed(name) is { IsCompiled: true });

    /// <summary>The project file's <see cref="ProjectFile.Plugins"/> now (ADR 0156, 0159).</summary>
    public const int PluginsVersion = 3;

    // Each move, and the plugins a file from before it gains: 3D physics
    // (ADR 0156), then 2D physics (ADR 0159).
    private static readonly (int Version, string[] Plugins)[] Moves =
    [
        (2, ["Physics", "CharacterController"]),
        (3, ["Physics2D", "CharacterController2D"]),
    ];

    // Official plugins folded into others (ADR 0159): a project listing the
    // old name gets the new one.
    private static readonly (string Old, string New)[] FoldedPlugins = [("Chains", "Physics2D")];

    /// <summary>The official plugins the engine's own parts moved into (ADR 0156, 0159): an older project listing its plugins gains them.</summary>
    public static readonly IReadOnlyList<string> MovedIntoPlugins = [.. Moves.SelectMany(move => move.Plugins)];

    public static Project Open(string projectFile)
    {
        ProjectFile file = Json.Deserialize<ProjectFile>(File.ReadAllBytes(projectFile));
        GiveMovedPlugins(projectFile, file);
        ModKit? kit = null;
        if (file.ModKit.Length > 0)
        {
            string folder = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(projectFile))!, file.ModKit));
            kit = File.Exists(Path.Combine(folder, ModKit.FileName))
                ? ModKit.Read(folder)
                : throw new InvalidDataException($"its mod kit, {folder}, isn't there (or has no {ModKit.FileName})");
            if (!CrucibleVersion.Accepts(kit.File.Crucible))
            {
                throw new InvalidDataException(
                    $"its mod kit was built with Crucible {CrucibleVersion.LineOf(kit.File.Crucible) ?? kit.File.Crucible}; this is {CrucibleVersion.Line}");
            }
        }
        Project project = new(projectFile, file.Name, [.. file.PhysicsLayers.Take(32)], file.Build,
            [.. file.SortingLayers.Take(32)], [.. file.Official], file.Input, kit, file.UITheme, file.Settings);
        Directory.CreateDirectory(project.AssetsFolder);
        Directory.CreateDirectory(project.CacheFolder);
        project.RefreshPlugins();
        return project;
    }

    // A file from before the engine's parts moved into plugins, listing the
    // official plugins it uses, gains each move's once (ADR 0156, 0159), so
    // what the project used is still there; a plugin folded into another is
    // listed as that one. Written back, marked done. A file using all of
    // them has nothing to gain and isn't written.
    private static void GiveMovedPlugins(string projectFile, ProjectFile file)
    {
        if (file.Official.Contains(Crucible.Assets.OfficialPlugins.All))
        {
            return;
        }
        bool changed = false;
        foreach ((string old, string now) in FoldedPlugins.Where(folded => file.Official.Contains(folded.Old)))
        {
            file.Official[file.Official.IndexOf(old)] = now;
            file.Official = [.. file.Official.Distinct()];
            changed = true;
        }
        if (file.Plugins < PluginsVersion)
        {
            foreach (string name in Moves.Where(move => move.Version > file.Plugins).SelectMany(move => move.Plugins))
            {
                if (!file.Official.Contains(name))
                {
                    file.Official.Add(name);
                }
            }
            file.Plugins = PluginsVersion;
            changed = true;
        }
        if (!changed)
        {
            return;
        }
        try
        {
            Files.WriteAtomically(projectFile, Json.Serialize(file));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Read-only: used with the plugins, given them again next time.
        }
    }

    /// <summary>
    /// Writes the official plugins the project uses (ADR 0153), by name,
    /// into its file, keeping the rest as it is; they're used once the
    /// project is opened again.
    /// </summary>
    public void SetOfficial(IReadOnlyList<string> names)
    {
        ProjectFile file = Json.Deserialize<ProjectFile>(File.ReadAllBytes(ProjectFilePath));
        file.Official = [.. names];
        Files.WriteAtomically(ProjectFilePath, Json.Serialize(file));
    }

    /// <summary>
    /// Saves one change made in Project Settings (ADR 0186) into the project
    /// file, keeping the rest of what it holds as it is.
    /// </summary>
    internal void Change(Action<ProjectFile> change)
    {
        ProjectFile file = Json.Deserialize<ProjectFile>(File.ReadAllBytes(ProjectFilePath));
        change(file);
        Files.WriteAtomically(ProjectFilePath, Json.Serialize(file));
        PhysicsLayers = [.. file.PhysicsLayers.Take(32)];
        SortingLayers = LayersOf([.. file.SortingLayers.Take(32)]);
        Input = file.Input;
        UITheme = file.UITheme;
        Settings = file.Settings;
    }

    /// <summary>
    /// Writes the game's UI theme (ADR 0167) into the project file, keeping
    /// the rest of what it holds as it is; none for the default theme alone.
    /// </summary>
    public void SetUITheme(AssetId theme) => Change(file => file.UITheme = theme);

    /// <summary>
    /// Saves new build settings into the project file, keeping the rest of
    /// what it holds as it is.
    /// </summary>
    public void SaveBuild(BuildSettings build)
    {
        ProjectFile file = Json.Deserialize<ProjectFile>(File.ReadAllBytes(ProjectFilePath));
        file.Build = build;
        Files.WriteAtomically(ProjectFilePath, Json.Serialize(file));
        Build = build;
    }

    /// <summary>
    /// Makes a new project in <paramref name="folder"/>, with a .gitignore
    /// keeping the cache and cooked builds out; using the official plugins
    /// named in <paramref name="official"/> (ADR 0153), or all of them.
    /// </summary>
    public static Project Create(string folder, string name, IReadOnlyList<string>? official = null)
    {
        Directory.CreateDirectory(folder);
        string projectFile = Path.Combine(folder, name + Extension);
        ProjectFile file = new() { Name = name, Plugins = PluginsVersion };
        if (official is not null)
        {
            file.Official = [.. official];
        }
        Files.WriteAtomically(projectFile, Json.Serialize(file));
        Project project = new(projectFile, name, official: official);
        MakeFolders(project);
        return project;
    }

    /// <summary>
    /// Makes a mod project (ADR 0144) in <paramref name="folder"/>, made with
    /// the mod kit in <paramref name="kitFolder"/>: its file names the kit
    /// (relative to it where it can), and it uses the official plugins the
    /// game does. Throws if the kit can't be read.
    /// </summary>
    public static Project CreateMod(string folder, string name, string kitFolder)
    {
        ModKit kit = ModKit.Read(kitFolder);
        Directory.CreateDirectory(folder);
        string projectFile = Path.Combine(folder, name + Extension);
        Files.WriteAtomically(projectFile, Json.Serialize(new ProjectFile
        {
            Name = name,
            ModKit = Path.GetRelativePath(Path.GetFullPath(folder), kit.Folder).Replace('\\', '/'),
            Official = [.. kit.File.Official],
            Plugins = PluginsVersion,
        }));
        Project project = Open(projectFile);
        MakeFolders(project);
        return project;
    }

    // Its folders, and a .gitignore keeping the cache and builds out.
    private static void MakeFolders(Project project)
    {
        foreach (string child in (string[])[project.AssetsFolder, project.CodeFolder, project.PluginsFolder, project.CacheFolder])
        {
            Directory.CreateDirectory(child);
        }
        string ignore = Path.Combine(project.Root, ".gitignore");
        if (!File.Exists(ignore))
        {
            File.WriteAllText(ignore, "/Cache/\n/Build/\n");
        }
    }
}

internal static class Files
{
    // A temporary file beside the target, then a rename over it: readers see
    // the old file or the new one, never half of one.
    public static void WriteAtomically(string path, ReadOnlySpan<byte> contents)
    {
        string temporary = $"{path}.tmp-{Environment.ProcessId}-{Guid.NewGuid():N}";
        try
        {
            using (FileStream stream = new(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                stream.Write(contents);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }
}
