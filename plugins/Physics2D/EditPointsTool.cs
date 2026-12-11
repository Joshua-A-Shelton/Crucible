using Crucible.Editor;
using Crucible.Platform;
using Crucible.UI;

namespace Crucible.Physics2D.Editor;

/// <summary>
/// Edit Points (ADR 0095, 0121, 0139): a Chain collider's points, for the
/// selected entity: drag a point, drag a segment's dot to insert one,
/// Delete removes the selected one; a click away selects what's under it,
/// ending it, and the Viewport goes back to Move.
/// </summary>
internal sealed class EditPointsTool(EditorContext editor, ChainHandles chains) : ViewportTool(Physics2DExtension.ToolId, "Edit Points")
{
    public override string? Icon => "spline";

    private bool _dragging;
    private bool _active;

    public override void Activated(ToolView view)
    {
        _active = true;
        if (!chains.IsEditing)
        {
            chains.Start(editor.Selection.Selected);
        }
    }

    public override void Deactivated(ToolView view)
    {
        _active = false;
        chains.Stop();
    }

    /// <summary>Editing ended while it's on: the Viewport goes back to Move.</summary>
    internal void Stopped()
    {
        if (_active)
        {
            editor.Tools.Activate("Scene.Move");
        }
    }

    public override bool PointerDown(ToolView view, ToolPointer pointer)
    {
        if (pointer.Button != PointerButton.Left || pointer.Alt)
        {
            return false;
        }
        if (chains.IsEditing && chains.BeginDrag(view.Camera, view.Size, pointer.Position))
        {
            _dragging = true;
            return true;
        }
        view.SelectAt(pointer.Position);
        return true;
    }

    public override void PointerMove(ToolView view, ToolPointer pointer)
    {
        if (_dragging)
        {
            chains.Drag(view.Camera, view.Size, pointer.Position, pointer.Ctrl);
        }
        else if (chains.IsEditing && chains.Hover(view.Camera, view.Size, pointer.Position))
        {
            view.Redraw();
        }
    }

    public override void PointerUp(ToolView view, ToolPointer pointer)
    {
        if (_dragging)
        {
            chains.EndDrag();
            _dragging = false;
        }
    }

    public override bool KeyDown(ToolView view, KeyEvent key) =>
        key.Keycode == Keycode.Delete && (key.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Gui)) == 0 &&
        chains.DeleteSelected();

    public override bool Delete() => chains.DeleteSelected();

    public override void Draw(ToolView view, ToolCanvas canvas)
    {
        chains.Update();
        if (chains.IsEditing)
        {
            chains.Draw(canvas.Canvas, view.Camera, view.Size);
        }
    }
}
