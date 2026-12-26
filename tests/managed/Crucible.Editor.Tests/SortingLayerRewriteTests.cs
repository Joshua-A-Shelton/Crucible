using System.Text;
using System.Text.Json.Nodes;
using Crucible.Ecs;
using Crucible.Scenes;
using Crucible.Serialization;

namespace Crucible.Editor.Tests;

// Sorting layers moved and deleted in Project Settings (ADR 0186): what's in
// scenes and prefabs follows. The files here are on Default 0, Characters 1,
// Sky 2; the window does it with a project in launcher.jit.project-settings.

[Serialized]
public partial struct LayeredTestPart
{
    [SortingLayer] public uint Layer;
    public int Weight;
}

[Component, Serialized(Version = 2)]
public partial struct LayeredTest
{
    [SortingLayer, FormerlyNamed("Depth")] public uint SortingLayer;
    public LayeredTestPart Part;
    public int Count;
    public Entity Friend;

    // Version 1 counted from one.
    static void Migrate(JsonObject data, int fromVersion) => data["Count"] = (data["Count"]?.GetValue<int>() ?? 1) - 1;
}

[Component, Serialized]
public partial class LayeredTestList
{
    public List<LayeredTestPart> Parts = [];
    public uint SortingLayer; // a number of the game's own
}

[NotInParallel("sorting-layer-rewrite")]
public class SortingLayerRewriteTests
{
    private const string Layered = "Crucible.Editor.Tests.LayeredTest", Listed = "Crucible.Editor.Tests.LayeredTestList";

    [Before(Class)]
    public static void Register() => new Crucible.Generated.ComponentRegistration().Register();

    private static byte[] File(string components, string rest = "") => Encoding.UTF8.GetBytes($$"""
        {
          "$guid": "0c4e1a52-0164-4c3a-9b7e-2f6a1c0d4e81",
          "Entities": [
            {
              "Id": "00000000000000a1",
              "Components": {
                {{components}}
              }
            }{{rest}}
          ]
        }
        """);

    // Sky to the top: Default 0 to 1, Characters 1 to 2, Sky 2 to 0.
    private static SortingLayerRewrite SkyFirst() => SortingLayerRewrite.Move(3, 2, 0);

    private static async Task Rewrites(string components, string expected)
    {
        byte[] file = File(components);
        byte[] moved = SkyFirst().InFile("file", file);
        await Assert.That(Encoding.UTF8.GetString(moved)).IsEqualTo(Encoding.UTF8.GetString(File(expected)));
    }

    [Test]
    public Task OnlyTheNumbersChange() => Rewrites(
        $$""" "{{Listed}}": { "Parts": [ { "Layer": 0, "Weight": 1 },   { "Layer": 1,"Weight": 2 } , { "Layer": 2, "Weight": 2 }, { "Layer": 7, "Weight": 7 } ], "SortingLayer": 2 } """,
        $$""" "{{Listed}}": { "Parts": [ { "Layer": 1, "Weight": 1 },   { "Layer": 2,"Weight": 2 } , { "Layer": 0, "Weight": 2 }, { "Layer": 7, "Weight": 7 } ], "SortingLayer": 2 } """);

    [Test]
    public Task AComponentWithoutItsCodeFollowsByName() => Rewrites(
        """ "Gone.Speaker": { "SortingLayer": 1, "Depth": 1, "Parts": [ { "SortingLayer": 2 } ] } """,
        """ "Gone.Speaker": { "SortingLayer": 2, "Depth": 1, "Parts": [ { "SortingLayer": 0 } ] } """);

    [Test]
    public async Task AnOlderVersionIsWrittenAsItIsNow()
    {
        byte[] moved = SkyFirst().InFile("file", File($$"""
            "Gone.Before": { "Text":"as it was" },
                    "{{Layered}}": { "Depth": 1, "Count": 5, "Friend": "00000000000000a1" }
            """));
        string text = Encoding.UTF8.GetString(moved);
        await Assert.That(text).Contains("""{ "Text":"as it was" }""");
        JsonNode now = JsonNode.Parse(moved)!["Entities"]![0]!["Components"]![Layered]!;
        await Assert.That(now["SortingLayer"]!.GetValue<int>()).IsEqualTo(2);
        await Assert.That(now["Depth"]).IsNull();
        await Assert.That(now["Count"]!.GetValue<int>()).IsEqualTo(4);
        await Assert.That(now["Part"]!["Layer"]!.GetValue<int>()).IsEqualTo(1);
        await Assert.That(now["Friend"]!.GetValue<string>()).IsEqualTo("00000000000000a1");
        await Assert.That(text).Contains("\n          \"$version\": 2,\n");
    }

