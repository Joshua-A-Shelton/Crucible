using System.Globalization;
using System.Numerics;
using Crucible.Platform;
using Crucible.Text;
using Crucible.UI;
using ProfilerApi = Crucible.Profiler.Api;

namespace Crucible.Editor;

/// <summary>
/// The Profiler (ADR 0180): while it's open, every frame is recorded and the
/// last ten seconds kept. A strip of frame times on top (click one to see
/// it); below, the timeline: a track per thread (the main thread, the job
/// workers) and per GPU queue, each scope a bar under the one it ran in.
/// Wheel zooms, dragging pans, clicking a bar selects it. Pause stops
/// recording, so a frame can be looked at; the memory column shows each
/// subsystem's memory and .NET's heap, now and at their peak.
/// </summary>
public sealed class ProfilerPanel : EditorPanel
{
    private readonly ulong[] _taken = new ulong[3 * 4096];
    private readonly Toggle _pause = EditorIcons.Toggle("pause", "Pause: stop recording and look at what was");
    private readonly Button _latest = EditorIcons.Button("skip-forward", "Follow the latest frame");
    private readonly Label _frameText = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Label _selectedText = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
    private readonly StackPanel _memory = new() { Spacing = 2 };
    private readonly Dictionary<uint, string> _names = [];
    private readonly List<string> _threadNames = [];
    private readonly MemoryRow[] _memoryRows;
    private int _attached;
    private long _lastTrim;
    private long _lastMemory;

    public ProfilerPanel() : base("Profiler", "Profiler")
    {
        Graph = new FrameGraph(this);
        Timeline = new TimelineView(this);
        _pause.Changed += toggle =>
        {
            Diagnostics.Profiler.SetRecording(!toggle.IsOn && _attached > 0);
            if (!toggle.IsOn)
            {
                Timeline.Follow();
            }
        };
        _latest.Clicked += _ => Timeline.Follow();
        _frameText.Classes.Add("frame-time");
        _selectedText.Classes.Add("muted");

        StackPanel left = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
        left.Add(_pause);
        left.Add(_latest);
        left.Add(_frameText);
        DockPanel tools = new();
        tools.Classes.Add("viewport-tools");
        DockPanel.SetDock(left, Dock.Left);
        tools.Add(left);
        tools.Add(_selectedText);

        string[] tags = Enum.GetNames<MemoryTag>().Where(name => name != nameof(MemoryTag.Count)).ToArray();
        _memoryRows = new MemoryRow[tags.Length + 2];
        Label memoryTitle = new("Memory (now / peak)");
        memoryTitle.Classes.Add("muted");
        _memory.Add(memoryTitle);
        for (int i = 0; i < _memoryRows.Length; ++i)
        {
            string name = i < tags.Length ? tags[i] : i == tags.Length ? ".NET heap" : "Total";
            _memoryRows[i] = new MemoryRow(name);
            _memory.Add(_memoryRows[i].Row);
        }
        ScrollView memory = new() { Content = _memory, Padding = new Thickness(6, 4, 6, 4), Width = 230 };

        DockPanel page = new();
        DockPanel.SetDock(tools, Dock.Top);
        DockPanel.SetDock(Graph, Dock.Top);
        DockPanel.SetDock(memory, Dock.Right);
        page.Add(tools);
        page.Add(Graph);
        page.Add(memory);
        page.Add(Timeline);
        AddChild(page);
    }

    internal ProfilerHistory History { get; } = new();

    internal FrameGraph Graph { get; }

    internal TimelineView Timeline { get; }

    /// <summary>Whether recording is paused.</summary>
    internal bool IsPaused => _pause.IsOn;

    /// <summary>Pauses or resumes recording (the checks; the button does the same).</summary>
    internal void SetPaused(bool paused) => _pause.IsOn = paused;

    protected override void OnAttached(UIRoot root)
    {
        // Open while attached: a tab moved between groups is detached and
        // attached again.
        if (_attached++ == 0 && !_pause.IsOn)
        {
            Diagnostics.Profiler.SetRecording(true);
        }
    }

