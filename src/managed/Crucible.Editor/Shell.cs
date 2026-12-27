using System.Numerics;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Assets.Importers;
using Crucible.Binary;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Platform;
using Crucible.Render;
using Crucible.Scenes;
using Crucible.Text;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// The editor's shell (ADR 0066): its windows, menus and commands, panels and
/// their docking, the saved layout, and opening projects; its scene and
/// edits are in Shell.Scene.cs (ADR 0068). Main thread only.
/// </summary>
internal sealed partial class Shell
{
    // Each root's shell, for elements finding theirs.
    private static readonly Dictionary<UIRoot, Shell> _shells = [];

    private readonly FrameContext _context;
    private readonly string? _settingsPath;
    private readonly List<EditorWindow> _windows = [];
    private readonly Dictionary<string, EditorPanel> _open = new(StringComparer.Ordinal);
    // The pick asked for in a viewport, and the frame that answers it.
    private readonly Theme _theme;
    private readonly EditorTheme _editorTheme;
    private string? _themeError;
    private readonly FontHandle _font;
    private readonly Menu _recentMenu = new();
    private readonly MenuItem _recentItem = new("Recent Projects");
    private TabDrag? _drag;
    private bool _stopped;
    // CRUCIBLE_DEBUG_DRAGS=1: the platform's drag events, as the editor sees them.
    private readonly bool _debugDrags = Environment.GetEnvironmentVariable("CRUCIBLE_DEBUG_DRAGS") == "1";
    private uint _debugOver = uint.MaxValue;

    /// <summary>The <c>--game-arg</c> values the editor was started with.</summary>
    internal IReadOnlyDictionary<string, string> GameArguments => _context.GameArguments;

    public Shell(FrameContext context, string? settingsPath)
    {
        Current = this;
        _context = context;
        // Components nothing registers are kept to be written back (ADR 0154).
        Scene.KeepUnregistered = true;
        SceneDocument.History.Changed += _ => HistoryChangedForRecovery();
        _settingsPath = settingsPath;
        // Crucible's official plugins (ADR 0123), built beside the editor.
        Crucible.Assets.OfficialPlugins.Folder = Path.Combine(Path.GetDirectoryName(GameBuilder.EditorAssembly())!, "Plugins");
        Settings = EditorSettings.Load(settingsPath);
        CppTools.InUse = Settings.CppTools;
        _font = LoadFont();
        EditorIcons.Font = LoadFont("lucide.ttf");
        CodeEditor.MonoFont = LoadFont("NotoSansMono-Regular.ttf"); // text assets edited as text (ADR 0174)
        // The editor's look (ADR 0129), from Editor.crstyle beside the editor.
        _editorTheme = new EditorTheme(Path.Combine(Path.GetDirectoryName(FontsFolder())!, EditorTheme.FileName));
        _theme = _editorTheme.Theme;
        Thumbnails = new Thumbnails(this);
        // The shader library beside the editor (not beside the launcher hosting it), for game materials.
        ShaderImporter.LibraryFolder = Path.Combine(Path.GetDirectoryName(FontsFolder())!, "shaders");
        if (_editorTheme.Load() is { } themeError)
        {
            _themeError = themeError; // logged once the Log exists
        }
        Main = new EditorWindow(context.Window, context.Surface, true, false, _theme, _font);
        // A package's build (--build) goes on from the import at once.
        ImportsFirst = context.Window.Value != 0 && !context.GameArguments.ContainsKey("build");
        Main.StatusBar.GpuWarning = GpuWarning(Graphics.Device, Graphics.Fallback);
        // The play controls centered in the title bar's row (ADR 0130).
        Toolbar = new PlayToolbar(this);
        Main.TitleBar.Center = Toolbar;
        Add(Main);
        RegisterPanels();
        // What the editor's own editors open (ADR 0120), and its tools (ADR 0121).
        RegisterTools();
        RegisterCommands();
        BuildMenus();
        // Layouts are per project: until one opens, the default.
        RestoreLayout(null);
        Crucible.Log.Api.Received += EngineMessage;
        Status("No project open");
        Log($"{EngineInfo.Name} editor started (window drags: {Platform.Api.WindowDragSupport()})");
        LoadOfficialPlugins();
    }

    /// <summary>The running editor's shell (one per process), for its checks and tests.</summary>
    public static Shell? Current { get; private set; }

    public EditorSettings Settings { get; }

    public CommandRegistry Commands { get; } = new();

    public PanelRegistry Panels { get; } = new();

    public EditorWindow Main { get; }

    /// <summary>The play toolbar under the main window's menu bar (ADR 0088).</summary>
    public PlayToolbar Toolbar { get; }

    public IReadOnlyList<EditorWindow> Windows => _windows;

    public Project? Project { get; private set; }

    /// <summary>The open project's assets, imported when it opened (ADR 0067).</summary>
    public AssetDatabase? Database { get; private set; }

    public PrefabLibrary? Prefabs { get; private set; }

    /// <summary>What's selected in the document in front (ADR 0151): picked in a viewport, outlined, and moved by its handles.</summary>
    public Selection Selection => Document.Selection;

    /// <summary>
    /// The asset whose import settings the inspector shows (ADR 0087), or
    /// <see cref="AssetId.None"/>: chosen in the Assets panel, which clears
    /// the entity selection; selecting an entity clears it.
    /// </summary>
    public AssetId InspectedAsset
    {
        get => _inspectedAsset;
        set
        {
            _inspectedAsset = value;
            if (!value.IsNone)
            {
                InspectSelection();
                Selection.Selected = Entity.Null;
            }
        }
    }

    private AssetId _inspectedAsset;

    /// <summary>The open scene's file, or null; one in the project is remembered as its last (ADR 0152).</summary>
    public string? ScenePath
    {
        get => _scenePath;
        private set
        {
            _scenePath = value;
            if (value is not null && Project?.AssetPathOf(value) is { } scene &&
                Settings.LastSceneOf(Project.ProjectFilePath) != scene)
            {
                Settings.SetLastScene(Project.ProjectFilePath, scene);
                SaveSettings();
            }
        }
    }

    private string? _scenePath;

    public LogPanel? LogPanel => _open.GetValueOrDefault("Log") as LogPanel;

    /// <summary>The editor holding an element, through its root.</summary>
    public static Shell? Of(UIElement element) =>
        element.Root is { } root && _shells.TryGetValue(root, out Shell? shell) ? shell : null;

    public EditorWindow? WindowOf(UIElement element) => _windows.Find(window => window.Root == element.Root);

    // -----------------------------------------------------------------------
    // Frames
    // -----------------------------------------------------------------------

