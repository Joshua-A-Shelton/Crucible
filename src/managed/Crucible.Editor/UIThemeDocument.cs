using System.Text;
using System.Text.Json;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// A <c>.crstyle</c> as the UI Theme Editor edits it (ADR 0173): its ID,
/// tokens and styles, each style's values and transitions in file order.
/// Read leniently (a style's selector or a value may be wrong while it's
/// edited; <see cref="Theme.Parse(string)"/> says what), written back as
/// the hand-written themes are: a style on one line when it fits.
/// </summary>
internal sealed class UIThemeFile
{
    // A style written on one line up to this length; longer, its parts on lines of their own.
    private const int LineLength = 120;

    public string Guid = "";

    public List<KeyValuePair<string, JsonElement>> Tokens = [];

    public List<UIThemeStyle> Styles = [];

    /// <summary>Reads a theme file; InvalidDataException if it isn't a theme's shape at all.</summary>
    public static UIThemeFile Parse(string text)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text,
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"not JSON: {exception.Message}", exception);
        }
        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("a theme is an object with a Styles array");
            }
            UIThemeFile file = new();
            if (root.TryGetProperty("$guid", out JsonElement guid) && guid.ValueKind == JsonValueKind.String)
            {
                file.Guid = guid.GetString()!;
            }
            if (root.TryGetProperty("Tokens", out JsonElement tokens) && tokens.ValueKind == JsonValueKind.Object)
            {
                file.Tokens = [.. tokens.EnumerateObject().Select(token => KeyValuePair.Create(token.Name, token.Value.Clone()))];
            }
            if (root.TryGetProperty("Styles", out JsonElement styles) && styles.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement entry in styles.EnumerateArray())
                {
                    if (entry.ValueKind != JsonValueKind.Object)
                    {
                        throw new InvalidDataException("a style is an object with a Selector");
                    }
                    UIThemeStyle style = new()
                    {
                        Selector = entry.TryGetProperty("Selector", out JsonElement selector) && selector.ValueKind == JsonValueKind.String
                            ? selector.GetString()!
                            : "",
                    };
                    if (entry.TryGetProperty("Set", out JsonElement set) && set.ValueKind == JsonValueKind.Object)
                    {
                        style.Set = [.. set.EnumerateObject().Select(value => KeyValuePair.Create(value.Name, value.Value.Clone()))];
                    }
                    if (entry.TryGetProperty("Transitions", out JsonElement transitions) && transitions.ValueKind == JsonValueKind.Object)
                    {
                        style.Transitions = [.. transitions.EnumerateObject().Select(value => KeyValuePair.Create(value.Name, value.Value.Clone()))];
                    }
                    file.Styles.Add(style);
                }
            }
            return file;
        }
    }

    /// <summary>Whether the text has comments, which a theme written from the editor doesn't keep.</summary>
    public static bool HasComments(string text)
    {
        Utf8JsonReader reader = new(Encoding.UTF8.GetBytes(text),
            new JsonReaderOptions { CommentHandling = JsonCommentHandling.Allow, AllowTrailingCommas = true });
        try
        {
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.Comment)
                {
                    return true;
                }
            }
        }
        catch (JsonException)
        {
        }
        return false;
    }

    public UIThemeFile Clone() => Parse(Write());

    /// <summary>The file's text: its ID, tokens one a line, then its styles, each on one line when it fits.</summary>
    public string Write()
    {
        StringBuilder text = new("{\n");
        List<string> parts = [];
        if (Guid.Length > 0)
        {
            parts.Add($"  \"$guid\": {Quote(Guid)}");
        }
        if (Tokens.Count > 0)
        {
            parts.Add("  \"Tokens\": {\n" + string.Join(",\n", Tokens.Select(token => $"    {Quote(token.Key)}: {Compact(token.Value)}")) + "\n  }");
        }
        parts.Add(Styles.Count == 0 ? "  \"Styles\": []" : "  \"Styles\": [\n" + string.Join(",\n", Styles.Select(StyleText)) + "\n  ]");
        text.Append(string.Join(",\n", parts)).Append("\n}\n");
        return text.ToString();
    }

    private static string StyleText(UIThemeStyle style)
    {
        List<string> parts = [$"\"Selector\": {Quote(style.Selector)}"];
        if (style.Set.Count > 0)
        {
            parts.Add($"\"Set\": {Values(style.Set)}");
        }
        if (style.Transitions.Count > 0)
        {
            parts.Add($"\"Transitions\": {Values(style.Transitions)}");
        }
        string line = "    { " + string.Join(", ", parts) + " }";
        return line.Length <= LineLength ? line : "    {\n" + string.Join(",\n", parts.Select(part => "      " + part)) + "\n    }";
    }

    private static string Values(List<KeyValuePair<string, JsonElement>> values) =>
        "{ " + string.Join(", ", values.Select(value => $"{Quote(value.Key)}: {Compact(value.Value)}")) + " }";

    // A value on one line, with a space after each comma and colon, as the hand-written themes have.
    internal static string Compact(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => value.EnumerateObject().Any()
            ? "{ " + string.Join(", ", value.EnumerateObject().Select(each => $"{Quote(each.Name)}: {Compact(each.Value)}")) + " }"
            : "{}",
        JsonValueKind.Array => "[" + string.Join(", ", value.EnumerateArray().Select(Compact)) + "]",
        _ => value.GetRawText(),
    };

    // Escaped only where JSON needs it, so a selector's ">" stays readable.
    private static string Quote(string text) =>
        "\"" + JsonEncodedText.Encode(text, System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping) + "\"";
}