    protected override void OnDetached(UIRoot root)
    {
        if (--_attached == 0)
        {
            Diagnostics.Profiler.SetRecording(false);
        }
    }

    public override void Tick()
    {
        if (Diagnostics.Profiler.IsRecording)
        {
            Take();
        }
        long now = Environment.TickCount64;
        if (now - _lastTrim > 1000)
        {
            _lastTrim = now;
            History.Trim();
        }
        if (now - _lastMemory > 250)
        {
            _lastMemory = now;
            SampleMemory();
        }
        Timeline.Update();
        _frameText.Text = FrameSummary();
        _selectedText.Text = Timeline.Selected is { } selected ? Describe(selected.Sample, selected.Thread) : "";
        Graph.InvalidateVisual();
        Timeline.InvalidateVisual();
    }

    /// <summary>Takes what the core recorded since the last frame.</summary>
    internal void Take()
    {
        uint count;
        do
        {
            count = ProfilerApi.TakeEvents(_taken);
            History.AddEvents(_taken.AsSpan(0, (int)count));
        }
        while (count >= _taken.Length - 2);
        do
        {
            count = ProfilerApi.TakeFrames(_taken);
            History.AddFrames(_taken.AsSpan(0, (int)count));
        }
        while (count == _taken.Length);
    }

    internal string NameOf(uint id)
    {
        if (!_names.TryGetValue(id, out string? name))
        {
            name = id == 0 ? "?" : ProfilerApi.NameText(id);
            _names[id] = name;
        }
        return name;
    }

    internal string ThreadNameOf(int index)
    {
        while (_threadNames.Count <= index)
        {
            _threadNames.Add("");
        }
        if (_threadNames[index].Length == 0 || _threadNames[index].StartsWith("Thread", StringComparison.Ordinal))
        {
            // "Main" may be named after its first events.
            _threadNames[index] = ProfilerApi.ThreadName((uint)index);
        }
        return _threadNames[index];
    }

    internal static string Duration(double ns) =>
        ns >= 1e6 ? (ns / 1e6).ToString("0.00 'ms'", CultureInfo.InvariantCulture)
        : (ns / 1e3).ToString("0.0 'µs'", CultureInfo.InvariantCulture);

    internal string Describe(ProfilerSample sample, int thread) =>
        $"{NameOf(sample.Name)}: {Duration(sample.End - sample.Begin)} on {ThreadNameOf(thread)}";

    // The frame the timeline shows, or the newest finished one.
    private string FrameSummary()
    {
        IReadOnlyList<ulong> frames = History.Frames;
        int frame = Timeline.ShownFrame;
        if (frame < 0 || History.FrameEnd(frame) is not { } end)
        {
            return frames.Count == 0 ? (Diagnostics.Profiler.IsRecording ? "Waiting for a frame" : "Paused") : "";
        }
        string text = $"Frame {Duration(end - frames[frame])}";
        if (GpuTime(frames[frame], end) is { } gpu)
        {
            text += $", GPU {Duration(gpu)}";
        }
        ulong dropped = ProfilerApi.DroppedEvents();
        return dropped > 0 ? $"{text} ({dropped} events lost)" : text;
    }

    // The GPU's busy time in a frame: its tracks' passes overlapping it.
    internal double? GpuTime(ulong start, ulong end)
    {
        double busy = 0;
        bool any = false;
        for (int t = 0; t < History.ThreadCount; ++t)
        {
            if (!ThreadNameOf(t).StartsWith("GPU", StringComparison.Ordinal))
            {
                continue;
            }
            IReadOnlyList<ProfilerSample> samples = History.Thread(t);
            for (int i = ProfilerHistory.FirstEndingAtOrAfter(samples, start); i < samples.Count && samples[i].Begin < end; ++i)
            {
                any = true;
                busy += Math.Min(samples[i].End, end) - Math.Max(samples[i].Begin, start);
            }
        }
        return any ? busy : null;
    }

