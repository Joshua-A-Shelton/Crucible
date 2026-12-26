using System.Numerics;
using Crucible.Assets;
using Crucible.Loop;
using Crucible.Platform;
using Crucible.UI;
using H = Crucible.Editor.HierarchyChecks;
using L = Crucible.Editor.UILayoutWorkspaceChecks;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Editor;

/// <summary>
/// The UI theme tab checking itself (ADRs 0174, 0176), for CTest's
/// launcher.jit.ui-theme: run with the Diorama's project and
/// <c>--game-arg check-ui-theme=&lt;folder&gt;</c>. On a copy: Create makes
/// a theme and opens its text, the project's theme unchanged; the preview
/// says it has no font until the text gives one; a theme typed in shows on
/// Controls, red, and green under the pointer; its parts are highlighted,
/// colors get squares in the text and the font its file's name; a click
/// lists the Applied Styles and goes to a style's line; a mistake marks its
/// line and keeps the last good theme; Tab and Enter indent; completion as
/// typed and on Ctrl+Space; a color's square opens the picker, which
/// rewrites it, a drag undoing as one; the preview pans and zooms; Ctrl+S saves the text as typed, comments and
/// all; a change on disk is read again; a project layout in the preview;
/// the layout editor's Open Theme and zoom; Assets' menu items. The window
/// is saved as ui-theme.png, and with the completion list open as
/// ui-theme-completion.png.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class UIThemeWorkspaceChecks : GameSystem
{
    private const string FontGuid = "4c8e2a61-3f9d-4b07-a5e1-6d2c9b8f0a13";
    private const int ScancodeReturn = 40, ScancodeEscape = 41, ScancodeTab = 43, ScancodeSpace = 44, ScancodeDown = 81;

    // A theme as someone would type it: a comment, a token, a font for everything, buttons red, green when hovered.
    private const string Typed = $$"""
        {
          // The game's look.
          "$guid": "{{Guid}}",
          "Tokens": {
            "accent": "#e01010"
          },
          "Styles": [
            { "Selector": "*", "Set": { "Font": "{{FontGuid}}" } },
            { "Selector": "Button", "Set": { "Background": "@accent" } },
            { "Selector": "Button:hover", "Set": { "Background": "#10e010" } }
          ]
        }

        """;

    private const string Guid = "6a2f8e13-4b7c-4d90-a1e5-3c8b9d2f7e61";

    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-ui-theme", out string? folder))
        {
            Enabled = false;
            return;
        }
        _folder = folder;
        _script = Script().GetEnumerator();
        _wait = 3;
    }

    public override void Run(FrameContext context)
    {
        if (_script is null || _wait-- > 0)
        {
            return;
        }
        try
        {
            if (_script.MoveNext())
            {
                _wait = _script.Current;
                return;
            }
        }
        catch (Exception exception)
        {
            Check(false, "the script ran", exception.ToString());
        }
        _script = null;
        Console.WriteLine(_failures == 0
            ? $"UIThemeWorkspaceChecks: all {_checks} checks passed"
            : $"UIThemeWorkspaceChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        AssetChecks.OpenCopy(shell, Path.Combine(Path.GetFullPath(_folder), "ui-theme-project"),
            Path.Combine("Assets", "Scenes", "Village.crscene"));
        shell.RestoreLayout(null);
        yield return 3;
        Project project = shell.Project!;
        AssetDatabase database = shell.Database!;
        UIRoot root = shell.Main.Root;
        WindowHandle main = shell.Main.Window;
        string fonts = Path.Combine(project.AssetsFolder, "Fonts");
        Directory.CreateDirectory(fonts);
        File.Copy(Path.Combine(Shell.FontsFolder(), Shell.StarterFont), Path.Combine(fonts, Shell.StarterFont), overwrite: true);
        File.WriteAllText(Path.Combine(fonts, Shell.StarterFont + ".crmeta"), $$"""{ "Guid": "{{FontGuid}}", "Importer": "Font" }""");
        shell.RefreshAssets();
        yield return 2;

        // Create > UI Theme: its text in the tab, not chosen as the project's theme.
        AssetId before = project.UITheme;
        string? path = shell.CreateUITheme("New UI Theme.crstyle");
        yield return 3;
        AssetEntry? entry = path is null ? null : database.Find(path);
        Check(path == "New UI Theme.crstyle" && entry is { Importer: "Style" }, "Create > UI Theme makes New UI Theme.crstyle", path ?? "none");
        if (entry is null)
        {
            yield break;
        }
        AssetId id = entry.Id;
        UIThemeWorkspace? tab = Tab(shell, id);
        Check(tab is { IsLoaded: true, IsDirty: false } && tab.Editor.Text.Contains("\"Selector\": \"*\"", StringComparison.Ordinal) &&
              project.UITheme == before, "it opens as text with a * style, nothing unsaved, and isn't made the project's theme");
        if (tab is null)
        {
            yield break;
        }
        // Fill: the UI laid out at the preview's own size, fitted at 100% with nothing around it.
        Vector2 filled = tab.ScreenSize;
        Check(tab.SizeIndex == PreviewZoom.FillIndex && tab.Preview.Zoom.IsFitted && MathF.Abs(tab.Preview.Zoom.Percent - 100) < 1 &&
              MathF.Abs(filled.X - (tab.Preview.ActualSize.X - 16) * root.Scale) < 1.5f,
            "the theme editor's preview starts at Fill: the preview's own size, at 100%",
            $"{filled} in {tab.Preview.ActualSize}, {tab.Preview.Zoom.Percent}%");
        tab.SizeIndex = 0; // 1280 × 720
        yield return 4;
        Check(tab.Showing == "Controls" && tab.Preview.Content is not null, "the preview shows Controls");
        Check(tab.Problem.StartsWith("No font", StringComparison.Ordinal), "with no font set, the toolbar says so", tab.Problem);

        // A theme typed in (here, replaced whole, as a paste): the preview follows, the helpers appear.
        CodeEditor editor = tab.Editor;
        editor.Replace(0, editor.Text.Length, Typed);
        yield return 2;
        Check(tab.Problem.StartsWith("The $guid isn't this theme's ID", StringComparison.Ordinal),
            "a $guid that isn't the asset's is warned of", tab.Problem);
        string typed = Typed.Replace(Guid, id.ToString(), StringComparison.Ordinal); // its own, as pasting into it should keep
        editor.Replace(0, editor.Text.Length, typed);
        yield return 4;
        Check(tab.Problem.Length == 0 && editor.ErrorLine is null && tab.IsDirty && tab.HasUnsavedChanges,
            "a theme typed in reads: nothing to say, the tab marked unsaved", tab.Problem);
        IReadOnlyList<CodeInlay> inlays = editor.Reading.Inlays;
        Check(inlays.Count == 3 && inlays.Select(inlay => inlay.ToolTip).Count(tip => tip.Contains("@accent", StringComparison.Ordinal)) == 1,
            "a square for each color: the token, the style using it, and the hover color",
            string.Join(" | ", inlays.Select(inlay => inlay.ToolTip)));
        Check(editor.Reading.Hints is [{ Text: Shell.StarterFont, Line: 7 }], "the font's GUID is named by its file",
            string.Join(" | ", editor.Reading.Hints.Select(hint => $"{hint.Line}: {hint.Text}")));
        // Highlighting: each part by what it is to a theme.
        CodeTokenKind? KindAt(string written) => editor.Reading.Tokens
            .Where(token => token.Start == editor.Text.IndexOf(written, StringComparison.Ordinal)).Select(token => (CodeTokenKind?)token.Kind).FirstOrDefault();
        Check(KindAt("// The game's look.") == CodeTokenKind.Comment && KindAt("\"Tokens\"") == CodeTokenKind.Property &&
              KindAt("\"Button:hover\"") == CodeTokenKind.Selector && KindAt("\"@accent\"") == CodeTokenKind.Reference &&
              KindAt("\"#10e010\"") == CodeTokenKind.String && KindAt("{") == CodeTokenKind.Punctuation &&
              editor.Field.SpanColors.Length == editor.Reading.Tokens.Count,
            "comments, keys, selectors, @tokens, strings, and punctuation are each colored",
            $"{KindAt("// The game's look.")} {KindAt("\"Tokens\"")} {KindAt("\"Button:hover\"")} {KindAt("\"@accent\"")} {KindAt("\"#10e010\"")}");
        // The square sits in a gap before the value: the text after it moved aside.
        int hex = editor.Text.IndexOf("\"#10e010\"", StringComparison.Ordinal);
        CodeInlay? hoverSquare = inlays.FirstOrDefault(inlay => inlay.Index == hex);
        if (editor.Field.Layout is { } shaped && hoverSquare is not null && editor.InlayBounds(hoverSquare) is { } square)
        {
            float advance = shaped.Caret(hex).X - shaped.Caret(hex - 1).X, space = shaped.Caret(hex - 1).X - shaped.Caret(hex - 2).X;
            float caretX = editor.Field.Bounds.X + editor.Field.Padding.Left + shaped.Caret(hex).X;
            Check(advance > space + 10 && square.Right <= caretX + 0.5f && square.X >= caretX - advance,
                "a color's square sits in a gap before it, the text moved aside", $"{advance} vs {space}, {square} before {caretX}");
        }
        else
        {
            Check(false, "the hover color has a square");
        }
        Button? button = Descendants(tab.Preview.Content).OfType<Button>().FirstOrDefault(each => each.Text == "Button" && each.IsEnabled);
        Check(button is not null, "Controls has an enabled button");
        if (button is null)
        {
            yield break;
        }
        Vector2 inside = new(button.Bounds.X + 6, button.Bounds.Y + button.ActualSize.Y / 2); // clear of its text
        Vector4 pixel = default;
        for (long started = Environment.TickCount64; Environment.TickCount64 - started < 3000;) // Button's color fades, on the clock
        {
            pixel = L.PixelAt(tab.Preview.Surface, inside);
            if (pixel.X > 0.7f && pixel.Y < 0.2f)
            {
                break;
            }
            yield return 1;
        }
        Check(pixel.X > 0.7f && pixel.Y < 0.2f, "a button set to @accent draws red", pixel.ToString());
        H.Send(root, V.Motion(tab.Preview.ToView(inside)));
        for (long started = Environment.TickCount64; Environment.TickCount64 - started < 3000;)
        {
            yield return 1;
            pixel = L.PixelAt(tab.Preview.Surface, inside);
            if (pixel.Y > 0.7f && pixel.X < 0.2f)
            {
                break;
            }
        }
        Check((button.State & UIState.Hover) != 0 && pixel.Y > 0.7f && pixel.X < 0.2f, "pointed at, it's hovered and draws green", pixel.ToString());

        // A click: Applied Styles, as written; a style's button takes the caret to its line.
        V.Click(root, tab.Preview.ToView(inside));
        yield return 2;
        IReadOnlyList<string> applied = tab.AppliedLines;
        Check(tab.Preview.Picked == button && applied.Contains("Button:hover (line 10)") && applied.Contains("Background: \"#10e010\"") &&
              applied.Contains("Background: \"@accent\" (overridden)"),
            "a click lists the styles applying to it as written, the token's value overridden", string.Join(" | ", applied));
        tab.GoToStyle(2);
        yield return 1;
        Check(editor.Field.IsFocused && ThemeText.LineOf(editor.Text, editor.Field.CaretIndex) == 9, "Go to a style puts the caret on its line");

        // A mistake: its line marked, said in the toolbar, the last good theme kept; undone with Ctrl+Z in the text.
        int hover = editor.Text.IndexOf("\"Background\": \"#10e010\"", StringComparison.Ordinal);
        editor.Replace(hover + 1, "Background".Length, "Bckground");
        yield return 2;
        Check(editor.ErrorLine == 9 && tab.Problem.StartsWith("Line 10: ", StringComparison.Ordinal) && tab.Problem.Contains("Bckground", StringComparison.Ordinal),
            "a property that isn't one: its line marked and said", $"{editor.ErrorLine}: {tab.Problem}");
        pixel = L.PixelAt(tab.Preview.Surface, inside);
        Check(tab.Preview.Theme is not null && pixel.Y > 0.7f, "the preview keeps the last theme that read", pixel.ToString());
        editor.Field.Focus();
        L.Key(root, main, Keycode.Z, KeyModifiers.Ctrl);
        yield return 2;
        Check(editor.ErrorLine is null && tab.Problem.Length == 0 && editor.Text == typed, "Ctrl+Z in the text undoes it");
        int brace = editor.Text.LastIndexOf('}');
        editor.Replace(brace, 1, "");
        yield return 2;
        Check(editor.ErrorLine is not null && tab.Problem.Contains("not JSON", StringComparison.Ordinal), "JSON that won't read is marked too", tab.Problem);
        editor.Undo();
        yield return 1;

        // Scrolled both ways, a click puts the caret where it lands and leaves the view where it is.
        string padding = string.Concat(Enumerable.Range(0, 60).Select(i => $"  // line {i} {new string('-', 200)}\n"));
        int end = editor.Text.Length;
        editor.Replace(end, 0, padding);
        yield return 2;
        editor.Scroll.Offset = new Vector2(120, 300);
        yield return 2;
        Vector2 offset = editor.Scroll.Offset;
        System.Drawing.RectangleF viewport = editor.Scroll.Bounds;
        Vector2 clicked = new(viewport.X + viewport.Width / 2, viewport.Y + viewport.Height / 2);
        tab.Preview.Focus(); // the click comes from elsewhere: it focuses the text too
        yield return 1;
        V.Click(root, clicked);
        yield return 3;
        int landed = editor.Field.CaretIndex;
        int under = editor.Field.Layout?.HitTest(clicked - new Vector2(editor.Field.Bounds.X + editor.Field.Padding.Left,
            editor.Field.Bounds.Y + editor.Field.Padding.Top)) ?? -1;
        Check(Vector2.Distance(editor.Scroll.Offset, offset) < 0.5f && landed == under,
            "a click in scrolled text puts the caret where it lands and leaves the view where it is",
            $"{offset} then {editor.Scroll.Offset}, caret {landed} for {under}");
        editor.Undo();
        yield return 1;

        // Tab indents to two spaces; Enter keeps the line's indent, one step more after a bracket.
        int tokens = editor.Text.IndexOf("\"Tokens\": {", StringComparison.Ordinal) + "\"Tokens\": {".Length;
        editor.SelectAt(tokens);
        H.Send(root, H.KeyDown(ScancodeReturn, Keycode.Return));
        H.Type(root, "\"line\": 1,");
        int at = editor.Text.IndexOf("\"line\"", StringComparison.Ordinal);
        Check(at > 0 && editor.Text[(at - 5)..at] == "\n    ", "Enter after a bracket indents one step more",
            at > 5 ? editor.Text[(at - 6)..(at + 6)].Replace("\n", "\\n", StringComparison.Ordinal) : "");
        editor.SelectAt(at);
        H.Send(root, H.KeyDown(ScancodeTab, Keycode.Tab));
        Check(editor.Text[(at - 5)..(at + 3)] == "\n      \"", "Tab indents two spaces", editor.Text[(at - 5)..(at + 3)]);
        H.Send(root, new InputEvent { Type = InputEventType.KeyDown, Code = ScancodeTab, Keycode = Keycode.Tab, Modifiers = (uint)KeyModifiers.Shift });
        Check(editor.Text[(at - 5)..(at + 1)] == "\n    \"" && editor.Field.IsFocused, "Shift+Tab takes them away, and focus stays");
        editor.Undo();
        editor.Undo();
        editor.Undo();
        editor.Undo();
        yield return 1;
        Check(editor.Text == typed, "and all undoes", editor.Text);

        // Completion as typed: a new key in a Button style lists the properties a Button has.
        int hoverEnd = editor.Text.IndexOf("\"#10e010\"", StringComparison.Ordinal) + "\"#10e010\"".Length;
        editor.SelectAt(hoverEnd);
        H.Type(root, ", \"Bor");
        yield return 1;
        yield return 1;
        V.Save(shell.Main.Surface, Path.Combine(_folder, "ui-theme-completion.png"));
        IReadOnlyList<CodeChoice> listed = editor.Completions;
        Check(listed.Count >= 2 && listed.All(choice => choice.Label.StartsWith("Bor", StringComparison.Ordinal)) &&
              listed.Any(choice => choice.Label == "BorderColor" && choice.Detail == "color"),
            "typing a key lists the properties starting so, with what each holds",
            string.Join(" | ", listed.Select(choice => $"{choice.Label} ({choice.Detail})")));
        int chosen = listed.ToList().FindIndex(choice => choice.Label == "BorderWidth");
        for (int i = editor.CompletionIndex; i < chosen; ++i)
        {
            H.Send(root, H.KeyDown(ScancodeDown, ScancodeDown | (1u << 30)));
        }
        H.Send(root, H.KeyDown(ScancodeReturn, Keycode.Return));
        yield return 1;
        Check(editor.Completions.Count == 0 && editor.Text.Contains("\"#10e010\", \"BorderWidth\": } }", StringComparison.Ordinal) &&
              editor.Field.CaretIndex == editor.Text.IndexOf("\"BorderWidth\":", StringComparison.Ordinal) + "\"BorderWidth\":".Length,
            "Down and Enter write the choice, closing the key with its colon", editor.Text.Split('\n')[9]);
        editor.Undo();
        editor.Undo();
        yield return 1;
        Check(editor.Text == typed, "and it undoes", editor.Text.Split('\n')[9]);
        // A selector's state after ':'; a token after '@'; Ctrl+Space asks anywhere; Escape closes.
        int state = editor.Text.IndexOf("hover\"", StringComparison.Ordinal);
        editor.Field.Focus();
        editor.Field.Select(state, state + "hover".Length);
        H.Type(root, "h");
        yield return 1;
        Check(editor.Completions is [{ Label: "hover", Detail: "state" }], "a selector's ':' lists its states",
            string.Join(" | ", editor.Completions.Select(choice => choice.Label)));
        H.Send(root, H.KeyDown(ScancodeTab, Keycode.Tab));
        yield return 1;
        Check(editor.Text == typed, "Tab writes it too");
        int reference = editor.Text.IndexOf("@accent", StringComparison.Ordinal);
        editor.Field.Select(reference, reference + "@accent".Length);
        H.Type(root, "@");
        yield return 1;
        Check(editor.Completions.Any(choice => choice.Label == "@accent" && choice.Detail == "#e01010"), "'@' lists the tokens, with their values",
            string.Join(" | ", editor.Completions.Select(choice => $"{choice.Label} {choice.Detail}")));
        H.Send(root, H.KeyDown(ScancodeEscape, Keycode.Escape));
        Check(editor.Completions.Count == 0, "Escape closes the list");
        editor.Undo();
        yield return 1;
        int key = editor.Text.IndexOf("\"Background\": \"@accent\"", StringComparison.Ordinal) + 3;
        editor.SelectAt(key);
        H.Send(root, new InputEvent { Type = InputEventType.KeyDown, Code = ScancodeSpace, Keycode = Keycode.Space, Modifiers = (uint)KeyModifiers.Ctrl });
        yield return 1;
        Check(editor.Completions.Any(choice => choice.Label == "Background") && editor.Completions.All(choice => choice.Label.StartsWith("Ba", StringComparison.OrdinalIgnoreCase) ||
                  choice.Label.Contains("Ba", StringComparison.OrdinalIgnoreCase)),
            "Ctrl+Space lists what fits the word at the caret", string.Join(" | ", editor.Completions.Select(choice => choice.Label)));
        H.Send(root, H.KeyDown(ScancodeEscape, Keycode.Escape));
        yield return 1;
        Check(editor.Text == typed && editor.Completions.Count == 0, "nothing written until a choice is");

        // The token's square: the picker rewrites its color in place, a drag undoing as one step.
        editor.Scroll.Offset = Vector2.Zero; // the token's line starts in view
        yield return 2;
        CodeInlay? token = editor.Reading.Inlays.FirstOrDefault(inlay => inlay.ToolTip.StartsWith("accent:", StringComparison.Ordinal));
        if (token is not null && editor.InlayBounds(token) is { } squareAt)
        {
            V.Click(root, new Vector2(squareAt.X + squareAt.Width / 2, squareAt.Y + squareAt.Height / 2));
        }
        yield return 2;
        ColorPicker? picker = tab.Picker;
        Check(picker is not null, "a color's square opens the picker");
        picker?.PickHue(0.33f);
        yield return 1;
        picker?.PickHue(0.66f);
        yield return 1;
        string recolored = editor.Text;
        Check(!recolored.Contains("#e01010", StringComparison.Ordinal) &&
              System.Text.RegularExpressions.Regex.IsMatch(recolored, "\"accent\": \"#[0-9a-f]{6}\""),
            "picking rewrites the value, kept short while opaque", recolored.Split('\n')[4]);
        picker?.Close();
        yield return 1;
        editor.Undo();
        yield return 1;
        Check(editor.Text == typed, "the picker's changes undo as one step", editor.Text.Split('\n')[4]);

        // The font's note: choosing a font writes its GUID.
        ThemeValue font = tab.Map.Values.First(value => value.Name == "Font");
        ThemeLanguage.SetFont(editor, font.ValueStart, font.ValueLength, tab.Language.Fonts.Single());
        Check(editor.Text == typed && tab.Language.Fonts.Count == 1, "choosing a font writes its GUID (here the same one)");

        // The wheel pans (Shift sideways); Ctrl+wheel zooms about the pointer; Space+drag pans; the screen stays in sight.
        Vector2 center = new(640, 360);
        Vector2 placed = tab.Preview.ToView(center);
        float percent = tab.Preview.Zoom.Percent;
        H.Send(root, Wheel(placed, 0, -1, KeyModifiers.None));
        yield return 1;
        Vector2 panned = tab.Preview.ToView(center);
        Check(panned.Y < placed.Y - 1 && MathF.Abs(panned.X - placed.X) < 0.01f && MathF.Abs(tab.Preview.Zoom.Percent - percent) < 0.01f,
            "the wheel pans the preview, at the same zoom", $"{placed} then {panned}");
        H.Send(root, Wheel(panned, 0, -1, KeyModifiers.Shift));
        yield return 1;
        Vector2 sideways = tab.Preview.ToView(center);
        // As a scroll view scrolls: Shift+wheel down is the wheel's left.
        Check(sideways.X > panned.X + 1 && MathF.Abs(sideways.Y - panned.Y) < 0.01f, "Shift+wheel pans sideways", $"{panned} then {sideways}");
        H.Send(root, Wheel(sideways, 0, 1, KeyModifiers.Ctrl));
        yield return 1;
        Vector2 zoomed = tab.Preview.ToView(center);
        Check(tab.Preview.Zoom.Percent > percent * 1.1f && Vector2.Distance(zoomed, sideways) < 0.5f,
            "Ctrl+wheel zooms in about the pointer", $"{percent}% then {tab.Preview.Zoom.Percent}%, {sideways} then {zoomed}");
        tab.Preview.Focus();
        H.Send(root, new InputEvent { Type = InputEventType.KeyDown, Code = ScancodeSpace, Keycode = Keycode.Space });
        H.Send(root, V.Motion(zoomed), V.Button(zoomed, true), V.Motion(zoomed + new Vector2(30, 20)), V.Button(zoomed + new Vector2(30, 20), false));
        H.Send(root, new InputEvent { Type = InputEventType.KeyUp, Code = ScancodeSpace, Keycode = Keycode.Space });
        yield return 1;
        Vector2 dragged = tab.Preview.ToView(center);
        Check(Vector2.Distance(dragged, zoomed + new Vector2(30, 20)) < 0.5f && tab.Preview.Picked == button,
            "a drag with Space held pans, and picks nothing", $"{zoomed} then {dragged}");
        tab.Preview.Zoom.PanBy(new Vector2(1e6f, 1e6f));
        Vector2 corner = tab.Preview.ToView(Vector2.Zero);
        RectangleBounds(tab.Preview, out Vector2 viewMin, out Vector2 viewMax);
        Check(corner.X <= viewMax.X - 47 && corner.Y <= viewMax.Y - 47, "panned far, the screen stays in sight", $"{corner} in {viewMax}");
        tab.Preview.Zoom.ZoomAbout(tab.Preview.ActualSize / 2, 2);
        tab.Preview.Zoom.Fit();
        Check(tab.Preview.Zoom.IsFitted && MathF.Abs(tab.Preview.Zoom.Percent - percent) < 0.01f, "Fit puts it back");
        tab.Preview.Zoom.ActualSize();
        Check(MathF.Abs(tab.Preview.Zoom.Percent - 100) < 0.01f, "100% is one screen pixel to one of the editor's");
        tab.Preview.Zoom.Fit();
        tab.SizeIndex = PreviewZoom.FillIndex; // the picture at Fill, as the tab opens
        yield return 4;
        V.Save(shell.Main.Surface, Path.Combine(_folder, "ui-theme.png"));
        tab.SizeIndex = 0;
        yield return 2;

        // Ctrl+S: the text as typed, comments and all; it reads as a theme and imports.
        editor.Field.Focus();
        L.Key(root, main, Keycode.S, KeyModifiers.Ctrl);
        yield return 3;
        string file = project.FileOf(path!);
        Check(File.ReadAllText(file) == typed && !tab.IsDirty && !tab.HasUnsavedChanges, "Ctrl+S saves the text as typed, comment and all");
        ImportResult? imported = database.ImportAll().FirstOrDefault(result => result.Id == id);
        Check(imported is null || imported.Outcome != ImportOutcome.Failed, "it imports", imported?.Error ?? "");

        // Changed on disk while nothing is unsaved: read again.
        string changed = typed.Replace("#10e010", "#1010e0", StringComparison.Ordinal);
        File.WriteAllText(file, changed);
        yield return 3;
        Check(editor.Text == changed && !tab.IsDirty, "a change on disk is read again");

        // A layout of the project in the preview.
        File.WriteAllText(Path.Combine(project.AssetsFolder, "Menu.crui"), """
            { "Type": "AnchorPanel", "Children": [ { "Type": "Button", "Text": "Go", "Anchors": "Center", "Width": 300, "Height": 100 } ] }
            """);
        shell.RefreshAssets();
        yield return 2;
        tab.Showing = "Menu.crui";
        for (long started = Environment.TickCount64; Environment.TickCount64 - started < 3000;)
        {
            yield return 1;
            pixel = L.PixelAt(tab.Preview.Surface, new Vector2(500, 330)); // inside the button, clear of its text and the pointer
            if (pixel.X > 0.7f && pixel.Y < 0.2f)
            {
                break;
            }
        }
        Check(tab.Showing == "Menu.crui" && tab.Preview.Content is AnchorPanel && pixel.X > 0.7f && pixel.Y < 0.2f,
            "a layout of the project shows with the theme", pixel.ToString());

        // A theme with comments and no font, chosen as the project's: the layout editor's Open Theme opens its text.
        const string plainText = """
            {
              // A theme with no font.
              "$guid": "5b7e9c21-0d4f-4a83-b6e2-9f1c3a8d7e40",
              "Styles": [ { "Selector": "Label", "Set": { "FontSize": 20 } } ]
            }
            """;
        File.WriteAllText(Path.Combine(project.AssetsFolder, "Plain.crstyle"), plainText);
        shell.RefreshAssets();
        AssetEntry? plain = database.Find("Plain.crstyle");
        if (plain is not null)
        {
            project.SetUITheme(plain.Id);
        }
        string? layoutPath = shell.CreateUILayout("New UI Layout.crui");
        yield return 3;
        UILayoutWorkspace? layoutTab = shell.Workspaces.OfType<UILayoutWorkspace>().FirstOrDefault(each => each.Layout?.Path == layoutPath);
        layoutTab?.AddElement("Label");
        yield return 4;
        Check(layoutTab?.FontFix == "Open Theme", "the layout editor offers Open Theme", layoutTab?.FontFix ?? "no tab");
        if (layoutTab is not null)
        {
            layoutTab.Preview.Zoom.ZoomAbout(layoutTab.Preview.ActualSize / 2, 2);
            Check(!layoutTab.Preview.Zoom.IsFitted && layoutTab.Preview.Zoom.Bar.Root is not null, "the layout editor's preview zooms too");
            layoutTab.Preview.Zoom.Fit();
        }
        layoutTab?.FixFont();
        yield return 3;
        UIThemeWorkspace? plainTab = plain is null ? null : Tab(shell, plain.Id);
        Check(plainTab?.Editor.Text == plainText, "Open Theme opens the theme's text, comment and all");
        yield return 2;
        Check(plainTab?.Problem.StartsWith("No font", StringComparison.Ordinal) == true, "and says it gives no font", plainTab?.Problem ?? "");

        // Assets' menu: the theme editor, and the file outside the editor (not run: they'd open the system's apps).
        AssetsPanel assets = shell.Main.DockSpace.Panels.OfType<AssetsPanel>().Single();
        assets.ShowFolder("");
        yield return 2;
        AssetTile? tile = assets.Tiles.FirstOrDefault(each => each.Path == "New UI Theme.crstyle");
        ContextMenu? menu = tile is null ? null : assets.ShowMenu(tile, default);
        string[] titles = menu is null ? [] : [.. menu.Items.OfType<MenuItem>().Select(item => item.Title)];
        Check(titles.Contains("Edit UI Theme") && titles.Contains("Open in Default App") && titles.Contains("Show in Folder"),
            "a theme's menu opens it in the theme editor, in the default app, or in its folder", string.Join(", ", titles));
        menu?.Close();
        AssetTile? folder = assets.Tiles.FirstOrDefault(each => each.IsFolder);
        ContextMenu? folderMenu = folder is null ? null : assets.ShowMenu(folder, default);
        Check(folderMenu is not null && folderMenu.Items.OfType<MenuItem>().All(item => item.Title is not ("Open in Default App" or "Show in Folder")),
            "a folder's menu doesn't have them");
        folderMenu?.Close();
    }

    private static InputEvent Wheel(Vector2 at, float dx, float dy, KeyModifiers modifiers) => new()
    {
        Type = InputEventType.MouseWheel, X = at.X, Y = at.Y, Dx = dx, Dy = dy, Modifiers = (uint)modifiers,
    };

    private static void RectangleBounds(UIElement element, out Vector2 min, out Vector2 max)
    {
        min = new Vector2(element.Bounds.X, element.Bounds.Y);
        max = min + element.ActualSize;
    }

    private static UIThemeWorkspace? Tab(Shell shell, AssetId id) =>
        shell.Workspaces.OfType<UIThemeWorkspace>().FirstOrDefault(workspace => workspace.Asset == id);

    private static IEnumerable<UIElement> Descendants(UIElement? element)
    {
        if (element is null)
        {
            yield break;
        }
        foreach (UIElement child in element.Children)
        {
            yield return child;
            foreach (UIElement inner in Descendants(child))
            {
                yield return inner;
            }
        }
    }

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"UIThemeWorkspaceChecks: FAILED: {what} {detail}");
        }
    }
}
