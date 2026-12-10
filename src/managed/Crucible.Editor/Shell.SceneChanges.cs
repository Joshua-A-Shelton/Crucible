using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Scenes;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// Scene edits for extensions (ADR 0122): entities made, destroyed, moved,
/// and named as undo steps; items in the Hierarchy's Create menu; and the
/// editor's own Duplicate, rename, and Delete run past extensions first
/// (who may cancel, hold for a question, or add work after) and told
/// after, in the same undo step.
/// </summary>
internal sealed partial class Shell
{
    private readonly List<(string Path, Action<Entity> Create, EditorContext Owner)> _createItems = [];
    private readonly List<(string Path, Action<string, AssetEntry?> Create, EditorContext Owner)> _assetCreateItems = [];
    private readonly List<(string Kind, Func<World, AssetEntry, AssetPreview?> Fill, EditorContext Owner)> _assetPreviews = [];
    private readonly List<(Func<Entity, bool> Has, Action<Entity, ToolView, ToolCanvas> Draw, EditorContext Owner)> _gizmos = [];
    private readonly List<(Action<World> Draw, EditorContext Owner)> _overlays = [];
    private readonly List<AssetMenuItem> _assetMenuItems = [];

    private sealed record AssetMenuItem(string Path, Func<AssetEntry, bool> Shows, Action<AssetEntry> Run,
        Func<AssetEntry, bool>? IsChecked, EditorContext Owner);

    // -----------------------------------------------------------------------
    // Extensions' own edits: no questions, no events
    // -----------------------------------------------------------------------

    internal Entity CreateForExtension(string name, Entity parent)
    {
        if (!_context.HasWorld)
        {
            return Entity.Null;
        }
        Entity entity = World.CreateEntity();
        World.Set(entity, new SceneEntityId { Value = SceneIds.NewId() });
        if (name.Trim().Length > 0)
        {
            World.SetManaged(entity, new EntityName { Value = name.Trim() });
        }
        if (HasLive(parent))
        {
            World.SetParent(entity, parent);
        }
        RecordCreated(name.Trim().Length > 0 ? $"Create {name.Trim()}" : "Create Entity", entity);
        return entity;
    }

    internal bool DestroyForExtension(Entity entity)
    {
        if (!HasLive(entity) || SceneIds.IsInsideInstance(World, entity))
        {
            return false;
        }
        Delete(entity);
        return true;
    }

    internal bool RenameForExtension(Entity entity, string name)
    {
        if (!HasLive(entity))
        {
            return false;
        }
        Rename(entity, name);
        return true;
    }

    internal void AddCreateItem(string path, Action<Entity> create, EditorContext owner)
    {
        (string, Action<Entity>, EditorContext) item = (path, create, owner);
        _createItems.Add(item);
        RebuildEditCreate();
        owner.OnStop(() =>
        {
            _createItems.Remove(item);
            RebuildEditCreate();
        });
    }

    /// <summary>Runs an extension's Hierarchy Create item by its path (the checks); false if there's none.</summary>
    internal bool RunCreateItem(string path, Entity parent)
    {
        foreach ((string at, Action<Entity> create, EditorContext owner) in _createItems.ToArray())
        {
            if (at == path)
            {
                Guard(owner, path, () => create(HasLive(parent) ? parent : Entity.Null));
                return true;
            }
        }
        return false;
    }

    /// <summary>Runs an extension's Assets Create item by its path (the checks); false if there's none.</summary>
    internal bool RunAssetCreateItem(string path, string folder, AssetEntry? asset)
    {
        foreach ((string at, Action<string, AssetEntry?> create, EditorContext owner) in _assetCreateItems.ToArray())
        {
            if (at == path)
            {
                Guard(owner, path, () => create(folder, asset));
                return true;
            }
        }
        return false;
    }

    internal void AddGizmo(Func<Entity, bool> has, Action<Entity, ToolView, ToolCanvas> draw, EditorContext owner)
    {
        (Func<Entity, bool>, Action<Entity, ToolView, ToolCanvas>, EditorContext) gizmo = (has, draw, owner);
        _gizmos.Add(gizmo);
        owner.OnStop(() => _gizmos.Remove(gizmo));
    }

    internal void AddOverlay(Action<World> draw, EditorContext owner)
    {
        (Action<World>, EditorContext) overlay = (draw, owner);
        _overlays.Add(overlay);
        owner.OnStop(() => _overlays.Remove(overlay));
    }

    /// <summary>
    /// Extensions' overlays (ADR 0156): each frame, before the views render,
    /// as View > Colliders' outlines are drawn.
    /// </summary>
    internal void DrawOverlays(World world)
    {
        foreach ((Action<World> draw, EditorContext owner) in _overlays.ToArray())
        {
            Guard(owner, "Scene.AddOverlay", () => draw(world));
        }
    }

