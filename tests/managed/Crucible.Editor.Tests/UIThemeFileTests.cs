namespace Crucible.Editor.Tests;

// The UI Theme Editor's file (ADR 0173): read and written back as the hand-written themes are.
public class UIThemeFileTests
{
    // As the UiShowcase sample's theme is written: a style on one line when it fits, else spread out.
    private const string HandWritten = """
        {
          "$guid": "3f6a1c2e-8b4d-4e7a-9c1f-5d2b8a7e4c02",
          "Tokens": {
            "accent": "#2f6fdb",
            "radius": 10,
            "soft": "@accent/55%"
          },
          "Styles": [
            { "Selector": "Label", "Set": { "Font": "3f6a1c2e-8b4d-4e7a-9c1f-5d2b8a7e4c01", "FontSize": 18 } },
            {
              "Selector": ".panel",
              "Set": { "Background": "#262a32", "CornerRadii": 10, "Padding": 24, "BorderWidth": 1, "BorderColor": "#3a404b" }
            },
            { "Selector": "Label.title", "Set": { "FontSize": 40, "Margin": [0, 0, 0, 12] } },
            {
              "Selector": "Button.primary",
              "Set": { "Background": "@accent" },
              "Transitions": { "Background": { "Duration": 0.12, "Easing": "EaseOut" } }
            },
            { "Selector": ".panel > Label", "Set": { "Foreground": "#9aa0aa" } }
          ]
        }

        """;

    [Test]
    public async Task AHandWrittenThemeWritesBackUnchanged()
    {
        UIThemeFile file = UIThemeFile.Parse(HandWritten);
        await Assert.That(file.Tokens.Count).IsEqualTo(3);
        await Assert.That(file.Styles.Count).IsEqualTo(5);
        await Assert.That(file.Styles[3].Transition("Background")).IsNotNull();
        await Assert.That(file.Write()).IsEqualTo(HandWritten);
        await Assert.That(UIThemeFile.HasComments(HandWritten)).IsFalse();
    }

    [Test]
    public async Task CommentsAreFoundAndNotKept()
    {
        const string commented = """
            {
              // The game's look.
              "Styles": [ { "Selector": "*" } ]
            }
            """;
        await Assert.That(UIThemeFile.HasComments(commented)).IsTrue();
        await Assert.That(UIThemeFile.Parse(commented).Write()).IsEqualTo("{\n  \"Styles\": [\n    { \"Selector\": \"*\" }\n  ]\n}\n");
    }

    [Test]
    public async Task AnEmptyThemeHasAnEmptyStylesArray()
    {
        await Assert.That(new UIThemeFile().Write()).IsEqualTo("{\n  \"Styles\": []\n}\n");
        await Assert.That(UIThemeWorkspace.SelectorError("Button.primary:hover")).IsNull();
        await Assert.That(UIThemeWorkspace.SelectorError(".panel >")).IsNotNull();
        await Assert.That(UIThemeWorkspace.SelectorError(" ")).IsNotNull();
    }
}
