using System.Numerics;
using System.Text;
using Crucible.UI;

namespace Crucible.Tests;

// UI layout assets (ADR 0167), under JIT and NativeAOT: a .crui built into
// elements by registered type, its properties set from the layout table and
// the styled properties, named elements found, mistakes reported with where
// they are, and a changed file built again keeping named elements.
[NotInParallel("text")]
public class UILayoutAssetTests
{
    private const string Menu = """
        {
          "Type": "AnchorPanel",
          "Children": [
            {
              "Type": "StackPanel", "Name": "Menu", "Classes": ["panel"],
              "Spacing": 12, "Width": 300, "Anchors": "Center", "Background": "#203040",
              "Children": [
                { "Type": "Label", "Name": "Title", "Text": "Crucible", "Classes": ["title"] },
                { "Type": "Button", "Name": "Play", "Text": "Play" },
                { "Type": "Slider", "Name": "Volume", "Minimum": 0, "Maximum": 100, "Value": 70, "Step": 5 },
                { "Type": "Spinner", "Name": "Difficulty", "Options": ["Easy", "Normal", "Hard"], "SelectedIndex": 2 },
                {
                  "Type": "Grid", "Columns": [120, "*"], "Rows": ["Auto", "Auto"], "ColumnSpacing": 8,
                  "Children": [
                    { "Type": "Label", "Text": "Name", "Row": 1 },
                    { "Type": "TextField", "Name": "PlayerName", "Text": "Ayla", "Row": 1, "Column": 1 }
                  ]
                }
              ]
            }
          ]
        }
        """;

    [Test]
    public async Task ALayoutBuildsItsElementsWithTheirProperties()
    {
        UILayout layout = UILayout.Parse(Menu);
        await Assert.That(layout.Root).IsTypeOf<AnchorPanel>();
        StackPanel menu = layout.Find<StackPanel>("Menu");
        await Assert.That(menu.Spacing).IsEqualTo(12f);
        await Assert.That(menu.Width).IsEqualTo(300f);
        await Assert.That(menu.Classes.Contains("panel")).IsTrue();
        await Assert.That(menu.Background).IsEqualTo(new Vector4(0x20, 0x30, 0x40, 255) / 255f);
        await Assert.That(menu.Anchors).IsEqualTo(Anchors.Center);
        await Assert.That(layout.Find<Label>("Title").Text).IsEqualTo("Crucible");
        await Assert.That(layout.Find<Button>("Play").Text).IsEqualTo("Play");
        // The range is set before the value, whatever the file's order.
        Slider volume = layout.Find<Slider>("Volume");
        await Assert.That(volume.Value).IsEqualTo(70f);
        await Assert.That(layout.Find<Spinner>("Difficulty").SelectedIndex).IsEqualTo(2);
        TextField name = layout.Find<TextField>("PlayerName");
        await Assert.That(name.Text).IsEqualTo("Ayla");
        Grid grid = (Grid)menu.Children[^1];
        await Assert.That(grid.Columns.Count).IsEqualTo(2);
        await Assert.That(grid.Columns[1]).IsEqualTo(GridLength.Star());
        await Assert.That(grid.Rows[0]).IsEqualTo(GridLength.Auto);
        await Assert.That(name.GridRow).IsEqualTo(1);
        await Assert.That(name.GridColumn).IsEqualTo(1);
        await Assert.That(name.Name).IsEqualTo("PlayerName");
    }

    [Test]
    public async Task FindSaysWhatsWrong()
    {
        UILayout layout = UILayout.Parse(Menu);
        await Assert.That(() => layout.Find<Label>("Missing")).Throws<InvalidOperationException>()
            .WithMessageContaining("no element named Missing");
        await Assert.That(() => layout.Find<Label>("Play")).Throws<InvalidOperationException>()
            .WithMessageContaining("is a Button, not a Label");
    }

    [Test]
    public async Task MistakesAreReportedWithWhereTheyAre()
    {
        await Assert.That(() => UILayout.Parse("""{ "Type": "Wobble" }""")).Throws<InvalidDataException>()
            .WithMessageContaining("no element type Wobble");
        await Assert.That(() => UILayout.Parse("""{ "Type": "StackPanel", "Children": [ { "Type": "Label", "Name": "Hp", "Spacing": 4 } ] }"""))
            .Throws<InvalidDataException>().WithMessageContaining("Hp's Spacing: a Label has no property Spacing");
        await Assert.That(() => UILayout.Parse("""{ "Type": "Label", "Text": 4 }""")).Throws<InvalidDataException>()
            .WithMessageContaining("expected text");
        await Assert.That(() => UILayout.Parse("""{ "Type": "Label", "Children": [ { "Type": "Label" } ] }"""))
            .Throws<InvalidDataException>().WithMessageContaining("holds no elements");
        await Assert.That(() => UILayout.Parse("""{ "Type": "StackPanel", "Children": [ { "Type": "Label", "Name": "A" }, { "Type": "Label", "Name": "A" } ] }"""))
            .Throws<InvalidDataException>().WithMessageContaining("two elements are named A");
        await Assert.That(() => UILayout.Parse("""{ "Name": "NoType" }""")).Throws<InvalidDataException>()
            .WithMessageContaining("has no Type");
    }

