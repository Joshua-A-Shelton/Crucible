using System.Numerics;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Physics2D;
using Crucible.Scenes;
using Crucible.Serialization;

namespace Crucible.Tests.Physics2DPlugin;

// 2D physics from C# (ADR 0093), on the Physics2D plugin (ADR 0159): the
// components' defaults, saving (a polygon's points as a fixed array), and a
// world played by its 2D systems, queried.
[NotInParallel("jobs")]
public class Physics2DTests
{
    [Before(Class)]
    public static void Register() => PluginSetup.Start();

    [Test]
    public async Task ATriggersFrictionAndRestitutionAreHidden()
    {
        // A trigger makes no contacts (the owner, 2026-12-12). Chains can't be triggers, so theirs show.
        foreach (SerializedField[] fields in (SerializedField[][])
                 [[.. BoxCollider2D.SerializedFields], [.. CircleCollider2D.SerializedFields],
                  [.. CapsuleCollider2D.SerializedFields], [.. PolygonCollider2D.SerializedFields]])
        {
            foreach (string name in (string[])["Friction", "Restitution"])
            {
                SerializedField field = fields.Single(each => each.Name == name);
                await Assert.That(field.ShownWhen).IsEqualTo("IsTrigger");
                await Assert.That(field.ShownFor(System.Text.Json.Nodes.JsonValue.Create(true))).IsFalse();
                await Assert.That(field.ShownFor(System.Text.Json.Nodes.JsonValue.Create(false))).IsTrue();
            }
        }
        await Assert.That(ChainCollider2D.SerializedFields.Single(each => each.Name == "Friction").ShownWhen).IsNull();
    }

    [Test]
    public async Task ComponentsStartUsable()
    {
        await Assert.That(new Transform2D().Scale).IsEqualTo(Vector2.One);
        await Assert.That(Json.Deserialize<Transform2D>("{}").Scale).IsEqualTo(Vector2.One);
        RigidBody2D body = new();
        await Assert.That(body.Kind).IsEqualTo(Crucible.Physics.BodyKind.Dynamic);
        await Assert.That(body.Mask).IsEqualTo(uint.MaxValue);
        await Assert.That(new BoxCollider2D().Size).IsEqualTo(Vector2.One);
        await Assert.That(new CapsuleCollider2D().Height).IsEqualTo(2f);
        await Assert.That(new PolygonCollider2D().PointCount).IsEqualTo(4);
        await Assert.That(new ChainCollider2D().Friction).IsEqualTo(0.5f);
    }

    [Test]
    public async Task APolygonsPointsSaveAsAFixedArray()
    {
        PolygonCollider2D triangle = new() { PointCount = 3 };
        triangle.Points[0] = new Vector2(-1, 0);
        triangle.Points[1] = new Vector2(1, 0);
        triangle.Points[2] = new Vector2(0, 2);
        string json = Json.SerializeToString(triangle);
        PolygonCollider2D read = Json.Deserialize<PolygonCollider2D>(json);
        await Assert.That(read.Points[2]).IsEqualTo(new Vector2(0, 2));
        await Assert.That(read.PointCount).IsEqualTo(3);
        // All eight, always; a longer list is cut to them.
        await Assert.That(System.Text.Json.Nodes.JsonNode.Parse(json)!["Points"]!.AsArray().Count).IsEqualTo(8);
        SerializedField points = PolygonCollider2D.SerializedFields.Single(field => field.Name == "Points");
        await Assert.That(points.Kind).IsEqualTo(FieldKind.FixedArray);
        await Assert.That(points.FixedLength).IsEqualTo(8);
    }

    [Test]
    public async Task ABlockFallsOntoTheGroundAndRaysFindIt()
    {
        using World world = new();
        Entity Make(Vector2 at, Vector2 size, bool moves)
        {
            Entity entity = world.CreateEntity(Components.Of<BoxCollider2D>(), Components.Of<Transform2D>(),
                Components.Of<WorldTransform>());
            world.Set(entity, new BoxCollider2D { Size = size });
            world.Set(entity, new Transform2D { Position = at });
            if (moves)
            {
                world.Set(entity, new RigidBody2D());
            }
            return entity;
        }
        Make(new Vector2(0, -0.5f), new Vector2(20, 1), moves: false);
        Entity block = Make(new Vector2(0, 3), Vector2.One, moves: true);
        ScheduleBuilder builder = ScheduleBuilder.CreateDefault();
        builder.IncludeGameplaySystems = true;
        ulong now = 1_000_000_000;
        new FrameLoop(builder.Build()) { Clock = () => now += 16_666_667 }.Run(new FrameContext { World = world }, frameLimit: 150);
        await Assert.That(world.Read<Transform2D>(block).Position.Y).IsEqualTo(0.5f).Within(0.02f);
        await Assert.That(RigidBody2D.Pose(world, block).Found).IsTrue();
        RayHit2D hit = Crucible.Physics2D.Physics2D.Raycast(world, new Vector2(0, 10), new Vector2(0, -2), 20);
        await Assert.That(hit.Entity).IsEqualTo(block);
        await Assert.That(hit.Distance).IsEqualTo(9f).Within(0.02f);
    }

    [Test]
    public async Task ABlockPastIts2DJointsBreakForceFallsAndIsReported()
    {
        // ADR 0169, as 3D's: a 1 kg block on a weld that breaks past 5 N.
        await Assert.That(new Joint2D().SpringDamping).IsEqualTo(1f);
        using World world = new();
        Entity block = world.CreateEntity(Components.Of<BoxCollider2D>(), Components.Of<Transform2D>(),
            Components.Of<WorldTransform>(), Components.Of<RigidBody2D>(), Components.Of<Joint2D>());
        world.Set(block, new BoxCollider2D { Size = Vector2.One });
        world.Set(block, new Transform2D { Position = new Vector2(0, 5) });
        world.Set(block, new RigidBody2D());
        world.Set(block, new Joint2D { Kind = JointKind2D.Fixed, BreakForce = 5 });
        ScheduleBuilder builder = ScheduleBuilder.CreateDefault();
        builder.IncludeGameplaySystems = true;
        ulong now = 1_000_000_000;
        FrameLoop loop = new(builder.Build()) { Clock = () => now += 16_666_667 };
        FrameContext context = new() { World = world };
        loop.Run(context, frameLimit: 2); // the second frame ticks once
        Entity[] broken = new Entity[4];
        await Assert.That(Crucible.Physics2D.Physics2D.BrokenJoints(world, broken)).IsEqualTo(1);
        await Assert.That(broken[0]).IsEqualTo(block);
        loop.Run(context, frameLimit: 40);
        await Assert.That(world.Read<Joint2D>(block).Broken).IsTrue();
        await Assert.That(world.Read<Transform2D>(block).Position.Y).IsLessThan(4.5f);
    }
}
