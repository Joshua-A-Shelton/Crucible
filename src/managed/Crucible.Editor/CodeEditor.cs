using System.Drawing;
using System.Numerics;
using Crucible.Platform;
using Crucible.Text;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// Text assets edited as text (ADRs 0174, 0176): a monospaced font, line
/// numbers, no wrapping (it scrolls both ways), Tab indenting two spaces
/// (Shift+Tab taking them away), and Enter keeping the line's indent. Its
/// <see cref="Language"/> colors the tokens, puts inline editors in the
/// text (a color's square, a click picking it) and notes after lines, and
/// offers completions as a word is typed or on Ctrl+Space; its owner marks a
/// line that's wrong. Typing, the caret, selection, the clipboard, and undo
/// are a multi-line <see cref="TextField"/>'s.
/// </summary>
internal sealed class CodeEditor : UIElement
{
    private const int IndentWidth = 2;
    private const float InlayWidth = 15, InlaySize = 10;

    private readonly CodeText _field;
    private readonly ScrollView _scroll;
    private readonly Gutter _gutter;
    private readonly CompletionList _completions;
    private ICodeLanguage? _language;
    private CodeReading _reading = CodeReading.Empty;
    private int? _errorLine;
    private ColorPicker? _picker;

    public CodeEditor()
    {
        _field = new CodeText(this) { Multiline = true, LoadedFont = MonoFont };
        _field.Classes.Add("code-text");
        _scroll = new ScrollView { Content = _field, ScrollsHorizontally = true };
        _gutter = new Gutter(this);
        _gutter.Classes.Add("code-gutter");
        _completions = new CompletionList(this);
        _completions.Classes.Add("code-completions");
        _scroll.ScrollChanged += () =>
        {
            _gutter.InvalidateVisual();
            InvalidateArrange(); // the completion list follows the caret
        };
        _field.TextChanged += _ =>
        {
            _gutter.InvalidateMeasure();
            Refresh();
            if (_completions.IsOpen)
            {
                Complete(asked: true, keepClosed: true);
            }
            TextChanged?.Invoke(this);
        };
        Classes.Add("code-editor");
        AddChild(_gutter);
        AddChild(_scroll);
        AddChild(_completions);
    }

    /// <summary>The text's language: what colors it, puts editors in it, and completes it; null for plain text.</summary>
    public ICodeLanguage? Language
    {
        get => _language;
        set
        {
            _language = value;
            Refresh();
        }
    }

    /// <summary>What the language read in the text, as last read.</summary>
    internal CodeReading Reading => _reading;

    /// <summary>Reads the text again (the language's world changed: a font added, say).</summary>
    public void Refresh()
    {
        _reading = _language?.Read(_field.Text) ?? CodeReading.Empty;
        _field.SpanColors = [.. _reading.Tokens.Select(token => new TextSpanColor(token.Start, token.Length, ColorOf(token.Kind)))];
        List<TextGap> gaps = [];
        foreach (int index in _reading.Inlays.Select(inlay => inlay.Index).Where(index => index >= 0 && index <= _field.Text.Length).Distinct().Order())
        {
            gaps.Add(new TextGap(index, InlayWidth));
        }
        _field.Gaps = [.. gaps];
        _field.InvalidateMeasure();
    }

    /// <summary>A token kind's color: the editor theme's <c>code-&lt;kind&gt;</c> token.</summary>
    internal static Vector4 ColorOf(CodeTokenKind kind) => Shell.ThemeColor("code-" + kind.ToString().ToLowerInvariant());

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

    /// <summary>Where an inline editor's square is drawn, in the root's units (the checks click it).</summary>
    internal RectangleF? InlayBounds(CodeInlay inlay) => _field.InlayRect(inlay) is { } rect
        ? new RectangleF(_field.Bounds.X + rect.X, _field.Bounds.Y + rect.Y, rect.Width, rect.Height)
        : null;

    /// <summary>The color picker an inline editor opened; null if none is open.</summary>
    internal ColorPicker? Picker => _picker is { IsOpen: true } ? _picker : null;

