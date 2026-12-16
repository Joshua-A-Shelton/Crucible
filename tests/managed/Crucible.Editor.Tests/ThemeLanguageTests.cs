using Crucible.UI;

namespace Crucible.Editor.Tests;

// The theme's language (ADR 0176): what the editor colors, and what it offers where the caret is.
public class ThemeLanguageTests
{
    private const string Theme = """
        {
          // A comment.
          "Tokens": { "accent": "#2f6fdb", "glow": "@accent/50%" },
          "Styles": [
            { "Selector": "Button:hover", "Set": { "Background": "@accent", "BorderWidth": 2 },
              "Transitions": { "Background": { "Duration": 0.12, "Easing": "EaseOut" } } }
          ]
        }
        """;

    private static readonly ThemeLanguage Language = new(null);

    [Test]
    public async Task EachPartIsColoredByWhatItIsToATheme()
    {
        CodeReading reading = Language.Read(Theme);
        CodeTokenKind? KindAt(string written) => reading.Tokens
            .Where(token => token.Start == Theme.IndexOf(written, StringComparison.Ordinal)).Select(token => (CodeTokenKind?)token.Kind).FirstOrDefault();
        await Assert.That(KindAt("// A comment.")).IsEqualTo(CodeTokenKind.Comment);
        await Assert.That(KindAt("\"Tokens\"")).IsEqualTo(CodeTokenKind.Property);
        await Assert.That(KindAt("\"#2f6fdb\"")).IsEqualTo(CodeTokenKind.String);
        await Assert.That(KindAt("\"@accent/50%\"")).IsEqualTo(CodeTokenKind.Reference);
        await Assert.That(KindAt("\"Button:hover\"")).IsEqualTo(CodeTokenKind.Selector);
        await Assert.That(KindAt("2 }")).IsEqualTo(CodeTokenKind.Number);
        await Assert.That(KindAt("{ \"Selector\"")).IsEqualTo(CodeTokenKind.Punctuation);
        await Assert.That(reading.Tokens.Zip(reading.Tokens.Skip(1)).All(pair => pair.First.Start + pair.First.Length <= pair.Second.Start)).IsTrue();
    }

    [Test]
    public async Task ColorsWrittenOrNamedHaveSquares()
    {
        CodeReading reading = Language.Read(Theme);
        // The token's hex, the token naming it (at half opacity), and the style's reference.
        await Assert.That(Set(reading.Inlays.Select(inlay => inlay.Index))).IsEqualTo(Set([Theme.IndexOf("\"#2f6fdb\"", StringComparison.Ordinal), Theme.IndexOf("\"@accent/50%\"", StringComparison.Ordinal),
                Theme.IndexOf("\"@accent\",", StringComparison.Ordinal)]));
        await Assert.That(reading.Inlays[1].Color.W).IsEqualTo(0.5f).Within(0.01f);
    }

    [Test]
    public async Task KeysAreOfferedForWhereTheCaretIs()
    {
        await Assert.That(Set(Labels(Complete("{ \"|\" }")))).IsEqualTo(Set(["$guid", "Tokens", "Styles"]));
        await Assert.That(Set(Labels(Complete("{ \"Styles\": [ { \"Selector\": \"Label\", \"|\" } ] }")))).IsEqualTo(Set(["Set", "Transitions"])); // it has a Selector already
        string[] label = Labels(Complete("{ \"Styles\": [ { \"Selector\": \"Label\", \"Set\": { \"|\" } } ] }"));
        await Assert.That(label).Contains("Foreground");
        await Assert.That(label).Contains("Trimming"); // a Label's own
        await Assert.That(Labels(Complete("{ \"Styles\": [ { \"Selector\": \"Slider\", \"Set\": { \"|\" } } ] }"))).DoesNotContain("Trimming");
        await Assert.That(Labels(Complete("{ \"Styles\": [ { \"Selector\": \"*\", \"Set\": { \"|\" } } ] }"))).Contains("Trimming");
        await Assert.That(Set(Labels(Complete("{ \"Styles\": [ { \"Transitions\": { \"Background\": { \"|\" } } } ] }")))).IsEqualTo(Set(["Duration", "Easing"]));
    }

    [Test]
    public async Task ValuesAreOfferedForTheKeyTheyBelongTo()
    {
        await Assert.That(Set(Labels(Complete("{ \"Styles\": [ { \"Selector\": \"Button:|\" } ] }")))).IsEqualTo(Set(["hover", "pressed", "focus", "disabled"]));
        string[] controls = Labels(Complete("{ \"Styles\": [ { \"Selector\": \"Bu|\" } ] }"));
        await Assert.That(controls).Contains("Button");
        await Assert.That(controls).Contains("*");
        await Assert.That(Labels(Complete("{ \"Styles\": [ { \"Transitions\": { \"Background\": { \"Easing\": \"|\" } } } ] }")))
            .Contains("EaseOut");
        await Assert.That(Set(Labels(Complete("{ \"Tokens\": { \"accent\": \"#fff\" }, \"Styles\": [ { \"Set\": { \"Background\": \"@|\" } } ] }")))).IsEqualTo(Set(["@accent"]));
        await Assert.That(Labels(Complete("{ \"Styles\": [ { \"Selector\": \"Label\", \"Set\": { \"Trimming\": \"|\" } } ] }"))).Contains("End");
    }

    [Test]
    public async Task TypingOpensTheListOnlyWhereItHelps()
    {
        // A plain value takes only tokens: nothing until '@'.
        await Assert.That(Complete("{ \"Tokens\": { \"a\": \"#fff\" }, \"Styles\": [ { \"Set\": { \"Background\": \"|\" } } ] }", asked: false)).IsNull();
        await Assert.That(Complete("{ \"Tokens\": { \"a\": \"#fff\" }, \"Styles\": [ { \"Set\": { \"Background\": \"|\" } } ] }", asked: true)).IsNotNull();
        // Outside a string: nothing.
        await Assert.That(Complete("{ | }", asked: true)).IsNull();
    }

    [Test]
    public async Task AKeyNotClosedIsClosedWithItsColon()
    {
        string text = "{ \"Styles\": [ { \"Selector\": \"Label\", \"Set\": { \"Fore|\n";
        CodeCompletion? completion = Complete(text);
        await Assert.That(completion).IsNotNull();
        await Assert.That(completion!.Choices.Single(choice => choice.Label == "Foreground").Insert).IsEqualTo("Foreground\": ");
        int caret = text.IndexOf('|');
        await Assert.That(completion.Start).IsEqualTo(caret - "Fore".Length);
    }

    private static CodeCompletion? Complete(string marked, bool asked = true)
    {
        int caret = marked.IndexOf('|');
        return Language.Complete(marked.Remove(caret, 1), caret, asked);
    }

    // A collection as sorted text, compared as a whole.
    private static string Set<T>(IEnumerable<T> items) => string.Join(", ", items.Select(item => item?.ToString()).Order(StringComparer.Ordinal));

    private static string[] Labels(CodeCompletion? completion) => completion is null ? [] : [.. completion.Choices.Select(choice => choice.Label)];
}
