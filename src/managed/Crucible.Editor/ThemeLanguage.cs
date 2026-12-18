using System.Drawing;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using Crucible.Assets;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// A <c>.crstyle</c>'s language (ADR 0176): JSON with comments, colored by
/// what each part is to a theme (keys, selectors, <c>@token</c>s); a square
/// before each color, written or a token naming one, a click picking it or
/// going to the token; a style's Font named after its file; and completions
/// for where the caret is: the file's and a style's keys, a selector's
/// controls and states, the properties the selector's control has, their
/// values (enum names, project fonts, tokens), and transitions' keys.
/// </summary>
/// <param name="shell">The editor, for the project's fonts; null outside one (tests).</param>
internal sealed class ThemeLanguage(Shell? shell) : ICodeLanguage
{
    private static readonly string[] Easings = ["Linear", "Ease", "EaseIn", "EaseOut", "EaseInOut"];
    private static readonly string[] States = ["hover", "pressed", "focus", "disabled"];
    private static bool _registered;
    // Two readers at once (tests run in parallel) must both wait for every
    // control's styled properties: the flag is set only once they're in.
    private static readonly Lock _registering = new();

    /// <summary>The fonts in the project, by path: what a font's note lists and Font completes to.</summary>
    internal IReadOnlyList<AssetEntry> Fonts => shell?.Database is { } database
        ? [.. database.Assets.Where(asset => asset.Importer == "Font").OrderBy(asset => asset.Path, StringComparer.Ordinal)]
        : [];

    // -----------------------------------------------------------------------
    // Reading: tokens, colors' squares, fonts' notes
    // -----------------------------------------------------------------------

    public CodeReading Read(string text)
    {
        List<Lexeme> lexemes = Lex(text);
        ThemeText map = ThemeText.Read(text);
        return new CodeReading(Tokens(text, lexemes), Inlays(map), Hints(text, map));
    }

    private static List<CodeToken> Tokens(string text, List<Lexeme> lexemes)
    {
        List<CodeToken> tokens = [];
        Walk(text, lexemes, lexemes.Count, (lexeme, frame, isKey) =>
        {
            CodeTokenKind? kind = lexeme.Kind switch
            {
                LexemeKind.Comment => CodeTokenKind.Comment,
                LexemeKind.Number => CodeTokenKind.Number,
                LexemeKind.Word => lexeme.Text(text) is "true" or "false" or "null" ? CodeTokenKind.Keyword : null,
                LexemeKind.Punctuation => CodeTokenKind.Punctuation,
                LexemeKind.String when isKey => CodeTokenKind.Property,
                LexemeKind.String when frame?.Key == "Selector" && frame.Path == "Styles[]" => CodeTokenKind.Selector,
                LexemeKind.String when lexeme.Content(text).StartsWith('@') => CodeTokenKind.Reference,
                LexemeKind.String => CodeTokenKind.String,
                _ => null,
            };
            if (kind is { } found)
            {
                tokens.Add(new CodeToken(lexeme.Start, lexeme.Length, found));
            }
        });
        return tokens;
    }

    // A square before each color written in hex (a click picks it), or token naming one (a click goes to the token).
    private static List<CodeInlay> Inlays(ThemeText map)
    {
        List<CodeInlay> inlays = [];
        foreach (ThemeValue value in map.Values)
        {
            if (value.Text is not { } written || value.Section is not ("Tokens" or "Set"))
            {
                continue;
            }
            if (written.StartsWith('#') && ColorPicker.TryParseHex(written, out Vector4 srgba))
            {
                int start = value.ValueStart, length = value.ValueLength;
                bool shortForm = written.Length == 7; // "#rrggbb": kept so while opaque
                inlays.Add(new CodeInlay(start, srgba, $"{value.Name}: {written} (click to pick)",
                    (editor, rect) => editor.PickColor(start, length, srgba, rect, color => Quoted(color, shortForm))));
            }
            else if (written.StartsWith('@') && ResolveColor(map, written, []) is { } resolved && TokenValue(map, written) is { } token)
            {
                inlays.Add(new CodeInlay(value.ValueStart, resolved, $"{value.Name}: {written} (click to go to @{token.Name})",
                    (editor, _) => editor.SelectAt(token.ValueStart, token.ValueLength)));
            }
        }
        return inlays;
    }

    // A color as the text writes it: "#rrggbb" while opaque if it was written so, "#rrggbbaa" otherwise.
    private static string Quoted(Vector4 srgba, bool shortForm)
    {
        string hex = PropertyFields.Hex(srgba);
        return "\"" + (shortForm && hex.EndsWith("ff", StringComparison.Ordinal) ? hex[..7] : hex) + "\"";
    }

