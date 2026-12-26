using System.Numerics;
using Crucible.Editor;
using Crucible.UI;

namespace Crucible.Particles.Editor;

/// <summary>An effect's emitters in their tab (ADR 0185), one dragged by its grip showing where it goes.</summary>
internal sealed class EmitterList : UIElement
{
    private readonly ParticleEffectWorkspace _tab;
    private int _dragged = -1;
    private int _gap = -1; // the row it goes before, as they are now

    public EmitterList(ParticleEffectWorkspace tab)
    {
        _tab = tab;
        AddChild(Rows);
        AddChild(new DropLine(this)); // over the rows
    }

    public StackPanel Rows { get; } = new() { Spacing = 2 };

    // On either side of itself is where it is.
    private bool IsMove => _gap >= 0 && _gap != _dragged && _gap != _dragged + 1;

    public void Begin(int row)
    {
        _tab.Preview.Focus(); // so keys reach this tab, and a name being typed is kept
        (_dragged, _gap) = (row, row);
    }

    public void Drag(Vector2 position)
    {
        if (_dragged >= 0)
        {
            _gap = Rows.Children.Count(row => position.Y > row.Bounds.Y + row.Bounds.Height * 0.5f);
            InvalidateVisual();
        }
    }

    public void End()
    {
        (int from, int to, bool move) = (_dragged, _gap > _dragged ? _gap - 1 : _gap, IsMove);
        Cancel();
        if (move && from >= 0)
        {
            _tab.MoveEmitter(from, to);
        }
    }

    public void Cancel()
    {
        _dragged = _gap = -1;
        InvalidateVisual();
    }

    // Where the dragged emitter goes: a line between two rows, or past the last.
    private sealed class DropLine : UIElement
    {
        private readonly EmitterList _list;

        public DropLine(EmitterList list)
        {
            _list = list;
            IsHitTestVisible = false;
        }

        protected override void OnDraw(Canvas canvas)
        {
            if (_list._dragged >= 0 && _list.IsMove && _list.Rows.Children.Count > 0)
            {
                IReadOnlyList<UIElement> rows = _list.Rows.Children;
                float y = _list._gap < rows.Count ? rows[_list._gap].Bounds.Y - 2 : rows[^1].Bounds.Y + rows[^1].Bounds.Height;
                canvas.FillRect(new Vector2(0, y - Bounds.Y), new Vector2(ActualSize.X, 2), _list._tab.Editor.Theme.Color("accent"), 1);
            }
        }
    }
}

/// <summary>What an emitter's row is dragged by.</summary>
internal sealed class EmitterGrip : UIElement
{
    private readonly EmitterList _list;
    private readonly int _index;
    private bool _dragging;

    public EmitterGrip(EmitterList list, int index)
    {
        (_list, _index) = (list, index);
        Width = 22; // as Project Settings' layers'
        Icon icon = EditorIcons.Icon("grip-vertical");
        icon.Classes.Add("small");
        AddChild(icon);
    }

    protected override void OnPointerDown(PointerEvent e)
    {
        if (e.Button == PointerButton.Left)
        {
            e.Handled = true;
            _dragging = true;
            _list.Begin(_index);
        }
    }

    protected override void OnPointerMove(PointerEvent e)
    {
        if (_dragging)
        {
            e.Handled = true;
            _list.Drag(e.Position);
        }
    }

    protected override void OnPointerUp(PointerEvent e)
    {
        if (_dragging)
        {
            _dragging = false;
            _list.End();
        }
    }

    protected override void OnDetached(UIRoot root) => _dragging = false;
}
