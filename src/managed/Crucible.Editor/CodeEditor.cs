using System.Drawing;
using System.Numerics;
using Crucible.Platform;
using Crucible.Text;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>A color in a code editor's text: underlined in it, and a swatch in the gutter a click acts on.</summary>
/// <param name="Start">Where the value starts in the text.</param>
/// <param name="Length">How long it is.</param>
/// <param name="Color">The color shown, sRGB.</param>
/// <param name="ToolTip">What the swatch says when pointed at.</param>
/// <param name="Clicked">Its swatch was clicked: given the swatch's rectangle, in the root's units.</param>
internal sealed record CodeSwatch(int Start, int Length, Vector4 Color, string ToolTip, Action<RectangleF> Clicked);

/// <summary>A note after a line's end (a font's file name for its GUID) that a click acts on.</summary>
/// <param name="Line">The 0-based line it follows.</param>
/// <param name="Clicked">It was clicked: given its rectangle, in the root's units.</param>
internal sealed record CodeHint(int Line, string Text, string ToolTip, Action<RectangleF> Clicked);

/// <summary>
/// Text assets edited as text (ADR 0174): a monospaced font, line numbers,
/// no wrapping (it scrolls both ways), Tab indenting two spaces (Shift+Tab
/// taking them away), and Enter keeping the line's indent. Its owner marks
/// what it knows about the text: colors (a swatch in the gutter, the value
/// underlined), notes after lines, and a line that's wrong. Typing, the
/// caret, selection, the clipboard, and undo are a multi-line
/// <see cref="TextField"/>'s.
/// </summary>
internal sealed class CodeEditor : UIElement
{
    private const int IndentWidth = 2;
    private const float SwatchSize = 9, SwatchStep = 12;
    private const int SwatchesPerLine = 3;

    private readonly CodeText _field;
    private readonly ScrollView _scroll;
    private readonly Gutter _gutter;
    private IReadOnlyList<CodeSwatch> _swatches = [];
    private IReadOnlyList<CodeHint> _hints = [];
    private int? _errorLine;

    public CodeEditor()
    {
        _field = new CodeText(this) { Multiline = true, LoadedFont = MonoFont };
        _field.Classes.Add("code-text");
        _scroll = new ScrollView { Content = _field, ScrollsHorizontally = true };
        _gutter = new Gutter(this);
        _gutter.Classes.Add("code-gutter");
        _scroll.ScrollChanged += _gutter.InvalidateVisual;
        _field.TextChanged += _ =>
        {
            _gutter.InvalidateMeasure();
            TextChanged?.Invoke(this);
        };
        Classes.Add("code-editor");
        AddChild(_gutter);
        AddChild(_scroll);
    }

    /// <summary>Noto Sans Mono, beside the editor (Fonts/, OFL), loaded by the shell.</summary>
    internal static FontHandle MonoFont { get; set; }

    /// <summary>The text. Setting it starts a new undo history (a file read again).</summary>
    public string Text
    {
        get => _field.Text;
        set
        {
            int caret = _field.CaretIndex;
            _field.Text = value;
            _field.Select(Math.Min(caret, value.Length), Math.Min(caret, value.Length));
        }
    }

    /// <summary>The text changed: typed, deleted, pasted, undone, replaced, or set.</summary>
    public event Action<CodeEditor>? TextChanged;

    /// <summary>The field it edits in (the checks type there).</summary>
    internal TextField Field => _field;

    internal ScrollView Scroll => _scroll;

    public bool Undo() => _field.Undo();

    public bool Redo() => _field.Redo();

    /// <summary>Replaces part of the text as an edit undo puts back; with <paramref name="merge"/>, a run of them undoes as one.</summary>
    public void Replace(int start, int length, string text, bool merge = false) => _field.Replace(start, length, text, merge);

    /// <summary>Selects part of the text and shows it, the field focused.</summary>
    public void SelectAt(int start, int length = 0)
    {
        _field.Focus();
        _field.Select(start, start + length);
    }

