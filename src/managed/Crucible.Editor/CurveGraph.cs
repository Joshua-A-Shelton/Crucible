using System.Drawing;
using System.Globalization;
using System.Numerics;
using Crucible.Animation;
using Crucible.Platform;
using Crucible.Text;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>A line of a <see cref="CurveGraph"/> (ADR 0185): a curve with its name, its color, and how far its values go.</summary>
public sealed class CurveLine(string name, Vector4 color, float least, float most)
{
    public string Name { get; } = name;

    /// <summary>sRGB and alpha, as the theme's colors.</summary>
    public Vector4 Color { get; } = color;

    /// <summary>What its points' values are kept between.</summary>
    public float Least { get; } = least;

    public float Most { get; } = most;

    /// <summary>Its curve; set it, then <see cref="CurveGraph.Refresh"/>. Without points it's 1 throughout.</summary>
    public Curve Curve { get; set; }

    /// <summary>Whether it's drawn; its checkbox.</summary>
    public bool IsShown { get; set; } = true;
}

/// <summary>
/// Curves over a life, from 0 to 1, on one graph (ADR 0185), all in the same
/// units. Clicking a line's name or its points makes it the active one, drawn
/// bolder with its points: drag them, double-click where there's none to add
/// one, Delete to remove one, or type into the fields. A line without points
/// is flat at 1.
/// </summary>
public sealed class CurveGraph : UIElement
{
    /// <summary>Room left of the graph for its scale; a <see cref="ColorRampEditor"/> under it leaves the same, so times line up.</summary>
    public const float Gutter = 44;

    internal const float RightMargin = 12;

    private readonly DockPanel _page = new();
    private readonly WrappedRow _names = new();
    private readonly NumberField _time = new() { Minimum = 0, Maximum = 1, Step = 0.01, Width = 64, ToolTip = "The point's time: 0 at the start, 1 at the end" };
    private readonly NumberField _value = new() { Step = 0.01, Width = 72, ToolTip = "The point's value" };
    private readonly StackPanel _point = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly List<CurveLine> _lines = [];
    private readonly List<(Toggle Shown, Button Name)> _rows = [];
    private readonly List<Label> _labels = [];
    private readonly Plot _plot;
    private bool _showing;

    public CurveGraph()
    {
        _plot = new Plot(this);
        _point.Add(new Label("Time") { VerticalAlignment = VerticalAlignment.Center });
        _point.Add(_time);
        _point.Add(new Label("Value") { VerticalAlignment = VerticalAlignment.Center });
        _point.Add(_value);
        _time.ValueChanged += _ => TypePoint();
        _value.ValueChanged += _ => TypePoint();
        CurveHeader header = new(_names, _point) { Margin = new Thickness(0, 4, 0, 2) };
        DockPanel.SetDock(header, Dock.Top);
        _page.Add(header);
        _page.Add(_plot);
        AddChild(_page);
        Refresh();
    }

    public IReadOnlyList<CurveLine> Lines => _lines;

    /// <summary>The line clicks add points to; -1 for none.</summary>
    public int ActiveLine { get; private set; } = -1;

    /// <summary>The active line's selected point; -1 for none.</summary>
    public int SelectedPoint { get; private set; } = -1;

    /// <summary>Whether a point is being dragged: its changes are one edit until it's let go.</summary>
    public bool IsDragging => _plot.IsDragging;