    /// <summary>
    /// Opens the color picker on a color written in the text (an inline
    /// editor's click): each change writes <paramref name="format"/>'s text
    /// over it, a drag undoing as one step.
    /// </summary>
    /// <param name="hasAlpha">Whether the color has an alpha to pick (a float3 hasn't).</param>
    public void PickColor(int start, int length, Vector4 srgba, RectangleF at, Func<Vector4, string> format, bool hasAlpha = true)
    {
        _picker?.Close();
        if (Root is not { } root)
        {
            return;
        }
        _field.Select(start, start + length); // shows which value, and starts a new undo step
        ColorPicker picker = new() { HasAlpha = hasAlpha, Color = PropertyFields.Linear(srgba), Position = new Vector2(at.X, at.Bottom + 4) };
        int current = length;
        picker.ColorChanged += changed =>
        {
            string written = format(PropertyFields.Srgb(changed.Color));
            Replace(start, current, written, merge: true);
            current = written.Length;
        };
        _picker = picker;
        picker.Open(root);
    }

    /// <summary>Closes what it opened: the color picker, the completion list.</summary>
    public void CloseHelpers()
    {
        _picker?.Close();
        _completions.Close();
    }

    // -----------------------------------------------------------------------
    // Completion
    // -----------------------------------------------------------------------

    /// <summary>The completion list's choices as shown, filtered; empty while it's closed (the checks read it).</summary>
    internal IReadOnlyList<CodeChoice> Completions => _completions.IsOpen ? _completions.Shown : [];

    /// <summary>The chosen completion's index in <see cref="Completions"/>.</summary>
    internal int CompletionIndex => _completions.Selected;

    /// <summary>
    /// Asks the language what fits at the caret and lists it, filtered by
    /// what's typed of the word; closes the list if nothing does.
    /// <paramref name="keepClosed"/>: only refilters an open list.
    /// </summary>
    internal void Complete(bool asked, bool keepClosed = false)
    {
        int caret = _field.CaretIndex;
        string text = _field.Text;
        if (_language?.Complete(text, caret, asked) is not { } completion || caret < completion.Start ||
            caret > completion.Start + completion.Length || _field.SelectionLength > 0)
        {
            _completions.Close();
            return;
        }
        string typed = text[completion.Start..caret];
        List<CodeChoice> shown =
        [
            .. completion.Choices.Where(choice => choice.Label.StartsWith(typed, StringComparison.OrdinalIgnoreCase)),
            .. completion.Choices.Where(choice => !choice.Label.StartsWith(typed, StringComparison.OrdinalIgnoreCase) &&
                                                  choice.Label.Contains(typed, StringComparison.OrdinalIgnoreCase)),
        ];
        // Nothing fits, or what's typed is the only choice already.
        if (shown.Count == 0 || (shown.Count == 1 && shown[0].Insert == text.Substring(completion.Start, completion.Length) && !asked))
        {
            _completions.Close();
            return;
        }
        if (keepClosed && !_completions.IsOpen)
        {
            return;
        }
        _completions.Show(completion, shown);
        InvalidateArrange();
    }

    /// <summary>Writes the chosen completion over the word it completes.</summary>
    internal void AcceptCompletion(int index)
    {
        if (!_completions.IsOpen || index < 0 || index >= _completions.Shown.Count)
        {
            return;
        }
        CodeCompletion completion = _completions.Completion!;
        CodeChoice choice = _completions.Shown[index];
        _completions.Close();
        _field.Replace(completion.Start, completion.Length, choice.Insert);
        int caret = completion.Start + choice.Insert.Length;
        _field.Select(caret, caret);
    }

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
        // The completion list under the caret's line, or above it where there's no room below.
        _completions.Measure(new Vector2(content.Width, content.Height));
        Vector2 size = _completions.IsOpen ? _completions.DesiredSize : Vector2.Zero;
        if (size == Vector2.Zero || _field.Layout is not { } layout || _completions.Completion is not { } completion)
        {
            _completions.Arrange(new RectangleF(content.X, content.Y, 0, 0));
            return;
        }
        TextCaret at = layout.Caret(completion.Start);
        Vector2 origin = TextOrigin;
        float x = Math.Clamp(origin.X + at.X - 4, content.X, MathF.Max(content.Right - size.X, content.X));
        float below = origin.Y + at.Top + at.Height + 2;
        float y = below + size.Y <= content.Bottom || origin.Y + at.Top - size.Y - 2 < content.Y ? below : origin.Y + at.Top - size.Y - 2;
        _completions.Arrange(new RectangleF(x, y, size.X, size.Y));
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