    /// <summary>The selected entity's gizmos (ADR 0139), over a view showing the scene.</summary>
    internal void DrawGizmos(SceneView view, ToolView tool, ToolCanvas canvas)
    {
        Entity selected = Selection.Selected;
        if (!ShowsDocument(view) || _gizmos.Count == 0 || !HasLive(selected))
        {
            return;
        }
        foreach ((Func<Entity, bool> has, Action<Entity, ToolView, ToolCanvas> draw, EditorContext owner) in _gizmos.ToArray())
        {
            if (has(selected))
            {
                Guard(owner, "Scene.AddGizmo", () => draw(selected, tool, canvas));
            }
        }
    }

    internal void AddAssetPreview(string kind, Func<World, AssetEntry, AssetPreview?> fill, EditorContext owner)
    {
        (string, Func<World, AssetEntry, AssetPreview?>, EditorContext) item = (kind, fill, owner);
        _assetPreviews.Add(item);
        owner.OnStop(() => _assetPreviews.Remove(item));
    }

    /// <summary>Whether an extension shows assets of a kind (its importer's name, ADR 0138) in the preview and thumbnails.</summary>
    internal bool HasAssetPreview(string kind) => _assetPreviews.Any(preview => preview.Kind == kind);

    /// <summary>What an extension placed in a preview's world to show an asset (ADR 0138); null if none shows it.</summary>
    internal AssetPreview? PreviewAsset(World world, AssetEntry asset)
    {
        foreach ((string kind, Func<World, AssetEntry, AssetPreview?> fill, EditorContext owner) in _assetPreviews)
        {
            if (kind == asset.Importer || asset.Path.EndsWith(kind, StringComparison.OrdinalIgnoreCase))
            {
                AssetPreview? shown = null;
                Guard(owner, "Assets.AddPreview", () => shown = fill(world, asset));
                return shown;
            }
        }
        return null;
    }

    internal void AddAssetCreateItem(string path, Action<string, AssetEntry?> create, EditorContext owner)
    {
        (string, Action<string, AssetEntry?>, EditorContext) item = (path, create, owner);
        _assetCreateItems.Add(item);
        owner.OnStop(() => _assetCreateItems.Remove(item));
    }

    internal void AddAssetMenuItem(string path, Func<AssetEntry, bool> shows, Action<AssetEntry> run,
        Func<AssetEntry, bool>? isChecked, EditorContext owner)
    {
        AssetMenuItem item = new(path, shows, run, isChecked, owner);
        _assetMenuItems.Add(item);
        owner.OnStop(() => _assetMenuItems.Remove(item));
    }

    /// <summary>Extensions' items in an asset's right-click menu (ADR 0156), those showing for it.</summary>
    internal void AddAssetMenuItems(Menu menu, AssetEntry asset)
    {
        foreach (AssetMenuItem item in _assetMenuItems.ToArray())
        {
            bool shows = false, isChecked = false;
            Guard(item.Owner, item.Path, () =>
            {
                shows = item.Shows(asset);
                isChecked = shows && item.IsChecked?.Invoke(asset) == true;
            });
            if (shows && AddPathItem(menu, item.Path, () => Guard(item.Owner, item.Path, () => item.Run(asset))) is { } added)
            {
                added.IsChecked = isChecked;
            }
        }
    }

    /// <summary>
    /// Extensions' items in the Hierarchy's Create menu (a context menu or a
    /// submenu of it), by path, given the entity clicked.
    /// </summary>
    internal void AddCreateItems(Menu menu, Entity parent)
    {
        foreach ((string path, Action<Entity> create, EditorContext owner) in _createItems)
        {
            AddPathItem(menu, path, () => Guard(owner, path, () => create(HasLive(parent) ? parent : Entity.Null)));
        }
    }

    /// <summary>Extensions' items in the Assets panel's Create menu (ADR 0123), given the folder and the asset clicked.</summary>
    internal void AddAssetCreateItems(Menu menu, string folder, AssetEntry? asset)
    {
        foreach ((string path, Action<string, AssetEntry?> create, EditorContext owner) in _assetCreateItems)
        {
            AddPathItem(menu, path, () => Guard(owner, path, () => create(folder, asset)));
        }
    }

