using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Platform;
using Crucible.Scenes;
using Crucible.Serialization;
using Crucible.UI;

namespace Crucible.Editor;

// The scene being edited (ADR 0068): its file, its undo history, whether
// it's changed since saved (an asterisk in the title), and the edits the
// hierarchy and viewport make, each recorded as an undo step.
internal sealed partial class Shell
{
    private static readonly string _transformName = Components.NameOf(typeof(LocalTransform));
    private static readonly string _transform2DName = Components.NameOf(typeof(Transform2D));
    private static readonly string _nameName = Components.NameOf(typeof(EntityName));

    private bool _savingAs;      // the save dialog is open
    private Action? _afterSave;  // what a Save chosen in the unsaved-changes dialog goes on to
    private bool _quitConfirmed; // the unsaved-changes dialog said quit
    private Dialog? _confirm;

    /// <summary>The undo history of the document in front (ADR 0151).</summary>
    public UndoHistory History => Document.History;

    /// <summary>The scene's own asset ID, written into its file.</summary>
    public AssetId SceneId { get; private set; } = AssetId.New();

    /// <summary>Whether the open scene has unsaved changes.</summary>
    public bool IsDirty => SceneDocument.History.IsDirty;

    /// <summary>The open scene's entities changed: a scene opened or made new, or a step done, undone, or redone.</summary>
    public event Action? SceneChanged;

    internal bool HasWorld => _context.HasWorld;

    /// <summary>The world of the document in front (ADR 0151): the scene's, or a workspace's.</summary>
    internal World World => Document.World;