    private void SampleMemory()
    {
        ulong total = 0;
        int tags = _memoryRows.Length - 2;
        for (int i = 0; i < tags; ++i)
        {
            ulong bytes = Crucible.Api.MemoryUsage((MemoryTag)i).Bytes;
            total += bytes;
            _memoryRows[i].Show(bytes);
        }
        ulong managed = (ulong)GC.GetTotalMemory(false);
        _memoryRows[tags].Show(managed);
        _memoryRows[tags + 1].Show(total + managed);
    }

    private static string Megabytes(ulong bytes) =>
        (bytes / (1024.0 * 1024.0)).ToString(bytes < 10 * 1024 * 1024 ? "0.00" : "0.0", CultureInfo.InvariantCulture);

    // A memory line: the name, then now / peak in megabytes.
    private sealed class MemoryRow
    {
        private readonly Label _value = new() { HorizontalAlignment = HorizontalAlignment.End };
        private ulong _peak;

        public MemoryRow(string name)
        {
            Label label = new(name);
            DockPanel.SetDock(_value, Dock.Right);
            Row.Add(_value);
            Row.Add(label);
        }

        public DockPanel Row { get; } = new();

        public void Show(ulong bytes)
        {
            _peak = Math.Max(_peak, bytes);
            _value.Text = $"{Megabytes(bytes)} / {Megabytes(_peak)} MB";
        }
    }

    /// <summary>The frames' times, newest at the right; a click shows that frame.</summary>
    internal sealed class FrameGraph : UIElement
    {
        private const float BarWidth = 3, Gap = 1, GraphHeight = 56;
        private readonly ProfilerPanel _panel;
        private readonly ShapedText _sixty = new(), _thirty = new();

        public FrameGraph(ProfilerPanel panel)
        {
            _panel = panel;
            Height = GraphHeight;
            ClipToBounds = true;
        }

        // The frame under an x, or -1.
        internal int FrameAt(float x)
        {
            IReadOnlyList<ulong> frames = _panel.History.Frames;
            int finished = frames.Count - 1; // the newest is still running
            int frame = finished - 1 - (int)((ActualSize.X - x) / (BarWidth + Gap));
            return frame >= 0 && frame < finished ? frame : -1;
        }

        protected override void OnDraw(Canvas canvas)
        {
            Vector2 size = ActualSize;
            canvas.FillRect(Vector2.Zero, size, Shell.ThemeColor("field"));
            Vector4 bar = Shell.ThemeColor("muted"), accent = Shell.ThemeColor("accent"), line = Shell.ThemeColor("divider");
            // Up to 50 ms: 60 and 30 frames a second as guides.
            const double top = 50e6;
            float Y(double ns) => size.Y - (float)(Math.Min(ns, top) / top) * (size.Y - 2);
            foreach ((double ns, ShapedText text, string label) in new[] { (1e9 / 60, _sixty, "60 fps"), (1e9 / 30, _thirty, "30 fps") })
            {
                float y = MathF.Round(Y(ns));
                canvas.FillRect(new Vector2(0, y), new Vector2(size.X, 1), line);
                if (text.Shape(this, GlyphRendering.Exact, label, 0) is { } layout)
                {
                    canvas.DrawText(layout, new Vector2(size.X - layout.Size.X - 4, y - layout.Size.Y), line);
                }
            }
            IReadOnlyList<ulong> frames = _panel.History.Frames;
            int shown = (int)(size.X / (BarWidth + Gap));
            int finished = frames.Count - 1;
            int first = Math.Max(0, finished - shown);
            int selected = _panel.Timeline.ShownFrame;
            for (int i = first; i < finished; ++i)
            {
                double ns = frames[i + 1] - frames[i];
                float x = size.X - (finished - i) * (BarWidth + Gap);
                float y = Y(ns);
                canvas.FillRect(new Vector2(x, y), new Vector2(BarWidth, size.Y - y), i == selected ? accent : bar);
            }
        }

        protected override void OnPointerDown(PointerEvent e)
        {
            if (e.Button != PointerButton.Left)
            {
                return;
            }
            e.Handled = true;
            int frame = FrameAt(e.Position.X - Bounds.X);
            if (frame >= 0)
            {
                _panel.Timeline.ShowFrame(frame);
            }
        }

