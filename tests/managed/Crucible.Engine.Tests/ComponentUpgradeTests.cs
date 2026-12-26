using System.Text;
using System.Text.Json.Nodes;
using Crucible.Ecs;
using Crucible.Scenes;
using Crucible.Serialization;

namespace Crucible.Tests;

// What a game or plugin has when one of its saved components changes (ADR
// 0164): a component renamed ([FormerlyNamed] on its type, ADR 0138), and
// one reshaped (Scene.AddComponentUpgrade, ADR 0156). The engine's own
// changes rewrite the samples instead; these keep the tools covered.

[Component, Serialized]
[FormerlyNamed("Crucible.Tests.UpgradeHealthOld")]
public partial struct UpgradeHealth
{
    [FormerlyNamed("Amount")] public int Value;
}

// Once saved with a Velocity and its own Layers; now a Speed, its layers on
// a body beside it.
[Component, Serialized]
public partial struct UpgradeMover
{
    public float Speed;
}

[Component, Serialized]
public partial struct UpgradeBody
{
    public int Layers;
}

public class ComponentUpgradeTests
{
    [Before(Class)]
    public static void Register()
    {
        new Crucible.Generated.ComponentRegistration().Register();
        Scene.AddComponentUpgrade("Crucible.Tests.UpgradeMover", (component, companions) =>
        {
            if (!component.ContainsKey("Velocity"))
            {
                return false;
            }
            component["Speed"] = component["Velocity"]?.DeepClone();
            component.Remove("Velocity");
            companions["Crucible.Tests.UpgradeBody"] = new JsonObject { ["Layers"] = component["Layers"]?.DeepClone() ?? 1 };
            component.Remove("Layers");
            return true;
        });
    }

    [Test]
    public async Task AnUpgradeRewritesAnOldComponentAsASceneIsRead()
    {
        const string mover = """ "Crucible.Tests.UpgradeMover": { "Velocity": 2.5, "Layers": 3 } """;
        string json = $$"""
            { "$guid": "0c4e1a52-0164-4c3a-9b7e-2f6a1c0d4e81", "Entities": [
              { "Id": "6c0c0c0c0c0c0c01", "Components": { {{mover}} } },
              { "Id": "6c0c0c0c0c0c0c02", "Prefab": "56dc8cab-d989-4bc0-87bf-f2754d45a10a",
                "Overrides": { "6c0c0c0c0c0c0c02": { "Components": { {{mover}} } } } } ] }
            """;
        // Read into a world: the new shape, and its companion beside it.
        using World world = new();
        SceneLoad load = Scene.Load(world, Encoding.UTF8.GetBytes($$"""
            { "$guid": "0c4e1a52-0164-4c3a-9b7e-2f6a1c0d4e80", "Entities": [
              { "Id": "6c0c0c0c0c0c0c01", "Components": { {{mover}} } } ] }
            """));
        await Assert.That(load.SkippedComponents).IsEmpty();
        Entity entity = load.Roots.Single();
        await Assert.That(world.Read<UpgradeMover>(entity).Speed).IsEqualTo(2.5f);
        await Assert.That(world.Read<UpgradeBody>(entity).Layers).IsEqualTo(3);

        // A prefab instance's override is upgraded too, its companion an override as well.
        SceneFile file = SceneFile.Parse(Encoding.UTF8.GetBytes(json));
        foreach (List<ComponentJson> components in (List<ComponentJson>[])[file.Roots[0].Components, file.Roots[1].Overrides[0].Override.Components])
        {
            string Of(string name) => Encoding.UTF8.GetString(components.Single(found => found.Name == name).Json.Span);
            await Assert.That(Of("Crucible.Tests.UpgradeMover")).IsEqualTo("""{"Speed":2.5}""");
            await Assert.That(Of("Crucible.Tests.UpgradeBody")).IsEqualTo("""{"Layers":3}""");
        }

        // One already current is left alone.
        SceneFile current = SceneFile.Parse(Encoding.UTF8.GetBytes(
            """{ "Entities": [ { "Id": "6c0c0c0c0c0c0c03", "Components": { "Crucible.Tests.UpgradeMover": { "Speed": 1 } } } ] }"""));
        await Assert.That(current.Roots[0].Components.Count).IsEqualTo(1);
    }

    [Test]
    public async Task ARenamedComponentIsReadByItsFormerName()
    {
        const string json = """
            { "$guid": "0c4e1a52-0164-4c3a-9b7e-2f6a1c0d4e82", "Entities": [
              { "Id": "6c0c0c0c0c0c0c11", "Components": { "Crucible.Tests.UpgradeHealthOld": { "Value": 7 } } } ] }
            """;
        using World world = new();
        SceneLoad load = Scene.Load(world, Encoding.UTF8.GetBytes(json));
        await Assert.That(load.SkippedComponents).IsEmpty();
        await Assert.That(world.Read<UpgradeHealth>(load.Roots.Single()).Value).IsEqualTo(7);
        // Saved again, under its new name.
        string saved = Encoding.UTF8.GetString(Scene.Save(world, load.Id));
        await Assert.That(saved).Contains("Crucible.Tests.UpgradeHealth\"");
        await Assert.That(saved).DoesNotContain("UpgradeHealthOld");
    }

    // A prefab instance's change, saved under a field's former name, still
    // wins over the prefab's value under its new one.
    [Test]
    public async Task AnOverrideOfARenamedFieldStillApplies()
    {
        JsonNode? merged = ComponentDiff.Merge(JsonNode.Parse("""{"Value":1}"""), JsonNode.Parse("""{"Amount":7}"""));
        UpgradeHealth read = Json.Deserialize<UpgradeHealth>(ComponentDiff.ToBytes(merged));
        await Assert.That(read.Value).IsEqualTo(7);
    }
}
