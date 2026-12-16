using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Crucible.Editor;

/// <summary>
/// A value in a theme's text (ADR 0174): a token, or a property a style
/// sets or transitions. Positions are indices into the text; a string's
/// value span includes its quotes.
/// </summary>
/// <param name="Section">"Tokens", "Set", "Transitions", or "Selector".</param>
/// <param name="Style">The style's index in Styles; -1 for a token.</param>
/// <param name="Name">The token's or property's name ("Selector" for a selector).</param>
/// <param name="Text">A string value's text, unquoted; null for anything else.</param>
internal sealed record ThemeValue(string Section, int Style, string Name, int KeyStart, int ValueStart, int ValueLength, string? Text);

/// <summary>
/// Where things are in a <c>.crstyle</c>'s text, read as far as it goes (a
/// theme being typed is often half written): each style's start, each
/// token and value, and the place an error from <see cref="UI.Theme.Parse(string)"/>
/// points at.
/// </summary>
internal sealed partial class ThemeText
{
    private readonly string _text;
    private readonly byte[] _bytes;
    private readonly bool _ascii;

    private ThemeText(string text)
    {
        _text = text;
        _bytes = Encoding.UTF8.GetBytes(text);
        _ascii = _bytes.Length == text.Length;
    }

    /// <summary>Where each style's object starts, in file order.</summary>
    public List<int> StyleStarts { get; } = [];

    /// <summary>Every token, selector, and property set or transitioned, in file order.</summary>
    public List<ThemeValue> Values { get; } = [];

    /// <summary>Where the Tokens key is; -1 if it has none.</summary>
    public int TokensStart { get; private set; } = -1;

    /// <summary>Where the Styles key is; -1 if it has none.</summary>
    public int StylesStart { get; private set; } = -1;

    public static ThemeText Read(string text)
    {
        ThemeText map = new(text);
        Utf8JsonReader reader = new(map._bytes, new JsonReaderOptions
        {
            CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
        });
        try
        {
            map.ReadRoot(ref reader);
        }
        catch (JsonException)
        {
            // Read as far as it goes.
        }
        return map;
    }

    /// <summary>The 0-based line an index is on.</summary>
    public static int LineOf(string text, int index)
    {
        int line = 0;
        index = Math.Clamp(index, 0, text.Length);
        for (int i = 0; i < index; ++i)
        {
            if (text[i] == '\n')
            {
                ++line;
            }
        }
        return line;
    }

    /// <summary>
    /// Where an error from <see cref="UI.Theme.Parse(string)"/> points: the
    /// line of the JSON that won't read, or the token, style, or property
    /// its path names. Null if it names nothing found.
    /// </summary>
    public int? Locate(InvalidDataException error)
    {
        if (error.InnerException is JsonException { LineNumber: { } line, BytePositionInLine: { } column })
        {
            return IndexOfLine((int)line) + (int)Math.Min(column, int.MaxValue);
        }
        string message = error.Message;
        Match token = TokenError().Match(message);
        if (token.Success)
        {
            ThemeValue? named = Values.FirstOrDefault(value => value.Section == "Tokens" && value.Name == token.Groups[1].Value);
            return named?.KeyStart ?? (TokensStart >= 0 ? TokensStart : null);
        }
        if (message.StartsWith("Tokens", StringComparison.Ordinal))
        {
            return TokensStart >= 0 ? TokensStart : null;
        }
        Match style = StyleError().Match(message);
        if (!style.Success || !int.TryParse(style.Groups[1].ValueSpan, out int index))
        {
            return message.StartsWith("Styles", StringComparison.Ordinal) && StylesStart >= 0 ? StylesStart : null;
        }
        string section = style.Groups[2].Value;
        string name = style.Groups[3].Success ? style.Groups[3].Value : style.Groups[4].Value;
        if (section.Length > 0 && name.Length > 0 &&
            Values.FirstOrDefault(value => value.Style == index && value.Section == section && value.Name == name) is { } found)
        {
            return found.KeyStart;
        }
        if (section.Length == 0 && Values.FirstOrDefault(value => value.Style == index && value.Section == "Selector") is { } selector &&
            message.Contains(": ", StringComparison.Ordinal) && !message.Contains("a style is an object", StringComparison.Ordinal))
        {
            return selector.ValueStart; // a selector that won't parse
        }
        return index < StyleStarts.Count ? StyleStarts[index] : null;
    }