    /// <summary>The colors it shows; set again after every change.</summary>
    public IReadOnlyList<CodeSwatch> Swatches
    {
        get => _swatches;
        set
        {
            _swatches = value;
            _gutter.InvalidateMeasure();
            _field.InvalidateVisual();
        }
    }

    /// <summary>The notes after lines; set again after every change.</summary>
    public IReadOnlyList<CodeHint> Hints
    {
        get => _hints;
        set
        {
            _hints = value;
            _field.InvalidateMeasure();
        }
    }

    /// <summary>The 0-based line marked as wrong; null for none.</summary>
    public int? ErrorLine
    {
        get => _errorLine;
        set
        {
            _errorLine = value;
            _gutter.InvalidateVisual();
            _field.InvalidateVisual();
        }
    }

    /// <summary>Where a line is drawn, in the root's units (null if the text isn't laid out).</summary>
    internal RectangleF? LineBounds(int line)
    {
        if (_field.Layout is not { } layout || line < 0 || line >= layout.LineCount)
        {
            return null;
        }
        TextLine each = layout.Line(line);
        Vector2 origin = TextOrigin;
        return new RectangleF(origin.X, origin.Y + each.Top, MathF.Max(each.Width, 1), each.Height);
    }

    /// <summary>Where a hint is drawn, in the root's units (the checks click it).</summary>
    internal RectangleF? HintBounds(CodeHint hint) => _field.HintRect(hint) is { } rect
        ? new RectangleF(_field.Bounds.X + rect.X, _field.Bounds.Y + rect.Y, rect.Width, rect.Height)
        : null;

    /// <summary>Where a swatch is drawn in the gutter, in the root's units (the checks click it).</summary>
    internal RectangleF? SwatchBounds(CodeSwatch swatch) => _gutter.SwatchRect(swatch) is { } rect
        ? new RectangleF(_gutter.Bounds.X + rect.X, _gutter.Bounds.Y + rect.Y, rect.Width, rect.Height)
        : null;

    // The text's top left, in the root's units.
    private Vector2 TextOrigin => new(_field.Bounds.X + _field.Padding.Left, _field.Bounds.Y + _field.Padding.Top);

    protected override Vector2 MeasureCore(Vector2 available)
    {
        _gutter.Measure(available);
        float gutter = _gutter.DesiredSize.X;
        _scroll.Measure(new Vector2(MathF.Max(available.X - gutter, 0), available.Y));
        return new Vector2(gutter + _scroll.DesiredSize.X, MathF.Max(_gutter.DesiredSize.Y, _scroll.DesiredSize.Y));
    }

    protected override void ArrangeCore(RectangleF content)
    {
        float gutter = _gutter.DesiredSize.X;
        _gutter.Arrange(new RectangleF(content.X, content.Y, gutter, content.Height));
        _scroll.Arrange(new RectangleF(content.X + gutter, content.Y, MathF.Max(content.Width - gutter, 0), content.Height));
    }

    // Lines' indents: Tab puts two spaces at the caret, or before every selected line; Shift+Tab takes up to two away.
    private void Indent(bool outdent)
    {
        string text = _field.Text;
        int start = _field.SelectionStart, end = start + _field.SelectionLength;
        bool lines = _field.SelectionLength > 0 && text.IndexOf('\n', start, end - start) >= 0;
        if (!outdent && !lines)
        {
            int column = start - (text.LastIndexOf('\n', Math.Max(start - 1, 0)) + 1);
            if (start == 0)
            {
                column = 0;
            }
            _field.Replace(start, _field.SelectionLength, new string(' ', IndentWidth - column % IndentWidth));
            _field.Select(_field.SelectionStart + _field.SelectionLength, _field.SelectionStart + _field.SelectionLength);
            return;
        }
        int first = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        if (end > first && end > 0 && text[end - 1] == '\n')
        {
            --end; // a selection ending at a line's start leaves that line be
        }
        int last = text.IndexOf('\n', end);
        last = last < 0 ? text.Length : last;
        string[] each = text[first..last].Split('\n');
        for (int i = 0; i < each.Length; ++i)
        {
            if (outdent)
            {
                int spaces = 0;
                while (spaces < IndentWidth && spaces < each[i].Length && each[i][spaces] == ' ')
                {
                    ++spaces;
                }
                each[i] = each[i][spaces..];
            }
            else if (each[i].Length > 0)
            {
                each[i] = new string(' ', IndentWidth) + each[i];
            }
        }
        string replaced = string.Join('\n', each);
        if (replaced != text[first..last])
        {
            _field.Replace(first, last - first, replaced);
        }
    }

