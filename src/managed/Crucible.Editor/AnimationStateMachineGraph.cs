using System.Numerics;
using Crucible.Platform;
using Crucible.Text;
using Crucible.UI;
using Machine = Crucible.Assets.AnimationStateMachineDefinition;

namespace Crucible.Editor;

internal sealed partial class AnimationStateMachineWorkspace
{
    /// <summary>
    /// The graph (ADR 0165): states as boxes where the sidecar's layout puts
    /// them, transitions as arrows (both ways between two states side by
    /// side), Any State's from its own node. Drag a box to move it; drag
    /// from near its edge to another box to add a transition; click an
    /// arrow to select it; right-click for the menu; the wheel zooms and
    /// the middle button (or dragging empty space) pans.
    /// </summary>
    internal sealed class GraphView : UIElement
    {
        /// <summary>A box's size, in graph units.</summary>
        internal static readonly Vector2 NodeSize = new(160, 40);

        private const float Edge = 8; // how near a box's edge a drag adds a transition

        private readonly AnimationStateMachineWorkspace _workspace;
        private readonly Dictionary<string, ShapedText> _texts = new(StringComparer.Ordinal);
        private readonly HashSet<string> _used = new(StringComparer.Ordinal);
        private Vector2 _pan;
        private float _zoom = 1;
        private bool _framed;
        private Vector2 _last;
        private bool _panning;
        private string? _moving;      // the node being dragged (a state's name, or the Any State key)
        private Vector2 _grab;        // where in it it was grabbed, in graph units
        private string? _linking;     // the node a transition is being dragged from
        private Vector2 _pointer;     // the pointer, locally, while linking
        private bool _linkByClick;    // begun from the menu: a click on a state ends it

        public GraphView(AnimationStateMachineWorkspace workspace)
        {
            _workspace = workspace;
            IsFocusable = true;
            ClipToBounds = true;
        }

        /// <summary>The graph's point at the middle of the view, for a state added from the toolbar.</summary>
        internal Vector2 Center() => ToGraph(ActualSize * 0.5f) - NodeSize * 0.5f;

        /// <summary>Fits everything in view, at most at full size.</summary>
        internal void FrameAll()
        {
            if (_workspace.StateMachine is not { } document || document.Layout.Count == 0 || ActualSize.X <= 0)
            {
                _framed = false;
                return;
            }
            Vector2 min = new(float.MaxValue), max = new(float.MinValue);
            foreach ((string key, Vector2 at) in document.Layout)
            {
                if (key == AnimationStateMachineDocument.AnyStateKey || document.Machine.FindState(key) is not null)
                {
                    min = Vector2.Min(min, at);
                    max = Vector2.Max(max, at + NodeSize);
                }
            }
            Vector2 span = max - min + new Vector2(80);
            _zoom = Math.Clamp(MathF.Min(ActualSize.X / span.X, ActualSize.Y / span.Y), 0.25f, 1);
            _pan = ActualSize * 0.5f - (min + max) * 0.5f * _zoom;
            _framed = true;
            InvalidateVisual();
        }

        internal Vector2 ToGraph(Vector2 local) => (local - _pan) / _zoom;

        internal Vector2 ToLocal(Vector2 graph) => graph * _zoom + _pan;

        private Vector2 Local(PointerEvent e) => e.Position - new Vector2(Bounds.X, Bounds.Y);

        // The nodes drawn: Any State, then each state, by key, with where each sits.
        private IEnumerable<(string Key, Vector2 At)> Nodes(AnimationStateMachineDocument document)
        {
            if (document.Layout.TryGetValue(AnimationStateMachineDocument.AnyStateKey, out Vector2 any))
            {
                yield return (AnimationStateMachineDocument.AnyStateKey, any);
            }
            foreach (Machine.State state in document.Machine.States)
            {
                if (document.Layout.TryGetValue(state.Name, out Vector2 at))
                {
                    yield return (state.Name, at);
                }
            }
        }