    private int IndexOfLine(int line)
    {
        int at = 0;
        for (int i = 0; i < line; ++i)
        {
            int next = _text.IndexOf('\n', at);
            if (next < 0)
            {
                return _text.Length;
            }
            at = next + 1;
        }
        return at;
    }

    // "Tokens: \"bad name\" isn't…", or "Styles[3] (Button).Set.Background: …" (a token named in a style's value is
    // found by the style's path).
    [GeneratedRegex("^Tokens: \"([^\"]*)\"")]
    private static partial Regex TokenError();

    // Styles[i], then optionally (selector), then .Set or .Transitions, then .Name, or ": Name isn't a styled property".
    [GeneratedRegex(@"^Styles\[(\d+)\](?: \(.*?\))?(?:\.(Set|Transitions)(?:\.([A-Za-z0-9_]+)|: ([A-Za-z0-9_]+) isn't a styled property)?)?")]
    private static partial Regex StyleError();

    private int At(long bytes)
    {
        int offset = (int)Math.Min(bytes, _bytes.Length);
        return _ascii ? offset : Encoding.UTF8.GetCharCount(_bytes, 0, offset);
    }

    private void ReadRoot(ref Utf8JsonReader reader)
    {
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            return;
        }
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            int key = At(reader.TokenStartIndex);
            string name = reader.GetString() ?? "";
            if (!reader.Read())
            {
                return;
            }
            if (name == "Tokens" && reader.TokenType == JsonTokenType.StartObject)
            {
                TokensStart = key;
                ReadValues(ref reader, "Tokens", -1);
            }
            else if (name == "Styles" && reader.TokenType == JsonTokenType.StartArray)
            {
                StylesStart = key;
                ReadStyles(ref reader);
            }
            else
            {
                reader.Skip();
            }
        }
    }

    private void ReadStyles(ref Utf8JsonReader reader)
    {
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            int index = StyleStarts.Count;
            StyleStarts.Add(At(reader.TokenStartIndex));
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                reader.Skip();
                continue;
            }
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                int key = At(reader.TokenStartIndex);
                string name = reader.GetString() ?? "";
                if (!reader.Read())
                {
                    return;
                }
                if (name is "Set" or "Transitions" && reader.TokenType == JsonTokenType.StartObject)
                {
                    ReadValues(ref reader, name, index);
                }
                else if (name == "Selector")
                {
                    Values.Add(Value(ref reader, "Selector", index, "Selector", key));
                }
                else
                {
                    reader.Skip();
                }
            }
        }
    }

    // The properties of an object, each with its value's span; reader at its start, left at its end.
    private void ReadValues(ref Utf8JsonReader reader, string section, int style)
    {
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            int key = At(reader.TokenStartIndex);
            string name = reader.GetString() ?? "";
            if (!reader.Read())
            {
                return;
            }
            Values.Add(Value(ref reader, section, style, name, key));
        }
    }

    // A value's span: a string or number as it's written, an object or array to its end.
    private ThemeValue Value(ref Utf8JsonReader reader, string section, int style, string name, int key)
    {
        int start = At(reader.TokenStartIndex);
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                {
                    long end = reader.TokenStartIndex + reader.ValueSpan.Length + 2;
                    return new ThemeValue(section, style, name, key, start, At(end) - start, reader.GetString());
                }
            case JsonTokenType.StartObject:
            case JsonTokenType.StartArray:
                reader.Skip();
                return new ThemeValue(section, style, name, key, start, At(reader.TokenStartIndex + 1) - start, null);
            default:
                return new ThemeValue(section, style, name, key, start, At(reader.TokenStartIndex + reader.ValueSpan.Length) - start, null);
        }
    }
}