    // The token a reference names ("@accent" or "@accent/50%"); null if the text has none by that name.
    private static ThemeValue? TokenValue(ThemeText map, string reference)
    {
        string name = reference[1..].Split('/')[0];
        return map.Values.FirstOrDefault(value => value.Section == "Tokens" && value.Name == name);
    }

    // A reference's color, through tokens naming tokens, at its opacity; null if it isn't one.
    private static Vector4? ResolveColor(ThemeText map, string reference, HashSet<string> seen)
    {
        if (TokenValue(map, reference) is not { Text: { } inner } token || !seen.Add(token.Name))
        {
            return null;
        }
        Vector4? color = inner.StartsWith('#') && ColorPicker.TryParseHex(inner, out Vector4 srgba) ? srgba
            : inner.StartsWith('@') ? ResolveColor(map, inner, seen)
            : null;
        int slash = reference.IndexOf('/');
        if (color is { } found && slash > 0 &&
            float.TryParse(reference[(slash + 1)..].TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out float percent))
        {
            return found with { W = found.W * percent / 100 };
        }
        return color;
    }

    // A style's Font named after its file at the line's end; a click lists the project's fonts.
    private List<CodeHint> Hints(string text, ThemeText map)
    {
        List<CodeHint> hints = [];
        foreach (ThemeValue value in map.Values)
        {
            if (value.Section != "Set" || value.Name != "Font" || value.Text is not { } written)
            {
                continue;
            }
            AssetEntry? font = AssetId.TryParse(written, out AssetId id) ? shell?.Database?.Find(id) : null;
            string shown = font is not null ? Path.GetFileName(font.Path)
                : written.Length == 0 ? "Choose a font…"
                : "Not a font in the project: choose one…";
            int start = value.ValueStart, length = value.ValueLength;
            hints.Add(new CodeHint(ThemeText.LineOf(text, value.ValueStart), shown, "Click to choose a font from the project",
                (editor, rect) => ChooseFont(editor, start, length, rect)));
        }
        return hints;
    }

    /// <summary>Writes a font's GUID over a Font value in the text (a font note's menu does).</summary>
    internal static void SetFont(CodeEditor editor, int start, int length, AssetEntry font) =>
        editor.Replace(start, length, "\"" + font.Id + "\"");