        /// <summary>The node under a local point, and whether it's near the node's edge; null for none.</summary>
        internal (string Key, bool OnEdge)? NodeAt(Vector2 local)
        {
            if (_workspace.StateMachine is not { } document)
            {
                return null;
            }
            Vector2 at = ToGraph(local);
            foreach ((string key, Vector2 position) in Nodes(document).Reverse())
            {
                Vector2 inside = at - position;
                if (inside.X >= 0 && inside.Y >= 0 && inside.X <= NodeSize.X && inside.Y <= NodeSize.Y)
                {
                    float edge = Edge / _zoom;
                    bool onEdge = inside.X < edge || inside.Y < edge || NodeSize.X - inside.X < edge || NodeSize.Y - inside.Y < edge;
                    return (key, onEdge);
                }
            }
            return null;
        }

        /// <summary>The transition whose arrow is under a local point; -1 for none.</summary>
        internal int TransitionAt(Vector2 local)
        {
            if (_workspace.StateMachine is not { } document)
            {
                return -1;
            }
            int found = -1;
            float nearest = 6;
            List<Machine.Transition> transitions = document.Machine.Transitions;
            for (int i = 0; i < transitions.Count; ++i)
            {
                if (Arrow(document, transitions[i]) is not { } arrow)
                {
                    continue;
                }
                float distance = DistanceToSegment(local, ToLocal(arrow.From), ToLocal(arrow.To));
                if (distance < nearest)
                {
                    nearest = distance;
                    found = i;
                }
            }
            return found;
        }

        // Where a transition's arrow runs, in graph units, from box edge to box edge; set beside its
        // opposite when there's one; null when a state it names has no box (or it goes to itself).
        private static (Vector2 From, Vector2 To)? Arrow(AnimationStateMachineDocument document, Machine.Transition transition)
        {
            string from = transition.From ?? AnimationStateMachineDocument.AnyStateKey;
            if (from == transition.To || !document.Layout.TryGetValue(from, out Vector2 a) || !document.Layout.TryGetValue(transition.To, out Vector2 b) ||
                (transition.From is not null && document.Machine.FindState(transition.From) is null) || document.Machine.FindState(transition.To) is null)
            {
                return null;
            }
            Vector2 start = a + NodeSize * 0.5f, end = b + NodeSize * 0.5f;
            Vector2 direction = end - start;
            if (direction.LengthSquared() < 1)
            {
                return null;
            }
            direction = Vector2.Normalize(direction);
            bool both = document.Machine.Transitions.Any(other => other.To == from && other.From == transition.To);
            if (both)
            {
                Vector2 side = new Vector2(-direction.Y, direction.X) * 7;
                start += side;
                end += side;
            }
            return (start + direction * ToBoxEdge(direction), end - direction * ToBoxEdge(direction));
        }

        // How far from a box's centre its edge is, going this way.
        private static float ToBoxEdge(Vector2 direction)
        {
            float x = MathF.Abs(direction.X) > 1e-4f ? NodeSize.X * 0.5f / MathF.Abs(direction.X) : float.MaxValue;
            float y = MathF.Abs(direction.Y) > 1e-4f ? NodeSize.Y * 0.5f / MathF.Abs(direction.Y) : float.MaxValue;
            return MathF.Min(x, y);
        }

        private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = ab.LengthSquared() > 0 ? Math.Clamp(Vector2.Dot(point - a, ab) / ab.LengthSquared(), 0, 1) : 0;
            return Vector2.Distance(point, a + ab * t);
        }