    [Test]
    public async Task AnOverridesFormerNameIsKnown()
    {
        string rest(int layer) => $$"""
            ,
            { "Id": "00000000000000a2", "Prefab": "56dc8cab-d989-4bc0-87bf-f2754d45a10a",
              "Overrides": { "00000000000000a2": { "Components": { "{{Layered}}": { "$version": 2, "Depth": {{layer}}, "Count": 1 } } } },
              "AddedChildren": { "00000000000000a2": [ { "Id": "00000000000000a3", "Components": { "Gone.Speaker": { "SortingLayer": {{layer}} } } } ] } }
            """;
        byte[] moved = SkyFirst().InFile("file", File("", rest(1)));
        await Assert.That(Encoding.UTF8.GetString(moved)).IsEqualTo(Encoding.UTF8.GetString(File("", rest(2))));
    }

    [Test]
    public async Task ADeletedLayersEntitiesComeBackToIt()
    {
        byte[] file = File($$"""
            "Gone.A": { "SortingLayer": 0 }, "Gone.B": { "SortingLayer": 1 }, "Gone.C": { "SortingLayer": 2 },
                    "{{Listed}}": { "Parts": [ { "Layer": 0, "Weight": 1 }, { "Layer": 1, "Weight": 1 }, { "Layer": 2, "Weight": 1 } ], "SortingLayer": 1 }
            """);
        HashSet<string> on = [];
        SortingLayerRewrite delete = SortingLayerRewrite.Delete(3, 1, 0);
        byte[] without = delete.InFile("file", file, on);
        await Assert.That(on.Count).IsEqualTo(1);
        await Assert.That(Encoding.UTF8.GetString(without)).IsEqualTo(Encoding.UTF8.GetString(File($$"""
            "Gone.A": { "SortingLayer": 0 }, "Gone.B": { "SortingLayer": 0 }, "Gone.C": { "SortingLayer": 1 },
                    "{{Listed}}": { "Parts": [ { "Layer": 0, "Weight": 1 }, { "Layer": 0, "Weight": 1 }, { "Layer": 1, "Weight": 1 } ], "SortingLayer": 1 }
            """)));
        await Assert.That(delete.Back(2, 1, 0).InFile("file", without).SequenceEqual(file)).IsTrue();
        // The first one deleted: the next takes its number.
        SortingLayerRewrite first = SortingLayerRewrite.Delete(3, 0, 0);
        await Assert.That(first.Back(2, 0, 0).InFile("file", first.InFile("file", file)).SequenceEqual(file)).IsTrue();
    }

    [Test]
    public async Task SettingsFollow()
    {
        JsonObject values = new() { ["Layer"] = 1, ["Weight"] = 1 }, plain = new() { ["Weight"] = 1 };
        await Assert.That(SkyFirst().InSettings("Combat", values, LayeredTestPart.SerializedFields)!.ToJsonString()).IsEqualTo("""{"Layer":2,"Weight":1}""");
        await Assert.That(ReferenceEquals(SkyFirst().InSettings("Combat", plain, LayeredTestPart.SerializedFields), plain)).IsTrue();
        await Assert.That(SkyFirst().InSettings("Gone", new JsonObject { ["SortingLayer"] = 2 }, null)!.ToJsonString()).IsEqualTo("""{"SortingLayer":0}""");
    }

    [Test]
    public async Task AnOpenWorldFollows()
    {
        using World world = new();
        Entity entity = Scene.Load(world, File($$"""
            "{{Layered}}": { "$version": 2, "SortingLayer": 1, "Friend": "00000000000000a1" }
            """)).Roots.Single();
        SceneIds.Write(world, entity, "Gone.Speaker", new JsonObject { ["SortingLayer"] = 2 });
        SkyFirst().InWorld(world, world);
        await Assert.That(world.Read<LayeredTest>(entity).SortingLayer).IsEqualTo(2u);
        await Assert.That(world.Read<LayeredTest>(entity).Part.Layer).IsEqualTo(1u);
        await Assert.That(world.Read<LayeredTest>(entity).Friend).IsEqualTo(entity);
        await Assert.That(SceneIds.Read(world, entity, "Gone.Speaker")!["SortingLayer"]!.GetValue<int>()).IsEqualTo(0);
    }
}
