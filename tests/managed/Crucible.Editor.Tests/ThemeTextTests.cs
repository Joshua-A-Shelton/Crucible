using Crucible.UI;

namespace Crucible.Editor.Tests;

// Where things are in a theme's text (ADR 0174): what the theme editor marks, underlines, and goes to.
public class ThemeTextTests
{
    private const string Theme = """
        {
          // Comments are read past.
          "Tokens": { "accent": "#2f6fdb", "rounded": 6 },
          "Styles": [
            { "Selector": "Label", "Set": { "FontSize": 18 } },
            { "Selector": "Button.primary", "Set": { "Background": "@accent", "Margin": [0, 0, 0, 12] },
              "Transitions": { "Background": { "Duration": 0.12 } } }
          ]
        }
        """;

    [Test]
    public async Task StylesTokensAndValuesAreFoundWithTheirSpans()
    {
        ThemeText map = ThemeText.Read(Theme);
        await Assert.That(map.StyleStarts.Count).IsEqualTo(2);
        await Assert.That(ThemeText.LineOf(Theme, map.StyleStarts[1])).IsEqualTo(5);
        ThemeValue accent = map.Values.Single(value => value.Section == "Tokens" && value.Name == "accent");
        await Assert.That(Theme.Substring(accent.ValueStart, accent.ValueLength)).IsEqualTo("\"#2f6fdb\"");
        await Assert.That(accent.Text).IsEqualTo("#2f6fdb");
        ThemeValue margin = map.Values.Single(value => value.Style == 1 && value.Name == "Margin");
        await Assert.That(Theme.Substring(margin.ValueStart, margin.ValueLength)).IsEqualTo("[0, 0, 0, 12]");
        await Assert.That(map.Values.Any(value => value.Section == "Transitions" && value.Name == "Background")).IsTrue();
        await Assert.That(map.Values.Single(value => value.Section == "Selector" && value.Style == 1).Text).IsEqualTo("Button.primary");
    }

    [Test]
    public async Task HalfWrittenTextIsReadAsFarAsItGoes()
    {
        string half = Theme[..Theme.IndexOf("\"Margin\"", StringComparison.Ordinal)];
        ThemeText map = ThemeText.Read(half);
        await Assert.That(map.StyleStarts.Count).IsEqualTo(2);
        await Assert.That(map.Values.Any(value => value.Name == "Background" && value.Style == 1)).IsTrue();
    }

    [Test]
    public async Task ErrorsPointAtWhatTheyName()
    {
        string misspelt = Theme.Replace("\"Background\": \"@accent\"", "\"Bckground\": \"@accent\"", StringComparison.Ordinal);
        await Assert.That(LineOfError(misspelt)).IsEqualTo(5);
        string unknownToken = Theme.Replace("@accent", "@acent", StringComparison.Ordinal);
        await Assert.That(LineOfError(unknownToken)).IsEqualTo(5);
        string badSelector = Theme.Replace("\"Selector\": \"Label\"", "\"Selector\": \"Label >\"", StringComparison.Ordinal);
        await Assert.That(LineOfError(badSelector)).IsEqualTo(4);
        string notJson = Theme.Replace("\"FontSize\": 18", "\"FontSize\": 18 18", StringComparison.Ordinal);
        await Assert.That(LineOfError(notJson)).IsEqualTo(4);
    }

    // The line Theme.Parse's error is marked on; -1 if it parsed or names nothing found.
    private static int LineOfError(string text)
    {
        try
        {
            Crucible.UI.Theme.Parse(text);
            return -1;
        }
        catch (InvalidDataException error)
        {
            return ThemeText.Read(text).Locate(error) is { } at ? ThemeText.LineOf(text, at) : -1;
        }
    }
}