        protected override void OnDraw(Canvas canvas)
        {
            Vector2 size = ActualSize;
            canvas.FillRect(Vector2.Zero, size, Shell.ThemeColor("field"));
            if (_workspace.StateMachine is not { } document)
            {
                Text(canvas, "This state machine can't be read; see the Console.", new Vector2(12, 12), Shell.ThemeColor("muted"));
                return;
            }
            if (!_framed && size.X > 0)
            {
                FrameAll();
            }
            Vector4 text = Shell.ThemeColor("text"), muted = Shell.ThemeColor("muted"), accent = Shell.ThemeColor("accent"), edge = Shell.ThemeColor("edge");
            Vector4 control = Shell.ThemeColor("control"), header = Shell.ThemeColor("header"), onAccent = Shell.ThemeColor("on-accent");
            _used.Clear();

            // A grid, faint, every 40 units.
            float step = 40 * _zoom;
            if (step >= 8)
            {
                Vector4 line = Shell.ThemeColor("divider") with { W = 0.45f };
                for (float x = ((_pan.X % step) + step) % step; x < size.X; x += step)
                {
                    canvas.FillRect(new Vector2(MathF.Round(x), 0), new Vector2(1, size.Y), line);
                }
                for (float y = ((_pan.Y % step) + step) % step; y < size.Y; y += step)
                {
                    canvas.FillRect(new Vector2(0, MathF.Round(y)), new Vector2(size.X, 1), line);
                }
            }

            // What the watched character is doing (ADR 0165's live view): its state and the transition blending.
            var live = _workspace.Live;
            List<Machine.Transition> transitions = document.Machine.Transitions;
            Vector2? blendDot = null; // drawn over the boxes, so it shows as the blend leaves one
            for (int i = 0; i < transitions.Count; ++i)
            {
                if (Arrow(document, transitions[i]) is { } arrow)
                {
                    bool selected = i == _workspace.SelectedTransition;
                    bool blending = live is { } now && now.Transition == i;
                    Vector2 from = ToLocal(arrow.From), to = ToLocal(arrow.To);
                    DrawArrow(canvas, from, to, selected || blending ? accent : muted, selected || blending ? 2.5f : 1.5f);
                    if (blending)
                    {
                        blendDot = Vector2.Lerp(from, to, live!.Value.Progress);
                    }
                }
            }
            if (_linking is { } linking && document.Layout.TryGetValue(linking, out Vector2 linkFrom))
            {
                DrawArrow(canvas, ToLocal(linkFrom + NodeSize * 0.5f), _pointer, accent, 2);
            }

            string start = document.Machine.StartState;
            Vector2 box = NodeSize * _zoom;
            foreach ((string key, Vector2 at) in Nodes(document))
            {
                Vector2 position = ToLocal(at);
                bool any = key == AnimationStateMachineDocument.AnyStateKey;
                bool selected = !any && key == _workspace.SelectedState;
                // The state playing: solid accent, dark text, so it reads at a glance in motion.
                bool playing = !any && live is { } current && current.State == key;
                canvas.FillRect(position, box, playing ? accent : any ? header : control, 5 * _zoom);
                canvas.StrokeRect(position, box, playing && selected ? text : selected || playing ? accent : edge,
                    selected || playing ? 2 : 1, new Vector4(5 * _zoom));
                if (playing)
                {
                    // How far through the state it is: a dark bar on a faint track, inside its bottom edge.
                    float through = Math.Clamp(live!.Value.Phase, 0, 1);
                    Vector2 track = position + new Vector2(6 * _zoom, box.Y - 9 * _zoom);
                    Vector2 span = new(box.X - 12 * _zoom, 5 * _zoom);
                    canvas.FillRect(track, span, onAccent with { W = 0.25f }, 2.5f * _zoom);
                    canvas.FillRect(track, span with { X = span.X * through }, onAccent, 2.5f * _zoom);
                }
                if (!any && key == start)
                {
                    // The start state: a bar down its left side, and a badge above.
                    canvas.FillRect(position, new Vector2(4 * _zoom, box.Y), playing ? onAccent : accent, new Vector4(5 * _zoom, 0, 0, 5 * _zoom));
                    Text(canvas, "Start", position + new Vector2(0, -16), accent);
                }
                string label = any ? "Any State" : key;
                if (Shaped(label) is { } layout && _zoom >= 0.5f)
                {
                    // Raised a little on the state playing, clear of its bar.
                    Vector2 centred = position + (box - layout.Size) * 0.5f - new Vector2(0, playing ? 3 * _zoom : 0);
                    canvas.PushClip(position, box);
                    canvas.DrawText(layout, new Vector2(MathF.Round(centred.X), MathF.Round(centred.Y)), playing ? onAccent : any ? muted : text);
                    canvas.PopClip();
                }
            }
            if (blendDot is { } dot)
            {
                // A dot travelling along the transition as the blend goes, ringed to stand off what's under it.
                canvas.FillRect(dot - new Vector2(9), new Vector2(18), Shell.ThemeColor("field"), 9);
                canvas.FillRect(dot - new Vector2(7), new Vector2(14), accent, 7);
            }
            foreach (string stale in _texts.Keys.Where(key => !_used.Contains(key)).ToList())
            {
                _texts[stale].Detach();
                _texts.Remove(stale);
            }
        }