    [Test]
    public async Task AButtonHoldsOneElement()
    {
        UILayout layout = UILayout.Parse("""{ "Type": "Button", "Children": [ { "Type": "Label", "Name": "Inside", "Text": "Go" } ] }""");
        await Assert.That(((Button)layout.Root).Content).IsSameReferenceAs(layout.Find<Label>("Inside"));
        await Assert.That(() => UILayout.Parse("""{ "Type": "Button", "Children": [ { "Type": "Label" }, { "Type": "Label" } ] }"""))
            .Throws<InvalidDataException>().WithMessageContaining("holds one element");
    }

    [Test]
    public async Task AChangedFileKeepsNamedElementsAndTheirBindings()
    {
        UILayout layout = UILayout.Parse(Menu);
        UIRoot root = new() { Content = layout.Root };
        UIElement top = layout.Root;
        Label title = layout.Find<Label>("Title");
        Button play = layout.Find<Button>("Play");
        int gold = 5;
        title.Bind(() => gold, value => $"{value} G");
        play.ToolTip = "Starts the game"; // set in code, and no file sets it
        // Play moves to the top, the title loses its class, the volume goes.
        layout.Reload("""
            {
              "Type": "AnchorPanel",
              "Children": [
                { "Type": "Button", "Name": "Play", "Text": "Start" },
                { "Type": "StackPanel", "Name": "Menu", "Children": [ { "Type": "Label", "Name": "Title" } ] }
              ]
            }
            """);
        await Assert.That(layout.Root).IsSameReferenceAs(top);
        await Assert.That(layout.Find<Button>("Play")).IsSameReferenceAs(play);
        await Assert.That(play.Text).IsEqualTo("Start");
        await Assert.That(play.Parent).IsSameReferenceAs(top);
        await Assert.That(layout.Find<Label>("Title")).IsSameReferenceAs(title);
        await Assert.That(title.Classes.Contains("title")).IsFalse();
        await Assert.That(() => layout.Find<Slider>("Volume")).Throws<InvalidOperationException>();
        await Assert.That(layout.Find<StackPanel>("Menu").Background).IsEqualTo(Vector4.Zero); // set in code before, cleared
        // What the old file set and the new one doesn't goes back to a new element's (ADR 0168); what code set stays.
        await Assert.That(layout.Find<StackPanel>("Menu").Spacing).IsEqualTo(new StackPanel().Spacing);
        await Assert.That(title.Text).IsEqualTo(""); // until its binding runs
        await Assert.That(play.ToolTip).IsEqualTo("Starts the game");
        gold = 9;
        root.UpdateLayout(new Vector2(800, 600));
        await Assert.That(title.Text).IsEqualTo("9 G"); // its binding carried on (and handlers, on the same element)
        root.Content = null;
    }

    [Test]
    public async Task TheFileIsWrittenBackAsRead()
    {
        UILayoutNode node = UILayoutNode.Parse(Encoding.UTF8.GetBytes(Menu));
        string written = node.Write();
        UILayoutNode again = UILayoutNode.Parse(Encoding.UTF8.GetBytes(written));
        await Assert.That(again.Write()).IsEqualTo(written);
        await Assert.That(again.Children[0].Name).IsEqualTo("Menu");
        await Assert.That(string.Join(",", again.Children[0].Properties.Select(property => property.Key)))
            .IsEqualTo("Spacing,Width,Anchors,Background");
        UILayout.Parse(written).Find<Slider>("Volume"); // and it still builds
    }

    [Test]
    public async Task TheEnginesControlsAreRegisteredByName()
    {
        string[] names = [.. UILayout.Types.Select(type => type.Name)];
        foreach (string expected in (string[])["AnchorPanel", "StackPanel", "Grid", "DockPanel", "Label", "Button", "Toggle",
                     "Slider", "Spinner", "ComboBox", "TextField", "NumberField", "ListBox", "ScrollView", "Image"])
        {
            await Assert.That(names).Contains(expected);
        }
        await Assert.That(names).DoesNotContain("ListItem"); // made by its list, not public to make
    }
}