        protected override void OnDetached(UIRoot root)
        {
            _sixty.Detach();
            _thirty.Detach();
        }
    }

    /// <summary>
    /// The timeline: a track per thread, its scopes as bars, each row one
    /// level deeper. Follows the newest finished frame until it's zoomed,
    /// dragged, or a frame is picked.
    /// </summary>
    internal sealed class TimelineView : UIElement
    {
        private const float Gutter = 112, Ruler = 18, RowHeight = 18, TrackGap = 6;

        // Bars take these, by name, so a name keeps its color.
        private static readonly Vector4[] _colors =
        [
            new(0.55f, 0.71f, 0.93f, 1), new(0.60f, 0.82f, 0.62f, 1), new(0.95f, 0.75f, 0.50f, 1),
            new(0.80f, 0.66f, 0.92f, 1), new(0.93f, 0.62f, 0.66f, 1), new(0.55f, 0.84f, 0.84f, 1),
            new(0.90f, 0.84f, 0.52f, 1), new(0.75f, 0.75f, 0.78f, 1),
        ];

        private readonly ProfilerPanel _panel;
        private readonly Dictionary<string, ShapedText> _texts = new(StringComparer.Ordinal);
        private readonly HashSet<string> _used = new(StringComparer.Ordinal);
        private double _start, _end;     // the view, in profiler nanoseconds
        private float _scroll;           // vertical, in pixels
        private bool _following = true;
        private bool _dragging, _dragged;
        private Vector2 _last, _pointer = new(-1);

        public TimelineView(ProfilerPanel panel)
        {
            _panel = panel;
            IsFocusable = true;
            ClipToBounds = true;
        }

        /// <summary>The frame the view starts in, or -1.</summary>
        internal int ShownFrame { get; private set; } = -1;

        /// <summary>The bar clicked last, and its thread.</summary>
        internal (ProfilerSample Sample, int Thread)? Selected { get; private set; }

        internal bool IsFollowing => _following;

        internal (double Start, double End) View => (_start, _end);

        /// <summary>Follows the newest finished frame again.</summary>
        internal void Follow()
        {
            _following = true;
            Update();
        }

        /// <summary>Shows a frame whole, and stops following.</summary>
        internal void ShowFrame(int frame)
        {
            ProfilerHistory history = _panel.History;
            if (frame < 0 || frame >= history.Frames.Count || history.FrameEnd(frame) is not { } end)
            {
                return;
            }
            _following = false;
            Frame(history.Frames[frame], end);
            ShownFrame = frame;
        }

        // A frame, with a little room on each side.
        private void Frame(ulong start, ulong end)
        {
            double margin = (end - start) * 0.02;
            _start = start - margin;
            _end = end + margin;
        }

        internal void Update()
        {
            ProfilerHistory history = _panel.History;
            int finished = history.Frames.Count - 2;
            if (_following && finished >= 0)
            {
                Frame(history.Frames[finished], history.Frames[finished + 1]);
            }
            ShownFrame = history.Frames.Count == 0 ? -1 : history.FrameAt((ulong)Math.Max(0, (_start + _end) / 2));
        }

        // The tracks with anything kept: the main thread, the GPU's, the workers, then the rest.
        private List<int> Tracks()
        {
            ProfilerHistory history = _panel.History;
            List<int> tracks = [];
            for (int t = 0; t < history.ThreadCount; ++t)
            {
                if (history.Thread(t).Count > 0)
                {
                    tracks.Add(t);
                }
            }
            // Workers by number, then other threads as they came.
            (int Group, int Number) Order(int t)
            {
                string name = _panel.ThreadNameOf(t);
                return name == "Main" ? (0, 0)
                    : name.StartsWith("GPU", StringComparison.Ordinal) ? (1, t)
                    : name.StartsWith("Worker ", StringComparison.Ordinal) && int.TryParse(name.AsSpan(7), out int worker) ? (2, worker)
                    : (3, t);
            }
            return [.. tracks.OrderBy(Order)];
        }

