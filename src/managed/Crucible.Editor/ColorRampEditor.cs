using System.Numerics;
using Crucible.Animation;
using Crucible.Platform;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// A color over a life, from 0 to 1 (ADR 0185): a strip of it, with its stops
/// under it. Click a stop to choose it, drag it to move it, double-click the
/// strip to add one, Delete to remove one; the chosen one's color and time
/// are beside. Without stops it's white. Under a <see cref="CurveGraph"/>,
/// their times line up.
/// </summary>
public sealed class ColorRampEditor : UIElement
{
    private readonly Strip _strip;
    private readonly NumberField _time = new() { Minimum = 0, Maximum = 1, Step = 0.01, Width = 64, ToolTip = "The color's time: 0 at the start, 1 at the end" };
    private readonly ColorField _color = new() { HasAlpha = false, Width = 64, ToolTip = "The chosen color" };
    private readonly StackPanel _stop = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly Label _name = new("Color") { VerticalAlignment = VerticalAlignment.Center };
    private bool _showing;

    public ColorRampEditor()
    {
        _strip = new Strip(this);
        _stop.Add(new Label("Time") { VerticalAlignment = VerticalAlignment.Center });
        _stop.Add(_time);
        _stop.Add(_color);
        _time.ValueChanged += _ =>
        {
            if (!_showing)
            {
                MoveStop((float)_time.Value);
            }
        };
        _color.ColorChanged += field =>
        {
            if (!_showing)
            {
                SetColor(new Vector3(Srgb(field.Color.X), Srgb(field.Color.Y), Srgb(field.Color.Z)));
            }
        };
        CurveHeader header = new(_name, _stop) { Margin = new Thickness(0, 2, 0, 2) };
        DockPanel page = new();
        DockPanel.SetDock(header, Dock.Top);
        page.Add(header);
        page.Add(_strip);
        AddChild(page);
        Refresh();
    }