    /// <summary>The frame's platform events the UI doesn't route: drags, closing floating windows, dialogs.</summary>
    public void ProcessEvents(ReadOnlySpan<InputEvent> events, ReadOnlySpan<byte> text)
    {
        PollImport();
        foreach (ref readonly InputEvent input in events)
        {
            switch (input.Type)
            {
                case InputEventType.DragMoved when _carried is not null:
                    CarriedDragMoved(input.Window, new Vector2(input.X, input.Y));
                    break;
                case InputEventType.DragDropped when _carried is not null:
                    CarriedDragEnded(input.Window, new Vector2(input.X, input.Y), dropped: true);
                    break;
                case InputEventType.DragCanceled when _carried is not null:
                    CarriedDragEnded(input.Window, default, dropped: false);
                    break;
                case InputEventType.DragMoved:
                    PlatformDragMoved(input.Window, new Vector2(input.X, input.Y));
                    break;
                case InputEventType.DragDropped:
                    PlatformDragDropped(input.Window, new Vector2(input.X, input.Y));
                    break;
                case InputEventType.DragCanceled:
                    PlatformDragEnded();
                    break;
                case InputEventType.FileDragMoved:
                    FileDragMoved(input.Window, new Vector2(input.X, input.Y));
                    break;
                case InputEventType.FileDropped:
                    FileDropped(input.Window, new Vector2(input.X, input.Y),
                        input.Value > 0 && input.Code >= 0 && input.Code + input.Value <= text.Length
                            ? System.Text.Encoding.UTF8.GetString(text.Slice(input.Code, input.Value))
                            : null);
                    break;
                case InputEventType.FileDragEnded:
                    FileDragEnded();
                    break;
                case InputEventType.WindowFocusGained:
                    _watcher?.MarkAll(); // changes made in other programs meanwhile
                    break;
                case InputEventType.QuitRequested:
                    KeepUnsaved();
                    break;
                case InputEventType.WindowCloseRequested:
                    uint closed = input.Window.Value;
                    if (_windows.Find(window => !window.IsMain && window.Window.Value == closed) is { } floating)
                    {
                        DockBack(floating);
                    }
                    else if (closed == Main.Window.Value)
                    {
                        KeepUnsaved();
                    }
                    break;
                case InputEventType.FileDialogResult:
                    string? answer = input.Value > 0 && input.Code >= 0 && input.Code + input.Value <= text.Length
                        ? System.Text.Encoding.UTF8.GetString(text.Slice(input.Code, input.Value))
                        : null;
                    if (_fileChosen is { } chosenFile)
                    {
                        // An extension's ChooseFile (ADR 0112's Import…).
                        _fileChosen = null;
                        chosenFile(answer);
                    }
                    else if (NewProjectFolderChosen(answer))
                    {
                        // New Project's Browse… (ADR 0153).
                    }
                    else if (_unpackingSave)
                    {
                        _unpackingSave = false;
                        UnpackSave(answer);
                    }
                    else if (_buildingPlugins is not null)
                    {
                        PluginFolderChosen(answer);
                    }
                    else if (SteamSdkChosen(answer))
                    {
                        // The Steamworks SDK's folder (ADR 0145).
                    }
                    else if (ModDialogAnswered(answer))
                    {
                        // A mod kit, a mod project's place, or a game's asset's replacement (ADR 0144).
                    }
                    else if (_prefabbing is not null)
                    {
                        PrefabPlaceChosen(answer); // Create Prefab's (ADR 0150)
                    }
                    else if (_savingAs)
                    {
                        SaveDialogAnswered(answer);
                    }
                    else if (answer is { } chosen)
                    {
                        if (chosen.EndsWith(Scene.Extension, StringComparison.OrdinalIgnoreCase))
                        {
                            OpenScene(chosen);
                        }
                        else
                        {
                            OpenProjectAndScene(chosen);
                        }
                    }
                    break;
            }
        }
    }

    /// <summary>Renders the floating windows; the launcher renders the main one.</summary>
    public void RenderFloating()
    {
        foreach (EditorWindow window in _windows)
        {
            if (!window.IsMain)
            {
                window.UpdateFrame(); // its title bar follows its tree
                Status status = Render.Api.RenderFrame(window.Surface, default, 0, 0.02f, 0.02f, 0.025f, 1);
                if (status < 0)
                {
                    Log($"A floating window failed to render ({status})");
                }
            }
        }
    }

    public void Shutdown()
    {
        if (_stopped)
        {
            return;
        }
        _stopped = true;
        WaitForImport();
        // A clean quit: the open scene's recovery copy goes (ADR 0148).
        DiscardRecovery();
        foreach (PreviewView preview in _previews.ToArray())
        {
            preview.Dispose();
        }
        Thumbnails.Dispose();
        Crucible.Log.Api.Received -= EngineMessage;
        _watcher?.Dispose();
        _codeWatcher?.Dispose();
        foreach ((NativeBuilder _, AssetWatcher? watcher) in _modules)
        {
            watcher?.Dispose();
        }
        _standalone.Stop();
        if (IsPlaying)
        {
            StopSystems();
        }
        // The project's layout, as it is (quit from the start screen, there's none).
        if (StartScreen is null && Project is { } open)
        {
            Settings.SetLayout(open.ProjectFilePath, SaveLayout());
        }
        SaveSettings();
        ClosePlugins();
        foreach (EditorWindow window in _windows.ToArray())
        {
            Remove(window);
        }
        Fonts.Unload(_font);
        Fonts.Unload(EditorIcons.Font);
        EditorIcons.Font = default;
        if (Current == this)
        {
            Current = null;
        }
    }

    // -----------------------------------------------------------------------
    // Projects
    // -----------------------------------------------------------------------

    /// <summary>Opens a project; false (saying why) if it can't be read.</summary>
    public bool OpenProject(string projectFile)
    {
        WaitForImport();
        // The project open now keeps its layout as it is.
        if (Project is { } before && StartScreen is null)
        {
            Settings.SetLayout(before.ProjectFilePath, SaveLayout());
        }
        try
        {
            Project = Project.Open(projectFile);
            _copied = null; // another project's layers
            Project.EditorAssetsFolder = Thumbnails.EditorAssetsFolder();
            Thumbnails.Clear();
            RuntimeSettings.Install(Project.RuntimeSettings);
            // Saves made while developing go in the project's Cache (ADR 0142).
            Crucible.Saves.SaveGames.Folder = Path.Combine(Project.CacheFolder, "Saves");
            LastBuild = null;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException
                                              or System.Text.Json.JsonException or ArgumentException)
        {
            Log($"Can't open {projectFile}: {exception.Message}");
            return false;
        }
        Settings.AddRecentProject(Project.ProjectFilePath);
        SaveSettings();
        RebuildRecent();
        Main.Instead = null; // the start screen gives way to the panels
        _startScreen?.Dispose();
        _startScreen = null;
        // The project's own layout (or the default): another's panels don't carry over.
        RestoreLayout(Settings.LayoutOf(Project.ProjectFilePath));
        Status($"{Project.Name} — {Project.ProjectFilePath}");
        UpdateTitle();
        Log($"Opened {Project.Name}");
        ImportAssets(Project);
        OfferRecoveryForProject();
        return true;
    }

    /// <summary>
    /// Opens the project's scene open last (ADR 0152), when the user opens
    /// the project (at start without a scene, Open Project, Recent); the
    /// checks open theirs, so OpenProject alone doesn't.
    /// </summary>
    internal void ReopenLastScene()
    {
        if (Project is not { } project || Settings.LastSceneOf(project.ProjectFilePath) is not { } scene)
        {
            return;
        }
        string file = project.FileOf(scene);
        if (!File.Exists(file))
        {
            Log($"{scene}, open last time, is gone");
            return;
        }
        Log($"Reopened {scene}");
        OpenScene(file);
    }

    /// <summary>The editor's own importers, without the plugins'.</summary>
    internal static Importer[] BuiltInImporters() =>
    [
        new TextureImporter(), new MeshImporter(), new ShaderImporter(), new MaterialImporter(), new FontImporter(), new StyleImporter(),
        new AnimationStateMachineImporter(), new SoundImporter(), new InputImporter(), new UILayoutImporter(),
    ];

    // Everything changed since the last import, imported now; the renderer
    // reads imported files from the database (step 5 watches for changes).
    private void ImportAssets(Project project)
    {
        Importer[] importers =
        [
            .. BuiltInImporters(),
            // The plugins' (ADR 0138): Tilemaps' Tileset and Tilemap, say.
            .. PluginImporters(project),
        ];
        AssetTile.ImporterIcons.Clear();
        foreach (Importer importer in importers.Where(importer => importer.Icon is not null))
        {
            AssetTile.ImporterIcons[importer.Name] = importer.Icon!;
        }
        AssetDatabase database = AssetDatabase.Open(project, importers, PluginImportExtensions(project));
        int imported = 0, failed = 0;
        foreach (ImportResult result in WithImportedFirst(database.ImportAll()))
        {
            if (result.Outcome == ImportOutcome.Imported)
            {
                ++imported;
            }
            else if (result.Outcome is not (ImportOutcome.UpToDate or ImportOutcome.NoImporter))
            {
                ++failed;
                LogError($"Can't import {result.Path}: {result.Outcome} {result.Error}");
            }
        }
        Database = database;
        Prefabs = database.Prefabs();
        // Imported assets, and scenes and prefabs as they're saved (Scene.LoadAsync, ADR 0099).
        AssetSource.Install(id => database.ImportedFile(id) is { } path ? File.ReadAllBytes(path)
            : database.Find(id) is { } entry &&
              (entry.Path.EndsWith(Scene.Extension, StringComparison.OrdinalIgnoreCase) ||
               entry.Path.EndsWith(Prefab.Extension, StringComparison.OrdinalIgnoreCase))
                ? File.ReadAllBytes(project.FileOf(entry.Path))
                : null);
        Log($"{database.Assets.Count()} assets, {imported} imported" + (failed > 0 ? $", {failed} failed" : ""));
        WatchAssets(project);
        AssetsChanged?.Invoke();
        OpenProjectCode(project);
    }

