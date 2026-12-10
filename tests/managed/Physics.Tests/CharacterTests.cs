using System.Numerics;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Physics;
using Crucible.Scenes;

namespace Crucible.Tests.PhysicsPlugin;

// Characters from C# (ADR 0091), the CharacterController plugin's on the
// Physics plugin's (ADR 0156): a world played a few ticks by the physics, a
// character moved and launched; and the old controller read from scenes.
[NotInParallel("jobs")]
public class CharacterTests
{
    [Before(Class)]
    public static void Register() => PluginSetup.Start();

    [Test]
    public async Task ACharacterFallsWithTheWorldsGravityAndEasesUpStepsByDefault()
    {
        await Assert.That(new CharacterController().GravityScale).IsEqualTo(1f);
        await Assert.That(Crucible.Serialization.Json.Deserialize<CharacterController>("{}").GravityScale).IsEqualTo(1f);
        await Assert.That(new CharacterController().StepSmoothing).IsEqualTo(0.1f);
    }

    [Test]
    public async Task ACharacterLandsWalksAndJumps()
    {
        using World world = new();
        Entity floor = world.CreateEntity(Components.Of<BoxCollider>(), Components.Of<LocalTransform>(),
            Components.Of<WorldTransform>());
        world.Set(floor, new BoxCollider { Size = new Vector3(20, 1, 20) });
        world.Set(floor, LocalTransform.Identity with { Position = new Vector3(0, -0.5f, 0) });
        Entity walker = world.CreateEntity(Components.Of<CharacterController>(), Components.Of<RigidBody>(),
            Components.Of<CapsuleCollider>(), Components.Of<LocalTransform>(), Components.Of<WorldTransform>());
        world.Set(walker, new CharacterController());
        world.Set(walker, CharacterController.Body());
        world.Set(walker, CharacterController.Capsule(0.4f, 2.1f));
        world.Set(walker, LocalTransform.Identity with { Position = new Vector3(0, 1, 0) });
        ScheduleBuilder builder = ScheduleBuilder.CreateDefault();
        builder.IncludeGameplaySystems = true;
        ulong now = 1_000_000_000;
        new FrameLoop(builder.Build()) { Clock = () => now += 16_666_667 }.Run(new FrameContext { World = world }, frameLimit: 3);

        CharacterMove move = default;
        for (int i = 0; i < 60; ++i)
        {
            move = CharacterController.Move(world, walker, new Vector3(0.02f, 0, 0), 1 / 60f);
        }
        await Assert.That(move.Grounded).IsTrue();
        await Assert.That(move.Position.Y).IsEqualTo(0f).Within(0.02f);
        await Assert.That(move.Position.X).IsEqualTo(1.2f).Within(0.01f);
        CharacterController.Launch(world, walker, 4);
        move = CharacterController.Move(world, walker, Vector3.Zero, 1 / 60f);
        await Assert.That(move.Grounded).IsFalse();
        await Assert.That(move.FallSpeed).IsGreaterThan(3.5f);
        await Assert.That(move.Position.Y).IsGreaterThan(0.05f);
    }

    [Test]
    public async Task AnOldCharacterControllerIsUpgraded()
    {
        // Saved before ADR 0156: its own size and layers. A plain entity and a
        // prefab instance's override (the Walker's Level adds one so).
        const string controller = """
            "Crucible.Physics.CharacterController": {
              "Radius": 0.3, "Height": 1.0, "StepHeight": 0.3, "SlopeLimit": 0.785,
              "Layers": 2, "Mask": 5, "GravityScale": 1, "StepSmoothing": 0.1 }
            """;
        string json = $$"""
            { "$guid": "7c0a3b52-15de-4b7e-9d61-0e4a5c2f1b93", "Entities": [
              { "Id": "1c0c0c0c0c0c0c01", "Components": { {{controller}} } },
              { "Id": "1c0c0c0c0c0c0c02", "Prefab": "56dc8cab-d989-4bc0-87bf-f2754d45a10a",
                "Overrides": { "1c0c0c0c0c0c0c02": { "Components": { {{controller}} } } } },
              { "Id": "1c0c0c0c0c0c0c03", "Components": {
                "Crucible.Physics.Collider": { "Shape": "Sphere" }, {{controller}} } } ] }
            """;
        SceneFile file = SceneFile.Parse(System.Text.Encoding.UTF8.GetBytes(json));
        foreach (List<ComponentJson> components in (List<ComponentJson>[])[file.Roots[0].Components, file.Roots[1].Overrides[0].Override.Components])
        {
            string Of(string name) => System.Text.Encoding.UTF8.GetString(components.Single(found => found.Name == name).Json.Span);
            await Assert.That(Of("Crucible.Physics.CharacterController"))
                .IsEqualTo("""{"StepHeight":0.3,"SlopeLimit":0.785,"GravityScale":1,"StepSmoothing":0.1}""");
            // Its body as it was: a capsule from its feet, its caps 1.3 m apart above them.
            await Assert.That(Of("Crucible.Physics.CapsuleCollider"))
                .IsEqualTo("""{"Radius":0.3,"Height":1.9,"Offset":[0,0.95,0]}""");
            await Assert.That(Of("Crucible.Physics.RigidBody")).IsEqualTo("""{"Kind":"Kinematic","Layers":2,"Mask":5}""");
        }
        // A collider of its own stays, as the collider of its shape (ADR 0157).
        List<ComponentJson> own = file.Roots[2].Components;
        await Assert.That(own.Count(found => found.Name == "Crucible.Physics.SphereCollider")).IsEqualTo(1);
        // Read back, it's current: nothing more to do.
        SceneFile again = SceneFile.Parse(System.Text.Encoding.UTF8.GetBytes(
            """{ "Entities": [ { "Id": "1c0c0c0c0c0c0c01", "Components": { "Crucible.Physics.CharacterController": { "StepHeight": 0.2 } } } ] }"""));
        await Assert.That(again.Roots[0].Components.Count).IsEqualTo(1);
    }