/// <summary>One style of a theme file: its selector, values, and transitions, in file order.</summary>
internal sealed class UIThemeStyle
{
    public string Selector = "";

    public List<KeyValuePair<string, JsonElement>> Set = [];

    public List<KeyValuePair<string, JsonElement>> Transitions = [];

    public JsonElement? Get(string name) => Set.FindIndex(value => value.Key == name) is var i and >= 0 ? Set[i].Value : null;

    public JsonElement? Transition(string name) =>
        Transitions.FindIndex(value => value.Key == name) is var i and >= 0 ? Transitions[i].Value : null;
}

/// <summary>
/// What a theme's tab edits (ADR 0173): its file, with an undo history of
/// its own. As a layout's (ADR 0167), every edit is a step holding the
/// whole file's text before and after.
/// </summary>
internal sealed class UIThemeDocument
{
    private readonly Shell _shell;
    private TextStep? _last;
    private long _lastTicks;

    public UIThemeDocument(Shell shell, AssetId asset, string path, UIThemeFile file, string text)
    {
        _shell = shell;
        Asset = asset;
        Path = path;
        File = file;
        SavedText = text;
        HadComments = UIThemeFile.HasComments(text);
        History.Changed += _ => Changed?.Invoke();
    }

    public AssetId Asset { get; }

    /// <summary>Its file under Assets.</summary>
    public string Path { get; }

    public string Title => System.IO.Path.GetFileName(Path);

    public UIThemeFile File { get; private set; }

    public UndoHistory History { get; } = new();

    public bool IsDirty => History.IsDirty;

    /// <summary>Whether the file as read had comments, which saving drops.</summary>
    public bool HadComments { get; private set; }

    /// <summary>The file as it was read or last saved: a change on disk to something else reloads it while nothing is unsaved.</summary>
    public string SavedText { get; private set; }

    /// <summary>After any change: an edit, an undo or redo, a save, or a reload.</summary>
    public event Action? Changed;

    /// <summary>
    /// Changes it as one undo step. Edits of the same <paramref name="key"/>
    /// within a second join the last step (a number scrubbed), so one undo
    /// takes them all back.
    /// </summary>
    public void Edit(string title, string key, Action<UIThemeFile> change)
    {
        string before = File.Write();
        change(File);
        string after = File.Write();
        if (before == after)
        {
            return;
        }
        long now = Environment.TickCount64;
        if (_last is not null && _last.Key == key && key.Length > 0 && now - _lastTicks < 1000 && History.NextUndo == _last)
        {
            _last.After = after;
            _lastTicks = now;
            History.MarkUnsaved();
            Changed?.Invoke();
            return;
        }
        _last = new TextStep(this, title, key, before, after);
        _lastTicks = now;
        History.Push(_last);
    }

    public bool Undo() => History.Undo(_shell.World);

    public bool Redo() => History.Redo(_shell.World);

    /// <summary>Writes the file; false (and logged) if it can't.</summary>
    public bool Save()
    {
        string text = File.Write();
        if (!_shell.SaveUITheme(this, text))
        {
            return false;
        }
        SavedText = text;
        HadComments = false;
        History.MarkSaved();
        Changed?.Invoke();
        return true;
    }

    /// <summary>Reads the file again (changed on disk, nothing unsaved): what's there now, the history cleared.</summary>
    public void Reload(UIThemeFile file, string text)
    {
        File = file;
        SavedText = text;
        HadComments = UIThemeFile.HasComments(text);
        History.Clear();
        _last = null;
        Changed?.Invoke();
    }

    private void Restore(string text)
    {
        File = UIThemeFile.Parse(text);
        Changed?.Invoke();
    }

    // An edit: the whole file before and after.
    private sealed class TextStep(UIThemeDocument document, string title, string key, string before, string after) : UndoStep(title)
    {
        public string Key { get; } = key;

        public string After { get; set; } = after;

        public override bool ChangesScene => true;

        public override void Undo(World world) => document.Restore(before);

        public override void Redo(World world) => document.Restore(After);
    }
}