    // -----------------------------------------------------------------------
    // Scenes (ADR 0067): opened into the engine's world, which the viewports
    // show; making, saving, and editing them are in Shell.Scene.cs.
    // -----------------------------------------------------------------------

    public void OpenScene(string sceneFile)
    {
        if (!_context.HasWorld)
        {
            return;
        }
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(sceneFile);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log($"Can't open {sceneFile}: {exception.Message}");
            return;
        }
        World world = _context.World;
        ActivateSceneDocument();
        Selection.Selected = Entity.Null;
        ClearScene(world);
        ScenePath = null;
        SceneId = AssetId.New();
        try
        {
            SceneLoad load = Scene.Load(world, bytes, prefabs: Prefabs);
            // Its assets loaded on jobs before the next frame, so it opens
            // whole (ADR 0099).
            Crucible.Assets.Api.StartLoads(world.Live);
            Crucible.Assets.Api.WaitForLoads();
            ScenePath = Path.GetFullPath(sceneFile);
            SceneId = load.Id.IsNone ? AssetId.New() : load.Id;
            Log($"Opened {Path.GetFileName(sceneFile)}: {load.Roots.Count} entities at the top" +
                (load.SkippedComponents.Count > 0 ? $"; kept unregistered {string.Join(", ", load.SkippedComponents)}" : ""));
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or InvalidDataException)
        {
            Log($"Can't open {sceneFile}: {exception.Message}");
            ClearScene(world);
        }
        if (Database is null)
        {
            Log("No project is open: the scene's models and textures can't be found");
        }
        SceneReplaced();
        OfferRecoveryForScene();
    }

    // Every entity a scene made (they carry scene IDs); children go with their parents.
    private static void ClearScene(World world)
    {
        using Query query = world.CreateQuery([Components.Of<SceneEntityId>()]);
        Collector collector = new() { Found = [] };
        query.ForEachChunk(ref collector);
        foreach (Entity entity in collector.Found)
        {
            world.Destroy(entity);
        }
    }

    private struct Collector : IChunkJob
    {
        public List<Entity> Found;

        public readonly void Execute(in ChunkView chunk) => Found.AddRange(chunk.Entities);
    }

    // -----------------------------------------------------------------------
    // Viewports (ADR 0067)
    // -----------------------------------------------------------------------

    /// <summary>
    /// Renders every open viewport, before the windows (so they draw this
    /// frame's image), and takes in the answer to a pick.
    /// </summary>
    public void RenderViewports()
    {
        PollTheme();
        // The Assets panel's thumbnails (ADR 0132): one step of the one rendering.
        Thumbnails.Update();
        if (!_context.HasWorld)
        {
            return;
        }
        World world = _context.World;
        // The tab last clicked in decides the document in front (ADR 0151).
        FollowDocument();
        FollowInspected();
        World edited = World;
        // Entities gone (deleted, undone) leave the selection (ADR 0149).
        if (Selection.All.Any(entity => !edited.IsAlive(entity)))
        {
            Selection.Set([.. Selection.All.Where(edited.IsAlive)]);
        }
        Toolbar.Update();
        PollAssets();
        PollNative();
        PollCode();
        PollStandalone();
        PollRecovery();
        UpdatePlacement();
        if (_open.GetValueOrDefault("Hierarchy") is HierarchyPanel hierarchy)
        {
            hierarchy.Update();
        }
        if (_open.GetValueOrDefault("Inspector") is InspectorPanel inspector)
        {
            inspector.Update();
        }
        if (_open.GetValueOrDefault("Assets") is AssetsPanel assets)
        {
            assets.Update();
        }
        // A view may show no outline (SceneView.ShowsOutlines; RenderViews);
        // only views of the document in front show its selection.
        Entity[] outlined = Outlined(edited);
        if (ShowsSkeletons)
        {
            // Every posed character's bones (ADR 0079), in every view.
            Crucible.Animation.Animator.DrawSkeletons(world, _skeletonColor);
        }
        // Extensions' overlays (ADR 0156), every frame: each reads ShowsColliders
        // and ShowsQueries itself (colliders and queries are the Physics and
        // Physics2D plugins', ADR 0156, 0159).
        DrawOverlays(world);
        // Workspaces (ADR 0119) close when what they work on goes, shown or not.
        TickWorkspaces();
        // The Inspector's animation preview (ADR 0161), its frame shown
        // only while the views draw.
        TickScenePreview(_context.DeltaSeconds);
        RenderWorkspaces(world, edited, outlined);
        foreach (EditorPanel panel in _open.Values)
        {
            if (panel is ViewportPanel viewport && viewport.Root is not null)
            {
                viewport.View.Render(world, IsSceneDocument ? outlined : []);
                viewport.Refresh();
            }
            else if (panel is GamePanel game && game.Root is not null && game.Group?.ActivePanel == game)
            {
                game.View.Render(world);
            }
            else if (panel is BuildSettingsPanel build && build.IsStale)
            {
                build.Refresh(); // another project opened
            }
        }
        PutBackPreviewSprite();
        // Every open panel's own frame (ADR 0123), extensions' guarded.
        foreach (EditorPanel panel in _open.Values.ToArray())
        {
            TickPanel(panel);
        }
        // The views' picks answered, for their tools (ADR 0121).
        TickTools();
        // Previews' worlds (ADR 0125): their clocks and animation, drawn while shown.
        foreach (PreviewView preview in _previews.ToArray())
        {
            preview.Tick(_context.DeltaSeconds);
        }
    }


    // A panel's frame (EditorPanel.Tick), its throwing logged.
    private void TickPanel(EditorPanel panel)
    {
        try
        {
            panel.Tick();
        }
        catch (Exception exception)
        {
            LogError($"{panel.Title}: {Message(exception)}");
        }
    }

    // A click picks a mesh; the selection is what it belongs to: the
    // topmost entity above it (a prefab instance's root).
    private static Entity TopOf(World world, Entity entity)
    {
        for (Entity parent = world.ParentOf(entity); parent.Value != 0; parent = world.ParentOf(entity))
        {
            entity = parent;
        }
        return entity;
    }

    // The selection and what's under it (ADR 0149: every selected entity).
    private Entity[] Outlined(World world)
    {
        if (Selection.Count == 0)
        {
            return [];
        }
        List<Entity> found = [];
        Stack<Entity> pending = new(Selection.All.Where(world.IsAlive));
        Span<Entity> children = stackalloc Entity[64];
        while (pending.Count > 0 && found.Count < 65536)
        {
            Entity entity = pending.Pop();
            found.Add(entity);
            int count = world.ChildrenOf(entity, children);
            for (int i = 0; i < Math.Min(count, children.Length); ++i)
            {
                pending.Push(children[i]);
            }
        }
        return [.. found];
    }

    /// <summary>Where the handles act from with several selected (ADR 0149); kept in the settings.</summary>
    internal PivotMode Pivot
    {
        get => Settings.Pivot;
        set
        {
            if (Settings.Pivot != value)
            {
                Settings.Pivot = value;
                SaveSettings();
            }
        }
    }

    private (Matrix4x4 Pivot, (Entity Entity, Matrix4x4 World)[] Starts)? _handleDrag;

    // What the handles move: the selected entities with a transform, none inside another.
    private (Entity Entity, Matrix4x4 World)[] HandledEntities() =>
        [.. TopmostOf(Selection.All).Where(HasTransform).Select(entity => (entity, World.ComputeWorldTransform(entity)))];

    private bool HasTransform(Entity entity) =>
        World.Has(entity, Components.Of<LocalTransform>()) || World.Has(entity, Components.Of<Transform2D>());

    /// <summary>
    /// The handles' matrix; null with nothing selected (or no world). With
    /// one, or the Active pivot, the active entity's world matrix; with
    /// several and Center, the middle of their places, turned as the active
    /// one is, unscaled (ADR 0149).
    /// </summary>
    internal Matrix4x4? SelectedTransform()
    {
        if (!_context.HasWorld || Selection.Selected.Value == 0 || !World.IsAlive(Selection.Selected) ||
            !HasTransform(Selection.Selected))
        {
            return null;
        }
        Matrix4x4 active = World.ComputeWorldTransform(Selection.Selected);
        if (Selection.Count == 1 || Pivot == PivotMode.Active)
        {
            return active;
        }
        (Entity Entity, Matrix4x4 World)[] handled = HandledEntities();
        if (handled.Length < 2)
        {
            return active;
        }
        Vector3 center = Vector3.Zero;
        foreach ((_, Matrix4x4 world) in handled)
        {
            center += world.Translation;
        }
        center /= handled.Length;
        Matrix4x4.Decompose(active, out _, out Quaternion rotation, out _);
        return Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(center);
    }

    /// <summary>A handle drag starts: what each entity was, so the drag acts from there (ADR 0149).</summary>
    internal void BeginHandleDrag() =>
        _handleDrag = SelectedTransform() is { } pivot ? (pivot, HandledEntities()) : null;

    internal void EndHandleDrag() => _handleDrag = null;

    /// <summary>
    /// Moves the handles to a world matrix: every selected entity (none
    /// inside another) moves, turns, and grows with them about the pivot,
    /// from where it was when the drag started (now, outside one).
    /// </summary>
    internal void SetSelectedTransform(Matrix4x4 worldMatrix)
    {
        if (SelectedTransform() is not { } now)
        {
            return;
        }
        (Matrix4x4 from, (Entity Entity, Matrix4x4 World)[] starts) = _handleDrag ?? (now, HandledEntities());
        if (!Matrix4x4.Invert(from, out Matrix4x4 inverse))
        {
            return;
        }
        Matrix4x4 change = inverse * worldMatrix;
        foreach ((Entity entity, Matrix4x4 start) in starts)
        {
            if (World.IsAlive(entity))
            {
                // The active one alone takes the matrix as it is, as before several could be.
                SetWorldTransform(entity, starts.Length == 1 && entity.Value == Selection.Selected.Value ? worldMatrix : start * change);
            }
        }
    }

    // One entity to a world matrix, through its parent's space when it has one.
    private void SetWorldTransform(Entity entity, Matrix4x4 worldMatrix)
    {
        World world = World;
        Matrix4x4 local = worldMatrix;
        if (world.ParentOf(entity) is { Value: not 0 } parent &&
            Matrix4x4.Invert(world.ComputeWorldTransform(parent), out Matrix4x4 inverse))
        {
            local = worldMatrix * inverse;
        }
        Matrix4x4.Decompose(local, out Vector3 scale, out Quaternion rotation, out Vector3 position);
        if (!world.Has(entity, Components.Of<LocalTransform>()))
        {
            // A 2D entity (ADR 0093): the handles' result in its XY plane, Z
            // as its depth and the turn about Z as its angle.
            JsonNode? flatBefore = SceneIds.Read(world, entity, _transform2DName);
            world.Set(entity, new Transform2D
            {
                Position = new Vector2(position.X, position.Y),
                Angle = MathF.Atan2(local.M12, local.M11),
                Scale = new Vector2(scale.X, scale.Y),
                Depth = position.Z,
            });
            RecordComponent(entity, _transform2DName, flatBefore, "Move");
            return;
        }
        JsonNode? before = SceneIds.Read(world, entity, _transformName);
        world.Set(entity, new LocalTransform { Position = position, Rotation = rotation, Scale = scale });
        RecordComponent(entity, _transformName, before, "Move");
    }

    /// <summary>Frames the selection in a viewport (F), or the scene's middle with nothing selected.</summary>
    internal void FrameSelection(SceneView view)
    {
        if (HandledEntities() is { Length: > 1 } several)
        {
            // Several: their middle, far enough back to take in each (ADR 0149).
            Vector3 center = several.Aggregate(Vector3.Zero, (sum, handled) => sum + handled.World.Translation) / several.Length;
            float reach = several.Max(handled => Vector3.Distance(handled.World.Translation, center));
            view.Camera.Frame(center, MathF.Max(reach * 2.5f, 3));
        }
        else if (SelectedTransform() is { } world)
        {
            Matrix4x4.Decompose(world, out Vector3 scale, out _, out Vector3 position);
            view.Camera.Frame(position, MathF.Max(MathF.Max(scale.X, scale.Y), scale.Z) * 3);
        }
        else
        {
            view.Camera.Frame(Vector3.Zero, 12);
        }
    }

    internal void SaveSettings()
    {
        try
        {
            Settings.Save(_settingsPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Crucible.Editor: can't save {_settingsPath}: {exception.Message}");
        }
    }

    // -----------------------------------------------------------------------
    // Commands and menus
    // -----------------------------------------------------------------------

    private void RegisterCommands()
    {
        Commands.Add(new Command("File.OpenProject", "Open Project…",
            () => Platform.Api.ShowOpenFileDialog(Main.Window, "Crucible projects", "crproject"))
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.O),
        });
        Commands.Add(new Command("File.OpenScene", "Open Scene…",
            () => ConfirmDiscard("opening another scene",
                () => Platform.Api.ShowOpenFileDialog(Main.Window, "Crucible scenes", "crscene")))
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl | KeyModifiers.Shift, Keycode.O),
        });
        RegisterSceneCommands();
        RegisterEntityCommands();
        RegisterPrefabCommands();
        RegisterPrefabWorkspace();
        RegisterAnimationStateMachineWorkspace();
        RegisterUILayoutWorkspace();
        RegisterUIThemeWorkspace();
        RegisterShaderWorkspace();
        RegisterAssetCommands();
        RegisterPlayCommands();
        RegisterStandaloneCommands();
        RegisterBuildCommands();
        RegisterPluginCommands();
        RegisterModCommands();
        RegisterProjectCommands();
        // A save as readable JSON, beside it (ADR 0142).
        Commands.Add(new Command("Tools.UnpackSave", "Unpack Save…", () =>
        {
            _unpackingSave = true;
            Platform.Api.ShowOpenFileDialog(Main.Window, "Crucible saves", "crsave");
        }));
        Commands.Add(new Command("File.Quit", "Quit", RequestQuit)
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.Q),
        });
        foreach ((string id, string title) in Panels.Panels)
        {
            Commands.Add(new Command($"Window.{id}", title, () => TogglePanel(id)) { IsChecked = () => _open.ContainsKey(id) });
        }
        Commands.Add(new Command("Window.ResetLayout", "Reset Layout", () => RestoreLayout(null)));
        Commands.Add(new Command("View.Skeletons", "Skeletons", () => ShowsSkeletons = !ShowsSkeletons)
        {
            IsChecked = () => ShowsSkeletons,
        });
        Commands.Add(new Command("View.Colliders", "Colliders", () => ShowsColliders = !ShowsColliders)
        {
            IsChecked = () => ShowsColliders,
        });
        Commands.Add(new Command("View.Queries", "Queries", () => ShowsQueries = !ShowsQueries)
        {
            IsChecked = () => ShowsQueries,
        });
        Commands.Add(new Command("Help.About", $"About {EngineInfo.Name}",
            () => Log($"{EngineInfo.Name} editor, M7 (ADR 0016, 0066)")));
    }

    // Light blue, so it stands out from the orange selection outline.
    private static readonly Vector4 _skeletonColor = new(0.3f, 0.75f, 1.0f, 1.0f);

    /// <summary>Whether the views draw every posed character's skeleton (View > Skeletons, ADR 0079).</summary>
    public bool ShowsSkeletons { get; set; }

    // Green, apart from the skeletons' blue and the selection's orange.
    internal static readonly Vector4 ColliderColor = new(0.4f, 1.0f, 0.45f, 1.0f);

    /// <summary>Whether the views draw every collider's outline (View > Colliders, ADR 0085).</summary>
    public bool ShowsColliders { get; set; }

    // A query's path in a stronger green than the colliders', red where it hit.
    internal static readonly Vector4 QueryMissedColor = new(0.1f, 0.85f, 0.1f, 1.0f);
    internal static readonly Vector4 QueryHitColor = new(1.0f, 0.25f, 0.2f, 1.0f);

    /// <summary>Whether the views draw the game's physics queries each frame (View > Queries, ADR 0090).</summary>
    public bool ShowsQueries { get; set; }

    private void BuildMenus()
    {
        Menu file = Main.MenuBar.Add("File");
        file.Add(Commands.Find("File.OpenProject")!);
        _recentItem.Submenu = _recentMenu;
        file.Add(_recentItem);
        RebuildRecent();
        file.Add(Commands.Find("File.NewProject")!);
        file.Add(Commands.Find("File.NewModProject")!);
        file.Add(Commands.Find("File.Plugins")!);
        file.Add(Commands.Find("File.ProjectSettings")!);
        file.Add(Commands.Find("File.EditorSettings")!);
        file.AddSeparator();
        file.Add(Commands.Find("File.NewScene")!);
        file.Add(Commands.Find("File.OpenScene")!);
        file.Add(Commands.Find("File.SaveScene")!);
        file.Add(Commands.Find("File.SaveSceneAs")!);
        file.AddSeparator();
        file.Add(Commands.Find("File.BuildPlugins")!);
        file.AddSeparator();
        file.Add(Commands.Find("File.Quit")!);

        Menu edit = Main.MenuBar.Add("Edit");
        edit.Add(Commands.Find("Edit.Undo")!);
        edit.Add(Commands.Find("Edit.Redo")!);
        edit.AddSeparator();
        edit.Add(Commands.Find("Play.Toggle")!);
        edit.Add(Commands.Find("Play.Pause")!);
        edit.Add(Commands.Find("Play.Step")!);
        edit.Add(Commands.Find("Play.RunStandalone")!);
        edit.AddSeparator();
        edit.Add(Commands.Find("Edit.Cut")!);
        edit.Add(Commands.Find("Edit.Copy")!);
        edit.Add(Commands.Find("Edit.Paste")!);
        edit.Add(Commands.Find("Edit.PasteAsChild")!);
        edit.AddSeparator();
        edit.Add(Commands.Find("Edit.Duplicate")!);
        edit.Add(Commands.Find("Edit.Rename")!);
        edit.Add(Commands.Find("Edit.Delete")!);
        edit.Add(Commands.Find("Edit.SelectAll")!);
        edit.AddSeparator();
        // The same Create as the Hierarchy's (ADR 0136), at the top level.
        _editCreate = edit.Add(new MenuItem("Create") { Submenu = CreateMenu(Entity.Null) });

        Menu viewMenu = Main.MenuBar.Add("View");
        viewMenu.Add(Commands.Find("View.Skeletons")!);
        viewMenu.Add(Commands.Find("View.Colliders")!);
        viewMenu.Add(Commands.Find("View.Queries")!);

        Menu build = Main.MenuBar.Add("Build");
        build.Add(Commands.Find("Build.Settings")!);
        build.Add(Commands.Find("Build.Build")!);
        build.AddSeparator();
        build.Add(Commands.Find("Build.MarkRelease")!);
        build.AddSeparator();
        build.Add(Commands.Find("Build.ModKit")!);
        build.Add(Commands.Find("Build.Mod")!);

        Menu tools = Main.MenuBar.Add("Tools");
        tools.Add(Commands.Find("Tools.UnpackSave")!);

        Menu window = Main.MenuBar.Add("Window");
        _windowMenu = window;
        foreach ((string id, _) in Panels.Panels)
        {
            window.Add(Commands.Find($"Window.{id}")!);
        }
        window.AddSeparator();
        window.Add(Commands.Find("Window.ResetLayout")!);

        Menu help = Main.MenuBar.Add("Help");
        help.Add(Commands.Find("Help.About")!);
    }

    // Tools > Unpack Save… (ADR 0142): the chosen save as JSON beside it.
    private bool _unpackingSave;

    internal string? UnpackSave(string? save)
    {
        if (save is null)
        {
            return null;
        }
        try
        {
            string unpacked = Path.ChangeExtension(save, ".json");
            File.WriteAllText(unpacked, Crucible.Saves.SaveGames.Unpack(File.ReadAllBytes(save)));
            Log($"Unpacked {Path.GetFileName(save)} into {unpacked}");
            return unpacked;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CrucibleException
                                              or System.Text.Json.JsonException)
        {
            LogError($"Can't unpack {Path.GetFileName(save)}: {exception.Message}");
            return null;
        }
    }

    /// <summary>The start screen while it's shown (ADR 0166), else null.</summary>
    internal StartScreen? StartScreen => _startScreen is { } screen && Main.Instead == screen.Page ? screen : null;

    private StartScreen? _startScreen;

    /// <summary>Shows the start screen in place of the panels until a project opens (ADR 0166).</summary>
    public void ShowStartScreen()
    {
        // Floating panel windows would stand around the small window: the
        // default layout until a project opens and brings its own.
        if (_windows.Any(window => !window.IsMain))
        {
            RestoreLayout(null);
        }
        _startScreen = new StartScreen(this);
        Main.Instead = _startScreen.Page;
    }

    /// <summary>Opens a project and the scene open in it last, as Recent does.</summary>
    internal void OpenProjectAndScene(string projectFile) => OpenProjectImportedFirst(projectFile, ReopenLastScene);

    /// <summary>Takes a project off the recent list (the start screen's Remove).</summary>
    internal void RemoveRecentProject(string projectFile)
    {
        Settings.RemoveRecentProject(projectFile);
        SaveSettings();
        RebuildRecent();
    }

    private void RebuildRecent()
    {
        Menu recent = new();
        foreach (string project in Settings.RecentProjects)
        {
            recent.Add(project, () => OpenProjectAndScene(project));
        }
        if (Settings.RecentProjects.Count == 0)
        {
            MenuItem none = recent.Add(new MenuItem("No recent projects"));
            none.State |= UIState.Disabled;
        }
        _recentItem.Submenu = recent;
    }

    // Keys no focused element used: the commands' shortcuts.
    // A workspace's first, while focus is in it (ADR 0119).
    private void HandleKeys(UIElement element, KeyEvent e)
    {
        if (!WorkspaceKey(element, e))
        {
            Commands.HandleShortcut(e);
        }
    }

    // -----------------------------------------------------------------------
    // Panels
    // -----------------------------------------------------------------------

    private void RegisterPanels()
    {
        Panels.Register("Hierarchy", "Hierarchy", () => new HierarchyPanel(this));
        Panels.Register("Viewport", "Viewport", () => new ViewportPanel(this));
        Panels.Register("Inspector", "Inspector", () => new InspectorPanel(this));
        Panels.Register("Assets", "Assets", () => new AssetsPanel(this));
        Panels.Register("Game", "Game", () => new GamePanel(this));
        Panels.Register("Log", "Log", () => new LogPanel());
        Panels.Register("Profiler", "Profiler", () => new ProfilerPanel());
        Panels.Register("BuildSettings", "Build Settings", () => new BuildSettingsPanel(this));
        Panels.Register("ProjectSettings", "Project Settings", () => new ProjectSettingsPanel(this));
        Panels.Register("EditorSettings", "Editor Settings", () => new EditorSettingsPanel(this));
    }

    // The open panel of an ID, made if it isn't open.
    private EditorPanel? Panel(string id)
    {
        if (_open.TryGetValue(id, out EditorPanel? panel))
        {
            return panel;
        }
        if (_reusable.Remove(id, out panel))
        {
            _open[id] = panel;
            return panel;
        }
        panel = Panels.Create(id);
        if (panel is not null)
        {
            _open[id] = panel;
        }
        return panel;
    }

    public void TogglePanel(string id)
    {
        if (_open.TryGetValue(id, out EditorPanel? panel))
        {
            ClosePanel(panel);
        }
        else if (Panel(id) is { } made)
        {
            Main.DockSpace.Dock(made, null, DockTarget.Center);
        }
    }

    /// <summary>Closes a panel; a workspace with unsaved changes asks first (ADR 0151).</summary>
    public void ClosePanel(EditorPanel panel)
    {
        if (panel is Workspace workspace)
        {
            ConfirmClose(workspace, () => ClosePanelNow(workspace));
            return;
        }
        ClosePanelNow(panel);
    }

    // Closes it, asking nothing (what a workspace works on is gone, or the question's answered).
    private void ClosePanelNow(EditorPanel panel)
    {
        if (!_open.TryGetValue(panel.Id, out EditorPanel? open) || open != panel)
        {
            return;
        }
        DisposePreviewsIn(panel);
        // A workspace's tab (ADR 0119) is its end.
        if (panel is Workspace workspace)
        {
            ClosedGuarded(workspace);
            _extensionPanels.Remove(panel.Id);
        }
        EditorWindow? window = WindowOf(panel);
        window?.DockSpace.Take(panel);
        _open.Remove(panel.Id);
        if (window is { IsMain: false } && !window.DockSpace.Panels.Any())
        {
            Remove(window);
        }
    }

    public void ShowTabMenu(DockTab tab, Vector2 at)
    {
        EditorPanel panel = tab.Panel;
        ContextMenu menu = new();
        menu.Add("Close", () => ClosePanel(panel));
        if (WindowOf(tab) is { IsMain: false } floating)
        {
            menu.Add("Dock to Main Window", () => DockBack(floating));
        }
        menu.Open(tab, at);
    }

    // A floating window's panels go back into the main window, and it closes.
    public void DockBack(EditorWindow floating)
    {
        foreach (EditorPanel panel in floating.DockSpace.Panels.ToArray())
        {
            Main.DockSpace.Dock(panel, null, DockTarget.Center);
        }
        Remove(floating);
    }

    // -----------------------------------------------------------------------
    // Dragging tabs (ADR 0066): within a window by the UI's own pointer
    // capture; out of it, torn off into a floating window, and then by the
    // platform's window drag across windows.
    // -----------------------------------------------------------------------

    private sealed class TabDrag(EditorPanel panel, EditorWindow source)
    {
        public EditorPanel Panel { get; } = panel;
        public EditorWindow Source { get; } = source;
        // Once the platform carries it: the window dragged (a torn-off one).
        public EditorWindow? Dragged { get; set; }
    }

    public bool BeginTabDrag(DockTab tab, Vector2 at)
    {
        if (_drag is not null || WindowOf(tab) is not { } window)
        {
            Debug($"no tab drag: a drag already {_drag is not null}");
            return false;
        }
        _drag = new TabDrag(tab.Panel, window);
        TabDragMoved(tab, at);
        return true;
    }

    public void TabDragMoved(DockTab tab, Vector2 at)
    {
        if (_drag is not { Dragged: null } drag)
        {
            return;
        }
        Vector2 size = drag.Source.Root.Size;
        if (at.X < 0 || at.Y < 0 || at.X >= size.X || at.Y >= size.Y)
        {
            drag.Source.DockSpace.ShowPreview(null);
            TearOff(drag, at);
            return;
        }
        drag.Source.DockSpace.ShowPreview(DropTarget(drag.Source, at, drag.Panel));
    }

    public void TabDragReleased(DockTab tab, Vector2 at)
    {
        if (_drag is not { Dragged: null } drag)
        {
            return;
        }
        _drag = null;
        drag.Source.DockSpace.ShowPreview(null);
        if (DropTarget(drag.Source, at, drag.Panel) is ({ } group, var where))
        {
            drag.Source.DockSpace.Dock(drag.Panel, group, where);
        }
    }

    // Where a panel would dock at a point of a window; null for nowhere (or
    // nowhere new: a group's only panel onto itself).
    private static (DockGroup Group, DockTarget Where)? DropTarget(EditorWindow window, Vector2 at, EditorPanel panel)
    {
        if (window.DockSpace.TargetAt(at) is not { } target)
        {
            return null;
        }
        return target.Group == panel.Group && panel.Group.Panels.Count == 1 ? null : target;
    }

    // The pointer left the window holding the tab: its panel goes into a
    // window of its own, which the platform drags (Full support: the window
    // follows the pointer). A floating window's only panel drags its window.
    private void TearOff(TabDrag drag, Vector2 at)
    {
        EditorWindow source = drag.Source;
        float scale = source.Root.Scale;
        Vector2 offset = new(32, 12); // the pointer over the new window's tab, in units
        EditorWindow dragged;
        if (!source.IsMain && source.DockSpace.Panels.Count() == 1)
        {
            dragged = source;
            offset = at;
        }
        else
        {
            Vector2 size = drag.Panel.Group?.ActualSize ?? new Vector2(480, 360);
            source.DockSpace.Take(drag.Panel);
            dragged = EditorWindow.CreateFloating(size, _theme, _font);
            // A child of the main window: kept above it, so tearing a panel
            // off doesn't send the main window behind others.
            Platform.Api.SetWindowParent(dragged.Window, Main.Window);
            Add(dragged);
            dragged.DockSpace.Dock(drag.Panel, null, DockTarget.Center);
            Vector2 screen = Platform.Api.PointerScreenPosition();
            Platform.Api.SetWindowPosition(dragged.Window, screen - offset);
        }
        bool started = source.Window.Value != 0 &&
                       Platform.Api.StartWindowDrag(source.Window, dragged.Window, offset * scale);
        if (started)
        {
            drag.Dragged = dragged;
            Log($"Dragging {drag.Panel.Title}");
        }
        else
        {
            _drag = null;
            Log($"{drag.Panel.Title} is floating");
        }
    }

    /// <summary>
    /// A floating window's title bar (or tab strip) dragged: the platform
    /// drags the window so it can dock where it's dropped. Where windows
    /// can't follow a drag, the system moves it instead (no docking).
    /// </summary>
    public void BeginWindowDrag(EditorWindow window, Vector2 at)
    {
        if (_drag is not null || window.IsMain || window.DockSpace.Panels.FirstOrDefault() is not { } panel)
        {
            Debug($"no window drag: a drag already {_drag is not null}");
            return;
        }
        if (Platform.Api.WindowDragSupport() == WindowDragSupport.Full &&
            Platform.Api.StartWindowDrag(window.Window, window.Window, at * window.Root.Scale))
        {
            _drag = new TabDrag(panel, window) { Dragged = window };
            return;
        }
        bool moved = Platform.Api.StartWindowMove(window.Window);
        Debug($"window drag refused; a move instead started: {moved}");
    }

    public static void ToggleMaximized(EditorWindow window)
    {
        if (Platform.Api.WindowMaximized(window.Window))
        {
            Platform.Api.RestoreWindow(window.Window);
        }
        else
        {
            Platform.Api.MaximizeWindow(window.Window);
        }
    }

    private void PlatformDragMoved(WindowHandle over, Vector2 pixels)
    {
        if (_debugDrags && over.Value != _debugOver)
        {
            _debugOver = over.Value;
            Console.WriteLine($"Crucible.Editor: drag over window {over.Value} at {pixels} " +
                              $"(main {Main.Window.Value}, dragged {_drag?.Dragged?.Window.Value}, editor windows " +
                              $"{string.Join(", ", _windows.Select(window => window.Window.Value))})");
        }
        if (_drag is not { Dragged: { } dragged } drag)
        {
            return;
        }
        foreach (EditorWindow window in _windows)
        {
            bool target = window.Window.Value == over.Value && window != dragged;
            window.DockSpace.ShowPreview(target ? DropTarget(window, pixels / window.Root.Scale, drag.Panel) : null);
        }
    }

    // Dropped on one of our windows: the dragged window's panels dock there
    // (the first where it was dropped, the rest beside it), and it closes.
    private void PlatformDragDropped(WindowHandle over, Vector2 pixels)
    {
        if (_debugDrags)
        {
            Console.WriteLine($"Crucible.Editor: drag dropped on window {over.Value} at {pixels} (dragging: {_drag?.Dragged is not null})");
        }
        if (_drag is not { Dragged: { } dragged })
        {
            return;
        }
        PlatformDragEnded();
        if (_windows.Find(window => window.Window.Value == over.Value && window != dragged) is not { } target)
        {
            return;
        }
        Vector2 at = pixels / target.Root.Scale;
        (DockGroup Group, DockTarget Where)? where = target.DockSpace.TargetAt(at);
        EditorPanel[] panels = [.. dragged.DockSpace.Panels];
        DockGroup? group = where?.Group;
        DockTarget side = where?.Where ?? DockTarget.Center;
        foreach (EditorPanel panel in panels)
        {
            target.DockSpace.Dock(panel, group, side);
            group = panel.Group;
            side = DockTarget.Center;
        }
        Remove(dragged);
        Log($"Docked {string.Join(", ", panels.Select(panel => panel.Title))}");
    }

    private void Debug(string message)
    {
        if (_debugDrags)
        {
            Console.WriteLine($"Crucible.Editor: {message}");
        }
    }

    private void PlatformDragEnded()
    {
        Debug("drag ended");
        _drag = null;
        foreach (EditorWindow window in _windows)
        {
            window.DockSpace.ShowPreview(null);
        }
    }

    // -----------------------------------------------------------------------
    // Windows
    // -----------------------------------------------------------------------

    private void Add(EditorWindow window)
    {
        _windows.Add(window);
        window.ShowsPlaying = IsPlaying;
        _shells[window.Root] = this;
        window.Root.Pressing += PressedIn;
        window.Root.DragOutside = DragLeftWindow;
        if (window.Root.Content is { } content)
        {
            content.KeyDown += HandleKeys;
        }
        // The window's close buttons: the main one quits, a floating one docks back.
        Action<UIElement, UIEvent> close = window.IsMain
            ? (_, _) => RequestQuit()
            : (_, _) => DockBack(window);
        window.TitleBar.CloseButton.Activated += close;
        foreach (UIElement button in window.FloatingButtons.Children)
        {
            if (button is WindowButton { Kind: WindowButtonKind.Close })
            {
                button.Activated += close;
            }
        }
        window.UpdateFrame();
    }

    private void Remove(EditorWindow window)
    {
        if (_drag?.Dragged == window || _drag?.Source == window)
        {
            _drag = null;
        }
        foreach (EditorPanel panel in window.DockSpace.Panels.ToArray())
        {
            window.DockSpace.Take(panel);
        }
        _windows.Remove(window);
        _shells.Remove(window.Root);
        window.Dispose();
    }

    // -----------------------------------------------------------------------
    // The layout (ADR 0066): the main window's tree and each floating
    // window's size, place (where the platform tells it), and tree, saved in
    // the settings. A group is { "Panels": [ids], "Active": i }; a split is
    // { "Split": "Horizontal" | "Vertical", "Sizes": [...], "Children": [...] }.
    // -----------------------------------------------------------------------

    public JsonObject SaveLayout()
    {
        JsonArray floating = [];
        foreach (EditorWindow window in _windows)
        {
            if (window.IsMain || window.DockSpace.Node is not { } node)
            {
                continue;
            }
            Vector2 position = Platform.Api.WindowPosition(window.Window);
            Vector2 size = window.Root.Size;
            floating.Add((JsonNode)new JsonObject
            {
                ["Width"] = size.X,
                ["Height"] = size.Y,
                ["X"] = position.X,
                ["Y"] = position.Y,
                ["Node"] = Save(node),
            });
        }
        return new JsonObject
        {
            ["Main"] = Main.DockSpace.Node is { } main ? Save(main) : null,
            ["Floating"] = floating,
            ["PanelStates"] = SavePanelStates(),
            ["Absent"] = SaveAbsent(),
        };
    }

    private static JsonObject Save(UIElement node)
    {
        if (node is DockGroup group)
        {
            return new JsonObject
            {
                ["Panels"] = new JsonArray([.. group.Panels.Select(panel => (JsonNode)JsonValue.Create(panel.Id))]),
                ["Active"] = group.ActivePanel is { } active ? group.Panels.ToList().IndexOf(active) : 0,
            };
        }
        var split = (DockSplit)node;
        return new JsonObject
        {
            ["Split"] = split.Orientation.ToString(),
            ["Sizes"] = new JsonArray([.. split.Sizes.Select(size => (JsonNode)JsonValue.Create(size))]),
            ["Children"] = new JsonArray([.. split.Nodes.Select(child => (JsonNode)Save(child))]),
        };
    }

    /// <summary>Lays the windows out from saved JSON, or the default layout for null (or JSON that doesn't make one).</summary>
    public void RestoreLayout(JsonObject? layout)
    {
        _drag = null;
        foreach (EditorWindow window in _windows.ToArray())
        {
            if (!window.IsMain)
            {
                Remove(window);
            }
        }
        foreach (EditorPanel panel in Main.DockSpace.Panels.ToArray())
        {
            Main.DockSpace.Take(panel);
        }
        // The editor's own panels are placed again rather than made anew: the
        // Log keeps its messages. Extensions' and workspaces' come from the layout.
        _reusable.Clear();
        foreach ((string id, EditorPanel panel) in _open)
        {
            if (panel is not (PendingPanel or Workspace) && !_extensionPanels.ContainsKey(id))
            {
                _reusable[id] = panel;
            }
        }
        _open.Clear();
        _layoutStates = layout?["PanelStates"] as JsonObject;
        try
        {
            LoadAbsent(layout);
            Restore(layout);
        }
        finally
        {
            _layoutStates = null;
            _reusable.Clear();
        }
    }

    // The editor's own panels while a layout is restored, to place again.
    private readonly Dictionary<string, EditorPanel> _reusable = new(StringComparer.Ordinal);

    private void Restore(JsonObject? layout)
    {
        UIElement? main = layout?["Main"] is JsonObject saved ? Load(saved) : null;
        if (main is null)
        {
            Main.DockSpace.Node = DefaultLayout();
            return;
        }
        Main.DockSpace.Node = main;
        if (layout?["Floating"] is JsonArray floating)
        {
            foreach (JsonNode? entry in floating)
            {
                if (entry is JsonObject window && window["Node"] is JsonObject saved2 && Load(saved2) is { } node)
                {
                    EditorWindow made = EditorWindow.CreateFloating(
                        new Vector2(Number(window["Width"], 480), Number(window["Height"], 360)), _theme, _font);
                    Platform.Api.SetWindowParent(made.Window, Main.Window);
                    Add(made);
                    made.DockSpace.Node = node;
                    Platform.Api.SetWindowPosition(made.Window, new Vector2(Number(window["X"], 0), Number(window["Y"], 0)));
                }
            }
        }
    }

    // The default: hierarchy left, inspector right, the viewport over the
    // assets and log in the middle.
    private UIElement DefaultLayout()
    {
        DockSplit middle = new(Orientation.Vertical);
        middle.Add(Group("Viewport", "Game"), 0.68f);
        middle.Add(Group("Assets", "Log"), 0.32f);
        DockSplit columns = new(Orientation.Horizontal);
        columns.Add(Group("Hierarchy"), 0.2f);
        columns.Add(middle, 0.558f);
        columns.Add(Group("Inspector"), 0.242f);
        return columns;
    }

    private DockGroup Group(params string[] ids)
    {
        DockGroup group = new();
        foreach (string id in ids)
        {
            if (Panel(id) is { } panel)
            {
                group.Add(panel);
            }
        }
        if (group.Panels.Count > 0)
        {
            group.Activate(group.Panels[0]);
        }
        return group;
    }

    // A saved node; null if it names no panel the editor has (unknown IDs
    // and repeats are skipped).
    private UIElement? Load(JsonObject saved)
    {
        if (saved["Panels"] is JsonArray ids)
        {
            DockGroup group = new();
            List<(string Id, int Index)> absent = [];
            for (int i = 0; i < ids.Count; ++i)
            {
                if (ids[i]?.GetValueKind() != System.Text.Json.JsonValueKind.String || _open.ContainsKey(ids[i]!.GetValue<string>()))
                {
                    continue;
                }
                string id = ids[i]!.GetValue<string>();
                if (RestorePanel(id, out bool isAbsent) is { } panel)
                {
                    group.Add(panel);
                }
                else if (isAbsent && _layoutStates?[id] is JsonObject)
                {
                    absent.Add((id, i));
                }
            }
            // Panels nothing provides are kept beside the group's first, not shown.
            string? beside = group.Panels.Count > 0 ? group.Panels[0].Id : null;
            foreach ((string id, int index) in absent)
            {
                _absent.Add(new AbsentPanel(id, (JsonObject)_layoutStates![id]!.DeepClone(), beside, index));
            }
            if (group.Panels.Count == 0)
            {
                return null;
            }
            int active = (int)Number(saved["Active"], 0);
            group.Activate(group.Panels[Math.Clamp(active, 0, group.Panels.Count - 1)]);
            return group;
        }
        if (saved["Children"] is not JsonArray children)
        {
            return null;
        }
        DockSplit split = new(saved["Split"]?.ToString() == "Vertical" ? Orientation.Vertical : Orientation.Horizontal);
        JsonArray? sizes = saved["Sizes"] as JsonArray;
        for (int i = 0; i < children.Count; ++i)
        {
            if (children[i] is JsonObject child && Load(child) is { } node)
            {
                split.Add(node, sizes is not null && i < sizes.Count ? Number(sizes[i], 1) : 1);
            }
        }
        return split.Nodes.Count switch
        {
            0 => null,
            1 => Unwrap(split),
            _ => split,
        };
    }

    private static UIElement Unwrap(DockSplit split)
    {
        UIElement only = split.Nodes[0];
        split.Remove(only);
        return only;
    }

    // A number, whether parsed (a JSON element) or made in memory (an int or a float).
    private static float Number(JsonNode? node, float fallback) =>
        node?.GetValueKind() == System.Text.Json.JsonValueKind.Number
            ? float.Parse(node.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture)
            : fallback;

    // -----------------------------------------------------------------------
    // Look and messages
    // -----------------------------------------------------------------------

    public void Status(string text) => Main.StatusBar.Text = text;

    /// <summary>
    /// The status bar's standing warning (ADR 0172): what the editor runs on
    /// when it isn't what was asked for, or is a software GPU; empty otherwise.
    /// </summary>
    internal static string GpuWarning(GpuInfo? device, GraphicsFallback fallback)
    {
        if (device is not { } gpu)
        {
            return "";
        }
        if (gpu.Type == GpuType.Software)
        {
            return $"Software rendering ({gpu.Name}): no GPU could start";
        }
        return fallback switch
        {
            GraphicsFallback.GpuMissing => $"On {gpu.Name}: the GPU asked for isn't here",
            GraphicsFallback.GpuFailed => $"On {gpu.Name}: the GPU asked for didn't start",
            GraphicsFallback.OtherBackend => $"On {gpu.Backend}: the backend asked for didn't start",
            _ => "",
        };
    }

    /// <summary>Each message as it's logged (the checks read them).</summary>
    internal event Action<string>? Logged;

    public void Log(string message)
    {
        Console.WriteLine($"Crucible.Editor: {message}");
        LogPanel?.Add(message);
        Logged?.Invoke(message);
        Main.StatusBar.Text = Project is null ? message : $"{Project.Name} — {message}";
    }

    /// <summary>A warning in the Log, marked and coloured as the core's are.</summary>
    public void LogWarning(string message)
    {
        Console.WriteLine($"Crucible.Editor: Warning: {message}");
        LogPanel?.Add($"Warning: {message}", "log-warning");
        Logged?.Invoke(message);
        Main.StatusBar.Text = Project is null ? message : $"{Project.Name} — {message}";
    }

    // The core's messages (ADR 0087), already printed to the terminal by
    // the core: in the Log, warnings and errors marked and coloured.
    private void EngineMessage(Crucible.Log.LogLevel level, string text)
    {
        switch (level)
        {
            case Crucible.Log.LogLevel.Warning:
                LogPanel?.Add($"Warning: {text}", "log-warning");
                break;
            case Crucible.Log.LogLevel.Error:
                LogPanel?.Add($"Error: {text}", "log-error");
                Main.StatusBar.Text = $"Error: {text}";
                break;
            default:
                LogPanel?.Add(text);
                break;
        }
    }

    /// <summary>The editor's Fonts folder: beside the --game path the launcher loaded it from; in tests, beside them.</summary>
    internal static string FontsFolder()
    {
        string game = Crucible.Api.GamePath();
        string folder = game.Length > 0 ? Path.GetDirectoryName(Path.GetFullPath(game))! : AppContext.BaseDirectory;
        return Path.Combine(folder, "Fonts");
    }

    // Noto Sans, beside the editor (Fonts/, OFL), imported in memory as the
    // asset pipeline would; and Lucide's icons (ISC, ADR 0124) the same way.
    private static FontHandle LoadFont(string file = "NotoSans-Regular.ttf")
    {
        byte[] font = File.ReadAllBytes(Path.Combine(FontsFolder(), file));
        string path = Path.Combine(Path.GetTempPath(), $"crucible-editor-{Guid.NewGuid():N}.crfont");
        try
        {
            using ImportedFileWriter writer = new(Tag.Of("FONT"), 1);
            writer.Add(Tag.Of("DATA"), 1, font).Write(path, Compression.None);
            return Fonts.Load(File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>The editor's theme: the engine's default and Editor.crstyle's tokens and styles (ADR 0129).</summary>
    internal Theme Theme => _theme;

    /// <summary>A color token of the editor's theme, for drawing; grey if the theme lacks it (the Log says why).</summary>
    internal static Vector4 ThemeColor(string token)
    {
        try
        {
            return Current?._theme.Color(token) ?? new Vector4(0.5f, 0.5f, 0.5f, 1);
        }
        catch (InvalidDataException)
        {
            return new Vector4(0.5f, 0.5f, 0.5f, 1);
        }
    }

    // Editor.crstyle changed (or failed to read at start): the new look, or
    // what's wrong with it in the Log, the look kept as it was.
    private void PollTheme()
    {
        if (_themeError is not null && LogPanel is not null)
        {
            LogError(_themeError);
            _themeError = null;
        }
        if (_editorTheme.Poll(out string? error))
        {
            if (error is not null)
            {
                LogError(error);
            }
            else
            {
                Log($"Read {EditorTheme.FileName} again");
            }
        }
    }
}
