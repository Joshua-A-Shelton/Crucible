using Crucible.Assets;
using Crucible.Ecs;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// A workspace (ADR 0119): a tab among the editor's panels for working on
/// one thing (a map, a character), opened from what it's for and docked
/// beside the Viewport. It has its own parts in fixed splits
/// (<see cref="Arrange"/>), often a <see cref="SceneView"/> of its own; tools
/// above them (<see cref="Toolbar"/>); and keys
/// (<see cref="Commands"/>) that win over the editor's while it has focus.
/// It stays open until its tab's × (Done until ADR 0165), or <see cref="KeepOpen"/> saying
/// what it works on is gone, and comes back after a restart.
/// </summary>
/// <remarks>
/// Its subject, <see cref="Entity"/> or <see cref="Asset"/>, is set before
/// the subclass's constructor runs, so the title can name it.
/// </remarks>
public abstract class Workspace : EditorPanel
{
    // What the workspace being made is for, set by the shell around its making.
    [ThreadStatic]
    internal static WorkspaceSubject? Opening;

    private readonly DockPanel _page = new();
    private UIElement? _body;

    protected Workspace(string title) : base(Opening?.TabId ?? "Workspace", title)
    {
        WorkspaceSubject subject = Opening ?? new WorkspaceSubject("Workspace", "Workspace", 0, AssetId.None, AssetId.None);
        WorkspaceId = subject.WorkspaceId;
        EntityKey = subject.EntityKey;
        Scene = subject.Scene;
        Asset = subject.Asset;
        Toolbar = new WorkspaceToolbar();
        DockPanel.SetDock(Toolbar, Dock.Top);
        _page.Add(Toolbar);
        AddChild(_page);
    }

    /// <summary>The entity it works on, if it was opened for one and it's in the open scene; else none.</summary>
    public Entity Entity => Shell.Current?.WorkspaceEntity(this) ?? Entity.Null;

    /// <summary>The asset it works on, if it was opened for one; else none.</summary>
    public AssetId Asset { get; }

    /// <summary>Its tools, above its parts.</summary>
    public WorkspaceToolbar Toolbar { get; }

    /// <summary>Its keys: run while focus is in its tab, before the editor's own.</summary>
    public CommandRegistry Commands { get; } = new();

    /// <summary>
    /// Whether it may have several tabs at once, one per subject; when not,
    /// opening it for something else moves its one tab there.
    /// </summary>
    public virtual bool AllowsSeveral => false;

    /// <summary>
    /// Asked as it opens (false: it isn't opened) and each frame after
    /// (false closes its tab: what it works on is gone). By
    /// default, while its entity is in the scene it was opened in, and its
    /// asset is in the project.
    /// </summary>
    public virtual bool KeepOpen()
    {
        Shell? shell = Shell.Current;
        if (shell is null)
        {
            return true;
        }
        if (EntityKey != 0 && Entity.IsNull)
        {
            return false;
        }
        return Asset.IsNone || shell.Database?.Find(Asset) is not null;
    }

    /// <summary>
    /// What it edits, if it edits a document of its own (ADR 0151): while
    /// it's the tab last clicked in, the editor's Hierarchy, Inspector,
    /// tools, and Edit commands act on it, Ctrl+S saves it, its tab is
    /// marked while it has unsaved changes, and closing the tab asks first.
    /// </summary>
    public EditorDocument? Document { get; protected set; }

    /// <summary>
    /// What the Inspector shows while this tab is the one worked in (ADR
    /// 0119), as what's chosen in it; none by default, and the Inspector
    /// keeps to the selected entity or asset. The same element may be kept
    /// and changed. Keys pressed in it go to this tab's commands.
    /// </summary>
    public UIElement? InspectorContent { get; protected set; }

    /// <summary>The Inspector's heading over <see cref="InspectorContent"/>; the tab's title unless set.</summary>
    public string InspectorTitle { get => field.Length > 0 ? field : Title; protected set => field = value ?? ""; } = "";

    /// <summary>The heading's second part, quieter, as <see cref="EditorPanel.TitleDetail"/> is; empty for none.</summary>
    public string InspectorTitleDetail { get; protected set => field = value ?? ""; } = "";

    // Its tab's unsaved mark, following its document.
    internal void ShowUnsaved(bool unsaved) => HasUnsavedChanges = unsaved;

    /// <summary>
    /// What it holds that isn't saved yet; null when there's nothing. By
    /// default its document's. A workspace editing something of its own says
    /// so here: its tab is marked, and closing it or quitting asks first.
    /// </summary>
    protected internal virtual UnsavedWork? Unsaved => Document is { IsDirty: true } document ? new(document.Title, document.Save) : null;

    /// <summary>Called as its tab closes, by its ×, or <see cref="KeepOpen"/>.</summary>
    public virtual void Closed()
    {
    }

