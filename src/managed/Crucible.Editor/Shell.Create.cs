using System.Text;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Platform;
using Crucible.Render;
using Crucible.Render2D;
using Crucible.Scenes;
using Crucible.UI;

namespace Crucible.Editor;

// The entity menus (ADR 0136): the Hierarchy's and the viewport's right-click
// menus, and the Edit menu's Create, built in one place so they match. A
// row's menu works on its entity (selected as it opens); empty space's makes
// top-level entities. Entities go through the system clipboard as their
// scene text, so they paste between scenes and editors.
internal sealed partial class Shell
{
    // Marks the clipboard's text as entities (the line before their scene text).
    private const string ClipboardHeader = "crucible-entities/1";

    private MenuItem? _editCreate;

    private void RegisterEntityCommands()
    {
        Commands.Add(new Command("Edit.Cut", "Cut", () => Cut(Selection.Selected), HasSelection)
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.X),
        });
        Commands.Add(new Command("Edit.Copy", "Copy", () => Copy(Selection.Selected), HasSelection)
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.C),
        });
        Commands.Add(new Command("Edit.Paste", "Paste", () => Paste(asChild: false), CanPaste)
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.V),
        });
        Commands.Add(new Command("Edit.PasteAsChild", "Paste as Child", () => Paste(asChild: true), () => CanPaste() && HasSelection())
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl | KeyModifiers.Shift, Keycode.V),
        });
        Commands.Add(new Command("Hierarchy.MoveToTopLevel", "Move to Top Level", () => MoveToTopLevel(Selection.Selected),
            () => HasSelection() && !World.ParentOf(Selection.Selected).IsNull));
        Commands.Add(new Command("View.Frame", "Frame in Viewport", FrameInViewport));
        Commands.Add(new Command("Hierarchy.AddComponent", "Add Component…", () => AddComponentTo(Selection.Selected), HasSelection));
        Commands.Add(new Command("Hierarchy.ShowPrefab", "Show Prefab in Assets", () => ShowPrefabOf(Selection.Selected),
            () => HasSelection() && World.Has(Selection.Selected, Components.Of<PrefabInstance>())));
        Commands.Add(new Command("Hierarchy.ExpandAll", "Expand All", () => HierarchyPanel?.ExpandAll()));
        Commands.Add(new Command("Hierarchy.CollapseAll", "Collapse All", () => HierarchyPanel?.CollapseAll()));
    }

    private HierarchyPanel? HierarchyPanel => _open.GetValueOrDefault("Hierarchy") as HierarchyPanel;

    // -----------------------------------------------------------------------
    // Creating
    // -----------------------------------------------------------------------

    /// <summary>
    /// The Create menu (ADR 0136): Empty; 3D's camera, lights, and sky; 2D's
    /// sprite, pixel camera, and lights; then extensions' items by their
    /// paths ("2D/Tilemap" joins 2D). Under <paramref name="parent"/>, or at
    /// the top for none.
    /// </summary>
    internal Menu CreateMenu(Entity parent)
    {
        Menu create = new();
        create.Add("Empty", () => CreateEmpty(parent));
        Menu threeD = new();
        threeD.Add("Camera", () => Create(parent, "Camera", twoD: false, new Camera()));
        threeD.Add("Directional Light", () => Create(parent, "Directional Light", twoD: false, new DirectionalLight()));
        threeD.Add("Point Light", () => Create(parent, "Point Light", twoD: false, new PointLight()));
        threeD.Add("Spot Light", () => Create(parent, "Spot Light", twoD: false, new SpotLight()));
        threeD.Add("Sky", () => Create(parent, "Sky", twoD: false, new Sky()));
        create.Add(new MenuItem("3D") { Submenu = threeD });
        Menu twoD = new();
        twoD.Add("Sprite", () => Create(parent, "Sprite", twoD: true, new Sprite()));
        twoD.Add("Pixel Camera", () => Create(parent, "Pixel Camera", twoD: true, new PixelCamera()));
        Menu lights = new();
        lights.Add("Point Light", () => CreateLight2D(parent, Light2DKind.Point));
        lights.Add("Spot Light", () => CreateLight2D(parent, Light2DKind.Spot));
        lights.Add("Ambient Light", () => CreateLight2D(parent, Light2DKind.Ambient));
        twoD.Add(new MenuItem("Lights") { Submenu = lights });
        create.Add(new MenuItem("2D") { Submenu = twoD });
        AddCreateItems(create, parent);
        return create;
    }

    /// <summary>A new entity with a transform (3D or 2D), a name, and one component, under a parent (or at the top); selected.</summary>
    internal Entity Create<T>(Entity parent, string name, bool twoD, T component) where T : unmanaged
    {
        if (!_context.HasWorld)
        {
            return Entity.Null;
        }
        Entity entity = World.CreateEntity();
        if (twoD)
        {
            World.Set(entity, Transform2D.Identity);
        }
        else
        {
            World.Set(entity, LocalTransform.Identity);
        }
        World.Set(entity, new SceneEntityId { Value = SceneIds.NewId() });
        World.Set(entity, component);
        World.SetManaged(entity, new EntityName { Value = name });
        if (HasLive(parent))
        {
            World.SetParent(entity, parent);
        }
        RecordCreated($"Create {name}", entity);
        Selection.Selected = entity;
        return entity;
    }

    // The Edit menu's Create, made again as extensions add or take away theirs.
    private void RebuildEditCreate()
    {
        if (_editCreate is not null)
        {
            _editCreate.Submenu = CreateMenu(Entity.Null);
        }
    }

    // -----------------------------------------------------------------------
    // The menus
    // -----------------------------------------------------------------------

    /// <summary>
    /// An entity's menu (ADR 0136), as the Hierarchy and the viewport show
    /// it: Create (as its children), the clipboard and the entity's edits,
    /// then Add Component…, Move to Top Level, Frame in Viewport, Show Prefab
    /// in Assets, and its editors ("Open in …").
    /// </summary>
    internal ContextMenu EntityMenu(Entity entity)
    {
        Selection.Selected = entity;
        ContextMenu menu = new();
        menu.Add(new MenuItem("Create") { Submenu = CreateMenu(entity) });
        menu.AddSeparator();
        foreach (string id in (string[])["Edit.Cut", "Edit.Copy", "Edit.Paste", "Edit.PasteAsChild"])
        {
            menu.Add(Commands.Find(id)!);
        }
        menu.AddSeparator();
        foreach (string id in (string[])["Edit.Duplicate", "Edit.Rename", "Edit.Delete"])
        {
            menu.Add(Commands.Find(id)!);
        }
        menu.AddSeparator();
        menu.Add(Commands.Find("Hierarchy.AddComponent")!);
        if (!World.ParentOf(entity).IsNull)
        {
            menu.Add(Commands.Find("Hierarchy.MoveToTopLevel")!);
        }
        menu.Add(Commands.Find("View.Frame")!);
        if (World.Has(entity, Components.Of<PrefabInstance>()))
        {
            menu.Add(Commands.Find("Hierarchy.ShowPrefab")!);
        }
        // Its editors (ADR 0120): "Open in Map", and extensions'.
        (string Id, string Title)[] editors = [.. EditorsFor(entity)];
        if (editors.Length > 0)
        {
            menu.AddSeparator();
            foreach ((string id, string title) in editors)
            {
                menu.Add($"Open in {title}", () => OpenEntityIn(entity, id));
            }
        }
        return menu;
    }

    /// <summary>Empty space's menu (ADR 0136): Create (at the top level), Paste, and in the Hierarchy Expand All and Collapse All.</summary>
    internal ContextMenu EmptyMenu(bool inHierarchy)
    {
        Selection.Selected = Entity.Null;
        ContextMenu menu = new();
        menu.Add(new MenuItem("Create") { Submenu = CreateMenu(Entity.Null) });
        menu.Add(Commands.Find("Edit.Paste")!);
        if (inHierarchy)
        {
            menu.AddSeparator();
            menu.Add(Commands.Find("Hierarchy.ExpandAll")!);
            menu.Add(Commands.Find("Hierarchy.CollapseAll")!);
        }
        return menu;
    }

    // -----------------------------------------------------------------------
    // The clipboard
    // -----------------------------------------------------------------------

    /// <summary>An entity and what's under it on the clipboard, as scene text (prefab instances as instances).</summary>
    public void Copy(Entity entity)
    {
        if (!HasLive(entity))
        {
            return;
        }
        Clipboard.Text = ClipboardHeader + "\n" + Encoding.UTF8.GetString(SceneIds.Capture(World, entity, Prefabs));
        Status($"Copied {LabelOf(entity)}");
    }

    /// <summary>Copy, then Delete (past extensions, as Delete is).</summary>
    public void Cut(Entity entity)
    {
        if (!HasLive(entity) || RefuseInsideInstance(entity, "cut"))
        {
            return;
        }
        Copy(entity);
        DeleteWithChanges(entity);
    }

    /// <summary>Whether the clipboard holds entities.</summary>
    public bool CanPaste() => _context.HasWorld && Clipboard.Text.StartsWith(ClipboardHeader + "\n", StringComparison.Ordinal);

    /// <summary>
    /// The clipboard's entities, with new scene IDs: as a child of the
    /// selection (<paramref name="asChild"/>), else just after it, else
    /// last at the top. One undo step; extensions are told of them as of
    /// copies (ADR 0122). Selected after.
    /// </summary>
    public Entity Paste(bool asChild)
    {
        if (!CanPaste())
        {
            return Entity.Null;
        }
        byte[] subtree = Encoding.UTF8.GetBytes(Clipboard.Text[(ClipboardHeader.Length + 1)..]);
        Entity selected = HasLive(Selection.Selected) ? Selection.Selected : Entity.Null;
        if (!selected.IsNull && RefuseInsideInstance(asChild ? selected : World.ParentOf(selected), "paste into"))
        {
            return Entity.Null;
        }
        Entity parent = asChild ? selected : selected.IsNull ? Entity.Null : World.ParentOf(selected);
        int index = asChild || selected.IsNull ? -1 : SceneIds.SiblingIndex(World, selected) + 1;
        Entity made = Entity.Null;
        RunChange(new SceneChange([]), "Paste", _ => { }, () =>
        {
            try
            {
                made = SceneIds.Restore(World, subtree, SceneIds.IdOf(World, parent), index, Prefabs, newIds: true);
            }
            catch (Exception exception) when (exception is InvalidDataException or System.Text.Json.JsonException)
            {
                LogError($"Can't paste: {exception.Message}");
                return null;
            }
            RecordCreated("Paste", made);
            Selection.Selected = made;
            (Entity Original, Entity Copy)[] copies = [(made, made)];
            return scene => scene.RaiseDuplicated(copies);
        });
        return made;
    }

    // -----------------------------------------------------------------------
    // The rest of a row's menu
    // -----------------------------------------------------------------------

    /// <summary>Moves an entity to the top level, last, keeping where it is in the world.</summary>
    public void MoveToTopLevel(Entity entity)
    {
        if (HasLive(entity) && !World.ParentOf(entity).IsNull)
        {
            Reparent(entity, Entity.Null, -1);
        }
    }

    // The Viewport frames the selection, as F does in it.
    private void FrameInViewport()
    {
        if (Main.DockSpace.Panels.OfType<ViewportPanel>().FirstOrDefault() is { } viewport)
        {
            FrameSelection(viewport.View);
        }
    }

    // Add Component's picker for an entity (selected first, so the Inspector shows it).
    private void AddComponentTo(Entity entity)
    {
        if (!HasLive(entity))
        {
            return;
        }
        Selection.Selected = entity;
        OpenPanel("Inspector");
        if (_open.GetValueOrDefault("Inspector") is InspectorPanel inspector)
        {
            inspector.ShowAddMenu();
        }
    }

    // A prefab instance's prefab (or model) selected in the Assets panel, its folder shown.
    private void ShowPrefabOf(Entity entity)
    {
        if (!HasLive(entity) || !World.Has(entity, Components.Of<PrefabInstance>()) ||
            Database?.Find(World.Read<PrefabInstance>(entity).Prefab) is not { } prefab)
        {
            return;
        }
        OpenPanel("Assets");
        if (Main.DockSpace.Panels.OfType<AssetsPanel>().FirstOrDefault() is { } assets)
        {
            assets.ShowFolder(AssetPaths.FolderOf(prefab.Path), select: prefab.Path);
        }
    }
}