    // Enter: a new line indented as this one is (one step more after an opening bracket).
    private void NewLine()
    {
        string text = _field.Text;
        int start = _field.SelectionStart;
        int lineStart = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        int indent = 0;
        while (lineStart + indent < start && text[lineStart + indent] == ' ')
        {
            ++indent;
        }
        string before = text[lineStart..start].TrimEnd();
        if (before.EndsWith('{') || before.EndsWith('['))
        {
            indent += IndentWidth;
        }
        _field.Replace(start, _field.SelectionLength, "\n" + new string(' ', indent));
        int caret = _field.SelectionStart + _field.SelectionLength;
        _field.Select(caret, caret);
    }

    private static Vector4 Muted => Shell.ThemeColor("muted");

    private static Vector4 Error => Shell.ThemeColor("error");

    /// <summary>The field: a multi-line text field with the editor's keys, drawing the owner's marks.</summary>
    private sealed class CodeText(CodeEditor editor) : TextField
    {
        private const int ScancodeReturn = 40, ScancodeEscape = 41, ScancodeTab = 43, ScancodeKeypadEnter = 88;
        private readonly Dictionary<CodeHint, ShapedText> _hintText = [];
        private float _hintsWidth;

        protected override void OnKeyDown(KeyEvent e)
        {
            bool plain = (e.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Gui)) == 0;
            switch (e.Scancode)
            {
                case ScancodeTab when plain:
                    editor.Indent((e.Modifiers & KeyModifiers.Shift) != 0);
                    e.Handled = true;
                    return;
                case ScancodeReturn or ScancodeKeypadEnter when plain:
                    editor.NewLine();
                    e.Handled = true;
                    return;
                case ScancodeEscape:
                    return; // the file's text isn't put back: Escape goes on
            }
            base.OnKeyDown(e);
        }

        // Focused from code or by Tab: the caret stays where it was, rather than selecting everything.
        protected override void OnGotFocus(UIEvent e)
        {
            int caret = CaretIndex;
            int anchor = caret == SelectionStart ? SelectionStart + SelectionLength : SelectionStart;
            base.OnGotFocus(e);
            Select(anchor, caret);
        }

        protected override Vector2 MeasureCore(Vector2 available)
        {
            Vector2 size = base.MeasureCore(available);
            _hintsWidth = 0;
            foreach (CodeHint hint in editor._hints)
            {
                if (HintRect(hint) is { } rect)
                {
                    _hintsWidth = MathF.Max(_hintsWidth, rect.Right - Padding.Left + 8);
                }
            }
            return size with { X = MathF.Max(size.X, _hintsWidth) };
        }

