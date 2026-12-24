using System.Numerics;
using Crucible.Ecs;
using Crucible.Platform;
using Crucible.Scenes;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// Viewport tools (ADR 0121): the scene's tools, the editor's own (Move,
/// Rotate, Scale, Edit Points) and extensions', each a button on the
/// Viewport's toolbar and a key; the tool on in the Viewport; and their
/// code run guarded.
/// </summary>
internal sealed partial class Shell
{
    private readonly List<(ViewportTool Tool, Shortcut? Shortcut)> _tools = [];
    private ViewportTool? _move;

    /// <summary>The scene's tools, the editor's first, in the order registered.</summary>
    internal IReadOnlyList<(ViewportTool Tool, Shortcut? Shortcut)> Tools => _tools;

    /// <summary>Whether a tool is the editor's own (the toolbar groups them before extensions').</summary>
    internal static bool IsEditorTool(ViewportTool tool) => tool.GetType().Assembly == typeof(Shell).Assembly;

    /// <summary>Raised when tools are registered or taken out.</summary>
    internal event Action? ToolsChanged;

    /// <summary>Move: the scene views' tool when no other is on.</summary>
    internal ViewportTool DefaultTool => _move ??= new TransformTool(this, "Scene.Move", "Move", HandleMode.Move);

    private void RegisterTools()
    {
        AddTool(DefaultTool, new Shortcut(KeyModifiers.None, Keycode.W), null);
        AddTool(new TransformTool(this, "Scene.Rotate", "Rotate", HandleMode.Rotate), new Shortcut(KeyModifiers.None, Keycode.E), null);
        AddTool(new TransformTool(this, "Scene.Scale", "Scale", HandleMode.Scale), new Shortcut(KeyModifiers.None, Keycode.R), null);
    }

    internal bool AddTool(ViewportTool tool, Shortcut? shortcut, EditorContext? owner)
    {
        if (_tools.Any(known => known.Tool.Id == tool.Id))
        {
            LogWarning($"{owner?.Extension ?? "The editor"}: a tool \"{tool.Id}\" is already registered");
            return false;
        }
        if (shortcut is { } wanted && _tools.FirstOrDefault(known => known.Shortcut == wanted) is { Tool: { } taken })
        {
            LogWarning($"{tool.Id} wants {wanted}, already used by {taken.Id}; it has no shortcut");
            shortcut = null;
        }
        _tools.Add((tool, shortcut));
        owner?.OnStop(() =>
        {
            _tools.RemoveAll(known => known.Tool == tool);
            foreach (SceneView view in SceneViews().Where(view => view.Tool == tool))
            {
                view.Tool = DefaultTool;
            }
            ToolsChanged?.Invoke();
        });
        ToolsChanged?.Invoke();
        return true;
    }

    /// <summary>Turns a registered tool on in the Viewport; false for one not registered or no Viewport.</summary>
    internal bool ActivateTool(string id)
    {
        if (_tools.FirstOrDefault(known => known.Tool.Id == id).Tool is not { } tool ||
            _open.GetValueOrDefault("Viewport") is not ViewportPanel viewport)
        {
            return false;
        }
        viewport.View.Tool = tool;
        return true;
    }

    /// <summary>The tool a key chooses in a scene's view, if any.</summary>
    internal ViewportTool? ToolForKey(KeyEvent e) => _tools.FirstOrDefault(known => known.Shortcut is { } key && key.Matches(e)).Tool;

    // Every scene view open: the Viewport's and workspaces'.
    // Edit > Delete offered to the viewports' tools first (ADR 0139).
    private bool ToolDeletes() =>
        SceneViews().Select(view => view.Tool).OfType<ViewportTool>().Distinct()
            .Any(tool => GuardTool(tool, "Delete", tool.Delete, false));

    private IEnumerable<SceneView> SceneViews()
    {
        foreach (EditorPanel panel in _open.Values)
        {
            if (panel is ViewportPanel viewport)
            {
                yield return viewport.View;
            }
            else if (panel is Workspace workspace)
            {
                foreach (SceneView view in ViewsIn(workspace))
                {
                    yield return view;
                }
            }
        }
    }

    private static IEnumerable<SceneView> ViewsIn(UIElement element)
    {
        foreach (UIElement child in element.Children)
        {
            if (child is SceneView view)
            {
                yield return view;
            }
            else
            {
                foreach (SceneView inner in ViewsIn(child))
                {
                    yield return inner;
                }
            }
        }
    }

    // Each frame: the views' picks answered.
    private void TickTools()
    {
        foreach (SceneView view in SceneViews())
        {
            view.PollPick();
            ShowViewportControls(view);
        }
    }

    /// <summary>A tool's code, guarded: an exception is logged, not the editor's end.</summary>
    internal void GuardTool(ViewportTool tool, string what, Action run)
    {
        try
        {
            run();
        }
        catch (Exception exception)
        {
            LogError($"{tool.Id}: {what} failed: {Message(exception)}");
        }
    }

    internal T GuardTool<T>(ViewportTool tool, string what, Func<T> run, T fallback)
    {
        try
        {
            return run();
        }
        catch (Exception exception)
        {
            LogError($"{tool.Id}: {what} failed: {Message(exception)}");
            return fallback;
        }
    }

    /// <summary>What a click picks: the topmost entity above what's drawn (a prefab instance's root).</summary>
    internal Entity Pickable(Entity entity) => entity.IsNull || !_context.HasWorld ? Entity.Null : TopOf(World, entity);
}