        // The deepest row a track uses in view.
        private int Depth(IReadOnlyList<ProfilerSample> samples)
        {
            int depth = 0;
            for (int i = ProfilerHistory.FirstEndingAtOrAfter(samples, (ulong)Math.Max(0, _start)); i < samples.Count; ++i)
            {
                if (samples[i].Begin <= _end)
                {
                    depth = Math.Max(depth, samples[i].Depth);
                }
            }
            return depth;
        }

        private float X(double ns) => Gutter + (float)((ns - _start) / (_end - _start) * (ActualSize.X - Gutter));

        private double Time(float x) => _start + (x - Gutter) / (ActualSize.X - Gutter) * (_end - _start);

        /// <summary>The bar under a point in the view, and its thread.</summary>
        internal (ProfilerSample Sample, int Thread)? SampleAt(Vector2 local)
        {
            if (local.X < Gutter || _end <= _start)
            {
                return null;
            }
            double time = Time(local.X);
            double slop = (_end - _start) / (ActualSize.X - Gutter) * 2; // two pixels
            float y = Ruler - _scroll;
            foreach (int t in Tracks())
            {
                IReadOnlyList<ProfilerSample> samples = _panel.History.Thread(t);
                int depth = Depth(samples);
                float height = (depth + 1) * RowHeight;
                if (local.Y >= y && local.Y < y + height)
                {
                    int row = (int)((local.Y - y) / RowHeight);
                    (ProfilerSample, int)? best = null;
                    for (int i = ProfilerHistory.FirstEndingAtOrAfter(samples, (ulong)Math.Max(0, time - slop)); i < samples.Count; ++i)
                    {
                        ProfilerSample sample = samples[i];
                        if (sample.Depth == row && sample.Begin <= time + slop && sample.End + slop >= time)
                        {
                            best = (sample, t);
                            break;
                        }
                    }
                    return best;
                }
                y += height + TrackGap;
            }
            return null;
        }

        /// <summary>The middle of a sample's bar in the window, or null if it isn't in view (the checks).</summary>
        internal Vector2? PointOf(ProfilerSample sample, int thread)
        {
            float y = Ruler - _scroll;
            foreach (int t in Tracks())
            {
                int depth = Depth(_panel.History.Thread(t));
                if (t == thread)
                {
                    float x = (Math.Max(X(sample.Begin), Gutter) + Math.Min(X(sample.End), ActualSize.X)) / 2;
                    float middle = y + sample.Depth * RowHeight + RowHeight / 2;
                    return x < Gutter || x > ActualSize.X || middle < Ruler || middle > ActualSize.Y
                        ? null
                        : new Vector2(Bounds.X + x, Bounds.Y + middle);
                }
                y += (depth + 1) * RowHeight + TrackGap;
            }
            return null;
        }

