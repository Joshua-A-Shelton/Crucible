using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Crucible.Assets;

namespace Crucible.Editor;

/// <summary>
/// The user's editor settings (ADR 0066), one file for every project:
/// <c>editor.json</c> in the platform's preferences folder, holding the
/// recent projects, each one's last scene, and the window layout. A missing or unreadable file gives
/// the defaults (the unreadable one is reported, and replaced on save).
/// </summary>
public sealed class EditorSettings
{
    public const int MaxRecentProjects = 10;

    /// <summary>Project files, most recent first.</summary>
    public List<string> RecentProjects { get; } = [];

    /// <summary>
    /// Each project's scene open last (ADR 0152), by project file: its path
    /// under Assets, reopened when the project opens again.
    /// </summary>
    public Dictionary<string, string> LastScenes { get; } = new(StringComparer.Ordinal);

    /// <summary>The plugins whose assets the Assets panel shows whole (ADR 0190), by project file: Show in Assets, ticked.</summary>
    public Dictionary<string, IReadOnlyList<string>> ShownPlugins { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Each project's windows' layout as last saved, by project file (the
    /// shell's layout format), in the user's settings, never in the project:
    /// a project without one starts from the default layout.
    /// </summary>
    public Dictionary<string, JsonObject> Layouts { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The one layout of settings from before layouts were per project:
    /// given to the first project opened without one of its own, then gone.
    /// </summary>
    public JsonObject? Layout { get; set; }

    /// <summary>
    /// Always Open With (ADR 0120): the editor chosen for a kind of asset (its
    /// importer, or its file's extension) or a component (its name), by ID.
    /// </summary>
    public Dictionary<string, string> OpenWith { get; } = new(StringComparer.Ordinal);

    public const float DefaultInspectorNameWidth = 120;

    public const float DefaultAssetTileSize = 64;

    /// <summary>The Assets panel's tile size, as its slider last set it (ADR 0132).</summary>
    public float AssetTileSize { get; set; } = DefaultAssetTileSize;

    /// <summary>The Inspector's name column, as last dragged (ADR 0130).</summary>
    public float InspectorNameWidth { get; set; } = DefaultInspectorNameWidth;

    /// <summary>Where the handles act from with several selected (ADR 0149), as the Viewport's toggle last set it.</summary>
    public PivotMode Pivot { get; set; }

    /// <summary>
    /// This machine's Steamworks SDK (ADR 0145): the folder unzipped from
    /// Valve's download, whose steam_api library Build copies into the
    /// packages of games on Steam. Null until it's set.
    /// </summary>
    public string? SteamworksSdk { get; set; }

    /// <summary>The C++ tools' paths the person set (ADR 0191), in Editor Settings; those left null are searched for.</summary>
    public CppTools CppTools { get; } = new();

    /// <summary>
    /// The other machines (ADR 0146, 0181), each building its platform's
    /// packages: this machine's way to each, by platform. One isn't there
    /// until it's set.
    /// </summary>
    public Dictionary<PackagePlatform, RemoteMachine> RemoteMachines { get; } = [];

    /// <summary>Add Component's groups folded shut, by category path (ADR 0131).</summary>
    public HashSet<string> CollapsedCategories { get; } = new(StringComparer.Ordinal);

    /// <summary>Where the settings live; null when the platform has no preferences folder.</summary>
    public static string? DefaultPath
    {
        get
        {
            string folder = Platform.Api.PreferencesPath();
            return folder.Length == 0 ? null : Path.Combine(folder, "editor.json");
        }
    }

    public static EditorSettings Load(string? path)
    {
        EditorSettings settings = new();
        if (path is null || !File.Exists(path))
        {
            return settings;
        }
        try
        {
            if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject root)
            {
                throw new JsonException("not an object");
            }
            if (root["RecentProjects"] is JsonArray recent)
            {
                foreach (JsonNode? entry in recent)
                {
                    if (entry?.GetValueKind() == JsonValueKind.String)
                    {
                        settings.RecentProjects.Add(entry.GetValue<string>());
                    }
                }
            }
            if (root["LastScenes"] is JsonObject lastScenes)
            {
                foreach ((string project, JsonNode? scene) in lastScenes)
                {
                    if (scene?.GetValueKind() == JsonValueKind.String)
                    {
                        settings.LastScenes[project] = scene.GetValue<string>();
                    }
                }
            }
            if (root["ShownPlugins"] is JsonObject shownPlugins)
            {
                foreach ((string project, JsonNode? names) in shownPlugins)
                {
                    if (names is JsonArray list)
                    {
                        settings.ShownPlugins[project] = [.. list.Where(name => name?.GetValueKind() == JsonValueKind.String)
                            .Select(name => name!.GetValue<string>())];
                    }
                }
            }
            if (root["Layouts"] is JsonObject layouts)
            {
                foreach ((string project, JsonNode? layout) in layouts)
                {
                    if (layout is JsonObject saved)
                    {
                        settings.Layouts[project] = (JsonObject)saved.DeepClone();
                    }
                }
            }
            settings.Layout = root["Layout"]?.DeepClone() as JsonObject;
            if (root["InspectorNameWidth"] is JsonValue nameWidth && nameWidth.TryGetValue(out double width) &&
                double.IsFinite(width))
            {
                settings.InspectorNameWidth = Math.Clamp((float)width, InspectorPanel.MinNameWidth, InspectorPanel.MaxNameWidth);
            }
            if (root["AssetTileSize"] is JsonValue tileSize && tileSize.TryGetValue(out double tile) && double.IsFinite(tile))
            {
                settings.AssetTileSize = Math.Clamp((float)tile, AssetsPanel.MinTileSize, AssetsPanel.MaxTileSize);
            }
            if (root["CollapsedCategories"] is JsonArray collapsed)
            {
                foreach (JsonNode? entry in collapsed)
                {
                    if (entry?.GetValueKind() == JsonValueKind.String)
                    {
                        settings.CollapsedCategories.Add(entry.GetValue<string>());
                    }
                }
            }
            if (root["Pivot"] is JsonValue pivot && pivot.TryGetValue(out string? pivotName) &&
                Enum.TryParse(pivotName, out PivotMode pivotMode) && Enum.IsDefined(pivotMode))
            {
                settings.Pivot = pivotMode;
            }
            if (root["CppTools"] is JsonObject tools)
            {
                string? PathOf(string tool) =>
                    tools[tool] is JsonValue value && value.TryGetValue(out string? set) && set.Length > 0 ? set : null;
                settings.CppTools.Compiler = PathOf("Compiler");
                settings.CppTools.CMake = PathOf("CMake");
                settings.CppTools.Ninja = PathOf("Ninja");
                settings.CppTools.Clang = PathOf("Clang");
            }
            if (root["SteamworksSdk"] is JsonValue sdk && sdk.TryGetValue(out string? sdkFolder) && sdkFolder.Length > 0)
            {
                settings.SteamworksSdk = sdkFolder;
            }
            if (root["RemoteMachines"] is JsonObject remotes)
            {
                foreach ((string platformName, JsonNode? remote) in remotes)
                {
                    if (Enum.TryParse(platformName, out PackagePlatform platform) && ReadRemoteMachine(remote) is { } machine)
                    {
                        settings.RemoteMachines[platform] = machine;
                    }
                }
            }
            // Before macOS (ADR 0181) there was one, the other of Linux and
            // Windows: kept as that platform's.
            else if (ReadRemoteMachine(root["RemoteMachine"]) is { } machine && Project.ThisPlatform != PackagePlatform.MacOS)
            {
                settings.RemoteMachines[Project.ThisPlatform == PackagePlatform.Linux ? PackagePlatform.Windows : PackagePlatform.Linux] = machine;
            }
            if (root["OpenWith"] is JsonObject openWith)
            {
                foreach ((string kind, JsonNode? editor) in openWith)
                {
                    if (editor?.GetValueKind() == JsonValueKind.String)
                    {
                        settings.OpenWith[kind] = editor.GetValue<string>();
                    }
                }
            }
        }
        catch (Exception exception) when (exception is JsonException or IOException or InvalidOperationException)
        {
            Console.Error.WriteLine($"Crucible.Editor: {path} can't be read ({exception.Message}); using the defaults");
        }
        return settings;
    }

    /// <summary>Writes the settings (atomically: a crash never leaves half a file).</summary>
    // A machine's Host, Editor, and Folder; null without a host.
    private static RemoteMachine? ReadRemoteMachine(JsonNode? node) =>
        node is JsonObject remote && remote["Host"] is JsonValue host && host.TryGetValue(out string? hostName) && hostName.Length > 0
            ? new RemoteMachine
            {
                Host = hostName,
                Editor = remote["Editor"] is JsonValue editor && editor.TryGetValue(out string? command) ? command : "",
                Folder = remote["Folder"] is JsonValue folder && folder.TryGetValue(out string? where) && where.Length > 0
                    ? where : RemoteMachine.DefaultFolder,
            }
            : null;

    public void Save(string? path)
    {
        if (path is null)
        {
            return;
        }
        JsonObject root = new()
        {
            ["RecentProjects"] = new JsonArray([.. RecentProjects.Select(file => (JsonNode)JsonValue.Create(file))]),
        };
        if (LastScenes.Count > 0)
        {
            JsonObject lastScenes = [];
            foreach ((string project, string scene) in LastScenes.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                lastScenes[project] = scene;
            }
            root["LastScenes"] = lastScenes;
        }
        if (ShownPlugins.Count > 0)
        {
            JsonObject shownPlugins = [];
            foreach ((string project, IReadOnlyList<string> names) in ShownPlugins.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                shownPlugins[project] = new JsonArray([.. names.Select(name => (JsonNode)JsonValue.Create(name))]);
            }
            root["ShownPlugins"] = shownPlugins;
        }
        if (Layouts.Count > 0)
        {
            JsonObject layouts = [];
            foreach ((string project, JsonObject layout) in Layouts.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                layouts[project] = layout.DeepClone();
            }
            root["Layouts"] = layouts;
        }
        if (Layout is not null)
        {
            root["Layout"] = Layout.DeepClone();
        }
        if (InspectorNameWidth != DefaultInspectorNameWidth)
        {
            root["InspectorNameWidth"] = InspectorNameWidth;
        }
        if (AssetTileSize != DefaultAssetTileSize)
        {
            root["AssetTileSize"] = AssetTileSize;
        }
        if (CollapsedCategories.Count > 0)
        {
            root["CollapsedCategories"] = new JsonArray(
                [.. CollapsedCategories.Order(StringComparer.Ordinal).Select(group => (JsonNode)JsonValue.Create(group))]);
        }
        if (Pivot != PivotMode.Center)
        {
            root["Pivot"] = Pivot.ToString();
        }
        JsonObject tools = [];
        foreach ((string tool, string? set) in (IEnumerable<(string, string?)>)[("Compiler", CppTools.Compiler), ("CMake", CppTools.CMake),
                     ("Ninja", CppTools.Ninja), ("Clang", CppTools.Clang)])
        {
            if (set is not null)
            {
                tools[tool] = set;
            }
        }
        if (tools.Count > 0)
        {
            root["CppTools"] = tools;
        }
        if (SteamworksSdk is { Length: > 0 } sdk)
        {
            root["SteamworksSdk"] = sdk;
        }
        if (RemoteMachines.Count > 0)
        {
            JsonObject remotes = [];
            foreach ((PackagePlatform platform, RemoteMachine machine) in RemoteMachines.OrderBy(pair => pair.Key))
            {
                remotes[platform.ToString()] = new JsonObject { ["Host"] = machine.Host, ["Editor"] = machine.Editor, ["Folder"] = machine.Folder };
            }
            root["RemoteMachines"] = remotes;
        }
        if (OpenWith.Count > 0)
        {
            JsonObject openWith = [];
            foreach ((string kind, string editor) in OpenWith.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                openWith[kind] = editor;
            }
            root["OpenWith"] = openWith;
        }
        Files.WriteAtomically(path, Encoding.UTF8.GetBytes(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));
    }

    /// <summary>Records which of a project's plugins the Assets panel shows whole.</summary>
    public void SetShownPlugins(string projectFile, IReadOnlyList<string> names)
    {
        if (names.Count > 0)
        {
            ShownPlugins[Path.GetFullPath(projectFile)] = [.. names.Order(StringComparer.Ordinal)];
        }
        else
        {
            ShownPlugins.Remove(Path.GetFullPath(projectFile));
        }
    }

    /// <summary>A project's scene open last (its path under Assets), or null.</summary>
    public string? LastSceneOf(string projectFile) => LastScenes.GetValueOrDefault(Path.GetFullPath(projectFile));

    /// <summary>Records a project's scene open now (its path under Assets).</summary>
    public void SetLastScene(string projectFile, string scene) => LastScenes[Path.GetFullPath(projectFile)] = scene;

    /// <summary>
    /// A project's layout: its own, else the one from before layouts were per
    /// project (taken: no other project gets it), else null for the default.
    /// </summary>
    public JsonObject? LayoutOf(string projectFile)
    {
        if (Layouts.TryGetValue(Path.GetFullPath(projectFile), out JsonObject? layout))
        {
            return layout;
        }
        layout = Layout;
        Layout = null;
        return layout;
    }

    /// <summary>Records a project's layout as it is now.</summary>
    public void SetLayout(string projectFile, JsonObject layout) => Layouts[Path.GetFullPath(projectFile)] = layout;

    /// <summary>Puts a project first in the recent list (once), keeping at most <see cref="MaxRecentProjects"/>.</summary>
    public void AddRecentProject(string projectFile)
    {
        string full = Path.GetFullPath(projectFile);
        RecentProjects.RemoveAll(entry => string.Equals(entry, full, StringComparison.Ordinal));
        RecentProjects.Insert(0, full);
        if (RecentProjects.Count > MaxRecentProjects)
        {
            foreach (string dropped in RecentProjects.Skip(MaxRecentProjects))
            {
                Layouts.Remove(dropped);
            }
            RecentProjects.RemoveRange(MaxRecentProjects, RecentProjects.Count - MaxRecentProjects);
        }
    }

    /// <summary>Takes a project off the recent list, forgetting its layout.</summary>
    public void RemoveRecentProject(string projectFile)
    {
        RecentProjects.Remove(projectFile);
        Layouts.Remove(Path.GetFullPath(projectFile));
    }
}

/// <summary>
/// Another machine (ADR 0146, 0181): how to reach it and its Crucible, which
/// builds its platform's packages.
/// </summary>
public sealed class RemoteMachine
{
    /// <summary>Where projects go there, relative to its home unless absolute.</summary>
    public const string DefaultFolder = "crucible-builds";

    /// <summary>
    /// How to reach it: an SSH host as the user's OpenSSH knows it
    /// ("user@pc", or a Host from ~/.ssh/config), with their own keys; or
    /// "wsl", WSL on this Windows PC; or "local", this machine itself, in a
    /// folder of its own (for the checks).
    /// </summary>
    public string Host { get; set; } = "";

    /// <summary>Its Crucible editor there: the executable, with any options it needs (a build tree's --managed-dir).</summary>
    public string Editor { get; set; } = "";

    /// <summary>Where projects go there (<see cref="DefaultFolder"/>).</summary>
    public string Folder { get; set; } = DefaultFolder;
}
