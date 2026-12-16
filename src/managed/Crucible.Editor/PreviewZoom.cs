using System.Globalization;
using System.Numerics;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// How a UI preview shows its screen (ADR 0174): fitted to the view, or
/// zoomed and panned. The wheel zooms about the pointer, a middle-button
/// drag pans, and its toolbar group shows the zoom with Fit and 100% (one
/// screen pixel to one of the editor's). Shared by the layout and theme
/// editors' previews.
/// </summary>
internal sealed class PreviewZoom
{
    private const float Smallest = 0.05f, Largest = 16;
    private readonly UIElement _view;
    private readonly Func<Vector2> _screen;
    private readonly Label _percent = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 44 };
    private float? _zoom; // null: fitted
    private Vector2 _pan;
    private Vector2? _panFrom;

    /// <param name="view">The preview it places the screen in.</param>
    /// <param name="screen">The screen's size, in its units.</param>
    public PreviewZoom(UIElement view, Func<Vector2> screen)
    {
        _view = view;
        _screen = screen;
        _percent.ToolTip = "The preview's zoom: the wheel zooms, a middle-button drag pans";
        Button fit = new() { Text = "Fit", ToolTip = "Fit the screen to the preview" };
        fit.Clicked += _ => Fit();
        Button actual = new() { Text = "100%", ToolTip = "One screen pixel to one pixel of the editor" };
        actual.Clicked += _ => ActualSize();
        Bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        Bar.Add(_percent);
        Bar.Add(fit);
        Bar.Add(actual);
    }

    /// <summary>The toolbar group: the zoom, Fit, and 100%.</summary>
    public StackPanel Bar { get; }

    /// <summary>Whether it's fitted to the view, rather than zoomed.</summary>
    public bool IsFitted => _zoom is null;

    /// <summary>The zoom shown, in percent of the editor's pixels.</summary>
    public float Percent => Place().Scale * EditorScale * 100;

    private float EditorScale => _view.Root?.Scale ?? 1;

    /// <summary>Where the screen's top left sits in the view, and the screen's units to the view's.</summary>
    public (Vector2 Origin, float Scale) Place()
    {
        Vector2 size = _screen(), view = _view.ActualSize;
        float scale = _zoom ?? MathF.Max(MathF.Min((view.X - 16) / size.X, (view.Y - 16) / size.Y), 0.01f);
        return ((view - size * scale) / 2 + (_zoom is null ? Vector2.Zero : _pan), scale);
    }

    /// <summary>Fitted to the view again.</summary>
    public void Fit()
    {
        _zoom = null;
        _pan = Vector2.Zero;
        Changed();
    }

    /// <summary>One screen pixel to one of the editor's, centered.</summary>
    public void ActualSize()
    {
        _zoom = 1 / EditorScale;
        _pan = Vector2.Zero;
        Changed();
    }

    /// <summary>Zooms by a factor about a point in the view's own units (the pointer), keeping it still.</summary>
    public void ZoomAbout(Vector2 at, float factor)
    {
        (Vector2 origin, float scale) = Place();
        float zoomed = Math.Clamp(scale * factor, Smallest, Largest);
        Vector2 point = (at - origin) / scale; // on the screen
        Vector2 placed = at - point * zoomed;
        _zoom = zoomed;
        _pan = placed - (_view.ActualSize - _screen() * zoomed) / 2;
        Changed();
    }

    /// <summary>The preview's wheel: zooms about the pointer. True if it used it.</summary>
    public bool Wheel(PointerEvent e)
    {
        if (e.Wheel.Y == 0)
        {
            return false;
        }
        ZoomAbout(e.Position - new Vector2(_view.Bounds.X, _view.Bounds.Y), MathF.Pow(1.15f, e.Wheel.Y));
        return true;
    }

    /// <summary>A press: a middle-button one starts panning. True if it did.</summary>
    public bool Down(PointerEvent e)
    {
        if (e.Button != PointerButton.Middle)
        {
            return false;
        }
        if (_zoom is null)
        {
            _zoom = Place().Scale; // panning a fitted screen zooms it at the fitted size
        }
        _panFrom = e.Position;
        return true;
    }

    /// <summary>The pointer moved: pans while panning. True if it did.</summary>
    public bool Move(PointerEvent e)
    {
        if (_panFrom is not { } from)
        {
            return false;
        }
        _pan += e.Position - from;
        _panFrom = e.Position;
        Changed();
        return true;
    }

    /// <summary>A release: panning ends. True if it was panning.</summary>
    public bool Up(PointerEvent e)
    {
        if (_panFrom is null || e.Button != PointerButton.Middle)
        {
            return false;
        }
        _panFrom = null;
        return true;
    }

    /// <summary>Shows the zoom in the toolbar (a fitted zoom changes as the view does): called each frame.</summary>
    public void Tick()
    {
        string text = Percent.ToString("0", CultureInfo.InvariantCulture) + "%";
        if (_percent.Text != text)
        {
            _percent.Text = text;
        }
    }

    private void Changed()
    {
        Tick();
        _view.InvalidateVisual();
    }
}
