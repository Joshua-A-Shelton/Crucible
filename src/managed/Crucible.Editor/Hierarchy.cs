using System.Numerics;
using Crucible.Ecs;
using Crucible.Scenes;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// The scene's entities as a tree (ADR 0068): top-level entities and
/// children each in their order (ADR 0130), as they're saved. Selecting a row selects the entity
/// and the other way around; F2 renames it; dragging
/// a row onto another reparents or reorders it; a right-click opens a menu
/// (Create Empty, Rename, Duplicate, Delete). Each entity is labeled by its
/// <see cref="EntityName"/>, else its prefab's name, else its main
/// component. It's read again a frame after the scene changes. Typing in the
/// search field above it shows only the entities whose name or a component's
/// matches, under their parents, which are quieter; clearing it (Escape)
/// brings the rest back, folded as before, at what's selected.
/// </summary>
public sealed class HierarchyPanel : EditorPanel
{
    private readonly Shell _shell;
    private bool _stale = true;
    private bool _hadProject;
    // Over the tree when it's empty (ADR 0133): no project, or an empty scene.
    private readonly StackPanel _empty = new() { Spacing = 6, VerticalAlignment = VerticalAlignment.Start, IsHitTestVisible = false };
    private readonly Icon _emptyIcon = EditorIcons.Icon("box");
    private readonly Label _emptyTitle = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Label _emptyHint = new() { Wrap = true, HorizontalAlignment = HorizontalAlignment.Center };
    private bool _syncing;
    private const int ScancodeReturn = 40, ScancodeEscape = 41, ScancodeDown = 81, ScancodeKeypadEnter = 88; // SDL's
    private readonly Label _searchHint = new("Search") { VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    private readonly Button _clearSearch;
    private string _query = "";
    private string? _scenePath;
    // While searching: what matches, that and what holds it, and the folds to put back.
    private readonly HashSet<ulong> _matches = [];
    private readonly HashSet<ulong> _found = [];
    private HashSet<ulong>? _foldsBefore;

    internal HierarchyPanel(Shell shell) : base("Hierarchy", "Hierarchy")
    {
        ShowScene(shell.SceneName, shell.IsDirty, shell.ScenePath);
        _shell = shell;
        Tree = new TreeView { CanDrag = true, MultiSelect = true, ChildrenOf = ChildrenOf, BindRow = BindRow };
        Tree.Classes.Add("hierarchy");
        Tree.SelectionChanged += tree =>
        {
            if (!_syncing)
            {
                _shell.Selection.Set(tree.SelectedNodes.Select(EntityOf));
            }
        };
        Tree.Renamed += (_, node, text) => _shell.RenameWithChanges(EntityOf(node), text);
        Tree.Dropped += (_, drop) => Move(drop);
        Tree.DragOut = DragOut;
        Tree.ContextRequested += (_, node, at) => ShowMenu(node, at);
        Search = new TextField();
        Search.TextChanged += _ => SearchChanged();
        Search.KeyDown += (_, e) => SearchKey(e);
        _clearSearch = new Button
        {
            Content = EditorIcons.Icon("x"),
            ToolTip = "Clear the search",
            HorizontalAlignment = HorizontalAlignment.End,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        _clearSearch.Classes.Add("search-clear");
        _clearSearch.Clicked += _ => ClearSearch();
        _searchHint.Classes.Add("search-hint");
        Grid search = new();
        search.Classes.Add("search");
        search.Rows.Add(GridLength.Auto); // the field's height
        search.Add(Search);
        search.Add(_searchHint);
        search.Add(_clearSearch);
        Grid rows = new();
        rows.Add(Tree);
        rows.Add(_empty);
        DockPanel body = new();
        DockPanel.SetDock(search, Dock.Top);
        body.Add(search);
        body.Add(rows);
        AddChild(body);
        _empty.Classes.Add("empty-state");
        _emptyIcon.Classes.Add("empty-icon");
        _emptyTitle.Classes.Add("placeholder");
        _emptyHint.Classes.Add("empty-hint");
        _empty.Add(_emptyIcon);
        _empty.Add(_emptyTitle);
        _empty.Add(_emptyHint);
        AllowDrop = true;
    }

    // Its tab names the open scene (ADR 0133), a dot while it has unsaved changes, its path as the tooltip.
    internal void ShowScene(string name, bool unsaved, string? path)
    {
        TitleDetail = name;
        HasUnsavedChanges = unsaved;
        TitleToolTip = path ?? "Not saved yet";
        if (path != _scenePath)
        {
            _scenePath = path;
            ClearSearch(); // another scene's
        }
    }

    public TreeView Tree { get; }

    /// <summary>The search field above the tree.</summary>
    public TextField Search { get; }

    /// <summary>Whether the tree shows only what a search found.</summary>
    internal bool IsSearching => _query.Length > 0;

    /// <summary>The entities the search matches, in the tree's order; not the parents shown to hold them.</summary>
    internal IEnumerable<Entity> Matches =>
        Enumerable.Range(0, Tree.RowCount).Select(Tree.RowNode).Where(_matches.Contains).Select(EntityOf);

    protected override void OnAttached(UIRoot root)
    {
        _shell.SceneChanged += Invalidate;
        // The document in front's (ADR 0151), whichever that is.
        _shell.SelectionChanged += SelectionChanged;
        _stale = true;
    }

    protected override void OnDetached(UIRoot root)
    {
        _shell.SceneChanged -= Invalidate;
        _shell.SelectionChanged -= SelectionChanged;
    }

    private void Invalidate() => _stale = true;

    /// <summary>Reads the scene again if it changed; each frame, before the viewports render.</summary>
    internal void Update()
    {
        // A project opening without a scene changes what the empty tree says.
        _stale |= _hadProject != _shell.Project is not null;
        if (!_stale)
        {
            return;
        }
        _stale = false;
        _syncing = true;
        if (IsSearching)
        {
            FindMatches();
        }
        Tree.Refresh();
        Tree.SetSelection(_shell.Selection.All.Select(entity => entity.Value));
        _syncing = false;
        ShowEmpty();
    }

    // What the tree is when it's empty, and what to do about it.
    private void ShowEmpty()
    {
        bool project = _shell.Project is not null;
        _hadProject = project;
        bool empty = !project || ChildrenOf(null).Count == 0;
        _empty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        if (!empty)
        {
            return;
        }
        if (project && IsSearching)
        {
            _emptyIcon.Glyph = EditorIcons.Glyph("search");
            _emptyTitle.Text = "No matches";
            _emptyHint.Text = $"Nothing in this scene is named \"{_query}\" or has a component that is.";
            return;
        }
        _emptyIcon.Glyph = EditorIcons.Glyph(project ? "box" : "folder-open");
        _emptyTitle.Text = project ? "This scene is empty" : "No project open";
        _emptyHint.Text = project
            ? "Drag a model in from Assets, or right-click here to add an entity."
            : "Open or create one from the File menu.";
    }

    /// <summary>Whether it shows its empty state, and its title (for the checks).</summary>
    internal string? EmptyTitle => _empty.Visibility == Visibility.Visible ? _emptyTitle.Text : null;

    /// <summary>Starts renaming an entity's row, showing it first.</summary>
    internal bool BeginRename(Entity entity)
    {
        if (IsSearching && !_found.Contains(entity.Value))
        {
            ClearSearch(); // hidden by it
        }
        Reveal(entity);
        return Tree.BeginRename(entity.Value);
    }

    // Selected elsewhere (a pick): its row is shown, its parents expanded.
    private void SelectionChanged(Selection selection)
    {
        if (_syncing)
        {
            return;
        }
        _syncing = true;
        Entity selected = selection.Selected;
        if (selected.Value != 0)
        {
            Reveal(selected);
        }
        Tree.SetSelection(selection.All.Select(entity => entity.Value));
        _syncing = false;
    }

    private void Reveal(Entity entity)
    {
        if (!_shell.HasWorld)
        {
            return;
        }
        World world = _shell.World;
        bool expanded = false;
        for (Entity parent = world.IsAlive(entity) ? world.ParentOf(entity) : Entity.Null; !parent.IsNull;
             parent = world.ParentOf(parent))
        {
            if (!Tree.IsExpanded(parent.Value))
            {
                expanded = true;
                Tree.SetExpanded(parent.Value, true);
            }
        }
        if (expanded || _stale || Tree.IndexOf(entity.Value) < 0)
        {
            _stale = false;
            Tree.Refresh();
        }
        Tree.ScrollIntoView(entity.Value);
    }

    private void SearchChanged()
    {
        string query = Search.Text.Trim();
        _searchHint.Visibility = Search.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        _clearSearch.Visibility = Search.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (query == _query)
        {
            return;
        }
        _query = query;
        _found.Clear(); // everything holding a match opens again
        if (IsSearching)
        {
            _foldsBefore ??= Tree.ExpandedNodes;
            Tree.ExpandedNodes = [];
        }
        else if (_foldsBefore is { } folds)
        {
            Tree.ExpandedNodes = folds;
            _foldsBefore = null;
        }
        _stale = true;
        Update();
        if (!IsSearching && _shell.HasWorld && _shell.World.IsAlive(_shell.Selection.Selected))
        {
            Reveal(_shell.Selection.Selected); // what was looked for, where it lives
        }
    }

    internal void ClearSearch() => Search.Text = "";

    // Down goes into the tree, Enter to the first match, and Escape clears.
    private void SearchKey(KeyEvent e)
    {
        if (e.Scancode is ScancodeReturn or ScancodeKeypadEnter or ScancodeDown)
        {
            if (IsSearching)
            {
                e.Handled = Matches.FirstOrDefault() is { IsNull: false } first && Tree.FocusNode(first.Value);
            }
            else if (e.Scancode == ScancodeDown && Tree.RowCount > 0)
            {
                e.Handled = Tree.FocusNode(Tree.RowNode(0));
            }
        }
        else if (e.Scancode == ScancodeEscape && Search.Text.Length > 0)
        {
            e.Handled = true;
            ClearSearch();
        }
    }

    // What the search shows: entities whose label, or the name of one of
    // their components (as it's written, or as the Inspector shows it),
    // has the text in it; and what holds them, expanded the first time.
    private void FindMatches()
    {
        _matches.Clear();
        HashSet<ulong> before = [.. _found];
        _found.Clear();
        if (!_shell.HasWorld)
        {
            return;
        }
        World world = _shell.World;
        ComponentId[] components = [.. SavedComponents.All()
            .Where(saved => !Shell.IsPlainComponent(saved.Type) && (Has(saved.Type.Name) || Has(InspectorPanel.Pretty(saved.Type.Name))))
            .Select(saved => saved.Id)];
        Stack<Entity> pending = new(RootOrder.RootsOf(world));
        while (pending.TryPop(out Entity entity))
        {
            foreach (Entity child in SceneIds.ChildrenOf(world, entity))
            {
                pending.Push(child);
            }
            if (!Has(_shell.LabelOf(entity)) && !Array.Exists(components, id => world.Has(entity, id)))
            {
                continue;
            }
            _matches.Add(entity.Value);
            _found.Add(entity.Value);
            for (Entity parent = world.ParentOf(entity); !parent.IsNull; parent = world.ParentOf(parent))
            {
                _found.Add(parent.Value);
                if (!before.Contains(parent.Value))
                {
                    Tree.ExpandedNodes.Add(parent.Value);
                }
            }
        }

        bool Has(string text) => text.Contains(_query, StringComparison.OrdinalIgnoreCase);
    }

    private IReadOnlyList<ulong> ChildrenOf(ulong? node)
    {
        IReadOnlyList<ulong> children = EveryChildOf(node);
        return IsSearching ? [.. children.Where(_found.Contains)] : children;
    }

    private IReadOnlyList<ulong> EveryChildOf(ulong? node)
    {
        if (!_shell.HasWorld)
        {
            return [];
        }
        World world = _shell.World;
        if (node is not { } value)
        {
            return [.. RootOrder.RootsOf(world).Select(entity => entity.Value)];
        }
        Entity entity = EntityOf(value);
        return world.IsAlive(entity) ? [.. SceneIds.ChildrenOf(world, entity).Select(child => child.Value)] : [];
    }

    private void BindRow(TreeRow row)
    {
        Entity entity = EntityOf(row.Node);
        row.Text = _shell.HasWorld ? _shell.LabelOf(entity) : "";
        row.Classes.Set("holds-match", IsSearching && !_matches.Contains(row.Node));
        // Its icon, and a prefab instance's mark (ADR 0131).
        row.Icon.IconFont = EditorIcons.Font;
        string icon = _shell.HasWorld ? _shell.IconOf(entity) : "";
        row.Icon.Glyph = EditorIcons.Glyph(icon);
        row.Icon.ToolTip = icon == Shell.PrefabIcon ? "A prefab instance" : "";
        row.Mark.IconFont = EditorIcons.Font;
        bool instance = _shell.HasWorld && _shell.World.IsAlive(entity) &&
                        _shell.World.Has(entity, Components.Of<PrefabInstance>()) && icon != Shell.PrefabIcon;
        row.Mark.Glyph = instance ? EditorIcons.Glyph(Shell.PrefabIcon) : "";
        row.Mark.ToolTip = instance ? "A prefab instance" : "";
    }

    // Before or after a row: beside it, under its parent; inside: its last
    // child. A selected row dragged takes the others selected with it (ADR
    // 0149), in the hierarchy's order, as one step to undo; ones inside
    // another dragged go with it, and the target and what holds it stay.
    private void Move(TreeDrop drop)
    {
        if (!_shell.HasWorld)
        {
            return;
        }
        World world = _shell.World;
        Entity target = EntityOf(drop.Target);
        if (!world.IsAlive(EntityOf(drop.Node)) || !world.IsAlive(target))
        {
            return;
        }
        List<Entity> moving = [EntityOf(drop.Node)];
        if (Tree.SelectedNodes.Contains(drop.Node))
        {
            moving = [.. Tree.SelectedNodes.Select(EntityOf).Where(world.IsAlive)];
            moving.RemoveAll(entity => IsWithin(world, target, entity) || moving.Exists(other =>
                other.Value != entity.Value && IsWithin(world, entity, other)));
            moving.Sort((a, b) => RowIndex(a).CompareTo(RowIndex(b)));
        }
        if (moving.Count == 0)
        {
            return;
        }
        _shell.History.BeginGroup(moving.Count > 1 ? $"Move {moving.Count} in Hierarchy" : "Move in Hierarchy");
        bool moved = false;
        if (drop.Position == TreeDropPosition.Inside)
        {
            foreach (Entity entity in moving)
            {
                moved |= _shell.Reparent(entity, target, -1);
            }
            if (moved)
            {
                Tree.SetExpanded(target.Value, true);
            }
        }
        else
        {
            Entity parent = world.ParentOf(target);
            // Among the parent's children, or the top-level entities (ADR 0130), in order after the last placed.
            Entity after = target;
            bool first = true;
            foreach (Entity entity in moving)
            {
                Entity[] others = [.. (parent.IsNull ? RootOrder.RootsOf(world) : SceneIds.ChildrenOf(world, parent))
                    .Where(child => child.Value != entity.Value)];
                int index = Array.IndexOf(others, after) + (!first || drop.Position == TreeDropPosition.After ? 1 : 0);
                moved |= _shell.Reparent(entity, parent, index);
                after = entity;
                first = false;
            }
        }
        _shell.History.EndGroup();
    }

    // Whether an entity is another or inside it.
    private static bool IsWithin(World world, Entity entity, Entity other)
    {
        for (Entity at = entity; !at.IsNull; at = world.ParentOf(at))
        {
            if (at.Value == other.Value)
            {
                return true;
            }
        }
        return false;
    }

    private int RowIndex(Entity entity) => Tree.IndexOf(entity.Value) is var index and >= 0 ? index : int.MaxValue;

    private static Entity EntityOf(ulong node) => new() { Value = node };

    // Rows dragged out, into Assets to make prefabs of (ADR 0150): the
    // selection if the row is in it.
    private (object Payload, UIElement? Preview)? DragOut(ulong node)
    {
        Entity[] entities = Tree.SelectedNodes.Contains(node) ? [.. Tree.SelectedNodes.Select(EntityOf)] : [EntityOf(node)];
        Label preview = new(entities.Length > 1 ? $"{entities.Length} entities" : _shell.LabelOf(entities[0]));
        preview.Classes.Add("drag-preview");
        return (new EntityDrag(entities), preview);
    }

    // An asset dropped here (ADR 0071): placed under the row it's on, or at the top below the rows.
    // Files from other programs (ADR 0115) too: imported, then placed the same way.
    protected override void OnDragOver(DragEvent e)
    {
        if (e.Payload is FileDrag files)
        {
            e.Accepted = true;
            files.OnHierarchy = true;
            files.Parent = RowAt(e.Position);
            return;
        }
        e.Accepted = _shell.CanPlace(e.Payload);
    }

    private Entity RowAt(System.Numerics.Vector2 position)
    {
        for (int i = 0; i < Tree.RowCount; ++i)
        {
            if (Tree.RowOf(Tree.RowNode(i))?.Parent is { } row && row.Bounds.Contains(position.X, position.Y))
            {
                return EntityOf(Tree.RowNode(i));
            }
        }
        return Entity.Null;
    }

    protected override void OnDrop(DragEvent e)
    {
        if (e.Payload is not AssetDrag drag)
        {
            return;
        }
        Entity parent = RowAt(e.Position);
        Entity placed = _shell.Place(drag, parent);
        if (!placed.IsNull && !parent.IsNull)
        {
            Tree.SetExpanded(parent.Value, true);
        }
    }

    // The entity menu (ADR 0136), on a row its entity's, below the rows empty space's.
    private void ShowMenu(ulong? node, Vector2 at)
    {
        if (!_shell.HasWorld)
        {
            return;
        }
        Entity entity = node is { } value ? EntityOf(value) : Entity.Null;
        ContextMenu menu = node is not null && _shell.World.IsAlive(entity) ? _shell.EntityMenu(entity) : _shell.EmptyMenu(inHierarchy: true);
        menu.Open(Tree, at);
    }

    /// <summary>Every entity with children shown open.</summary>
    internal void ExpandAll() => SetAllExpanded(true);

    /// <summary>Every entity shown folded.</summary>
    internal void CollapseAll() => SetAllExpanded(false);

    private void SetAllExpanded(bool expanded)
    {
        if (!_shell.HasWorld)
        {
            return;
        }
        World world = _shell.World;
        Stack<Entity> pending = new(RootOrder.RootsOf(world));
        while (pending.TryPop(out Entity entity))
        {
            Entity[] children = [.. SceneIds.ChildrenOf(world, entity)];
            if (children.Length > 0)
            {
                Tree.SetExpanded(entity.Value, expanded);
            }
            foreach (Entity child in children)
            {
                pending.Push(child);
            }
        }
        Tree.Refresh();
    }
}
