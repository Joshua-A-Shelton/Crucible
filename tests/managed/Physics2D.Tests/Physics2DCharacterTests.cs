using System.Numerics;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Physics2D;
using Crucible.Scenes;
using Crucible.Serialization;

namespace Crucible.Tests.Physics2DPlugin;

// 2D characters and joints from C# (ADR 0094), on the Physics2D and
// CharacterController2D plugins (ADR 0159): the defaults, a world played a
// few ticks, then a character walked and launched, and a block held by a
// joint; and an old controller upgraded.
[NotInParallel("jobs")]
public class Physics2DCharacterTests
{
    [Before(Class)]
    public static void Register() => PluginSetup.Start();

    [Test]
    public async Task ACharacterStartsAsThe3DOneDoes()
    {
        CharacterController2D controller = new();
        await Assert.That(controller.GravityScale).IsEqualTo(1f);
        await Assert.That(controller.StepSmoothing).IsEqualTo(0.1f);
        await Assert.That(Json.Deserialize<CharacterController2D>("{}").StepHeight).IsEqualTo(0.3f);
    }

    [Test]
    public async Task ACharacterWalksAndJumpsAndAJointHolds()
    {
        using World world = new();
        Entity floor = world.CreateEntity(Components.Of<BoxCollider2D>(), Components.Of<Transform2D>(), Components.Of<WorldTransform>());
        world.Set(floor, new BoxCollider2D { Size = new Vector2(20, 1) });
        world.Set(floor, new Transform2D { Position = new Vector2(0, -0.5f) });
        Entity walker = world.CreateEntity(Components.Of<CharacterController2D>(), Components.Of<RigidBody2D>(),
            Components.Of<CapsuleCollider2D>(), Components.Of<Transform2D>(), Components.Of<WorldTransform>());
        world.Set(walker, new CharacterController2D());
        world.Set(walker, CharacterController2D.Body());
        world.Set(walker, CharacterController2D.Capsule(0.4f, 2.1f));
        world.Set(walker, new Transform2D());
        Entity held = world.CreateEntity(Components.Of<BoxCollider2D>(), Components.Of<RigidBody2D>(), Components.Of<Transform2D>(),
            Components.Of<WorldTransform>());
        world.Set(held, new BoxCollider2D());
        world.Set(held, new RigidBody2D());
        world.Set(held, new Transform2D { Position = new Vector2(5, 4) });
        world.Set(held, new Joint2D { Kind = JointKind2D.Fixed });
        ScheduleBuilder builder = ScheduleBuilder.CreateDefault();
        builder.IncludeGameplaySystems = true;
        ulong now = 1_000_000_000;
        new FrameLoop(builder.Build()) { Clock = () => now += 16_666_667 }.Run(new FrameContext { World = world }, frameLimit: 60);
        await Assert.That(world.Read<Transform2D>(held).Position.Y).IsEqualTo(4f).Within(0.02f);

        CharacterMove2D move = default;
        for (int i = 0; i < 30; ++i)
        {
            move = CharacterController2D.Move(world, walker, new Vector2(0.02f, 0), 1 / 60f);
        }
        await Assert.That(move.Grounded).IsTrue();
        await Assert.That(move.Position.X).IsEqualTo(0.6f).Within(0.01f);
        CharacterController2D.Launch(world, walker, 4);
        move = CharacterController2D.Move(world, walker, Vector2.Zero, 1 / 60f);
        await Assert.That(move.Grounded).IsFalse();
        await Assert.That(move.FallSpeed).IsGreaterThan(3.5f);
    }

    [Test]
    public async Task AnOldCharacterController2DIsUpgraded()
    {
        // Saved before ADR 0159: its own size and layers. A plain entity and a
        // prefab instance's override.
        const string controller = """
            "Crucible.Physics2D.CharacterController2D": {
              "Radius": 0.3, "Height": 1.0, "StepHeight": 0.3, "SlopeLimit": 0.785,
              "Layers": 2, "Mask": 5, "GravityScale": 1, "StepSmoothing": 0.1 }
            """;
        string json = $$"""
            { "$guid": "7c0a3b52-0159-4b7e-9d61-0e4a5c2f1b93", "Entities": [
              { "Id": "2c0c0c0c0c0c0c01", "Components": { {{controller}} } },
              { "Id": "2c0c0c0c0c0c0c02", "Prefab": "56dc8cab-d989-4bc0-87bf-f2754d45a10a",
                "Overrides": { "2c0c0c0c0c0c0c02": { "Components": { {{controller}} } } } } ] }
            """;
        SceneFile file = SceneFile.Parse(System.Text.Encoding.UTF8.GetBytes(json));
        foreach (List<ComponentJson> components in (List<ComponentJson>[])[file.Roots[0].Components, file.Roots[1].Overrides[0].Override.Components])
        {
            string Of(string name) => System.Text.Encoding.UTF8.GetString(components.Single(found => found.Name == name).Json.Span);
            await Assert.That(Of("Crucible.Physics2D.CharacterController2D"))
                .IsEqualTo("""{"StepHeight":0.3,"SlopeLimit":0.785,"GravityScale":1,"StepSmoothing":0.1}""");
            // Its body as it was: a capsule from its feet, its caps 1.3 m apart above them.
            await Assert.That(Of("Crucible.Physics2D.CapsuleCollider2D"))
                .IsEqualTo("""{"Radius":0.3,"Height":1.9,"Offset":[0,0.95],"Friction":0.6,"Restitution":0,"IsTrigger":false}""");
            await Assert.That(Of("Crucible.Physics2D.RigidBody2D")).IsEqualTo("""{"Kind":"Kinematic","Layers":2,"Mask":5}""");
        }
        // Read back, it's current: nothing more to do.
        SceneFile again = SceneFile.Parse(System.Text.Encoding.UTF8.GetBytes(
            """{ "Entities": [ { "Id": "2c0c0c0c0c0c0c01", "Components": { "Crucible.Physics2D.CharacterController2D": { "StepHeight": 0.2 } } } ] }"""));
        await Assert.That(again.Roots[0].Components.Count).IsEqualTo(1);
    }
}