    private static Vector4 Edge => Shell.ThemeColor("edge");

    private static Vector4 Error => Shell.ThemeColor("error");

    /// <summary>The field: a multi-line text field with the editor's keys, drawing the owner's marks.</summary>
    private sealed class CodeText(CodeEditor editor) : TextField
    {
        private const int ScancodeReturn = 40, ScancodeEscape = 41, ScancodeTab = 43, ScancodeSpace = 44, ScancodeKeypadEnter = 88;
        private const int ScancodePageUp = 75, ScancodePageDown = 78, ScancodeDown = 81, ScancodeUp = 82;
        private readonly Dictionary<CodeHint, ShapedText> _hintText = [];
        private float _hintsWidth;

        private IReadOnlyList<CodeHint> Hints => editor._reading.Hints;

        protected override void OnKeyDown(KeyEvent e)
        {
            bool plain = (e.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Gui)) == 0;
            CompletionList list = editor._completions;
            if (list.IsOpen)
            {
                switch (e.Scancode)
                {
                    case ScancodeDown or ScancodeUp or ScancodePageDown or ScancodePageUp when plain:
                        list.Move(e.Scancode switch
                        {
                            ScancodeDown => 1,
                            ScancodeUp => -1,
                            ScancodePageDown => CompletionList.Rows,
                            _ => -CompletionList.Rows,
                        });
                        e.Handled = true;
                        return;
                    case ScancodeReturn or ScancodeKeypadEnter or ScancodeTab when plain:
                        editor.AcceptCompletion(list.Selected);
                        e.Handled = true;
                        return;
                    case ScancodeEscape:
                        list.Close();
                        e.Handled = true;
                        return;
                }
            }
            if (e.Scancode == ScancodeSpace && e.Modifiers == KeyModifiers.Ctrl)
            {
                editor.Complete(asked: true);
                e.Handled = true;
                return;
            }
            int caret = CaretIndex;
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
            // The caret moved off the word: the list goes (typing and deleting refilter it).
            if (list.IsOpen && CaretIndex != caret && list.Completion is { } open &&
                (CaretIndex < open.Start || CaretIndex > open.Start + open.Length))
            {
                list.Close();
            }
        }

        protected override void OnTextInput(TextInputEvent e)
        {
            base.OnTextInput(e);
            if (!editor._completions.IsOpen)
            {
                editor.Complete(asked: false);
            }
        }

        protected override void OnLostFocus(UIEvent e)
        {
            editor._completions.Close();
            base.OnLostFocus(e);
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
            foreach (CodeHint hint in Hints)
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
            // Inline editors: a square of the color in its gap; a checkerboard under one that isn't opaque.
            foreach (CodeInlay inlay in editor._reading.Inlays)
            {
                if (InlayRect(inlay) is not { } rect)
                {
                    continue;
                }
                Vector2 at = new(rect.X, rect.Y), size = new(rect.Width, rect.Height);
                if (inlay.Color.W < 1)
                {
                    canvas.FillRect(at, size, new Vector4(1, 1, 1, 1), 2);
                    canvas.FillRect(at, size / 2, new Vector4(0.75f, 0.75f, 0.75f, 1));
                    canvas.FillRect(at + size / 2, size / 2, new Vector4(0.75f, 0.75f, 0.75f, 1));
                }
                canvas.FillRect(at, size, inlay.Color, 2);
                canvas.StrokeRect(at, size, Muted, 1, new Vector4(2));
            }
            foreach (CodeHint hint in Hints)
            {
                if (HintRect(hint) is { } rect && _hintText.TryGetValue(hint, out ShapedText? shaped) && shaped.Layout is { } text)
                {
                    canvas.FillRect(new Vector2(rect.X, rect.Y), new Vector2(rect.Width, rect.Height), Muted with { W = 0.14f }, 3);
                    canvas.DrawText(text, new Vector2(rect.X + 4, rect.Y), Muted);
                }
            }
        }

