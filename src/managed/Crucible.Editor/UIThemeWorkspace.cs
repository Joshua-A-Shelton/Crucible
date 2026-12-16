using System.Drawing;
using System.Globalization;
using System.Numerics;
using System.Text;
using Crucible.Assets;
using Crucible.Platform;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// A UI theme edited as text (ADR 0174, replacing ADR 0173's form): its
/// tab, opened from a <c>.crstyle</c>, one per theme. On the left the
/// file's text in a <see cref="CodeEditor"/>, its colors with swatches to
/// pick them and its fonts named; in the middle the theme live on Controls
/// or a project layout, re-read as you type, zoomable; on the right the
/// Applied Styles of the element last clicked in the preview, each taking
/// the caret to its style. The text is saved as typed, comments and all.
/// </summary>
internal sealed class UIThemeWorkspace : Workspace
{
    /// <summary>The workspace's ID, as registered.</summary>
    internal const string WorkspaceKey = "UITheme";

    private readonly Shell _shell;
    private readonly Label _problem = new() { VerticalAlignment = VerticalAlignment.Center, Trimming = TextTrimming.End };
    private readonly ComboBox _size = new() { Options = UILayoutWorkspace.Sizes, SelectedIndex = 1, Width = 120 };
    private readonly ComboBox _show = new() { Width = 200 };
    private readonly StackPanel _applied = new() { Spacing = 4 };
    private List<string> _layouts = [];
    private ThemeText _map = ThemeText.Read("");
    private string? _themeProblem;
    private bool _foreignId; // the text's $guid isn't the asset's
    private string _shownFor = "\0";
    private ColorPicker? _picker;