        protected override void OnDraw(Canvas canvas)
        {
            Vector2 origin = new(Padding.Left, Padding.Top);
            if (editor._errorLine is { } wrong && Layout is { } shown && wrong < shown.LineCount)
            {
                TextLine line = shown.Line(wrong);
                canvas.FillRect(new Vector2(0, origin.Y + line.Top), new Vector2(ActualSize.X, line.Height), Error with { W = 0.16f });
            }
            base.OnDraw(canvas);
            if (Layout is not { } layout)
            {
                return;
            }
            // Colors underlined in their own color.
            foreach (CodeSwatch swatch in editor._swatches)
            {
                if (swatch.Start + swatch.Length > Text.Length)
                {
                    continue;
                }
                TextCaret from = layout.Caret(swatch.Start), to = layout.Caret(swatch.Start + swatch.Length);
                if (MathF.Abs(from.Top - to.Top) > 0.5f)
                {
                    continue;
                }
                canvas.FillRect(origin + new Vector2(from.X, from.Top + from.Height - 2), new Vector2(to.X - from.X, 2), swatch.Color with { W = 1 });
            }
            foreach (CodeHint hint in editor._hints)
            {
                if (HintRect(hint) is { } rect && _hintText.TryGetValue(hint, out ShapedText? shaped) && shaped.Layout is { } text)
                {
                    canvas.FillRect(new Vector2(rect.X, rect.Y), new Vector2(rect.Width, rect.Height), Muted with { W = 0.14f }, 3);
                    canvas.DrawText(text, new Vector2(rect.X + 4, rect.Y), Muted);
                }
            }
        }

        // A hint's place in the field's own units: after its line's end; null if its line isn't there.
        internal RectangleF? HintRect(CodeHint hint)
        {
            if (Layout is not { } layout || hint.Line < 0 || hint.Line >= layout.LineCount)
            {
                return null;
            }
            if (!_hintText.TryGetValue(hint, out ShapedText? shaped))
            {
                foreach (CodeHint gone in _hintText.Keys.Where(each => !editor._hints.Contains(each)).ToList())
                {
                    _hintText[gone].Detach();
                    _hintText.Remove(gone);
                }
                shaped = new ShapedText { Loaded = MonoFont };
                _hintText[hint] = shaped;
            }
            if (shaped.Shape(this, GlyphRendering.Exact, hint.Text, 0) is not { } text)
            {
                return null;
            }
            TextLine line = layout.Line(hint.Line);
            return new RectangleF(Padding.Left + line.Width + 16, Padding.Top + line.Top, text.Size.X + 8, line.Height);
        }

        protected override void OnPointerDown(PointerEvent e)
        {
            if (e.Button == PointerButton.Left)
            {
                Vector2 at = e.Position - new Vector2(Bounds.X, Bounds.Y);
                foreach (CodeHint hint in editor._hints)
                {
                    if (HintRect(hint) is { } rect && rect.Contains(at.X, at.Y))
                    {
                        e.Handled = true;
                        hint.Clicked(new RectangleF(Bounds.X + rect.X, Bounds.Y + rect.Y, rect.Width, rect.Height));
                        return;
                    }
                }
            }
            base.OnPointerDown(e);
        }

        protected override void OnPointerMove(PointerEvent e)
        {
            Vector2 at = e.Position - new Vector2(Bounds.X, Bounds.Y);
            CodeHint? over = editor._hints.FirstOrDefault(hint => HintRect(hint) is { } rect && rect.Contains(at.X, at.Y));
            ToolTip = over?.ToolTip ?? "";
            base.OnPointerMove(e);
        }

