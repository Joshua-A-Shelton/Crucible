using System.Globalization;
using System.Numerics;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// How a UI preview shows its screen (ADRs 0174, 0175): fitted to the view,
/// or zoomed and panned. The wheel pans (Shift+wheel, or a trackpad,
/// sideways), Ctrl+wheel zooms about the pointer, a middle-button drag or
/// a drag with Space held pans, and its toolbar group shows the zoom with
/// Fit and 100% (one screen pixel to one of the editor's). The screen can't
/// be panned out of sight. Shared by the layout and theme editors'
/// previews, with their screen sizes.
/// </summary>
internal sealed class PreviewZoom
{
    private const float Smallest = 0.05f, Largest = 16;
    private const float WheelStep = 48, KeptInView = 48;

    /// <summary>The screen sizes a preview lays out at: fixed ones, the Game panel's, or Fill (the preview's own).</summary>
    internal static readonly string[] Sizes = ["1280 × 720", "1920 × 1080", "2560 × 1440", "1080 × 1920", "Game panel", "Fill"];

    /// <summary>Fill's index in <see cref="Sizes"/>: the UI laid out at the preview's own size, nothing around it.</summary>
    internal const int FillIndex = 5;

    /// <summary>The screen size a choice of <see cref="Sizes"/> means, in the screen's pixels.</summary>
    internal static Vector2 ScreenSize(int index, Shell shell, UIElement view) => index switch
    {
        0 => new Vector2(1280, 720),
        2 => new Vector2(2560, 1440),
        3 => new Vector2(1080, 1920),
        4 => shell.GameViewSize ?? new Vector2(1920, 1080),
        // The view less the fitted margin, at the editor's scale: fitted, it shows at 100%.
        FillIndex => Vector2.Max(Vector2.Round((view.ActualSize - new Vector2(16)) * (view.Root?.Scale ?? 1)), new Vector2(64)),
        _ => new Vector2(1920, 1080),
    };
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
        _percent.ToolTip = "The preview's zoom: Ctrl+wheel zooms; the wheel, a middle-button drag, or a drag with Space held pans";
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

    /// <summary>Space is held over the preview: a left drag pans.</summary>
    public bool SpaceHeld { get; set; }

    /// <summary>
    /// The preview's wheel: Ctrl+wheel zooms about the pointer; otherwise it
    /// pans, as a scroll view scrolls (Shift+wheel sideways). True if it used it.
    /// </summary>
    public bool Wheel(PointerEvent e)
    {
        Vector2 wheel = e.Wheel;
        if (wheel == Vector2.Zero)
        {
            return false;
        }
        if ((e.Modifiers & Platform.KeyModifiers.Ctrl) != 0)
        {
            if (wheel.Y != 0)
            {
                ZoomAbout(e.Position - new Vector2(_view.Bounds.X, _view.Bounds.Y), MathF.Pow(1.15f, wheel.Y));
            }
            return true;
        }
        if ((e.Modifiers & Platform.KeyModifiers.Shift) != 0 && wheel.X == 0)
        {
            wheel = new Vector2(wheel.Y, 0);
        }
        PanBy(new Vector2(-wheel.X, wheel.Y) * WheelStep);
        return true;
    }

    /// <summary>Moves the screen in the view, in the view's units; kept partly in sight.</summary>
    public void PanBy(Vector2 delta)
    {
        Hold();
        _pan += delta;
        Changed();
    }

    /// <summary>A press: a middle-button one, or a left one with Space held, starts panning. True if it did.</summary>
    public bool Down(PointerEvent e)
    {
        if (e.Button != PointerButton.Middle && !(e.Button == PointerButton.Left && SpaceHeld))
        {
            return false;
        }
        Hold();
        _panFrom = e.Position;
        return true;
    }

    // Panning a fitted screen keeps it at the fitted size, now zoomed.
    private void Hold() => _zoom ??= Place().Scale;

    /// <summary>The pointer moved: pans while panning. True if it did.</summary>
    public bool Move(PointerEvent e)
    {
        if (_panFrom is not { } from)
        {
            return false;
        }
        _panFrom = e.Position;
        PanBy(e.Position - from);
        return true;
    }

    /// <summary>A release: panning ends. True if it was panning.</summary>
    public bool Up(PointerEvent e)
    {
        if (_panFrom is null || e.Button is not (PointerButton.Middle or PointerButton.Left))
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
        // At least a corner of the screen stays in the view, so it can't be lost.
        if (_zoom is { } scale)
        {
            Vector2 view = _view.ActualSize, size = _screen() * scale;
            Vector2 centered = (view - size) / 2;
            Vector2 low = new Vector2(KeptInView) - size - centered, high = view - new Vector2(KeptInView) - centered;
            _pan = Vector2.Clamp(_pan, Vector2.Min(low, high), Vector2.Max(low, high));
        }
        Tick();
        _view.InvalidateVisual();
    }
}