    public UIThemeWorkspace(Shell shell) : base(TitleOf(shell, Opening?.Asset ?? AssetId.None))
    {
        _shell = shell;
        Preview = new UIThemePreview(this);
        _problem.Classes.Add("warning");
        _show.ToolTip = "What the preview shows: every control, or a layout of the project";
        _show.SelectionChanged += _ => Preview.InvalidateVisual();
        Toolbar.Add(_show);
        _size.ToolTip = "The screen size the preview lays out at";
        _size.SelectionChanged += _ => Preview.InvalidateVisual();
        Toolbar.Add(_size);
        Toolbar.Add(Preview.Zoom.Bar);
        Toolbar.Add(_problem);
        Commands.Add(new Command("UITheme.Undo", "Undo", () => Editor.Undo()) { Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.Z) });
        Commands.Add(new Command("UITheme.Redo", "Redo", () => Editor.Redo()) { Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.Y) });
        Commands.Add(new Command("UITheme.RedoShift", "Redo", () => Editor.Redo())
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl | KeyModifiers.Shift, Keycode.Z),
        });
        Commands.Add(new Command("UITheme.Save", "Save", () => Save()) { Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.S) });

        StackPanel right = new() { Spacing = 6, Margin = new Thickness(8) };
        Label heading = new("Applied Styles");
        heading.Classes.Add("field-header");
        right.Add(heading);
        right.Add(_applied);
        Arrange(Editor, Preview, new ScrollView { Content = right });
        Columns?.SetSizes([0.4f, 0.4f, 0.2f]);

        Path = shell.Database?.Find(Asset)?.Path ?? "";
        if (shell.Project is { } project && Path.Length > 0 && ReadText(project.FileOf(Path)) is { } text)
        {
            SavedText = text;
            Editor.Text = text;
            Editor.Field.Select(0, 0);
            IsLoaded = true;
        }
        else
        {
            shell.LogError($"Can't open {(Path.Length > 0 ? Path : "the theme")}: its file can't be read");
        }
        Editor.TextChanged += _ => Changed();
        Changed();
    }

    /// <summary>The file's text, edited.</summary>
    internal CodeEditor Editor { get; } = new();

    internal UIThemePreview Preview { get; }

    /// <summary>The file's path under Assets.</summary>
    internal string Path { get; }

    /// <summary>The text as last read or saved.</summary>
    internal string SavedText { get; private set; } = "";

    /// <summary>Whether its file was read (a tab that couldn't read it closes).</summary>
    internal bool IsLoaded { get; }

    /// <summary>The text differs from the file's.</summary>
    internal bool IsDirty => IsLoaded && Editor.Text != SavedText;

    /// <summary>Where things are in the text, as last read.</summary>
    internal ThemeText Map => _map;

    /// <summary>What's wrong, in the toolbar; empty if nothing.</summary>
    internal string Problem => _problem.Text;

    /// <summary>Applied Styles' lines, as shown: style buttons and their values (the checks read them).</summary>
    internal IReadOnlyList<string> AppliedLines => [.. Descendants(_applied).Select(element => element switch
    {
        Button button => button.Text ?? "",
        Label label when label.Parent is not Button => label.Text ?? "",
        _ => null,
    }).OfType<string>()];

    /// <summary>The preview's screen size, in units.</summary>
    internal Vector2 ScreenSize => _size.SelectedIndex switch
    {
        0 => new Vector2(1280, 720),
        2 => new Vector2(2560, 1440),
        3 => new Vector2(1080, 1920),
        4 => _shell.GameViewSize ?? new Vector2(1920, 1080),
        _ => new Vector2(1920, 1080),
    };

    internal int SizeIndex
    {
        get => _size.SelectedIndex;
        set => _size.SelectedIndex = value;
    }

    /// <summary>What the preview shows: "Controls", or a layout's path under Assets.</summary>
    internal string Showing
    {
        get => _show.SelectedIndex > 0 && _show.SelectedIndex <= _layouts.Count ? _layouts[_show.SelectedIndex - 1] : "Controls";
        set
        {
            RefreshLayouts();
            _show.SelectedIndex = Math.Max(_layouts.IndexOf(value) + 1, 0);
        }
    }

    /// <summary>The color picker a swatch opened; null if none is open.</summary>
    internal ColorPicker? Picker => _picker is { IsOpen: true } ? _picker : null;

    /// <summary>One tab per theme.</summary>
    public override bool AllowsSeveral => true;

    public override bool KeepOpen() => IsLoaded && base.KeepOpen();

    internal override UnsavedWork? Unsaved => IsDirty ? new(System.IO.Path.GetFileName(Path), Save) : null;

    /// <summary>Writes the text to the file as it is. False (and logged) if it can't be written.</summary>
    internal bool Save()
    {
        if (!IsLoaded)
        {
            return false;
        }
        string text = Editor.Text;
        if (!_shell.SaveUITheme(Path, text))
        {
            return false;
        }
        SavedText = text;
        ShowUnsaved(false);
        return true;
    }

    public override void Tick()
    {
        RefreshLayouts();
        Preview.ShowContent(Showing == "Controls" ? "" : Showing);
        Preview.Tick();
        ShowProblem();
        // Changed on disk (in another editor, or undone in Assets) while nothing here is unsaved: read again.
        if (IsLoaded && !IsDirty && _shell.Project is { } project && ReadText(project.FileOf(Path)) is { } text && text != SavedText)
        {
            SavedText = text;
            Editor.Text = text;
        }
    }

    public override void Closed()
    {
        _picker?.Close();
        Preview.Dispose();
        base.Closed();
    }

    // -----------------------------------------------------------------------
    // After each change: the preview's theme, what's wrong, the helpers
    // -----------------------------------------------------------------------

    private void Changed()
    {
        string text = Editor.Text;
        if (text == _shownFor)
        {
            return;
        }
        _shownFor = text;
        ShowUnsaved(IsDirty);
        _map = ThemeText.Read(text);
        _foreignId = IsLoaded && Crucible.Scenes.Scene.ReadId(Encoding.UTF8.GetBytes(text)) != Asset;
        InvalidDataException? error = Preview.ShowTheme(text);
        int? at = error is null ? null : _map.Locate(error);
        Editor.ErrorLine = at is { } index ? ThemeText.LineOf(text, index) : null;
        _themeProblem = error is null ? null
            : at is { } where ? $"Line {ThemeText.LineOf(text, where) + 1}: {error.Message}"
            : error.Message;
        Editor.Swatches = Swatches();
        Editor.Hints = FontHints(text);
        ShowProblem();
        FillApplied();
        Preview.InvalidateVisual();
    }

    // What's wrong in the toolbar: a theme that won't read (the last good one still shown), a layout that won't build,
    // text without a font.
    private void ShowProblem()
    {
        string text = _themeProblem is { } problem ? problem
            : _foreignId
                ? "The $guid isn't this theme's ID: saving makes it a different asset, and what uses this one loses it"
            : Preview.ContentProblem is { } content ? content
            : Preview.LacksFont ? "No font: text shows once a style sets Font (a \"*\" style does every element)"
            : "";
        if (_problem.Text != text)
        {
            _problem.Text = text;
            _problem.ToolTip = text;
        }
    }

    private void RefreshLayouts()
    {
        List<string> layouts = _shell.Database is { } database
            ? [.. database.Assets.Where(asset => asset.Importer == "UILayout").Select(asset => asset.Path).Order(StringComparer.Ordinal)]
            : [];
        if (layouts.SequenceEqual(_layouts) && _show.Options.Count == layouts.Count + 1)
        {
            return;
        }
        string showing = Showing;
        _layouts = layouts;
        _show.Options = ["Controls", .. layouts];
        _show.SelectedIndex = Math.Max(layouts.IndexOf(showing) + 1, 0);
    }

    // -----------------------------------------------------------------------
    // Colors: a swatch for each color written, or token naming one
    // -----------------------------------------------------------------------

    private List<CodeSwatch> Swatches()
    {
        List<CodeSwatch> swatches = [];
        foreach (ThemeValue value in _map.Values)
        {
            if (value.Text is not { } written || value.Section is not ("Tokens" or "Set"))
            {
                continue;
            }
            if (written.StartsWith('#') && ColorPicker.TryParseHex(written, out Vector4 srgba))
            {
                int start = value.ValueStart, length = value.ValueLength;
                swatches.Add(new CodeSwatch(start, length, srgba, $"{value.Name}: {written} (click to pick)",
                    rect => PickColor(start, length, srgba, rect)));
            }
            else if (written.StartsWith('@') && ResolveColor(written, []) is { } resolved && TokenValue(written) is { } token)
            {
                swatches.Add(new CodeSwatch(value.ValueStart, value.ValueLength, resolved,
                    $"{value.Name}: {written} (click to go to @{token.Name})", _ => Editor.SelectAt(token.ValueStart, token.ValueLength)));
            }
        }
        return swatches;
    }

    // The token a reference names ("@accent" or "@accent/50%"); null if the text has none by that name.
    private ThemeValue? TokenValue(string reference)
    {
        string name = reference[1..].Split('/')[0];
        return _map.Values.FirstOrDefault(value => value.Section == "Tokens" && value.Name == name);
    }

    // A reference's color, through tokens naming tokens, at its opacity; null if it isn't one.
    private Vector4? ResolveColor(string reference, HashSet<string> seen)
    {
        if (TokenValue(reference) is not { Text: { } inner } token || !seen.Add(token.Name))
        {
            return null;
        }
        Vector4? color = inner.StartsWith('#') && ColorPicker.TryParseHex(inner, out Vector4 srgba) ? srgba
            : inner.StartsWith('@') ? ResolveColor(inner, seen)
            : null;
        int slash = reference.IndexOf('/');
        if (color is { } found && slash > 0 &&
            float.TryParse(reference[(slash + 1)..].TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out float percent))
        {
            return found with { W = found.W * percent / 100 };
        }
        return color;
    }

    /// <summary>
    /// Opens the color picker on a color written in the text (a swatch's
    /// click): each change rewrites it in place, a drag undoing as one step.
    /// </summary>
    internal void PickColor(int start, int length, Vector4 srgba, RectangleF at)
    {
        _picker?.Close();
        if (Editor.Root is not { } root)
        {
            return;
        }
        string original = Editor.Text.Substring(start, Math.Min(length, Editor.Text.Length - start));
        bool shortForm = original.Length == 9; // "#rrggbb" with its quotes: kept so while opaque
        Editor.Field.Select(start, start + length); // shows which value, and starts a new undo step
        ColorPicker picker = new() { HasAlpha = true, Color = PropertyFields.Linear(srgba), Position = new Vector2(at.X, at.Bottom + 4) };
        int current = length;
        picker.ColorChanged += changed =>
        {
            string hex = PropertyFields.Hex(PropertyFields.Srgb(changed.Color));
            if (shortForm && hex.EndsWith("ff", StringComparison.Ordinal))
            {
                hex = hex[..7];
            }
            string quoted = "\"" + hex + "\"";
            Editor.Replace(start, current, quoted, merge: true);
            current = quoted.Length;
        };
        _picker = picker;
        picker.Open(root);
    }

    // -----------------------------------------------------------------------
    // Fonts: a style's Font named after its file, a click choosing another
    // -----------------------------------------------------------------------

    private List<CodeHint> FontHints(string text)
    {
        List<CodeHint> hints = [];
        foreach (ThemeValue value in _map.Values)
        {
            if (value.Section != "Set" || value.Name != "Font" || value.Text is not { } written)
            {
                continue;
            }
            AssetEntry? font = AssetId.TryParse(written, out AssetId id) ? _shell.Database?.Find(id) : null;
            string shown = font is not null ? System.IO.Path.GetFileName(font.Path)
                : written.Length == 0 ? "Choose a font…"
                : "Not a font in the project: choose one…";
            int start = value.ValueStart, length = value.ValueLength;
            hints.Add(new CodeHint(ThemeText.LineOf(text, value.ValueStart), shown, "Click to choose a font from the project",
                rect => ChooseFont(start, length, rect)));
        }
        return hints;
    }

    /// <summary>The fonts in the project, by path: what a font hint's menu lists.</summary>
    internal IReadOnlyList<AssetEntry> Fonts => _shell.Database is { } database
        ? [.. database.Assets.Where(asset => asset.Importer == "Font").OrderBy(asset => asset.Path, StringComparer.Ordinal)]
        : [];

    /// <summary>Writes a font's GUID over a Font value in the text (a font hint's menu does).</summary>
    internal void SetFont(int start, int length, AssetEntry font) => Editor.Replace(start, length, "\"" + font.Id + "\"");

    private void ChooseFont(int start, int length, RectangleF at)
    {
        ContextMenu menu = new();
        IReadOnlyList<AssetEntry> fonts = Fonts;
        if (fonts.Count == 0)
        {
            MenuItem none = menu.Add("No fonts in the project: add a .ttf or .otf to Assets", () => { });
            none.State |= UIState.Disabled;
        }
        foreach (AssetEntry font in fonts)
        {
            menu.Add(font.Path, () => SetFont(start, length, font));
        }
        menu.Open(Editor, new Vector2(at.X, at.Bottom));
    }

    // -----------------------------------------------------------------------
    // Applied Styles
    // -----------------------------------------------------------------------

    /// <summary>The preview picked an element (a click): its applied styles are listed.</summary>
    internal void Picked(UIElement? element) => FillApplied();

    /// <summary>Takes the caret to a style of the file (Applied Styles' buttons do).</summary>
    internal void GoToStyle(int index)
    {
        if (index >= 0 && index < _map.StyleStarts.Count)
        {
            Editor.SelectAt(_map.StyleStarts[index]);
        }
    }

    // The styles matching the picked element, most specific first (later first among equals): a value another
    // style above sets, or code set on the element, is marked overridden.
    private void FillApplied()
    {
        _applied.Clear();
        if (Preview.Picked is not { Root: not null } element || Preview.Theme is not { } theme)
        {
            _applied.Add(PropertyFields.Placeholder("Click an element in the preview to see the styles that apply to it."));
            return;
        }
        Label what = new(Describe(element)) { Wrap = true };
        what.Classes.Add("field-header");
        _applied.Add(what);
        var matching = theme.Styles.Select((style, i) => (Style: style, Index: i))
            .Where(each => each.Style.Selector.Matches(element))
            .OrderByDescending(each => each.Style.Selector.Specificity).ThenByDescending(each => each.Index).ToList();
        if (matching.Count == 0)
        {
            _applied.Add(PropertyFields.Placeholder("No style matches it."));
            return;
        }
        string text = Editor.Text;
        HashSet<StyledProperty> set = [];
        foreach ((Style style, int i) in matching)
        {
            int own = i - Preview.DefaultStyles;
            bool inFile = own >= 0 && own < _map.StyleStarts.Count;
            Button heading = new()
            {
                Text = inFile ? $"{style.Selector.Text} (line {ThemeText.LineOf(text, _map.StyleStarts[own]) + 1})"
                    : $"{style.Selector.Text} (default theme)",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ToolTip = inFile ? "Go to this style" : "The default theme's: a game's theme goes over it",
            };
            if (!inFile)
            {
                heading.State |= UIState.Disabled;
            }
            heading.Clicked += _ => GoToStyle(own);
            _applied.Add(heading);
            IEnumerable<(string Name, string Value)> values = inFile
                ? _map.Values.Where(value => value.Style == own && value.Section == "Set")
                    .Select(value => (value.Name, text.Substring(value.ValueStart, Math.Min(value.ValueLength, text.Length - value.ValueStart))))
                : style.Values.Select(value => (value.Key.Name, Shown(value.Key.Name, value.Value)));
            foreach ((string name, string value) in values)
            {
                StyledProperty? property = StyledProperty.Find(name);
                bool overridden = property is not null && (set.Contains(property) || element.IsSet(property));
                if (property is not null)
                {
                    set.Add(property);
                }
                _applied.Add(new Label(overridden ? $"{name}: {value} (overridden)" : $"{name}: {value}")
                {
                    Wrap = true, Margin = new Thickness(12, 0, 0, 0), Opacity = overridden ? 0.45f : 1,
                });
            }
        }
    }

    // An element as a selector would name it: its type, classes, and states.
    private static string Describe(UIElement element)
    {
        StringBuilder text = new(element.GetType().Name);
        foreach (string name in element.Classes)
        {
            text.Append('.').Append(name);
        }
        foreach (UIState state in new[] { UIState.Hover, UIState.Pressed, UIState.Focus, UIState.Disabled })
        {
            if ((element.State & state) != 0)
            {
                text.Append(':').Append(state.ToString().ToLowerInvariant());
            }
        }
        return text.ToString();
    }

    // A default theme's value as a file would write it: colors in hex, four numbers as one or a list.
    private static string Shown(string name, object value) => value switch
    {
        Vector4 color when LayoutProperties.DescribeStyled(name)?.Kind == LayoutValueKind.Color => PropertyFields.Hex(color),
        Vector4 four => Numbers(four.X, four.Y, four.Z, four.W),
        Thickness { Left: var l, Top: var t, Right: var r, Bottom: var b } => Numbers(l, t, r, b),
        float number => Number(number),
        _ => value.ToString() ?? "",
    };

    private static string Numbers(float a, float b, float c, float d) =>
        a == b && b == c && c == d ? Number(a) : $"[{Number(a)}, {Number(b)}, {Number(c)}, {Number(d)}]";

    private static string Number(float number) => number.ToString("0.##", CultureInfo.InvariantCulture);

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    private static IEnumerable<UIElement> Descendants(UIElement element)
    {
        foreach (UIElement child in element.Children)
        {
            yield return child;
            foreach (UIElement inner in Descendants(child))
            {
                yield return inner;
            }
        }
    }

    private static string TitleOf(Shell shell, AssetId asset) => System.IO.Path.GetFileName(shell.Database?.Find(asset)?.Path ?? "?");

    private static string? ReadText(string file)
    {
        try
        {
            return File.Exists(file) ? File.ReadAllText(file) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