        protected override void OnDetached(UIRoot root)
        {
            foreach (ShapedText shaped in _hintText.Values)
            {
                shaped.Detach();
            }
            _hintText.Clear();
            base.OnDetached(root);
        }
    }

    /// <summary>Line numbers, the wrong line marked, and the colors' swatches; scrolled with the text.</summary>
    private sealed class Gutter(CodeEditor editor) : UIElement
    {
        private readonly ShapedText _numbers = new() { Loaded = MonoFont };
        private string _numbersText = "";
        private int _digits;

        private int Lines => editor._field.Text.Count(c => c == '\n') + 1;

        private int SwatchColumns => editor._swatches.Count == 0 ? 0
            : Math.Min(editor._swatches.GroupBy(swatch => LineOf(swatch.Start)).Max(line => line.Count()), SwatchesPerLine);

        private float NumbersWidth => _numbers.Layout?.Size.X ?? 0;

        protected override Vector2 MeasureCore(Vector2 available)
        {
            int lines = Lines;
            int digits = Math.Max(lines.ToString(System.Globalization.CultureInfo.InvariantCulture).Length, 2);
            if (digits != _digits || _numbersText.Length == 0 || lines != _numbersText.Count(c => c == '\n') + 1)
            {
                _digits = digits;
                _numbersText = string.Join('\n', Enumerable.Range(1, lines).Select(line =>
                    line.ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(digits)));
            }
            _numbers.Shape(this, GlyphRendering.Exact, _numbersText, 0);
            int columns = SwatchColumns;
            return new Vector2(8 + NumbersWidth + (columns > 0 ? 6 + columns * SwatchStep : 0) + 8, 0);
        }

        protected override void OnDraw(Canvas canvas)
        {
            canvas.PushClip(Vector2.Zero, ActualSize);
            float top = editor.TextOrigin.Y - Bounds.Y;
            if (editor._errorLine is { } wrong && editor._field.Layout is { } layout && wrong < layout.LineCount)
            {
                TextLine line = layout.Line(wrong);
                canvas.FillRect(new Vector2(0, top + line.Top), new Vector2(ActualSize.X, line.Height), Error with { W = 0.3f });
            }
            if (_numbers.Layout is { } numbers)
            {
                canvas.DrawText(numbers, new Vector2(8, top), Muted);
            }
            foreach (CodeSwatch swatch in editor._swatches)
            {
                if (SwatchRect(swatch) is { } rect)
                {
                    Vector2 at = new(rect.X, rect.Y), size = new(rect.Width, rect.Height);
                    canvas.FillRect(at, size, swatch.Color with { W = 1 }, 2);
                    canvas.StrokeRect(at, size, Muted, 1, new Vector4(2));
                }
            }
            canvas.PopClip();
        }

        // A swatch's place in the gutter's own units: the first few on a line, side by side; null for others.
        internal RectangleF? SwatchRect(CodeSwatch swatch)
        {
            if (editor._field.Layout is not { } layout)
            {
                return null;
            }
            int line = LineOf(swatch.Start);
            if (line >= layout.LineCount)
            {
                return null;
            }
            int column = 0;
            foreach (CodeSwatch other in editor._swatches)
            {
                if (other == swatch)
                {
                    break;
                }
                if (LineOf(other.Start) == line)
                {
                    ++column;
                }
            }
            if (column >= SwatchesPerLine)
            {
                return null;
            }
            TextLine shown = layout.Line(line);
            float top = editor.TextOrigin.Y - Bounds.Y + shown.Top + (shown.Height - SwatchSize) / 2;
            return new RectangleF(8 + NumbersWidth + 6 + column * SwatchStep, top, SwatchSize, SwatchSize);
        }

        private int LineOf(int index) => ThemeText.LineOf(editor._field.Text, index);

        protected override void OnPointerDown(PointerEvent e)
        {
            if (e.Button != PointerButton.Left)
            {
                return;
            }
            Vector2 at = e.Position - new Vector2(Bounds.X, Bounds.Y);
            foreach (CodeSwatch swatch in editor._swatches)
            {
                if (SwatchRect(swatch) is { } rect && RectangleF.Inflate(rect, 2, 2).Contains(at.X, at.Y))
                {
                    e.Handled = true;
                    swatch.Clicked(new RectangleF(Bounds.X + rect.X, Bounds.Y + rect.Y, rect.Width, rect.Height));
                    return;
                }
            }
        }

        protected override void OnPointerMove(PointerEvent e)
        {
            Vector2 at = e.Position - new Vector2(Bounds.X, Bounds.Y);
            CodeSwatch? over = editor._swatches.FirstOrDefault(swatch =>
                SwatchRect(swatch) is { } rect && RectangleF.Inflate(rect, 2, 2).Contains(at.X, at.Y));
            ToolTip = over?.ToolTip ?? "";
        }

        protected override void OnDetached(UIRoot root) => _numbers.Detach();
    }
}