    // Off for a curve named beside it: a component's own field.
    internal bool ShowsNames
    {
        get => _names.Visibility == Visibility.Visible;
        init => _names.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    // How much taller its names are for not fitting one row.
    internal float WrappedHeight => _names.Wrapped;

    // A line's name over the graph, for a component's drawer to mark.
    internal (Button Button, Label Label) NameOf(int line) => (_rows[line].Name, _labels[line]);

    /// <summary>A line's curve was changed here.</summary>
    public event Action<CurveLine>? CurveChanged;

    public void Add(CurveLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        int index = _lines.Count;
        _lines.Add(line);
        StackPanel row = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
        Toggle shown = new() { IsOn = line.IsShown, ToolTip = $"Show {line.Name}", VerticalAlignment = VerticalAlignment.Center };
        shown.Changed += toggle =>
        {
            line.IsShown = toggle.IsOn;
            Refresh();
        };
        StackPanel content = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
        content.Add(new UIElement { Width = 12, Height = 3, CornerRadii = new Vector4(1.5f), Background = line.Color, VerticalAlignment = VerticalAlignment.Center });
        Label label = new(line.Name) { VerticalAlignment = VerticalAlignment.Center };
        content.Add(label);
        _labels.Add(label);
        Button name = new() { Content = content, ToolTip = $"Edit {line.Name}", VerticalAlignment = VerticalAlignment.Center };
        name.Classes.Add("tool");
        name.Clicked += _ => Select(index);
        row.Add(shown);
        row.Add(name);
        _names.Add(row);
        _rows.Add((shown, name));
        if (ActiveLine < 0)
        {
            ActiveLine = 0;
        }
        Refresh();
    }

    /// <summary>Makes a line the active one (shown, if it wasn't), and one of its points the selected one.</summary>
    public void Select(int line, int point = -1)
    {
        ActiveLine = line >= 0 && line < _lines.Count ? line : -1;
        SelectedPoint = point;
        if (ActiveLine >= 0)
        {
            _lines[ActiveLine].IsShown = true;
        }
        Refresh();
    }

    /// <summary>Shows the lines as they are now, after setting their curves.</summary>
    public void Refresh()
    {
        ReadOnlySpan<CurvePoint> points = ActiveLine >= 0 ? _lines[ActiveLine].Curve.Points : default;
        if (SelectedPoint >= points.Length)
        {
            SelectedPoint = -1;
        }
        _showing = true;
        for (int i = 0; i < _rows.Count; ++i)
        {
            _rows[i].Shown.IsOn = _lines[i].IsShown;
            _rows[i].Name.Classes.Set("on", i == ActiveLine);
        }
        _point.Visibility = SelectedPoint >= 0 ? Visibility.Visible : Visibility.Hidden;
        if (SelectedPoint >= 0)
        {
            _value.Minimum = _lines[ActiveLine].Least;
            _value.Maximum = _lines[ActiveLine].Most;
            _time.Value = Math.Round(points[SelectedPoint].Time, 3);
            _value.Value = Math.Round(points[SelectedPoint].Value, 3);
        }
        _showing = false;
        _plot.InvalidateVisual();
    }

    /// <summary>Adds a point to the active line, or takes the one already at that time; the first also puts the ends at 1.</summary>
    public void AddPoint(float time, float value)
    {
        if (ActiveLine < 0)
        {
            return;
        }
        CurveLine line = _lines[ActiveLine];
        List<CurvePoint> points = [.. line.Curve.Points];
        CurvePoint added = new(Math.Clamp(time, 0, 1), Math.Clamp(value, line.Least, line.Most));
        if (points.Count == 0)
        {
            points.AddRange([new CurvePoint(0, Math.Clamp(1, line.Least, line.Most)), new CurvePoint(1, Math.Clamp(1, line.Least, line.Most))]);
        }
        int at = points.FindIndex(point => MathF.Abs(point.Time - added.Time) < 0.01f);
        if (at >= 0)
        {
            points[at] = points[at] with { Value = added.Value };
        }
        else
        {
            at = points.FindIndex(point => point.Time > added.Time);
            at = at < 0 ? points.Count : at;
            points.Insert(at, added);
        }
        SelectedPoint = at;
        Change(points);
    }

    /// <summary>Moves the selected point, no further than its neighbors.</summary>
    public void MovePoint(float time, float value)
    {
        if (SelectedPoint < 0 || ActiveLine < 0)
        {
            return;
        }
        CurveLine line = _lines[ActiveLine];
        List<CurvePoint> points = [.. line.Curve.Points];
        const float apart = 0.001f;
        float least = SelectedPoint > 0 ? points[SelectedPoint - 1].Time + apart : 0;
        float most = SelectedPoint < points.Count - 1 ? points[SelectedPoint + 1].Time - apart : 1;
        CurvePoint moved = new(MathF.Max(MathF.Min(time, most), least), Math.Clamp(value, line.Least, line.Most));
        if (moved != points[SelectedPoint] && least <= most)
        {
            points[SelectedPoint] = moved;
            Change(points);
        }
    }

    /// <summary>Removes the selected point; without any, the line is flat at 1 again.</summary>
    public void RemovePoint()
    {
        if (SelectedPoint < 0 || ActiveLine < 0)
        {
            return;
        }
        List<CurvePoint> points = [.. _lines[ActiveLine].Curve.Points];
        points.RemoveAt(SelectedPoint);
        SelectedPoint = -1;
        Change(points);
    }

    private void Change(List<CurvePoint> points)
    {
        CurveLine line = _lines[ActiveLine];
        line.Curve = new Curve([.. points]);
        Refresh();
        CurveChanged?.Invoke(line);
    }

    private void TypePoint()
    {
        if (!_showing)
        {
            MovePoint((float)_time.Value, (float)_value.Value);
        }
    }

    /// <summary>Where a time and value are in the plot, from this control's top left (the checks).</summary>
    internal Vector2 PositionOf(float time, float value) => _plot.At(time, value) + new Vector2(_plot.Bounds.X - Bounds.X, _plot.Bounds.Y - Bounds.Y);

    // The lines and their scale.
    private sealed class Plot : UIElement
    {
        private const float Reach = 7; // how near a press takes a point
        private const float TopMargin = 8, BottomMargin = 20;

        private readonly CurveGraph _graph;
        private readonly DrawnTexts _texts;
        private (float Least, float Most) _range = (0, 1);
        private Vector2 _grip; // from the point to where it was pressed
        private Vector2? _hover;

        public Plot(CurveGraph graph)
        {
            _graph = graph;
            _texts = new DrawnTexts(this);
            IsFocusable = true;
            ClipToBounds = true;
        }

        public bool IsDragging { get; private set; }

        private Vector2 PlotSize => new(MathF.Max(ActualSize.X - Gutter - RightMargin, 1), MathF.Max(ActualSize.Y - TopMargin - BottomMargin, 1));

        public Vector2 At(float time, float value) => new(Gutter + time * PlotSize.X,
            TopMargin + (_range.Most - value) / (_range.Most - _range.Least) * PlotSize.Y);

        private (float Time, float Value) From(Vector2 at) => ((at.X - Gutter) / PlotSize.X,
            _range.Most - (at.Y - TopMargin) / PlotSize.Y * (_range.Most - _range.Least));

        private Vector2 Local(PointerEvent e) => e.Position - new Vector2(Bounds.X, Bounds.Y);

        // Everything shown, with 0 and 1 always; held still while a point is
        // dragged, or it would move away from under the pointer.
        private void Fit()
        {
            if (IsDragging)
            {
                return;
            }
            float least = 0, most = 1;
            foreach (CurveLine line in _graph._lines.Where(line => line.IsShown))
            {
                foreach (CurvePoint point in line.Curve.Points)
                {
                    least = MathF.Min(least, point.Value);
                    most = MathF.Max(most, point.Value);
                }
            }
            float room = (most - least) * 0.08f;
            _range = (least < 0 ? least - room : least, most + room);
        }

        protected override void OnDraw(Canvas canvas)
        {
            Fit();
            Theme? theme = Shell.Current?.Theme;
            Vector4 grid = theme?.Color("divider") ?? new Vector4(0.2f, 0.2f, 0.2f, 1);
            Vector4 muted = theme?.Color("muted") ?? new Vector4(0.56f, 0.56f, 0.56f, 1);
            Vector4 text = theme?.Color("text") ?? Vector4.One;
            Vector4 back = theme?.Color("field") ?? new Vector4(0.1f, 0.1f, 0.1f, 1);
            _texts.Begin();
            canvas.FillRect(new Vector2(Gutter, TopMargin), PlotSize, back);
            float step = StepOf(_range.Most - _range.Least, PlotSize.Y / 28);
            for (float value = MathF.Ceiling(_range.Least / step) * step; value <= _range.Most; value += step)
            {
                float y = MathF.Round(At(0, value).Y);
                canvas.FillRect(new Vector2(Gutter, y), new Vector2(PlotSize.X, 1), grid);
                string label = (MathF.Abs(value) < step * 0.01f ? 0 : value).ToString("0.###", CultureInfo.InvariantCulture);
                Vector2 size = _texts.Measure(label);
                _texts.Draw(canvas, label, new Vector2(Gutter - 6 - size.X, y - size.Y * 0.5f), muted);
            }
            for (int i = 0; i <= 4; ++i)
            {
                float x = MathF.Round(At(i * 0.25f, 0).X);
                canvas.FillRect(new Vector2(x, TopMargin), new Vector2(1, PlotSize.Y), grid);
                string label = (i * 0.25f).ToString("0.##", CultureInfo.InvariantCulture);
                Vector2 size = _texts.Measure(label);
                _texts.Draw(canvas, label, new Vector2(x - size.X * 0.5f, TopMargin + PlotSize.Y + 3), muted);
            }
            canvas.PushClip(new Vector2(Gutter - 6, 0), new Vector2(PlotSize.X + 12, TopMargin + PlotSize.Y + 6));
            for (int i = 0; i < _graph._lines.Count; ++i)
            {
                if (_graph._lines[i].IsShown && i != _graph.ActiveLine)
                {
                    DrawLine(canvas, _graph._lines[i], 1.5f, 0.75f);
                }
            }
            if (_graph.ActiveLine >= 0 && _graph._lines[_graph.ActiveLine] is { IsShown: true } active)
            {
                DrawLine(canvas, active, 2.5f, 1);
                ReadOnlySpan<CurvePoint> points = active.Curve.Points;
                for (int i = 0; i < points.Length; ++i)
                {
                    Vector2 at = At(points[i].Time, points[i].Value);
                    bool selected = i == _graph.SelectedPoint;
                    float radius = selected ? 5.5f : 4.5f;
                    canvas.FillRect(at - new Vector2(radius + 2), new Vector2(radius * 2 + 4), back, radius + 2);
                    canvas.FillRect(at - new Vector2(radius), new Vector2(radius * 2), selected ? text : active.Color, radius);
                }
            }
            canvas.PopClip();
            DrawHover(canvas, theme, muted, text);
            _texts.End();
        }

        private void DrawLine(Canvas canvas, CurveLine line, float width, float opacity)
        {
            int segments = Math.Clamp((int)(PlotSize.X / 4), 16, 256);
            Vector2[] points = new Vector2[segments + 1];
            for (int i = 0; i <= segments; ++i)
            {
                float time = i / (float)segments;
                points[i] = At(time, line.Curve.Evaluate(time));
            }
            canvas.DrawPolyline(points, width, line.Color with { W = line.Color.W * opacity });
        }

        // Every line's value under the pointer.
        private void DrawHover(Canvas canvas, Theme? theme, Vector4 muted, Vector4 text)
        {
            if (_hover is not { } at || IsDragging || at.X < Gutter || at.X > Gutter + PlotSize.X)
            {
                return;
            }
            float time = From(at).Time;
            canvas.FillRect(new Vector2(MathF.Round(at.X), TopMargin), new Vector2(1, PlotSize.Y), muted with { W = 0.5f });
            List<(string Text, Vector4? Color)> rows = [(time.ToString("0.00", CultureInfo.InvariantCulture), null)];
            rows.AddRange(_graph._lines.Where(line => line.IsShown).Select(line =>
                ($"{line.Name} {line.Curve.Evaluate(time).ToString("0.##", CultureInfo.InvariantCulture)}", (Vector4?)line.Color)));
            float height = _texts.Measure("0").Y, wide = rows.Max(row => _texts.Measure(row.Text).X) + 30;
            Vector2 size = new(wide, rows.Count * height + 8);
            Vector2 corner = new(at.X + 12 + wide > ActualSize.X ? at.X - 12 - wide : at.X + 12, MathF.Min(TopMargin + 4, MathF.Max(ActualSize.Y - size.Y, 0)));
            canvas.FillRect(corner, size, theme?.Color("badge") ?? new Vector4(0, 0, 0, 0.85f), 3);
            for (int i = 0; i < rows.Count; ++i)
            {
                float y = corner.Y + 4 + i * height;
                if (rows[i].Color is { } color)
                {
                    canvas.FillRect(new Vector2(corner.X + 7, y + height * 0.5f - 1.5f), new Vector2(10, 3), color, 1.5f);
                }
                _texts.Draw(canvas, rows[i].Text, new Vector2(corner.X + (rows[i].Color is null ? 7 : 22), y), rows[i].Color is null ? muted : text);
            }
        }

        // 1, 2, or 5 times a power of ten: near `lines` of them in the range.
        private static float StepOf(float range, float lines)
        {
            float rough = range / MathF.Max(lines, 1), power = MathF.Pow(10, MathF.Floor(MathF.Log10(rough)));
            return power * (rough / power <= 1 ? 1 : rough / power <= 2 ? 2 : rough / power <= 5 ? 5 : 10);
        }

        // The point there, the active line's before the others'.
        private (int Line, int Point)? PointAt(Vector2 at)
        {
            (int Line, int Point)? best = null;
            float nearest = Reach + 2;
            foreach (int i in Enumerable.Range(0, _graph._lines.Count).OrderBy(i => i == _graph.ActiveLine ? 0 : 1))
            {
                if (!_graph._lines[i].IsShown || (best is not null && i != _graph.ActiveLine))
                {
                    continue;
                }
                ReadOnlySpan<CurvePoint> points = _graph._lines[i].Curve.Points;
                for (int j = 0; j < points.Length; ++j)
                {
                    float distance = Vector2.Distance(At(points[j].Time, points[j].Value), at);
                    if (distance < nearest)
                    {
                        (nearest, best) = (distance, (i, j));
                    }
                }
            }
            return best;
        }

        // The line passing there, for a press to make active.
        private int LineAt(Vector2 at)
        {
            float time = From(at).Time;
            int best = -1;
            float nearest = Reach;
            for (int i = 0; i < _graph._lines.Count; ++i)
            {
                float distance = MathF.Abs(At(time, _graph._lines[i].Curve.Evaluate(time)).Y - at.Y);
                if (_graph._lines[i].IsShown && distance < nearest)
                {
                    (nearest, best) = (distance, i);
                }
            }
            return best;
        }

        protected override void OnPointerDown(PointerEvent e)
        {
            Focus();
            e.Handled = true;
            if (e.Button != PointerButton.Left)
            {
                return;
            }
            Vector2 at = Local(e);
            if (PointAt(at) is { } found)
            {
                _graph.Select(found.Line, found.Point);
                CurvePoint point = _graph._lines[found.Line].Curve.Points[found.Point];
                _grip = At(point.Time, point.Value) - at;
                IsDragging = true;
            }
            else if (e.ClickCount == 2)
            {
                (float time, float value) = From(at);
                IsDragging = true; // it can be dragged on
                _grip = Vector2.Zero;
                _graph.AddPoint(time, value);
            }
            else
            {
                int line = LineAt(at);
                _graph.Select(line >= 0 ? line : _graph.ActiveLine);
            }
        }

        protected override void OnPointerMove(PointerEvent e)
        {
            Vector2 at = Local(e);
            _hover = at;
            if (IsDragging)
            {
                (float time, float value) = From(at + _grip);
                _graph.MovePoint(time, value);
                e.Handled = true;
            }
            InvalidateVisual();
        }

        protected override void OnPointerUp(PointerEvent e)
        {
            IsDragging = false;
            InvalidateVisual();
        }

        protected override void OnPointerLeave(PointerEvent e)
        {
            _hover = null;
            InvalidateVisual();
        }

        protected override void OnKeyDown(KeyEvent e)
        {
            if (e.Keycode == Keycode.Delete && _graph.SelectedPoint >= 0)
            {
                _graph.RemovePoint();
                e.Handled = true;
            }
        }

        protected override void OnDetached(UIRoot root)
        {
            IsDragging = false;
            _texts.Clear();
        }
    }
}

/// <summary>Text a control draws itself, kept shaped between draws; what a draw no longer uses is let go.</summary>
internal sealed class DrawnTexts(UIElement element)
{
    private readonly Dictionary<string, ShapedText> _texts = new(StringComparer.Ordinal);
    private readonly HashSet<string> _used = new(StringComparer.Ordinal);

    public void Begin() => _used.Clear();

    public Vector2 Measure(string text) => Shape(text)?.Size ?? Vector2.Zero;

    public void Draw(Canvas canvas, string text, Vector2 at, Vector4 color)
    {
        if (Shape(text) is { } layout)
        {
            canvas.DrawText(layout, new Vector2(MathF.Round(at.X), MathF.Round(at.Y)), color);
        }
    }

    public void End()
    {
        foreach (string stale in _texts.Keys.Where(text => !_used.Contains(text)).ToArray())
        {
            _texts[stale].Detach();
            _texts.Remove(stale);
        }
    }

    public void Clear()
    {
        foreach (ShapedText text in _texts.Values)
        {
            text.Detach();
        }
        _texts.Clear();
    }

    private TextLayout? Shape(string text)
    {
        if (!_texts.TryGetValue(text, out ShapedText? shaped))
        {
            _texts[text] = shaped = new ShapedText();
        }
        _used.Add(text);
        return shaped.Shape(element, GlyphRendering.Exact, text, 0);
    }
}

/// <summary>Its children side by side, going on in another row where they don't fit.</summary>
internal sealed class WrappedRow : Panel
{
    private const float Apart = 4, RowsApart = 2;

    /// <summary>What the rows after the first add to its height.</summary>
    public float Wrapped { get; private set; }

    protected override Vector2 MeasureCore(Vector2 available)
    {
        foreach (UIElement child in Children)
        {
            child.Measure(available);
        }
        (Vector2 size, float first) = Place(available.X, null);
        Wrapped = size.Y - first;
        return size;
    }

    protected override void ArrangeCore(RectangleF content) =>
        // As wide as it was measured for, however that was rounded.
        Place(content.Width + 0.5f, (child, at) =>
            child.Arrange(new RectangleF(content.X + at.X, content.Y + at.Y, child.DesiredSize.X, child.DesiredSize.Y)));

    private (Vector2 Size, float FirstRow) Place(float width, Action<UIElement, Vector2>? put)
    {
        float x = 0, y = 0, tall = 0, wide = 0, first = -1;
        foreach (UIElement child in Children)
        {
            if (x > 0 && x + child.DesiredSize.X > width)
            {
                first = first < 0 ? tall : first;
                (x, y, tall) = (0, y + tall + RowsApart, 0);
            }
            put?.Invoke(child, new Vector2(x, y));
            wide = MathF.Max(wide, x + child.DesiredSize.X);
            tall = MathF.Max(tall, child.DesiredSize.Y);
            x += child.DesiredSize.X + Apart;
        }
        return (new Vector2(wide, y + tall), first < 0 ? tall : first);
    }
}

/// <summary>
/// The row over a <see cref="CurveGraph"/> or a <see cref="ColorRampEditor"/>:
/// what's in it, and the chosen point's fields at the right, lined up with the
/// graph. Where there isn't the width for both, the fields are a row under.
/// </summary>
internal sealed class CurveHeader : UIElement
{
    private const float Apart = 8, RowsApart = 3;

    private readonly UIElement _start, _fields;

    public CurveHeader(UIElement start, UIElement fields)
    {
        _start = start;
        _fields = fields;
        AddChild(start);
        AddChild(fields);
    }

    private float Both => _start.DesiredSize.X + (_start.DesiredSize.X > 0 ? Apart : 0) + _fields.DesiredSize.X;

    protected override Vector2 MeasureCore(Vector2 available)
    {
        _start.Measure(available);
        _fields.Measure(available);
        return Both <= available.X
            ? new Vector2(Both, MathF.Max(_start.DesiredSize.Y, _fields.DesiredSize.Y))
            : new Vector2(MathF.Max(_start.DesiredSize.X, _fields.DesiredSize.X), _start.DesiredSize.Y + RowsApart + _fields.DesiredSize.Y);
    }

    protected override void ArrangeCore(RectangleF content)
    {
        // In line with the graph where that fits, else from edge to edge.
        const float around = CurveGraph.Gutter + CurveGraph.RightMargin;
        bool wide = Both + around <= content.Width;
        float left = content.X + (wide ? CurveGraph.Gutter : 0), right = content.X + content.Width - (wide ? CurveGraph.RightMargin : 0);
        bool one = Both <= content.Width;
        float height = one ? content.Height : _start.DesiredSize.Y, width = _fields.DesiredSize.X;
        _start.Arrange(new RectangleF(left, content.Y, _start.DesiredSize.X, height));
        _fields.Arrange(one
            ? new RectangleF(right - width, content.Y, width, height)
            : new RectangleF(left, content.Y + height + RowsApart, width, _fields.DesiredSize.Y));
    }
}
