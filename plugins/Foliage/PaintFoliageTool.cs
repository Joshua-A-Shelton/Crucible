using System.Numerics;
using Crucible.Ecs;
using Crucible.Editor;
using Crucible.Platform;
using Crucible.UI;

namespace Crucible.Foliage.Editor;

/// <summary>
/// Paint Foliage (ADR 0183): the left button paints the ticked layers on the
/// ground under the pointer as the Foliage panel says; Shift erases and Ctrl
/// smooths meanwhile, [ and ] make the brush smaller and larger. The brush
/// is a circle lying on the ground, with one inside it for its hard part.
/// </summary>
internal sealed class PaintFoliageTool(FoliageEditing editing, Action showPanel) : ViewportTool(FoliageExtension.ToolId, "Paint Foliage")
{
    private const int CirclePoints = 48;

    private (Entity Ground, Vector2 At)? _hover;
    private Entity _stroking;
    private BrushMode _mode;

    public override string? Icon => "sprout";

    public override void Activated(ToolView view)
    {
        showPanel();
        view.View.Focus(); // for its keys, whatever opening the panel did
    }

    public override void Deactivated(ToolView view) => _hover = null;

    private BrushMode ModeFor(ToolPointer pointer) =>
        pointer.Ctrl ? BrushMode.Smooth : pointer.Shift && editing.Mode != BrushMode.Fill ? BrushMode.Erase : editing.Mode;

    // A view of a world of its own (a preview) isn't the scene's.
    private bool IsScene(ToolView view) => view.View.World is null || view.View.World == editing.Editor.Scene.World;

    private (Entity Ground, Vector2 At)? Under(ToolView view, ToolPointer pointer, Entity only = default)
    {
        (Vector3 origin, Vector3 direction) = view.Ray(pointer.Position);
        return IsScene(view) ? editing.Under(origin, direction, only) : null;
    }

    public override bool PointerDown(ToolView view, ToolPointer pointer)
    {
        if (pointer.Button != PointerButton.Left || pointer.Alt)
        {
            return false;
        }
        _hover = Under(view, pointer);
        _mode = ModeFor(pointer);
        if (_hover is not var (ground, at))
        {
            return true; // not a click for anything else
        }
        editing.Refresh();
        if (ground.Value != editing.Ground.Value || !editing.Alone.IsNone)
        {
            Crucible.Assets.AssetId before = editing.Foliage;
            editing.Choose(ground);
            if (editing.Foliage != before)
            {
                // Other layers than the panel showed: seen before they're painted.
                editing.Editor.Status = $"Painting {editing.NameOf(ground)} now";
                return true;
            }
        }
        if (_mode == BrushMode.Fill)
        {
            editing.Fill(clear: pointer.Shift);
        }
        else if (editing.Begin(_mode, at))
        {
            _stroking = ground;
        }
        return true;
    }

    public override void PointerMove(ToolView view, ToolPointer pointer)
    {
        if (editing.IsStroking)
        {
            _hover = Under(view, pointer, _stroking);
            if (_hover is var (_, at))
            {
                editing.MoveTo(at);
            }
        }
        else
        {
            _hover = Under(view, pointer);
            _mode = ModeFor(pointer);
        }
        view.Redraw();
    }

    public override void PointerUp(ToolView view, ToolPointer pointer)
    {
        editing.End();
        _stroking = Entity.Null;
    }

    public override bool KeyDown(ToolView view, KeyEvent key)
    {
        if (editing.IsStroking)
        {
            return true; // no undo or other tool halfway
        }
        if ((key.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Gui)) != 0 || key.Keycode is not ('[' or ']'))
        {
            return false;
        }
        float size = editing.Size, next = key.Keycode == ']' ? size * 1.2f : size / 1.2f;
        editing.Size = MathF.Round(next * 2) / 2 is var rounded && rounded != size ? rounded : size + (key.Keycode == ']' ? 0.5f : -0.5f);
        view.Redraw();
        return true;
    }

    public override void Draw(ToolView view, ToolCanvas canvas)
    {
        if (_hover is not var (ground, at) || editing.Editor.Scene.World?.IsAlive(ground) != true || _mode == BrushMode.Fill)
        {
            return;
        }
        Vector4 color = editing.Editor.Theme.Color(_mode switch
        {
            BrushMode.Erase => "error",
            BrushMode.Smooth => "override",
            _ => "accent",
        });
        Circle(canvas, ground, at, editing.Size / 2, 2, color);
        if (editing.Hardness is > 0.02f and < 0.98f)
        {
            Circle(canvas, ground, at, editing.Size / 2 * editing.Hardness, 1, color with { W = 0.5f });
        }
    }

    // On the ground, broken where the ground isn't.
    private void Circle(ToolCanvas canvas, Entity ground, Vector2 at, float radius, float width, Vector4 color)
    {
        Vector2 reach = new Vector2(radius) / editing.ScaleOf(ground);
        Vector3? last = null;
        for (int i = 0; i <= CirclePoints; ++i)
        {
            (float sin, float cos) = MathF.SinCos(i * MathF.Tau / CirclePoints);
            Vector3? point = editing.OnGround(ground, at + new Vector2(cos, sin) * reach);
            if (last is { } from && point is { } to)
            {
                canvas.WorldLine(from, to, width, color);
            }
            last = point;
        }
    }
}
