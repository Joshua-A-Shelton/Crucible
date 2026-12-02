using System.Text.Json.Nodes;
using Crucible.Ecs;

namespace Crucible.Editor.Tests;

// What's selected (ADR 0149): any number of entities in the order picked,
// the active one last; and an edit to several patched onto each one's value.
public class SelectionTests
{
    private static Entity E(ulong value) => new() { Value = value };

    private static string All(Selection selection) => string.Join(",", selection.All.Select(entity => entity.Value));

    [Test]
    public async Task SeveralAreKeptInOrderTheActiveLast()
    {
        Selection selection = new();
        int changes = 0;
        selection.Changed += _ => ++changes;
        selection.Add(E(1));
        selection.Add(E(2));
        selection.Add(E(3));
        await Assert.That(All(selection)).IsEqualTo("1,2,3");
        await Assert.That(selection.Selected.Value).IsEqualTo(3UL);
        await Assert.That(selection.Count).IsEqualTo(3);

        // Added again: it becomes the active one. Removed: the one before is.
        selection.Add(E(1));
        await Assert.That(All(selection)).IsEqualTo("2,3,1");
        selection.Remove(E(1));
        await Assert.That(selection.Selected.Value).IsEqualTo(3UL);

        // Toggle adds or takes out; nothing changes, nothing's raised.
        selection.Toggle(E(2));
        await Assert.That(All(selection)).IsEqualTo("3");
        selection.Toggle(E(4));
        await Assert.That(All(selection)).IsEqualTo("3,4");
        int before = changes;
        selection.Add(E(4));
        selection.Remove(E(9));
        selection.Set([E(3), E(4)]);
        await Assert.That(changes).IsEqualTo(before);
        await Assert.That(selection.Contains(E(3)) && !selection.Contains(E(2))).IsTrue();
    }

    [Test]
    public async Task SetTakesEachOnceAndSelectedSetsOneOrNone()
    {
        Selection selection = new();
        selection.Set([E(5), Entity.Null, E(6), E(5)]);
        await Assert.That(All(selection)).IsEqualTo("6,5");
        selection.Selected = E(7);
        await Assert.That(All(selection)).IsEqualTo("7");
        selection.Selected = Entity.Null;
        await Assert.That(selection.Count).IsEqualTo(0);
        await Assert.That(selection.Selected.IsNull).IsTrue();
        selection.Set([E(1), E(2)]);
        selection.Clear();
        await Assert.That(selection.All.Count).IsEqualTo(0);
    }

    private static string Patch(string shown, string edited, string target) =>
        ComponentSection.Json.Patch(JsonNode.Parse(shown), JsonNode.Parse(edited), JsonNode.Parse(target))!.ToJsonString();

    [Test]
    public async Task AnEditToSeveralChangesOnlyWhatChanged()
    {
        // One number of a vector; the others stay each one's own.
        await Assert.That(Patch("[1,2,3]", "[1,5,3]", "[7,8,9]")).IsEqualTo("[7,5,9]");
        // A field of an object, and one taken out.
        await Assert.That(Patch("""{"a":1,"b":2}""", """{"a":1,"b":3}""", """{"a":4,"b":5}""")).IsEqualTo("""{"a":4,"b":3}""");
        await Assert.That(Patch("""{"a":1,"b":2}""", """{"a":1}""", """{"a":4,"b":5}""")).IsEqualTo("""{"a":4}""");
        // A list's item added at the end, or the last taken off, whatever its length.
        await Assert.That(Patch("[1,2]", "[1,2,0]", "[3]")).IsEqualTo("[3,0]");
        await Assert.That(Patch("[1,2]", "[1]", "[3,4,5]")).IsEqualTo("[3,4]");
        // Anything else: the edited value.
        await Assert.That(Patch("1", "2", "3")).IsEqualTo("2");
        await Assert.That(Patch("[1,2]", "\"x\"", "[3]")).IsEqualTo("\"x\"");
    }
}