    [Test]
    public async Task AnOldColliderBecomesItsShapesComponent()
    {
        // Saved before ADR 0157: one Collider, its Shape saying which.
        SceneFile file = SceneFile.Parse(System.Text.Encoding.UTF8.GetBytes("""
            { "Entities": [
              { "Id": "1c0c0c0c0c0c0c01", "Components": { "Crucible.Physics.Collider": { "Shape": "Box", "Size": [2, 1, 3], "IsTrigger": true } } },
              { "Id": "1c0c0c0c0c0c0c02", "Components": { "Crucible.Physics.Collider": { "Shape": "Sphere", "Size": [0.25, 0, 0], "Friction": 0.1 } } },
              { "Id": "1c0c0c0c0c0c0c03", "Components": { "Crucible.Physics.Collider": { "Shape": "Mesh", "Mesh": "56dc8cab-d989-4bc0-87bf-f2754d45a10a", "MeshIndex": 2 } } },
              { "Id": "1c0c0c0c0c0c0c04", "Components": { "Crucible.Physics.Collider": { "Shape": "Convex", "Offset": [0, 1, 0], "GenerateIfMissing": true } } },
              { "Id": "1c0c0c0c0c0c0c05", "Components": { "Crucible.Physics.Collider": {} } } ] }
            """));
        string Only(int root)
        {
            ComponentJson component = file.Roots[root].Components.Single();
            return $"{component.Name} {System.Text.Encoding.UTF8.GetString(component.Json.Span)}";
        }
        await Assert.That(Only(0)).IsEqualTo(
            """Crucible.Physics.BoxCollider {"Size":[2,1,3],"Offset":[0,0,0],"Friction":0.5,"Restitution":0,"IsTrigger":true}""");
        await Assert.That(Only(1)).IsEqualTo(
            """Crucible.Physics.SphereCollider {"Radius":0.25,"Offset":[0,0,0],"Friction":0.1,"Restitution":0,"IsTrigger":false}""");
        await Assert.That(Only(2)).IsEqualTo(
            """Crucible.Physics.MeshCollider {"Mesh":"56dc8cab-d989-4bc0-87bf-f2754d45a10a","MeshIndex":2,"GenerateIfMissing":false,"Friction":0.5,"Restitution":0,"IsTrigger":false}""");
        await Assert.That(Only(3)).IsEqualTo(
            """Crucible.Physics.ConvexCollider {"MeshIndex":0,"GenerateIfMissing":true,"Offset":[0,1,0],"Friction":0.5,"Restitution":0,"IsTrigger":false}""");
        // The old defaults: a 1 m box.
        await Assert.That(Only(4)).StartsWith("""Crucible.Physics.BoxCollider {"Size":[1,1,1]""");
    }

    [Test]
    public async Task ACapsulesHeightNowIncludesItsEnds()
    {
        // Before ADR 0157 a capsule's size.y was the height between its caps' centers.
        SceneFile file = SceneFile.Parse(System.Text.Encoding.UTF8.GetBytes("""
            { "Entities": [ { "Id": "1c0c0c0c0c0c0c01", "Components": {
              "Crucible.Physics.Collider": { "Shape": "Capsule", "Size": [0.5, 1, 0] } } } ] }
            """));
        ComponentJson capsule = file.Roots[0].Components.Single();
        await Assert.That(capsule.Name).IsEqualTo("Crucible.Physics.CapsuleCollider");
        await Assert.That(System.Text.Encoding.UTF8.GetString(capsule.Json.Span)).StartsWith("""{"Radius":0.5,"Height":2,""");
        // And a character's helper sizes one from end to end, its feet at the origin.
        CapsuleCollider made = CharacterController.Capsule(0.4f, 2.1f);
        await Assert.That(made.Offset.Y).IsEqualTo(1.05f).Within(1e-6f);
    }
}