        protected override void OnDraw(Canvas canvas)
        {
            Vector2 size = ActualSize;
            Vector4 field = Shell.ThemeColor("field"), text = Shell.ThemeColor("text"), muted = Shell.ThemeColor("muted");
            Vector4 divider = Shell.ThemeColor("divider"), accent = Shell.ThemeColor("accent"), panel = Shell.ThemeColor("panel");
            Vector4 onBar = new(0.08f, 0.08f, 0.1f, 1);
            canvas.FillRect(Vector2.Zero, size, field);
            _used.Clear();
            ProfilerHistory history = _panel.History;
            if (history.Frames.Count < 2 || _end <= _start)
            {
                Text(canvas, Diagnostics.Profiler.IsRecording ? "Recording; the first frames are on their way." : "Paused.",
                    new Vector2(12, 12), muted);
                Forget();
                return;
            }

            // Frame starts, faint, across every track.
            for (int f = Math.Max(0, history.FrameAt((ulong)Math.Max(0, _start))); f < history.Frames.Count && history.Frames[f] <= _end; ++f)
            {
                float x = MathF.Round(X(history.Frames[f]));
                if (x >= Gutter)
                {
                    canvas.FillRect(new Vector2(x, Ruler), new Vector2(1, size.Y - Ruler), divider);
                }
            }

            float y = Ruler - _scroll;
            List<int> tracks = Tracks();
            (ProfilerSample Sample, int Thread)? hovered = _pointer.X >= 0 ? SampleAt(_pointer) : null;
            Span<float> lastXs = stackalloc float[64];
            canvas.PushClip(new Vector2(0, Ruler), new Vector2(size.X, Math.Max(0, size.Y - Ruler)));
            foreach (int t in tracks)
            {
                IReadOnlyList<ProfilerSample> samples = history.Thread(t);
                int depth = Depth(samples);
                float height = (depth + 1) * RowHeight;
                if (y + height >= Ruler && y <= size.Y)
                {
                    canvas.PushClip(new Vector2(Gutter, y), new Vector2(Math.Max(0, size.X - Gutter), height));
                    // Bars thinner than a pixel at the same spot are drawn once.
                    Span<float> lastX = lastXs[..Math.Min(depth + 1, lastXs.Length)];
                    lastX.Fill(float.MinValue);
                    for (int i = ProfilerHistory.FirstEndingAtOrAfter(samples, (ulong)Math.Max(0, _start)); i < samples.Count; ++i)
                    {
                        ProfilerSample sample = samples[i];
                        if (sample.Begin > _end || sample.Depth >= lastX.Length)
                        {
                            continue;
                        }
                        float x0 = X(sample.Begin), x1 = X(sample.End);
                        float width = x1 - x0;
                        if (width < 1)
                        {
                            if (MathF.Floor(x0) == lastX[sample.Depth])
                            {
                                continue;
                            }
                            lastX[sample.Depth] = MathF.Floor(x0);
                            width = 1;
                        }
                        Vector2 at = new(x0, y + sample.Depth * RowHeight + 1);
                        Vector2 bar = new(width, RowHeight - 2);
                        bool selected = Selected is { } s && s.Thread == t && s.Sample == sample;
                        bool hover = hovered is { } h && h.Thread == t && h.Sample == sample;
                        Vector4 color = _colors[sample.Name % (uint)_colors.Length];
                        canvas.FillRect(at, bar, selected ? accent : hover ? Vector4.Lerp(color, Vector4.One, 0.35f) : color, 2);
                        if (width > 24)
                        {
                            string label = _panel.NameOf(sample.Name);
                            if (Shaped(label) is { } layout)
                            {
                                float left = Math.Max(at.X, Gutter) + 4;
                                canvas.PushClip(new Vector2(left, at.Y), new Vector2(Math.Max(0, x1 - left - 2), bar.Y));
                                canvas.DrawText(layout, new Vector2(left, MathF.Round(at.Y + (bar.Y - layout.Size.Y) / 2)),
                                    selected ? Shell.ThemeColor("on-accent") : onBar);
                                canvas.PopClip();
                            }
                        }
                    }
                    canvas.PopClip();
                    // The track's name in the gutter.
                    canvas.FillRect(new Vector2(0, y), new Vector2(Gutter - 2, height), panel);
                    Text(canvas, _panel.ThreadNameOf(t), new Vector2(6, y + 2), text);
                }
                canvas.FillRect(new Vector2(0, y + height + TrackGap / 2), new Vector2(size.X, 1), divider);
                y += height + TrackGap;
            }
            canvas.PopClip();

            // The ruler: a tick every "nice" step, labeled from the view's start.
            canvas.FillRect(Vector2.Zero, new Vector2(size.X, Ruler), panel);
            double span = _end - _start;
            double step = NiceStep(span / Math.Max(1, (size.X - Gutter) / 90));
            double origin = history.FrameAt((ulong)Math.Max(0, _start)) is var f0 && f0 >= 0 ? history.Frames[f0] : _start;
            for (double tick = origin + Math.Ceiling((_start - origin) / step) * step; tick <= _end; tick += step)
            {
                float x = MathF.Round(X(tick));
                canvas.FillRect(new Vector2(x, Ruler - 5), new Vector2(1, 5), muted);
                Text(canvas, Duration(tick - origin), new Vector2(x + 3, 1), muted);
            }
            canvas.FillRect(new Vector2(0, Ruler - 1), new Vector2(size.X, 1), divider);

            // What's under the pointer.
            if (hovered is { } under)
            {
                string tip = _panel.Describe(under.Sample, under.Thread);
                if (Shaped(tip) is { } layout)
                {
                    Vector2 box = layout.Size + new Vector2(10, 6);
                    Vector2 at = new(Math.Min(_pointer.X + 12, size.X - box.X - 2), Math.Min(_pointer.Y + 16, size.Y - box.Y - 2));
                    canvas.FillRect(at, box, panel, 3);
                    canvas.DrawText(layout, at + new Vector2(5, 3), text);
                }
            }
            Forget();
        }