    // An item at a path ("2D/Tilemap"), joining submenus already there.
    private static MenuItem? AddPathItem(Menu menu, string path, Action run)
    {
        string[] parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return null;
        }
        Menu at = menu;
        foreach (string part in parts[..^1])
        {
            if (at.Items.OfType<MenuItem>().FirstOrDefault(item => item.Submenu is not null && item.Title == part) is { } existing)
            {
                at = existing.Submenu!;
                continue;
            }
            Menu submenu = new();
            at.Add(new MenuItem(part) { Submenu = submenu });
            at = submenu;
        }
        return at.Add(parts[^1], run);
    }

    // -----------------------------------------------------------------------
    // The editor's own changes, past extensions first
    // -----------------------------------------------------------------------

    // The extensions running now, each once.
    private IEnumerable<EditorContext> ExtensionContexts => _extensions.Select(extension => extension.Context).Distinct();

    // Asks the extensions (and the editor's own, first), then, once nothing
    // holds it and nothing cancelled it, makes the change in one undo step:
    // the change, the work added after it, and the after events.
    private void RunChange(SceneChange change, string title, Action<EditorScene> before, Func<Action<EditorScene>?> make)
    {
        foreach (EditorContext context in ExtensionContexts.ToArray())
        {
            Guard(context, $"{title} (before)", () => before(context.Scene));
        }
        change.WhenReady(() =>
        {
            History.BeginGroup(title);
            try
            {
                if (make() is not { } after)
                {
                    return;
                }
                foreach (Action then in change.ThenActions)
                {
                    try
                    {
                        then();
                    }
                    catch (Exception exception)
                    {
                        LogError($"{title}: work added to it failed: {Message(exception)}");
                    }
                }
                foreach (EditorContext context in ExtensionContexts.ToArray())
                {
                    Guard(context, $"{title} (after)", () => after(context.Scene));
                }
            }
            finally
            {
                History.EndGroup();
            }
        });
    }

    /// <summary>Delete (the command, the Hierarchy): past extensions and the editor's own map question first.</summary>
    internal void DeleteWithChanges(Entity entity) => DeleteWithChanges([entity]);

    /// <summary>Delete on several (ADR 0149), as one change and one undo step; what's under another goes with it.</summary>
    internal void DeleteWithChanges(IEnumerable<Entity> entities)
    {
        Entity[] roots = [.. TopmostOf(entities)]; // inside an instance too: removed from it (ADR 0150)
        if (roots.Length == 0)
        {
            return;
        }
        SceneChange change = new(roots);
        RunChange(change, roots.Length > 1 ? $"Delete {roots.Length}" : "Delete", scene => scene.RaiseDeleting(change), () =>
        {
            Entity[] live = [.. roots.Where(HasLive)];
            if (live.Length == 0)
            {
                return null;
            }
            ulong[] ids = [.. live.SelectMany(SubtreeOf).Select(under => SceneIds.IdOf(World, under))];
            foreach (Entity entity in live)
            {
                Delete(entity);
            }
            return scene => scene.RaiseDeleted(ids);
        });
    }

    /// <summary>Duplicate (the command): past extensions first; they're told each copy after.</summary>
    internal Entity DuplicateWithChanges(Entity entity) => DuplicateWithChanges([entity]) is [var copy, ..] ? copy : Entity.Null;

    /// <summary>Duplicate on several (ADR 0149): each just after its original, as one undo step; the copies selected after.</summary>
    internal Entity[] DuplicateWithChanges(IEnumerable<Entity> entities)
    {
        Entity[] roots = [.. TopmostOf(entities).Where(entity => !RefuseInsideInstance(entity, "duplicate"))];
        if (roots.Length == 0)
        {
            return [];
        }
        SceneChange change = new(roots);
        List<(Entity Original, Entity Copy)> copies = [];
        RunChange(change, roots.Length > 1 ? $"Duplicate {roots.Length}" : "Duplicate", scene => scene.RaiseDuplicating(change), () =>
        {
            foreach (Entity entity in roots.Where(HasLive))
            {
                if (Duplicate(entity) is { IsNull: false } copy)
                {
                    copies.Add((entity, copy));
                }
            }
            if (copies.Count == 0)
            {
                return null;
            }
            Selection.Set(copies.Select(pair => pair.Copy));
            (Entity Original, Entity Copy)[] made = [.. copies];
            return scene => scene.RaiseDuplicated(made);
        });
        return [.. copies.Select(pair => pair.Copy)];
    }

    /// <summary>A rename (the Hierarchy, F2): past extensions first; they're told the names after.</summary>
    internal void RenameWithChanges(Entity entity, string name)
    {
        if (!HasLive(entity))
        {
            return;
        }
        string before = World.Has(entity, Components.Of<EntityName>()) ? World.GetManaged<EntityName>(entity).Value : "";
        string after = name.Trim();
        if (before == after)
        {
            return;
        }
        SceneChange change = new([entity], after);
        RunChange(change, "Rename", scene => scene.RaiseRenaming(change), () =>
        {
            if (!HasLive(entity))
            {
                return null;
            }
            Rename(entity, after);
            return scene => scene.RaiseRenamed(entity, before, after);
        });
    }
}