    /// <summary>
    /// Its parts in fixed splits: the left, the center, and the right side
    /// by side, the bottom under them all. Splits are resizable, and their
    /// sizes are remembered. For any other shape, <see cref="Arrange(SplitPanel)"/>.
    /// </summary>
    protected void Arrange(UIElement? left, UIElement center, UIElement? right = null, UIElement? bottom = null)
    {
        ArgumentNullException.ThrowIfNull(center);
        Columns = new DockSplit(Orientation.Horizontal) { HoldsAnything = true };
        if (left is not null)
        {
            Columns.Add(left, 0.24f);
        }
        Columns.Add(center, 0.52f);
        if (right is not null)
        {
            Columns.Add(right, 0.24f);
        }
        Rows = null;
        UIElement body = Columns;
        if (bottom is not null)
        {
            Rows = new DockSplit(Orientation.Vertical) { HoldsAnything = true };
            Rows.Add(Columns, 0.72f);
            Rows.Add(bottom, 0.28f);
            body = Rows;
        }
        ShowBody(body);
    }

    /// <summary>
    /// Its parts in splits of its own, one inside another as it likes. Their
    /// sizes are remembered by their names, so two with one name are refused.
    /// </summary>
    protected void Arrange(SplitPanel split)
    {
        ArgumentNullException.ThrowIfNull(split);
        HashSet<string> names = [];
        foreach (SplitPanel each in SplitPanel.In(split))
        {
            if (!names.Add(each.Name))
            {
                throw new ArgumentException($"Two of the tab's splits are named \"{each.Name}\": each needs its own name", nameof(split));
            }
        }
        (Columns, Rows) = (null, null);
        ShowBody(split);
    }

    private void ShowBody(UIElement body)
    {
        if (_body is not null)
        {
            _page.Remove(_body);
        }
        _body = body;
        _page.Add(body);
    }

    // The splits it made itself, for their sizes to be kept.
    internal IEnumerable<SplitPanel> Splits => _body is SplitPanel ? SplitPanel.In(_body) : [];

    // The registered workspace it is, and what it was opened for.
    internal string WorkspaceId { get; }

    internal ulong EntityKey { get; }

    internal AssetId Scene { get; }

    internal DockSplit? Columns { get; private set; }

    internal DockSplit? Rows { get; private set; }
}

/// <summary>A workspace's tools (ADR 0119): commands as buttons, and other controls. Its tab's × closes it (ADR 0165 removed Done).</summary>
public sealed class WorkspaceToolbar : UIElement
{
    private readonly StackPanel _items = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    private readonly List<(Button Button, Command Command, bool Icon)> _commands = [];

    internal WorkspaceToolbar()
    {
        DockPanel row = new();
        row.Classes.Add("viewport-tools");
        row.Add(_items);
        AddChild(row);
    }

    /// <summary>A command's button: it runs the command, and shows whether it's on (an on-off command).</summary>
    public Button Add(Command command) => Add(command, null);

    /// <summary>
    /// A command's button showing an icon (ADR 0124), by its Lucide name; its
    /// title and key are its tooltip. Null (or an unknown name) shows the title.
    /// </summary>
    public Button Add(Command command, string? icon)
    {
        ArgumentNullException.ThrowIfNull(command);
        bool shown = icon is not null && EditorIcons.Has(icon);
        Button button = shown ? EditorIcons.Button(icon!, ToolTipOf(command)) : new Button(command.Title);
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Classes.Add("tool");
        button.Clicked += _ => command.Execute();
        _items.Add(button);
        _commands.Add((button, command, shown));
        return button;
    }

    private static string ToolTipOf(Command command)
    {
        string title = command.CurrentTitle?.Invoke() ?? command.Title;
        return command.Shortcut is { } key ? $"{title} ({key})" : title;
    }

    /// <summary>Any other control (a toggle, a row of its own), after what's there.</summary>
    public void Add(UIElement item) => _items.Add(item);

    // Each frame: the buttons follow their commands.
    internal void Refresh()
    {
        foreach ((Button button, Command command, bool icon) in _commands)
        {
            button.Classes.Set("on", command.IsChecked?.Invoke() == true);
            if (icon)
            {
                button.ToolTip = ToolTipOf(command);
            }
            else
            {
                button.Text = command.CurrentTitle?.Invoke() ?? command.Title;
            }
        }
    }
}

/// <summary>What a workspace is being opened for, and the tab it's in.</summary>
internal sealed record WorkspaceSubject(string WorkspaceId, string TabId, ulong EntityKey, AssetId Scene, AssetId Asset);

/// <summary>A workspace's unsaved work: what to call it, and saving it (false: not saved).</summary>
public sealed record UnsavedWork(string Title, Func<bool> Save);