/// <summary>
/// Move, Rotate, Scale (ADR 0067, 0121): the selection's handles in that
/// mode, dragged as one undo step; a click off them selects what's under it,
/// Ctrl+click adds or takes it out, and dragging off them draws a box that
/// selects what's in it (Ctrl adds), ADR 0149.
/// </summary>
internal sealed class TransformTool(Shell shell, string id, string title, HandleMode mode) : ViewportTool(id, title)
{
    public override string? Icon => mode switch
    {
        HandleMode.Rotate => "rotate-cw",
        HandleMode.Scale => "scale-3d",
        _ => "move",
    };

    private const float BoxThreshold = 4; // how far a press moves before it's a box

    private HandlePart _hot;
    private bool _dragging;
    private Vector2? _pressedAt; // a press off the handles: a click, or a box once it moves
    private Vector2 _boxTo;
    private bool _boxing;

    // The box's fill and edge: the selection outline's orange, faint and solid.
    private static readonly Vector4 _boxFill = new(1.0f, 0.5f, 0.1f, 0.12f);
    private static readonly Vector4 _boxEdge = new(1.0f, 0.5f, 0.1f, 0.9f);

    public HandleMode Mode => mode;

    public override void Activated(ToolView view) => view.View.Handles.Mode = mode;

    public override bool PointerDown(ToolView view, ToolPointer pointer)
    {
        // A view showing another document than the one in front (ADR 0151) is only looked through.
        if (pointer.Button != PointerButton.Left || pointer.Alt || !shell.ShowsDocument(view.View))
        {
            return false;
        }
        TransformHandles handles = view.View.Handles;
        handles.Mode = mode;
        if (shell.SelectedTransform() is { } world &&
            handles.HitTest(view.Camera, view.Size, world, pointer.Position) is var part && part != HandlePart.None)
        {
            handles.BeginDrag(part, view.Camera, view.Size, world, pointer.Position);
            shell.BeginHandleDrag();
            _dragging = true;
            // The drag's moves undo as one (ADR 0068).
            shell.History.BeginGroup(mode.ToString());
            return true;
        }
        _pressedAt = pointer.Position;
        _boxTo = pointer.Position;
        _boxing = false;
        return true;
    }

    public override void PointerMove(ToolView view, ToolPointer pointer)
    {
        TransformHandles handles = view.View.Handles;
        if (_dragging)
        {
            shell.SetSelectedTransform(handles.Drag(view.Camera, view.Size, pointer.Position, pointer.Ctrl));
            return;
        }
        if (_pressedAt is { } from)
        {
            _boxTo = pointer.Position;
            _boxing |= Vector2.Distance(from, pointer.Position) >= BoxThreshold;
            if (_boxing)
            {
                view.Redraw();
            }
            return;
        }
        HandlePart hot = shell.ShowsDocument(view.View) && shell.SelectedTransform() is { } world ? handles.HitTest(view.Camera, view.Size, world, pointer.Position) : HandlePart.None;
        if (hot != _hot)
        {
            _hot = hot;
            view.Redraw();
        }
    }

    public override void PointerUp(ToolView view, ToolPointer pointer)
    {
        if (_dragging)
        {
            view.View.Handles.EndDrag();
            shell.EndHandleDrag();
            shell.History.EndGroup();
            _dragging = false;
        }
        if (_pressedAt is not { } from)
        {
            return;
        }
        _pressedAt = null;
        if (_boxing)
        {
            _boxing = false;
            view.Redraw();
            SelectInBox(view, Vector2.Min(from, pointer.Position), Vector2.Max(from, pointer.Position), pointer.Ctrl);
            return;
        }
        bool toggle = pointer.Ctrl;
        view.PickEntity(from, picked =>
        {
            Entity entity = shell.Pickable(picked);
            if (!toggle)
            {
                shell.Selection.Selected = entity;
            }
            else if (!entity.IsNull)
            {
                shell.Selection.Toggle(entity);
            }
        });
    }

    // What a box takes: each entity a click could pick (the top-level ones)
    // whose place is inside it, as the view shows it.
    private void SelectInBox(ToolView view, Vector2 min, Vector2 max, bool add)
    {
        if (!shell.HasWorld)
        {
            return;
        }
        World world = shell.World;
        List<Entity> inside = add ? [.. shell.Selection.All] : [];
        foreach (Entity entity in RootOrder.RootsOf(world))
        {
            if ((world.Has(entity, Components.Of<LocalTransform>()) || world.Has(entity, Components.Of<Transform2D>())) &&
                view.Project(world.ComputeWorldTransform(entity).Translation) is { } at &&
                at.X >= min.X && at.Y >= min.Y && at.X <= max.X && at.Y <= max.Y)
            {
                inside.Add(entity);
            }
        }
        shell.Selection.Set(inside);
    }

    public override void Draw(ToolView view, ToolCanvas canvas)
    {
        if (shell.ShowsDocument(view.View) && shell.SelectedTransform() is { } world)
        {
            view.View.Handles.Draw(canvas.Canvas, view.Camera, view.Size, world, _hot);
        }
        if (_boxing && _pressedAt is { } from)
        {
            Vector2 min = Vector2.Min(from, _boxTo), size = Vector2.Abs(_boxTo - from);
            canvas.Rect(min, size, _boxFill);
            canvas.Rect(min, size, _boxEdge, 1);
        }
    }

    public override void Deactivated(ToolView view)
    {
        _pressedAt = null;
        _boxing = false;
    }
}