        // An inline editor's square in the field's own units: in the gap before its character.
        internal RectangleF? InlayRect(CodeInlay inlay)
        {
            if (Layout is not { } layout || inlay.Index < 0 || inlay.Index > Text.Length)
            {
                return null;
            }
            TextCaret caret = layout.Caret(inlay.Index);
            float x = Padding.Left - ScrollX + caret.X - InlayWidth + (InlayWidth - InlaySize) / 2 - 1;
            return new RectangleF(x, Padding.Top + caret.Top + (caret.Height - InlaySize) / 2, InlaySize, InlaySize);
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
                foreach (CodeHint gone in _hintText.Keys.Where(each => !Hints.Contains(each)).ToList())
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
            editor._completions.Close();
            if (e.Button == PointerButton.Left)
            {
                Vector2 at = e.Position - new Vector2(Bounds.X, Bounds.Y);
                if (InlayAt(at) is { } inlay && InlayRect(inlay) is { } square)
                {
                    e.Handled = true;
                    inlay.Clicked(editor, new RectangleF(Bounds.X + square.X, Bounds.Y + square.Y, square.Width, square.Height));
                    return;
                }
                foreach (CodeHint hint in Hints)
                {
                    if (HintRect(hint) is { } rect && rect.Contains(at.X, at.Y))
                    {
                        e.Handled = true;
                        hint.Clicked(editor, new RectangleF(Bounds.X + rect.X, Bounds.Y + rect.Y, rect.Width, rect.Height));
                        return;
                    }
                }
            }
            base.OnPointerDown(e);
        }

        protected override void OnPointerMove(PointerEvent e)
        {
            Vector2 at = e.Position - new Vector2(Bounds.X, Bounds.Y);
            ToolTip = InlayAt(at)?.ToolTip
                      ?? Hints.FirstOrDefault(hint => HintRect(hint) is { } rect && rect.Contains(at.X, at.Y))?.ToolTip
                      ?? "";
            base.OnPointerMove(e);
        }

        private CodeInlay? InlayAt(Vector2 at) => editor._reading.Inlays.FirstOrDefault(inlay =>
            InlayRect(inlay) is { } rect && RectangleF.Inflate(rect, 2, 2).Contains(at.X, at.Y));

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

    /// <summary>Line numbers and the wrong line marked; scrolled with the text.</summary>
    private sealed class Gutter(CodeEditor editor) : UIElement
    {
        private readonly ShapedText _numbers = new() { Loaded = MonoFont };
        private string _numbersText = "";
        private int _digits;

        private int Lines => editor._field.Text.Count(c => c == '\n') + 1;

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
            return new Vector2(8 + NumbersWidth + 12, 0);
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
            canvas.PopClip();
        }