    private void ChooseFont(CodeEditor editor, int start, int length, RectangleF at)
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
            menu.Add(font.Path, () => SetFont(editor, start, length, font));
        }
        menu.Open(editor, new Vector2(at.X, at.Bottom));
    }

    // -----------------------------------------------------------------------
    // Completion: by where the caret is
    // -----------------------------------------------------------------------

    public CodeCompletion? Complete(string text, int caret, bool asked)
    {
        List<Lexeme> lexemes = Lex(text);
        int at = lexemes.FindIndex(lexeme => lexeme.Kind == LexemeKind.String && caret > lexeme.Start &&
                                             (caret < lexeme.End || (!lexeme.Closed && caret <= lexeme.End)));
        if (at < 0)
        {
            return null; // the theme's names and values are all in strings
        }
        Lexeme target = lexemes[at];
        Frame? frame = null;
        bool isKey = false;
        Walk(text, lexemes, at + 1, (lexeme, inside, key) =>
        {
            frame = inside;
            isKey = key;
        });
        if (frame is null)
        {
            return null;
        }
        // The word at the caret: names, @tokens, $guid; a selector's parts are words of their own.
        int contentStart = target.Start + 1, contentEnd = target.Closed ? target.End - 1 : target.End;
        int start = caret, end = caret;
        while (start > contentStart && IsWordChar(text[start - 1]))
        {
            --start;
        }
        while (end < contentEnd && IsWordChar(text[end]))
        {
            ++end;
        }
        char before = start > contentStart ? text[start - 1] : '"';
        List<CodeChoice> choices = isKey ? Keys(frame, text[start..end]) : Values(frame, text, before);
        if (choices.Count == 0)
        {
            return null;
        }
        // As typed, the list comes with a word's first letter, an opening quote, or a selector's ':'; a
        // value that takes only tokens waits for its '@'.
        string typed = text[start..caret];
        if (!asked && ((start == caret && before is not ('"' or ':' or '.')) ||
                       (!isKey && !typed.StartsWith('@') && choices.All(choice => choice.Insert.StartsWith('@')))))
        {
            return null;
        }
        // An unclosed string is closed, a key followed by its colon (and a space, unless one follows).
        if (!target.Closed)
        {
            string close = isKey ? end < text.Length && text[end] == ' ' ? "\":" : "\": " : "\"";
            choices = [.. choices.Select(choice => choice with { Insert = choice.Insert + close })];
        }
        return new CodeCompletion(start, end - start, choices);
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '-' or '@' or '$';

    private List<CodeChoice> Keys(Frame frame, string word) => frame.Path switch
    {
        "" => Unused(frame, word, [new("$guid", "$guid", "the asset's ID"), new("Tokens", "Tokens", "named values"), new("Styles", "Styles", "the styles")]),
        "Styles[]" => Unused(frame, word, [new("Selector", "Selector", "what it styles"), new("Set", "Set", "the values"),
            new("Transitions", "Transitions", "how changes animate")]),
        "Styles[].Set" or "Styles[].Transitions" => Unused(frame, word, [.. Properties(frame.Parent?.Selector)]),
        "Styles[].Transitions.*" => Unused(frame, word, [new("Duration", "Duration", "seconds"), new("Easing", "Easing", "the curve")]),
        _ => [],
    };

    // Keys the object doesn't have yet, but for the one being written.
    private static List<CodeChoice> Unused(Frame frame, string word, List<CodeChoice> choices) =>
        [.. choices.Where(choice => choice.Insert == word || !frame.Keys.Contains(choice.Insert))];

    private List<CodeChoice> Values(Frame frame, string text, char before)
    {
        List<CodeChoice> tokens = [.. TokenNames(text).Select(token => new CodeChoice("@" + token.Name, "@" + token.Name, token.Text ?? ""))];
        switch (frame.Path)
        {
            case "Styles[]" when frame.Key == "Selector":
                return before switch
                {
                    ':' => [.. States.Select(state => new CodeChoice(state, state, "state"))],
                    '.' => [],
                    _ => [new("*", "*", "every element"), .. ElementTypes().Select(type => new CodeChoice(type.Name, type.Name, "control"))],
                };
            case "Styles[].Transitions.*" when frame.Key == "Easing":
                return [.. Easings.Select(easing => new CodeChoice(easing, easing, "easing"))];
            case "Tokens":
                return tokens;
            case "Styles[].Set" when frame.Key is { } name:
                return LayoutProperties.DescribeStyled(name) is not { } described ? tokens : described.Kind switch
                {
                    LayoutValueKind.Enum => [.. described.Choices.Select(choice => new CodeChoice(choice, choice, name)), .. tokens],
                    LayoutValueKind.Asset when described.AssetKind == "Font" =>
                        [.. Fonts.Select(font => new CodeChoice(Path.GetFileName(font.Path), font.Id.ToString(), "font")), .. tokens],
                    _ => tokens,
                };
            default:
                return [];
        }
    }

    // The styled properties a selector's control has (its last part's type); every one for "*" or a type not known.
    private static IEnumerable<CodeChoice> Properties(string? selector)
    {
        string subject = (selector ?? "").Split([' ', '>'], StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
        string name = subject.Split('.', ':')[0];
        Type? type = ElementTypes().Where(each => each.Name == name).Select(each => each.Type).FirstOrDefault();
        return StyledProperty.All.Where(property => type is null || property.AppliesTo(type))
            .OrderBy(property => property.Name, StringComparer.Ordinal)
            .Select(property => new CodeChoice(property.Name, property.Name, Describe(property.Name)));
    }

    private static string Describe(string property) => LayoutProperties.DescribeStyled(property) is { } described
        ? described.Kind switch
        {
            LayoutValueKind.Enum => "choice",
            LayoutValueKind.Asset => described.AssetKind.Length > 0 ? described.AssetKind.ToLowerInvariant() : "asset",
            var kind => kind.ToString().ToLowerInvariant(),
        }
        : "";

    // The controls a selector can name; their styled properties registered.
    private static IReadOnlyList<(string Name, Type Type)> ElementTypes()
    {
        IReadOnlyList<(string Name, Type Type)> types = UILayout.Types;
        lock (_registering)
        {
            if (!_registered)
            {
                // Base classes too: running a control's class constructor
                // doesn't run its bases', where shared properties live.
                foreach ((_, Type type) in types)
                {
                    for (Type? each = type; each is not null && each != typeof(object); each = each.BaseType)
                    {
                        RuntimeHelpers.RunClassConstructor(each.TypeHandle);
                    }
                }
                _registered = true;
            }
        }
        return types;
    }

    private static IEnumerable<ThemeValue> TokenNames(string text) =>
        ThemeText.Read(text).Values.Where(value => value.Section == "Tokens");

    // -----------------------------------------------------------------------
    // Lexing: JSON with comments, read as far as it goes
    // -----------------------------------------------------------------------

    private enum LexemeKind
    {
        String,
        Number,
        Word,
        Punctuation,
        Comment,
    }

    // A string's span includes its quotes; one not closed by the line's end runs to it.
    private readonly record struct Lexeme(LexemeKind Kind, int Start, int Length, bool Closed = true)
    {
        public int End => Start + Length;

        public string Text(string text) => text.Substring(Start, Length);

        public string Content(string text) => Kind != LexemeKind.String ? Text(text)
            : text.Substring(Start + 1, Math.Max(Length - (Closed ? 2 : 1), 0));
    }

    private static List<Lexeme> Lex(string text)
    {
        List<Lexeme> lexemes = [];
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            int start = i;
            if (char.IsWhiteSpace(c))
            {
                ++i;
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                while (i < text.Length && text[i] != '\n')
                {
                    ++i;
                }
                lexemes.Add(new Lexeme(LexemeKind.Comment, start, i - start));
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                int close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = close < 0 ? text.Length : close + 2;
                lexemes.Add(new Lexeme(LexemeKind.Comment, start, i - start));
            }
            else if (c == '"')
            {
                ++i;
                bool closed = false;
                while (i < text.Length && text[i] != '\n')
                {
                    if (text[i] == '\\')
                    {
                        i += 2;
                        continue;
                    }
                    if (text[i++] == '"')
                    {
                        closed = true;
                        break;
                    }
                }
                i = Math.Min(i, text.Length);
                lexemes.Add(new Lexeme(LexemeKind.String, start, i - start, closed));
            }
            else if (c is '{' or '}' or '[' or ']' or ':' or ',')
            {
                ++i;
                lexemes.Add(new Lexeme(LexemeKind.Punctuation, start, 1));
            }
            else if (c == '-' || char.IsDigit(c))
            {
                ++i;
                while (i < text.Length && (char.IsDigit(text[i]) || text[i] is '.' or 'e' or 'E' or '+' or '-'))
                {
                    ++i;
                }
                lexemes.Add(new Lexeme(LexemeKind.Number, start, i - start));
            }
            else
            {
                while (i < text.Length && char.IsLetterOrDigit(text[i]))
                {
                    ++i;
                }
                i = Math.Max(i, start + 1);
                lexemes.Add(new Lexeme(LexemeKind.Word, start, i - start));
            }
        }
        return lexemes;
    }

    /// <summary>
    /// An object or array the lexemes are inside: its path from the file's
    /// object ("" for that, "Styles[]" a style, "Styles[].Set" its values,
    /// "Styles[].Transitions.*" one transition), the key last read in it and
    /// whether its value comes next, and a style's selector.
    /// </summary>
    private sealed class Frame(Frame? parent, string path, bool isObject)
    {
        public Frame? Parent { get; } = parent;

        public string Path { get; } = path;

        public bool IsObject { get; } = isObject;

        public string? Key { get; set; }

        public bool AfterColon { get; set; }

        public string? Selector { get; set; }

        public HashSet<string> Keys { get; } = [];
    }

    // Visits the first `count` lexemes with the frame each is in and whether it's a key.
    private static void Walk(string text, List<Lexeme> lexemes, int count, Action<Lexeme, Frame?, bool> visit)
    {
        Frame? frame = null;
        for (int i = 0; i < count; ++i)
        {
            Lexeme lexeme = lexemes[i];
            bool isKey = false;
            if (lexeme.Kind == LexemeKind.Punctuation)
            {
                char c = text[lexeme.Start];
                switch (c)
                {
                    case '{' or '[':
                        string path = frame is null ? ""
                            : !frame.IsObject ? frame.Path + "[]"
                            : frame.Path == "Styles[].Transitions" ? "Styles[].Transitions.*"
                            : frame.Path.Length == 0 ? frame.Key ?? "?"
                            : frame.Path + "." + (frame.Key ?? "?");
                        visit(lexeme, frame, false);
                        frame = new Frame(frame, path, c == '{');
                        continue;
                    case '}' or ']':
                        frame = frame?.Parent;
                        if (frame is not null)
                        {
                            frame.AfterColon = false;
                        }
                        break;
                    case ':' when frame is not null:
                        frame.AfterColon = true;
                        break;
                    case ',' when frame is not null:
                        frame.AfterColon = false;
                        break;
                }
            }
            else if (lexeme.Kind == LexemeKind.String && frame is { IsObject: true, AfterColon: false })
            {
                isKey = true;
                frame.Key = lexeme.Content(text);
                frame.Keys.Add(frame.Key);
            }
            else if (lexeme.Kind == LexemeKind.String && frame is { IsObject: true, Key: "Selector" })
            {
                frame.Selector = lexeme.Content(text);
            }
            visit(lexeme, frame, isKey);
        }
    }
}
