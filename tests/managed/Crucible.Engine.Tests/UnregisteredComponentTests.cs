using System.Text;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Scenes;

namespace Crucible.Tests;

// Keeping the components nothing registers (ADR 0154): the editor keeps
// them and writes them back, an instance's overrides of them included; a
// game leaves them out. Scene.KeepUnregistered is process-wide, so these
// don't run beside each other.
[NotInParallel("unregistered")]
public class UnregisteredComponentTests
{
    private static readonly AssetId _sceneId = AssetId.Parse("5ce0e000-0000-4000-8000-000000000154");
    private static readonly AssetId _crate = AssetId.Parse("c0000000-0000-4000-8000-000000000154");

    [Before(Class)]
    public static void Register() => new Crucible.Generated.ComponentRegistration().Register();

    private static string Text(byte[] json) => Encoding.UTF8.GetString(json);

    private static byte[] Bytes(string json) => Encoding.UTF8.GetBytes(json);

    // A plain entity with a registered component and two that nothing registers, one nested, and a child.
    private const string Plain = """
        { "$guid": "5ce0e000-0000-4000-8000-000000000154", "Entities": [
          { "Id": "0000000000000001", "Components": {
              "Game.Gone": { "X": 1, "Nested": { "List": [1, 2, 3] } },
              "Crucible.Tests.SceneHealth": { "Value": 7 },
              "Zed.Plugin.Thing": {} },
            "Children": [ { "Id": "0000000000000002", "Components": { "Game.Gone": { "X": 2 } } } ] } ] }
        """;

    // A crate prefab: its root has one nothing registers, beside a registered one.
    private const string Crate = """
        { "$guid": "c0000000-0000-4000-8000-000000000154", "Entities": [
          { "Id": "0000000000000c00", "Components": {
              "Game.Gone": { "X": 1, "Y": 2 },
              "Crucible.Tests.SceneHealth": { "Value": 1 } } } ] }
        """;

    // Three crates: one changing and adding unregistered components, one removing the prefab's, one as it is.
    private const string Crates = """
        { "$guid": "5ce0e000-0000-4000-8000-000000000154", "Entities": [
          { "Id": "00000000000000a1", "Prefab": "c0000000-0000-4000-8000-000000000154",
            "Overrides": { "00000000000000a1": { "Components": { "Game.Added": { "Z": 3 }, "Game.Gone": { "Y": 5 } } } } },
          { "Id": "00000000000000a2", "Prefab": "c0000000-0000-4000-8000-000000000154",
            "Overrides": { "00000000000000a2": { "Removed": [ "Game.Gone" ] } } },
          { "Id": "00000000000000a3", "Prefab": "c0000000-0000-4000-8000-000000000154" } ] }
        """;

    private static PrefabLibrary Library() => new(id => id == _crate ? Bytes(Crate) : null);

    [Test]
    public async Task AComponentNothingRegistersIsKeptAndWrittenBack()
    {
        Scene.KeepUnregistered = true;
        try
        {
            using World world = new();
            SceneLoad load = Scene.Load(world, Bytes(Plain));
            await Assert.That(string.Join(",", load.SkippedComponents.Distinct().Order(StringComparer.Ordinal)))
                .IsEqualTo("Game.Gone,Zed.Plugin.Thing");
            string saved = Text(Scene.Save(world, _sceneId));

            // Written back in name order among the registered ones, values whole.
            int gone = saved.IndexOf("\"Game.Gone\"", StringComparison.Ordinal);
            int health = saved.IndexOf("\"Crucible.Tests.SceneHealth\"", StringComparison.Ordinal);
            int thing = saved.IndexOf("\"Zed.Plugin.Thing\"", StringComparison.Ordinal);
            await Assert.That(health).IsGreaterThan(-1);
            await Assert.That(health < gone && gone < thing).IsTrue();
            await Assert.That(saved).Contains("\"List\": [");
            await Assert.That(saved).Contains("\"X\": 2");

            // Loaded again and saved again: the same file.
            using World again = new();
            Scene.Load(again, Bytes(saved));
            await Assert.That(Text(Scene.Save(again, _sceneId))).IsEqualTo(saved);

            // Removing one drops it from what's written.
            Entity root = load.Roots[0];
            UnregisteredComponents.Set(world, root, "Zed.Plugin.Thing", null);
            await Assert.That(Text(Scene.Save(world, _sceneId))).DoesNotContain("Zed.Plugin.Thing");
        }
        finally
        {
            Scene.KeepUnregistered = false;
        }
    }

    [Test]
    public async Task AnInstancesUnregisteredOverridesAreKept()
    {
        Scene.KeepUnregistered = true;
        try
        {
            using World world = new();
            SceneLoad load = Scene.Load(world, Bytes(Crates), prefabs: Library());
            // Each holds the prefab's with its overrides merged in, as a registered one would.
            SortedDictionary<string, System.Text.Json.Nodes.JsonNode?> changed = UnregisteredComponents.Of(world, load.Roots[0])!;
            await Assert.That(changed["Game.Gone"]!.ToJsonString()).IsEqualTo("""{"X":1,"Y":5}""");
            await Assert.That(changed.ContainsKey("Game.Added")).IsTrue();
            await Assert.That(UnregisteredComponents.Of(world, load.Roots[1])).IsNull();
            await Assert.That(UnregisteredComponents.Of(world, load.Roots[2])!["Game.Gone"]!.ToJsonString()).IsEqualTo("""{"X":1,"Y":2}""");

            // Saved: only the differences, as the file had them.
            string saved = Text(Scene.Save(world, _sceneId, Library()));
            await Assert.That(saved).Contains("\"Game.Added\"");
            await Assert.That(saved).Contains("\"Y\": 5");
            await Assert.That(saved).DoesNotContain("\"X\": 1");
            await Assert.That(saved).Contains("\"Removed\": [\n            \"Game.Gone\"");
            await Assert.That(saved.Split("\"Overrides\"").Length - 1).IsEqualTo(2); // the third changes nothing

            using World again = new();
            Scene.Load(again, Bytes(saved), prefabs: Library());
            await Assert.That(Text(Scene.Save(again, _sceneId, Library()))).IsEqualTo(saved);
        }
        finally
        {
            Scene.KeepUnregistered = false;
        }
    }

    [Test]
    public async Task AGameLeavesThemOut()
    {
        using World world = new();
        SceneLoad load = Scene.Load(world, Bytes(Plain));
        await Assert.That(load.SkippedComponents).Contains("Game.Gone");
        await Assert.That(UnregisteredComponents.Of(world, load.Roots[0])).IsNull();
        string saved = Text(Scene.Save(world, _sceneId));
        await Assert.That(saved).DoesNotContain("Game.Gone");
        await Assert.That(saved).Contains("\"Value\": 7");
    }
}