        // A line with an arrowhead at its middle, so arrows both ways each show theirs.
        private static void DrawArrow(Canvas canvas, Vector2 from, Vector2 to, Vector4 color, float width)
        {
            canvas.DrawLine(from, to, width, color);
            Vector2 direction = to - from;
            if (direction.LengthSquared() < 4)
            {
                return;
            }
            direction = Vector2.Normalize(direction);
            Vector2 side = new(-direction.Y, direction.X);
            // A solid head: lines across it, from its tip back, narrowing to the point.
            Vector2 tip = (from + to) * 0.5f + direction * 6;
            for (float back = 0; back <= 11; back += 1)
            {
                Vector2 at = tip - direction * back;
                float half = back * 0.55f;
                canvas.DrawLine(at - side * half, at + side * half, 1.5f, color);
            }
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

        protected override void OnDetached(UIRoot root)
        {
            foreach (ShapedText shaped in _texts.Values)
            {
                shaped.Detach();
            }
            _texts.Clear();
        }

        // -------------------------------------------------------------------
        // Pointer and keys
        // -------------------------------------------------------------------

        protected override void OnPointerDown(PointerEvent e)
        {
            Focus();
            e.Handled = true;
            _last = e.Position;
            Vector2 local = Local(e);
            if (e.Button == PointerButton.Middle)
            {
                _panning = true;
                return;
            }
            if (e.Button == PointerButton.Right)
            {
                OpenMenu(local, e.Position);
                return;
            }
            if (e.Button != PointerButton.Left || _workspace.StateMachine is not { } document)
            {
                return;
            }
            if (_linkByClick)
            {
                EndLink(local);
                return;
            }
            if (NodeAt(local) is { } node)
            {
                bool any = node.Key == AnimationStateMachineDocument.AnyStateKey;
                if (!any)
                {
                    _workspace.Select(node.Key);
                }
                if (node.OnEdge || (e.Modifiers & KeyModifiers.Shift) != 0)
                {
                    _linking = node.Key;
                    _pointer = local;
                }
                else
                {
                    _moving = node.Key;
                    _grab = ToGraph(local) - document.Layout[node.Key];
                }
                return;
            }
            if (TransitionAt(local) is var transition && transition >= 0)
            {
                _workspace.Select(null, transition);
                return;
            }
            _workspace.Select(null);
            if (e.ClickCount == 2)
            {
                _workspace.AddStateAt(ToGraph(local) - NodeSize * 0.5f);
                return;
            }
            _panning = true;
        }

        protected override void OnPointerMove(PointerEvent e)
        {
            Vector2 local = Local(e);
            if (_panning)
            {
                _pan += e.Position - _last;
                _framed = true;
            }
            else if (_moving is { } moving)
            {
                Vector2 at = ToGraph(local) - _grab;
                _workspace.MoveNode(moving, new Vector2(MathF.Round(at.X / 10) * 10, MathF.Round(at.Y / 10) * 10));
            }
            else if (_linking is not null)
            {
                _pointer = local;
            }
            else
            {
                return;
            }
            _last = e.Position;
            e.Handled = true;
            InvalidateVisual();
        }

        protected override void OnPointerUp(PointerEvent e)
        {
            if (!_linkByClick)
            {
                EndLink(Local(e));
            }
            _panning = false;
            _moving = null;
            InvalidateVisual();
        }

        // A transition being dragged or clicked ends: added if it ends on another state.
        internal void EndLink(Vector2 local)
        {
            if (_linking is { } from && NodeAt(local) is { } to && to.Key != from && to.Key != AnimationStateMachineDocument.AnyStateKey)
            {
                _workspace.AddTransition(from == AnimationStateMachineDocument.AnyStateKey ? null : from, to.Key);
            }
            _linking = null;
            _linkByClick = false;
            InvalidateVisual();
        }

        protected override void OnPointerWheel(PointerEvent e)
        {
            Vector2 local = Local(e), under = ToGraph(local);
            float zoom = Math.Clamp(_zoom * (e.Wheel.Y > 0 ? 1.15f : e.Wheel.Y < 0 ? 1 / 1.15f : 1), 0.25f, 2);
            if (zoom != _zoom)
            {
                // The point under the pointer stays under it.
                _zoom = zoom;
                _pan = local - under * _zoom;
                _framed = true;
                InvalidateVisual();
            }
            e.Handled = true;
        }

        protected override void OnKeyDown(KeyEvent e)
        {
            if (e.Keycode == Keycode.Escape && _linking is not null)
            {
                _linking = null;
                _linkByClick = false;
                InvalidateVisual();
                e.Handled = true;
            }
            else if (e.Keycode is Keycode.Delete or Keycode.Backspace)
            {
                _workspace.DeleteSelected();
                e.Handled = true;
            }
            else if (e.Keycode == Keycode.F2 && _workspace.SelectedState is not null)
            {
                _workspace.BeginRename();
                e.Handled = true;
            }
        }

        // The menu at a point: a state's, Any State's, a transition's, or the graph's.
        internal ContextMenu? OpenMenu(Vector2 local, Vector2 at)
        {
            if (_workspace.StateMachine is not { } document)
            {
                return null;
            }
            ContextMenu menu = new();
            if (NodeAt(local) is { } node)
            {
                string key = node.Key;
                if (key == AnimationStateMachineDocument.AnyStateKey)
                {
                    menu.Add("Add Transition", () => BeginLink(key, local));
                }
                else
                {
                    _workspace.Select(key);
                    MenuItem start = menu.Add("Set as Start", () => _workspace.SetStart(key));
                    start.State |= document.Machine.StartState != key ? 0 : UIState.Disabled;
                    menu.Add("Add Transition", () => BeginLink(key, local));
                    menu.AddSeparator();
                    menu.Add("Rename", _workspace.BeginRename).Shortcut = new Shortcut(KeyModifiers.None, Keycode.F2);
                    menu.Add("Delete", _workspace.DeleteSelected).Shortcut = new Shortcut(KeyModifiers.None, Keycode.Delete);
                }
            }
            else if (TransitionAt(local) is var transition && transition >= 0)
            {
                _workspace.Select(null, transition);
                menu.Add("Delete", _workspace.DeleteSelected).Shortcut = new Shortcut(KeyModifiers.None, Keycode.Delete);
            }
            else
            {
                Vector2 graph = ToGraph(local) - NodeSize * 0.5f;
                menu.Add("Add State", () => _workspace.AddStateAt(graph));
                menu.Add("Frame All", FrameAll);
            }
            menu.Open(this, at);
            return menu;
        }

        // A transition being added from the menu: it follows the pointer until a click on a state.
        internal void BeginLink(string from, Vector2 local)
        {
            _linking = from;
            _linkByClick = true;
            _pointer = local;
            InvalidateVisual();
        }
    }
}