    // Off for a ramp named beside it: a component's own field.
    internal bool ShowsName
    {
        get => _name.Visibility == Visibility.Visible;
        init => _name.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    internal Label NameLabel => _name;

    /// <summary>The colors; setting them doesn't raise <see cref="RampChanged"/>.</summary>
    public ColorRamp Ramp
    {
        get;
        set
        {
            field = value;
            Refresh();
        }
    }

    /// <summary>The chosen stop; -1 for none.</summary>
    public int SelectedStop { get; private set; } = -1;

    /// <summary>Whether a stop is being dragged: its changes are one edit until it's let go.</summary>
    public bool IsDragging => _strip.IsDragging;

    /// <summary>The colors were changed here.</summary>
    public event Action<ColorRampEditor>? RampChanged;

    public void Select(int stop)
    {
        SelectedStop = stop;
        Refresh();
    }

    /// <summary>Adds a stop of the color already there, so nothing changes until it does; the first also marks the ends.</summary>
    public void AddStop(float time)
    {
        time = Math.Clamp(time, 0, 1);
        List<ColorStop> stops = [.. Ramp.Stops];
        ColorStop added = new(time, Ramp.Evaluate(time));
        if (stops.Count == 0)
        {
            stops.AddRange([new ColorStop(0, Vector3.One), new ColorStop(1, Vector3.One)]);
        }
        int at = stops.FindIndex(stop => MathF.Abs(stop.Time - time) < 0.01f);
        if (at < 0)
        {
            at = stops.FindIndex(stop => stop.Time > time);
            at = at < 0 ? stops.Count : at;
            stops.Insert(at, added);
        }
        SelectedStop = at;
        Change(stops);
    }

    /// <summary>Moves the chosen stop, no further than its neighbors.</summary>
    public void MoveStop(float time)
    {
        ReadOnlySpan<ColorStop> stops = Ramp.Stops;
        if (SelectedStop < 0)
        {
            return;
        }
        const float apart = 0.001f;
        float least = SelectedStop > 0 ? stops[SelectedStop - 1].Time + apart : 0;
        float most = SelectedStop < stops.Length - 1 ? stops[SelectedStop + 1].Time - apart : 1;
        float moved = MathF.Max(MathF.Min(time, most), least);
        if (moved != stops[SelectedStop].Time && least <= most)
        {
            List<ColorStop> changed = [.. stops];
            changed[SelectedStop] = changed[SelectedStop] with { Time = moved };
            Change(changed);
        }
    }

    /// <summary>The chosen stop's color, in sRGB from 0 to 1.</summary>
    public void SetColor(Vector3 color)
    {
        if (SelectedStop >= 0)
        {
            List<ColorStop> changed = [.. Ramp.Stops];
            changed[SelectedStop] = changed[SelectedStop] with { Color = Vector3.Clamp(color, Vector3.Zero, Vector3.One) };
            Change(changed);
        }
    }

    /// <summary>Removes the chosen stop; without any it's white again.</summary>
    public void RemoveStop()
    {
        if (SelectedStop >= 0)
        {
            List<ColorStop> changed = [.. Ramp.Stops];
            changed.RemoveAt(SelectedStop);
            SelectedStop = -1;
            Change(changed);
        }
    }

    private void Change(List<ColorStop> stops)
    {
        Ramp = new ColorRamp([.. stops]);
        RampChanged?.Invoke(this);
    }

    private void Refresh()
    {
        ReadOnlySpan<ColorStop> stops = Ramp.Stops;
        if (SelectedStop >= stops.Length)
        {
            SelectedStop = -1;
        }
        _showing = true;
        _stop.Visibility = SelectedStop >= 0 ? Visibility.Visible : Visibility.Hidden;
        if (SelectedStop >= 0)
        {
            Vector3 color = stops[SelectedStop].Color;
            Vector4 linear = new(ColorPicker.ToLinear(color.X), ColorPicker.ToLinear(color.Y), ColorPicker.ToLinear(color.Z), 1);
            _time.Value = Math.Round(stops[SelectedStop].Time, 3);
            if (Vector4.Distance(_color.Color, linear) > 1e-4f)
            {
                _color.Color = linear;
            }
        }
        _showing = false;
        _strip.InvalidateVisual();
    }

    private static float Srgb(float linear) => Math.Clamp(ColorPicker.ToSrgb(linear), 0, 1);

    private sealed class Strip : UIElement
    {
        private const float BandHeight = 16, StopSize = 12;

        private readonly ColorRampEditor _editor;
        private float _grip;

        public Strip(ColorRampEditor editor)
        {
            _editor = editor;
            IsFocusable = true;
            Height = BandHeight + StopSize + 6;
        }

        public bool IsDragging { get; private set; }

        private float Wide => MathF.Max(ActualSize.X - CurveGraph.Gutter - CurveGraph.RightMargin, 1);

        private float X(float time) => CurveGraph.Gutter + time * Wide;

        private float TimeAt(PointerEvent e) => (e.Position.X - Bounds.X - CurveGraph.Gutter) / Wide;

        protected override void OnDraw(Canvas canvas)
        {
            Theme? theme = Shell.Current?.Theme;
            Vector4 edge = theme?.Color("edge") ?? new Vector4(0.24f, 0.24f, 0.24f, 1), text = theme?.Color("text") ?? Vector4.One;
            // Blended in sRGB, as particles' colors are: in short pieces of one color each.
            int pieces = Math.Clamp((int)(Wide / 3), 1, 256);
            for (int i = 0; i < pieces; ++i)
            {
                float from = MathF.Round(X(i / (float)pieces)), to = MathF.Round(X((i + 1) / (float)pieces));
                canvas.FillRect(new Vector2(from, 0), new Vector2(to - from, BandHeight), new Vector4(_editor.Ramp.Evaluate((i + 0.5f) / pieces), 1));
            }
            canvas.StrokeRect(new Vector2(CurveGraph.Gutter, 0), new Vector2(Wide, BandHeight), edge, 1);
            ReadOnlySpan<ColorStop> stops = _editor.Ramp.Stops;
            for (int i = 0; i < stops.Length; ++i)
            {
                Vector2 at = new(MathF.Round(X(stops[i].Time)) - StopSize * 0.5f, BandHeight + 3);
                bool selected = i == _editor.SelectedStop;
                canvas.FillRect(at, new Vector2(StopSize), new Vector4(stops[i].Color, 1), 3);
                canvas.StrokeRect(at, new Vector2(StopSize), selected ? text : edge, selected ? 2 : 1, new Vector4(3));
            }
        }

        protected override void OnPointerDown(PointerEvent e)
        {
            Focus();
            e.Handled = true;
            if (e.Button != PointerButton.Left)
            {
                return;
            }
            float x = e.Position.X - Bounds.X;
            int best = -1;
            float nearest = StopSize * 0.5f + 2;
            ReadOnlySpan<ColorStop> stops = _editor.Ramp.Stops;
            for (int i = 0; i < stops.Length; ++i)
            {
                if (MathF.Abs(X(stops[i].Time) - x) < nearest)
                {
                    (nearest, best) = (MathF.Abs(X(stops[i].Time) - x), i);
                }
            }
            if (best >= 0)
            {
                _grip = X(stops[best].Time) - x;
                _editor.Select(best);
                IsDragging = true;
            }
            else if (e.ClickCount == 2)
            {
                IsDragging = true;
                _grip = 0;
                _editor.AddStop(TimeAt(e));
            }
            else
            {
                _editor.Select(-1);
            }
        }

        protected override void OnPointerMove(PointerEvent e)
        {
            if (IsDragging)
            {
                _editor.MoveStop(TimeAt(e) + _grip / Wide);
                e.Handled = true;
            }
        }

        protected override void OnPointerUp(PointerEvent e) => IsDragging = false;

        protected override void OnKeyDown(KeyEvent e)
        {
            if (e.Keycode == Keycode.Delete && _editor.SelectedStop >= 0)
            {
                _editor.RemoveStop();
                e.Handled = true;
            }
        }

        protected override void OnDetached(UIRoot root) => IsDragging = false;
    }
}