        private static double NiceStep(double raw)
        {
            double power = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(raw, 1))));
            foreach (double each in new[] { 1, 2, 5, 10 })
            {
                if (each * power >= raw)
                {
                    return each * power;
                }
            }
            return 10 * power;
        }

        private TextLayout? Shaped(string text)
        {
            if (!_texts.TryGetValue(text, out ShapedText? shaped))
            {
                shaped = new ShapedText();
                _texts[text] = shaped;
            }
            _used.Add(text);
            return shaped.Shape(this, GlyphRendering.Exact, text, 0);
        }

        private void Text(Canvas canvas, string text, Vector2 position, Vector4 color)
        {
            if (Shaped(text) is { } layout)
            {
                canvas.DrawText(layout, position, color);
            }
        }

        // Layouts not drawn this time are let go, so hovering doesn't pile them up.
        private void Forget()
        {
            if (_texts.Count <= _used.Count + 64)
            {
                return;
            }
            foreach (string key in _texts.Keys.Where(key => !_used.Contains(key)).ToList())
            {
                _texts[key].Detach();
                _texts.Remove(key);
            }
        }

        protected override void OnDetached(UIRoot root)
        {
            foreach (ShapedText shaped in _texts.Values)
            {
                shaped.Detach();
            }
            _texts.Clear();
        }

        private Vector2 Local(PointerEvent e) => e.Position - new Vector2(Bounds.X, Bounds.Y);

        protected override void OnPointerDown(PointerEvent e)
        {
            if (e.Button != PointerButton.Left)
            {
                return;
            }
            Focus();
            e.Handled = true;
            _dragging = true;
            _dragged = false;
            _last = e.Position;
        }

        protected override void OnPointerMove(PointerEvent e)
        {
            _pointer = Local(e);
            if (_dragging)
            {
                Vector2 moved = e.Position - _last;
                if (_dragged || moved.Length() > 3)
                {
                    _dragged = true;
                    _following = false;
                    double perPixel = (_end - _start) / Math.Max(1, ActualSize.X - Gutter);
                    _start -= moved.X * perPixel;
                    _end -= moved.X * perPixel;
                    _scroll = Math.Max(0, _scroll - moved.Y);
                    _last = e.Position;
                }
                e.Handled = true;
            }
            InvalidateVisual();
        }

        protected override void OnPointerUp(PointerEvent e)
        {
            if (_dragging && !_dragged)
            {
                Selected = SampleAt(Local(e));
            }
            _dragging = false;
            InvalidateVisual();
        }

        protected override void OnPointerLeave(PointerEvent e)
        {
            _pointer = new Vector2(-1);
            InvalidateVisual();
        }

        protected override void OnPointerWheel(PointerEvent e)
        {
            e.Handled = true;
            Vector2 local = Local(e);
            if ((e.Modifiers & KeyModifiers.Shift) != 0)
            {
                _scroll = Math.Max(0, _scroll - e.Wheel.Y * RowHeight * 3);
            }
            else if (e.Wheel.Y != 0 && local.X >= Gutter)
            {
                // The time under the pointer stays under it; from a microsecond to the whole history.
                double under = Time(local.X);
                double scale = e.Wheel.Y > 0 ? 1 / 1.25 : 1.25;
                double span = Math.Clamp((_end - _start) * scale, 1e3, ProfilerHistory.KeptNs);
                double share = (under - _start) / (_end - _start);
                _start = under - share * span;
                _end = _start + span;
                _following = false;
            }
            InvalidateVisual();
        }
    }
}