        protected override void OnDetached(UIRoot root) => _numbers.Detach();
    }

    /// <summary>
    /// The completion list, over the text under the caret: drawn by the
    /// editor rather than a popup, so the field keeps the keyboard while
    /// it's open. Up and Down choose, Enter or Tab writes the choice, a
    /// click on a row does too.
    /// </summary>
    private sealed class CompletionList(CodeEditor editor) : UIElement
    {
        internal const int Rows = 8;
        private const float Pad = 6, Gap = 16;
        private readonly ShapedText _labels = new() { Loaded = MonoFont }, _details = new() { Loaded = MonoFont };
        private int _first;

        public CodeCompletion? Completion { get; private set; }

        public IReadOnlyList<CodeChoice> Shown { get; private set; } = [];

        public int Selected { get; private set; }

        public bool IsOpen => Completion is not null;

        public void Show(CodeCompletion completion, IReadOnlyList<CodeChoice> shown)
        {
            bool same = Completion is not null && Selected < Shown.Count && Selected < shown.Count && Shown[Selected] == shown[Selected];
            Completion = completion;
            Shown = shown;
            if (!same)
            {
                Selected = 0;
                _first = 0;
            }
            Selected = Math.Min(Selected, shown.Count - 1);
            Reveal();
            InvalidateMeasure();
        }

        public void Close()
        {
            if (Completion is null)
            {
                return;
            }
            Completion = null;
            Shown = [];
            InvalidateMeasure();
            editor.InvalidateArrange();
        }

        public void Move(int by)
        {
            Selected = Math.Clamp(Selected + by, 0, Shown.Count - 1);
            Reveal();
            InvalidateMeasure();
        }

        private void Reveal() => _first = Math.Clamp(_first, Math.Max(Selected - Rows + 1, 0), Selected);

        private IEnumerable<CodeChoice> Visible => Shown.Skip(_first).Take(Rows);

        protected override Vector2 MeasureCore(Vector2 available)
        {
            if (!IsOpen)
            {
                return Vector2.Zero;
            }
            TextLayout? labels = _labels.Shape(this, GlyphRendering.Exact, string.Join('\n', Visible.Select(choice => choice.Label)), 0);
            TextLayout? details = _details.Shape(this, GlyphRendering.Exact, string.Join('\n', Visible.Select(choice => choice.Detail)), 0);
            if (labels is null)
            {
                return Vector2.Zero;
            }
            float width = labels.Size.X + (details is { Size.X: > 0 } ? Gap + details.Size.X : 0);
            return new Vector2(MathF.Min(MathF.Max(width, 120) + Pad * 2, MathF.Max(available.X, 120)), labels.Size.Y + Pad);
        }

        protected override void OnDraw(Canvas canvas)
        {
            if (!IsOpen || _labels.Layout is not { } labels)
            {
                return;
            }
            canvas.FillRect(Vector2.Zero, ActualSize, Shell.ThemeColor("panel"), 4);
            canvas.StrokeRect(Vector2.Zero, ActualSize, Edge, 1, new Vector4(4));
            canvas.PushClip(Vector2.Zero, ActualSize);
            int row = Selected - _first;
            if (row >= 0 && row < labels.LineCount)
            {
                TextLine line = labels.Line(row);
                canvas.FillRect(new Vector2(2, Pad / 2 + line.Top), new Vector2(ActualSize.X - 4, line.Height), Shell.ThemeColor("selection"), 3);
            }
            canvas.DrawText(labels, new Vector2(Pad, Pad / 2), Shell.ThemeColor("text"));
            if (_details.Layout is { } details)
            {
                canvas.DrawText(details, new Vector2(ActualSize.X - Pad - details.Size.X, Pad / 2), Muted);
            }
            canvas.PopClip();
        }

        /// <summary>The row a point in the root's units is over, as an index into <see cref="Shown"/>; -1 for none.</summary>
        internal int RowAt(Vector2 point)
        {
            if (_labels.Layout is not { } labels)
            {
                return -1;
            }
            float y = point.Y - Bounds.Y - Pad / 2;
            for (int i = 0; i < labels.LineCount; ++i)
            {
                TextLine line = labels.Line(i);
                if (y >= line.Top && y < line.Top + line.Height)
                {
                    return _first + i;
                }
            }
            return -1;
        }

        protected override void OnPointerDown(PointerEvent e)
        {
            if (e.Button == PointerButton.Left && RowAt(e.Position) is var row and >= 0)
            {
                e.Handled = true;
                editor.AcceptCompletion(row);
            }
        }

        protected override void OnPointerWheel(PointerEvent e)
        {
            _first = Math.Clamp(_first - (int)MathF.Round(e.Wheel.Y), 0, Math.Max(Shown.Count - Rows, 0));
            InvalidateMeasure();
            e.Handled = true;
        }

        protected override void OnDetached(UIRoot root)
        {
            _labels.Detach();
            _details.Detach();
        }
    }
}