    private void RegisterSceneCommands()
    {
        Commands.Add(new Command("File.NewScene", "New Scene", () => ConfirmDiscard("making a new scene", NewScene))
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.N),
        });
        // The document in front (ADR 0151): the scene, or a prefab in its tab.
        Commands.Add(new Command("File.SaveScene", "Save Scene", () => SaveDocument())
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.S),
        });
        Commands.Add(new Command("File.SaveSceneAs", "Save Scene As…", SaveSceneAs)
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl | KeyModifiers.Shift, Keycode.S),
        });
        Commands.Add(new Command("Edit.Undo", "Undo", () => Undo(), () => History.CanUndo)
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.Z),
        });
        Commands.Add(new Command("Edit.Redo", "Redo", () => Redo(), () => History.CanRedo)
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.Y),
        });
        Commands.Add(new Command("Edit.Rename", "Rename", RenameSelected, HasSelection)
        {
            Shortcut = new Shortcut(KeyModifiers.None, Keycode.F2),
        });
        Commands.Add(new Command("Edit.Duplicate", "Duplicate", () => DuplicateWithChanges(Selection.All), HasSelection)
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.D),
        });
        // What a viewport's tool has selected of its own first (a chain's
        // point with Edit Points, ADR 0095, 0139).
        Commands.Add(new Command("Edit.Delete", "Delete", () =>
        {
            if (!ToolDeletes())
            {
                // Past extensions and the map files' question first (ADR 0122).
                DeleteWithChanges(Selection.All);
            }
        }, HasSelection)
        {
            Shortcut = new Shortcut(KeyModifiers.None, Keycode.Delete),
        });
        // The top-level entities: a click picks those, and what's under them goes with them (ADR 0149).
        // During a search of the Hierarchy, what it found: never the rest, which is out of sight.
        Commands.Add(new Command("Edit.SelectAll", "Select All", () => Selection.Set(HierarchyPanel is { IsSearching: true } hierarchy
            ? hierarchy.Matches.ToArray()
            : RootOrder.RootsOf(World)), () => _context.HasWorld)
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.A),
        });
        Commands.Add(new Command("Hierarchy.CreateEmpty", "Create Empty", () => CreateEmpty(Entity.Null))
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl | KeyModifiers.Shift, Keycode.N),
        });
    }

    private bool HasSelection() => _context.HasWorld && Selection.Selected.Value != 0 && World.IsAlive(Selection.Selected);

    /// <summary>
    /// The live ones of these, each once, without any inside another of them
    /// (it goes with that one), in the Hierarchy's order (ADR 0149): what
    /// commands on several act on.
    /// </summary>
    internal Entity[] TopmostOf(IEnumerable<Entity> entities)
    {
        if (!_context.HasWorld)
        {
            return [];
        }
        World world = World;
        HashSet<ulong> all = [.. entities.Where(world.IsAlive).Select(entity => entity.Value)];
        List<Entity> topmost = [];
        foreach (ulong value in all)
        {
            Entity entity = new() { Value = value };
            bool inside = false;
            for (Entity parent = world.ParentOf(entity); !parent.IsNull && !inside; parent = world.ParentOf(parent))
            {
                inside = all.Contains(parent.Value);
            }
            if (!inside)
            {
                topmost.Add(entity);
            }
        }
        return [.. topmost.OrderBy(entity => HierarchyPath(world, entity), HierarchyOrder.Instance)];
    }

    // Where an entity is in the Hierarchy: its index among its siblings, from the top down.
    private static int[] HierarchyPath(World world, Entity entity)
    {
        List<int> path = [];
        for (Entity at = entity; !at.IsNull; at = world.ParentOf(at))
        {
            path.Add(SceneIds.SiblingIndex(world, at));
        }
        path.Reverse();
        return [.. path];
    }

    private sealed class HierarchyOrder : IComparer<int[]>
    {
        public static readonly HierarchyOrder Instance = new();

        public int Compare(int[]? x, int[]? y)
        {
            x ??= [];
            y ??= [];
            for (int i = 0; i < Math.Min(x.Length, y.Length); ++i)
            {
                if (x[i] != y[i])
                {
                    return x[i].CompareTo(y[i]);
                }
            }
            return x.Length.CompareTo(y.Length);
        }
    }

    // -----------------------------------------------------------------------
    // The document
    // -----------------------------------------------------------------------

    /// <summary>Clears the scene for a new one, with no file yet.</summary>
    public void NewScene()
    {
        if (!_context.HasWorld)
        {
            return;
        }
        ActivateSceneDocument();
        Selection.Selected = Entity.Null;
        ClearScene(SceneWorld);
        ScenePath = null;
        SceneId = AssetId.New();
        SceneReplaced();
        Log("New scene");
    }

    /// <summary>
    /// An empty scene in a folder of the Assets folder, "New Scene.crscene"
    /// (numbered if taken), written as one undo step, "Create Scene". Its
    /// path; null if it can't be made.
    /// </summary>
    internal string? CreateScene(string folder)
    {
        if (Project is not { } project)
        {
            return null;
        }
        string path = FreePath(project, folder, "New Scene" + Scene.Extension);
        using World empty = new();
        return WriteExtensionFile(path, Scene.Save(empty, AssetId.New()), "Create Scene") ? path : null;
    }

    // A scene opened or made new: nothing to undo, nothing unsaved.
    private void SceneReplaced()
    {
        SceneDocument.History.Clear();
        SceneChanged?.Invoke();
        UpdateTitle();
    }

    private void SceneEdited()
    {
        SceneChanged?.Invoke();
        UpdateTitle();
    }

    /// <summary>The scene's file name, or Untitled.</summary>
    public string SceneName => ScenePath is { } path ? Path.GetFileName(path) : "Untitled";

    private void UpdateTitle()
    {
        string scene = SceneName + (IsDirty ? "*" : "") + (IsPlaying ? " — Playing" : "") +
                       (IsPaused ? " (paused)" : "");
        Main.TitleBar.Title = Project is { } project
            ? $"{scene} — {project.Name} — {EngineInfo.Name}"
            : $"{scene} — {EngineInfo.Name}";
        // The title bar doesn't show it (ADR 0133): the system's title does
        // (the taskbar, the window switcher), the Hierarchy's tab names the
        // scene, and the status bar the project.
        Crucible.Platform.Api.SetWindowTitle(Main.Window, Main.TitleBar.Title);
        // The Hierarchy's tab names the document in front (ADR 0151), and its own tab marks it unsaved.
        if (_open.GetValueOrDefault("Hierarchy") is HierarchyPanel hierarchy)
        {
            if (IsSceneDocument)
            {
                hierarchy.ShowScene(SceneName, IsDirty, ScenePath);
            }
            else
            {
                hierarchy.ShowScene(Document.Title, Document.IsDirty, null);
            }
        }
        if (!IsSceneDocument && FindDocumentTab(Document) is { } tab)
        {
            ShowDocumentTitle(tab, Document);
        }
        Main.StatusBar.Project = Project?.Name ?? "";
    }

    /// <summary>Saves to the scene's file, or asks for one (Save As) if it has none. False when it couldn't save now.</summary>
    public bool SaveScene()
    {
        if (ScenePath is null)
        {
            SaveSceneAs();
            return false;
        }
        return WriteScene(ScenePath);
    }

    /// <summary>Asks where to save (the platform's save dialog), then saves there.</summary>
    public void SaveSceneAs()
    {
        string location = ScenePath ?? (Project is { } project
            ? Path.Combine(project.AssetsFolder, "Scenes", "Untitled" + Scene.Extension)
            : "Untitled" + Scene.Extension);
        _savingAs = true;
        Platform.Api.ShowSaveFileDialog(Main.Window, "Crucible scenes", "crscene", location);
    }

    private void SaveDialogAnswered(string? path)
    {
        _savingAs = false;
        if (path is null)
        {
            _afterSave = null; // canceled: whatever was waiting on the save doesn't happen
            return;
        }
        if (!path.EndsWith(Scene.Extension, StringComparison.OrdinalIgnoreCase))
        {
            path += Scene.Extension;
        }
        WriteScene(path);
    }

    /// <summary>Writes the scene to a file and makes it the scene's file; then does what was waiting on a save.</summary>
    public bool WriteScene(string path)
    {
        if (!_context.HasWorld || !CanChangeFile(path))
        {
            return false;
        }
        Action? after = _afterSave;
        _afterSave = null;
        try
        {
            byte[] bytes = Scene.Save(SceneWorld, SceneId, Prefabs);
            string? folder = Path.GetDirectoryName(Path.GetFullPath(path));
            if (folder is not null)
            {
                Directory.CreateDirectory(folder);
            }
            Files.WriteAtomically(path, bytes);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log($"Can't save {path}: {exception.Message}");
            return false;
        }
        ScenePath = Path.GetFullPath(path);
        SceneDocument.History.MarkSaved();
        DiscardRecovery();
        Log($"Saved {SceneName}");
        after?.Invoke();
        return true;
    }

    /// <summary>
    /// Does <paramref name="then"/> once unsaved changes are dealt with: at
    /// once if there are none, else after a dialog's Save (and the save),
    /// or Don't Save; Cancel does nothing.
    /// </summary>
    public void ConfirmDiscard(string doing, Action then)
    {
        if (!IsDirty)
        {
            then();
            return;
        }
        if (_confirm?.IsOpen == true)
        {
            return;
        }
        _confirm = new Dialog($"Save changes to {SceneName} before {doing}?", "Save", "Don't Save", "Cancel");
        _confirm.Chosen += (_, choice) =>
        {
            _confirm = null;
            if (choice == 0)
            {
                _afterSave = then;
                SaveScene();
            }
            else if (choice == 1)
            {
                DiscardRecovery(); // let go: nothing to recover
                then();
            }
        };
        _confirm.Open(Main.Root);
    }

    /// <summary>The unsaved-changes dialog while it's open, for the checks.</summary>
    internal Dialog? ConfirmDialog => _confirm?.IsOpen == true ? _confirm : null;

    /// <summary>Quits, after asking about unsaved changes.</summary>
    public void RequestQuit() => ConfirmDocuments(() => ConfirmDiscard("quitting", () =>
    {
        _quitConfirmed = true;
        _context.QuitRequested = true;
    }));

    // The OS or the main window's close asked to quit (the engine has set
    // QuitRequested): with unsaved changes, ask first.
    private void KeepUnsaved()
    {
        if ((IsDirty || Workspaces.Any(workspace => UnsavedOf(workspace) is not null)) && !_quitConfirmed)
        {
            _context.QuitRequested = false;
            RequestQuit();
        }
    }

    // -----------------------------------------------------------------------
    // Edits, each an undo step
    // -----------------------------------------------------------------------

    public bool Undo()
    {
        string? title = History.NextUndo?.Title;
        if (!_context.HasWorld || !History.Undo(World))
        {
            return false;
        }
        Status($"Undid {title}");
        return true;
    }

    public bool Redo()
    {
        string? title = History.NextRedo?.Title;
        if (!_context.HasWorld || !History.Redo(World))
        {
            return false;
        }
        Status($"Redid {title}");
        return true;
    }

    // A saved component changed (it's been set already); recorded against
    // its JSON before.
    private void RecordComponent(Entity entity, string component, JsonNode? before, string title)
    {
        ulong id = SceneIds.IdOf(World, entity);
        if (id == 0)
        {
            return; // not the scene's
        }
        JsonNode? after = SceneIds.Read(World, entity, component);
        if (!JsonNode.DeepEquals(before, after))
        {
            History.Push(new ComponentEdit(title, id, component, before, after));
        }
    }

    // Edits to the shape of a prefab instance below its root aren't saved
    // (ADR 0045's overrides change components and add children only).
    private bool RefuseInsideInstance(Entity entity, string doing)
    {
        if (!SceneIds.IsInsideInstance(World, entity))
        {
            return false;
        }
        Status($"Can't {doing} part of a prefab instance");
        return true;
    }

    /// <summary>Sets a saved component from JSON (null removes it), recorded as one step.</summary>
    public void SetComponent(Entity entity, string component, JsonNode? value, string title)
    {
        if (!HasLive(entity))
        {
            return;
        }
        JsonNode? before = SceneIds.Read(World, entity, component);
        SceneIds.Write(World, entity, component, value?.DeepClone());
        RecordComponent(entity, component, before, title);
    }

    /// <summary>Adds a saved component with its type's defaults (a transform: identity).</summary>
    public void AddComponent(Entity entity, string component)
    {
        if (!HasLive(entity) || SavedComponents.Find(component) is not { } saved || World.Has(entity, saved.Id))
        {
            return;
        }
        JsonNode? before = SceneIds.Read(World, entity, component);
        History.BeginGroup("Add Component");
        if (saved.Type == typeof(LocalTransform))
        {
            World.Set(entity, LocalTransform.Identity);
        }
        else
        {
            SceneIds.Write(World, entity, component, new JsonObject());
        }
        RecordComponent(entity, component, before, "Add Component");
        // And what it requires (ADR 0157), in the same step.
        AddRequiredOf(saved.Type, entity);
        History.EndGroup();
    }

    public void RemoveComponent(Entity entity, string component) => SetComponent(entity, component, null, "Remove Component");

    /// <summary>Names an entity (F2); an empty name removes its name.</summary>
    public void Rename(Entity entity, string name)
    {
        if (!HasLive(entity))
        {
            return;
        }
        JsonNode? before = SceneIds.Read(World, entity, _nameName);
        name = name.Trim();
        History.BeginGroup("Rename");
        if (name.Length > 0)
        {
            World.SetManaged(entity, new EntityName { Value = name });
        }
        else
        {
            World.Remove(entity, Components.Of<EntityName>());
        }
        RecordComponent(entity, _nameName, before, "Rename");
        History.EndGroup();
    }

    /// <summary>A new entity with only a transform and a name, under a parent (or at the top).</summary>
    public Entity CreateEmpty(Entity parent)
    {
        if (!_context.HasWorld)
        {
            return Entity.Null;
        }
        Entity entity = World.CreateEntity();
        World.Set(entity, LocalTransform.Identity);
        World.Set(entity, new SceneEntityId { Value = SceneIds.NewId() });
        World.SetManaged(entity, new EntityName { Value = "Empty" });
        if (HasLive(parent))
        {
            World.SetParent(entity, parent);
        }
        RecordCreated("Create Empty", entity);
        Selection.Selected = entity;
        return entity;
    }

    /// <summary>A copy of an entity and what's under it, with new scene IDs, just after it.</summary>
    public Entity Duplicate(Entity entity)
    {
        if (!HasLive(entity) || RefuseInsideInstance(entity, "duplicate"))
        {
            return Entity.Null;
        }
        Entity parent = World.ParentOf(entity);
        int index = SceneIds.SiblingIndex(World, entity);
        byte[] subtree = SceneIds.Capture(World, entity, Prefabs);
        Entity copy = SceneIds.Restore(World, subtree, SceneIds.IdOf(World, parent), index < 0 ? -1 : index + 1, Prefabs,
            newIds: true);
        RecordCreated("Duplicate", copy);
        Selection.Selected = copy;
        return copy;
    }

    private void RecordCreated(string title, Entity entity)
    {
        Entity parent = World.ParentOf(entity);
        if (parent.IsNull && !World.Has(entity, Components.Of<RootOrder>()))
        {
            RootOrder.Insert(World, entity, -1); // a new top-level entity goes last (ADR 0130)
        }
        History.Push(new SubtreeEdit(title, SceneIds.IdOf(World, entity), SceneIds.Capture(World, entity, Prefabs),
            SceneIds.IdOf(World, parent), SceneIds.SiblingIndex(World, entity), created: true, Prefabs));
    }

    /// <summary>Destroys an entity and what's under it.</summary>
    public void Delete(Entity entity)
    {
        if (!HasLive(entity))
        {
            return;
        }
        if (SceneIds.IsInsideInstance(World, entity) && !IsSceneDocument)
        {
            // In a prefab's tab (ADR 0151), a nested prefab changes in its own.
            Entity outer = PrefabValues.OutermostOf(World, entity);
            string name = PrefabName(World.Read<PrefabInstance>(outer).Prefab);
            Status(IsPrefabFileInstance(outer) ? $"Open {name} to change what's in it" : $"{name} is a model: what's in it can't be changed here");
            return;
        }
        if (SceneIds.IsInsideInstance(World, entity))
        {
            // Part of an instance: it saves the prefab's entities as removed
            // (ADR 0150), and the scene as saved before and after is the step.
            byte[] before = Scene.Save(World, SceneId, Prefabs);
            Selection.Remove(entity);
            World.Destroy(entity);
            History.Push(new PrefabEdit(this, "Delete", [], before, Scene.Save(World, SceneId, Prefabs)));
            return;
        }
        SubtreeEdit step = new("Delete", SceneIds.IdOf(World, entity), SceneIds.Capture(World, entity, Prefabs),
            SceneIds.IdOf(World, World.ParentOf(entity)), SceneIds.SiblingIndex(World, entity), created: false, Prefabs);
        Selection.Remove(entity); // and anything under it selected, pruned each frame
        World.Destroy(entity);
        History.Push(step);
    }

    /// <summary>
    /// Moves an entity under <paramref name="parent"/> (or to the top for
    /// none), at <paramref name="index"/> among its other children, or
    /// among the top-level entities (-1: last; ADR 0130), keeping where it
    /// is in the world.
    /// </summary>
    public bool Reparent(Entity entity, Entity parent, int index)
    {
        if (!HasLive(entity) || RefuseInsideInstance(entity, "move"))
        {
            return false;
        }
        World world = World;
        for (Entity at = parent; !at.IsNull; at = world.ParentOf(at))
        {
            if (at.Value == entity.Value)
            {
                return false; // into itself
            }
        }
        Entity oldParent = world.ParentOf(entity);
        // Its place in the world kept, for an entity with a 3D transform; one
        // without (a 2D entity, ADR 0093; one an extension just made, ADR
        // 0122) keeps what it has.
        bool placed = world.Has(entity, Components.Of<LocalTransform>());
        (ulong, int, LocalTransform) before = (SceneIds.IdOf(world, oldParent), SceneIds.SiblingIndex(world, entity),
            placed ? world.Read<LocalTransform>(entity) : default);
        LocalTransform local = placed ? ParentEdit.Keeping(world, entity, parent) : default;
        world.SetParent(entity, parent, parent.IsNull || index < 0 ? uint.MaxValue : (uint)index);
        if (parent.IsNull)
        {
            RootOrder.Insert(world, entity, index);
        }
        if (placed)
        {
            world.Set(entity, local);
        }
        (ulong, int, LocalTransform) after = (SceneIds.IdOf(world, parent), SceneIds.SiblingIndex(world, entity), local);
        if (before.Item1 == after.Item1 && before.Item2 == after.Item2)
        {
            if (placed)
            {
                world.Set(entity, before.Item3);
            }
            return false;
        }
        History.Push(new ParentEdit("Move in Hierarchy", SceneIds.IdOf(world, entity), before, after));
        return true;
    }

    /// <summary>
    /// What the hierarchy calls an entity: its name; else an instance's
    /// prefab's file name; else its main component's type ("Camera"); else
    /// "Entity".
    /// </summary>
    public string LabelOf(Entity entity)
    {
        World world = World;
        if (!world.IsAlive(entity))
        {
            return "";
        }
        if (world.Has(entity, Components.Of<EntityName>()) && world.GetManaged<EntityName>(entity).Value is { Length: > 0 } name)
        {
            return name;
        }
        if (world.Has(entity, Components.Of<PrefabInstance>()))
        {
            AssetId prefab = world.Read<PrefabInstance>(entity).Prefab;
            return Database?.Find(prefab) is { } asset ? Path.GetFileNameWithoutExtension(asset.Path) : "Prefab";
        }
        foreach (string component in _mainComponents)
        {
            if (SavedComponents.Find(component) is { } saved && world.Has(entity, saved.Id))
            {
                return saved.Type.Name;
            }
        }
        return "Entity";
    }

    /// <summary>
    /// The icon a Hierarchy row shows (ADR 0131): its main component's (as
    /// for its label), else that of another of its components that names one
    /// (by name), else a prefab instance's "package" (an instance whose root
    /// has nothing telling of its own), else a dot.
    /// </summary>
    public string IconOf(Entity entity)
    {
        World world = World;
        if (!world.IsAlive(entity))
        {
            return "";
        }
        foreach (string component in _mainComponents)
        {
            if (SavedComponents.Find(component) is { } saved && world.Has(entity, saved.Id) &&
                EditorIcons.OfComponent(saved.Type) is { Length: > 0 } icon)
            {
                return icon;
            }
        }
        string? other = SavedComponents.All()
            .Where(saved => !_plainComponents.Contains(saved.Type) && world.Has(entity, saved.Id))
            .OrderBy(saved => saved.Type.Name, StringComparer.Ordinal)
            .Select(saved => EditorIcons.OfComponent(saved.Type))
            .FirstOrDefault(icon => icon.Length > 0);
        return other ?? (world.Has(entity, Components.Of<PrefabInstance>()) ? PrefabIcon : "dot");
    }

    /// <summary>A prefab instance's icon, and the mark beside an instance whose icon is its component's.</summary>
    public const string PrefabIcon = "package";

    // What every entity has, saying nothing about what it is.
    private static readonly HashSet<Type> _plainComponents =
        [typeof(LocalTransform), typeof(Transform2D), typeof(EntityName)];

    internal static bool IsPlainComponent(Type type) => _plainComponents.Contains(type);

    // Which of an entity's components says what it is, most telling first.
    private static readonly string[] _mainComponents =
    [
        Components.NameOf(typeof(Crucible.Render.Camera)),
        Components.NameOf(typeof(Crucible.Render.DirectionalLight)),
        Components.NameOf(typeof(Crucible.Render.PointLight)),
        Components.NameOf(typeof(Crucible.Render.SpotLight)),
        Components.NameOf(typeof(Crucible.Render.Sky)),
        Components.NameOf(typeof(Crucible.Render.Wind)),
        Components.NameOf(typeof(Crucible.Render.AmbientLight)),
        Components.NameOf(typeof(Crucible.Render.PostProcess)),
        Components.NameOf(typeof(Crucible.Render2D.PointLight2D)),
        Components.NameOf(typeof(Crucible.Render2D.SpotLight2D)),
        Components.NameOf(typeof(Crucible.Render2D.AmbientLight2D)),
        Components.NameOf(typeof(MeshInstance)),
    ];

    private void RenameSelected()
    {
        if (_open.GetValueOrDefault("Hierarchy") is HierarchyPanel hierarchy && HasSelection())
        {
            hierarchy.BeginRename(Selection.Selected);
        }
    }

    private bool HasLive(Entity entity) =>
        _context.HasWorld && entity.Value != 0 && World.IsAlive(entity) && SceneIds.IdOf(World, entity) != 0;

    // As HasLive, in the open scene whichever document is in front (workspaces' entities are the scene's).
    private bool HasLiveInScene(Entity entity) =>
        _context.HasWorld && entity.Value != 0 && SceneWorld.IsAlive(entity) && SceneIds.IdOf(SceneWorld, entity) != 0;
}
