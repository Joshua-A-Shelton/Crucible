using System.Numerics;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Physics;
using Crucible.Scenes;

namespace Crucible.Tests.PhysicsPlugin;

// Joints from C# (ADR 0092), on the Physics plugin (ADR 0156): every kind saves by
// name, and a block held to the world by a fixed joint doesn't fall while a
// free one does.
[NotInParallel("jobs")]
public class JointTests
{
    [Before(Class)]
    public static void Register() => PluginSetup.Start();

    [Test]
    public async Task EveryKindSavesByName()
    {
        foreach (JointKind kind in Enum.GetValues<JointKind>())
        {
            string json = Crucible.Serialization.Json.SerializeToString(new Joint { Kind = kind });
            await Assert.That(json).Contains($"\"{kind}\"");
            await Assert.That(Crucible.Serialization.Json.Deserialize<Joint>(json).Kind).IsEqualTo(kind);
        }
    }

    [Test]
    public async Task AFixedJointToTheWorldHoldsABlock()
    {
        using World world = new();
        Entity Block(float x)
        {
            Entity entity = world.CreateEntity(Components.Of<BoxCollider>(), Components.Of<RigidBody>(),
                Components.Of<LocalTransform>(), Components.Of<WorldTransform>());
            world.Set(entity, new BoxCollider());
            world.Set(entity, new RigidBody());
            world.Set(entity, LocalTransform.Identity with { Position = new Vector3(x, 5, 0) });
            return entity;
        }
        Entity held = Block(0), free = Block(3);
        world.Add(held, Components.Of<Joint>());
        world.Set(held, new Joint { Kind = JointKind.Fixed });
        ScheduleBuilder builder = ScheduleBuilder.CreateDefault();
        builder.IncludeGameplaySystems = true;
        ulong now = 1_000_000_000;
        new FrameLoop(builder.Build()) { Clock = () => now += 16_666_667 }.Run(new FrameContext { World = world }, frameLimit: 60);
        await Assert.That(RigidBody.Pose(world, held).Position.Y).IsEqualTo(5f).Within(0.02f);
        await Assert.That(RigidBody.Pose(world, free).Position.Y).IsLessThan(4f);
    }

    [Test]
    public async Task ABlockPastItsJointsBreakForceFallsAndIsReported()
    {
        // ADR 0169: a 1 kg block on a weld that breaks past 5 N; a new joint's springs settle.
        await Assert.That(new Joint().SpringDamping).IsEqualTo(1f);
        using World world = new();
        Entity block = world.CreateEntity(Components.Of<BoxCollider>(), Components.Of<RigidBody>(),
            Components.Of<LocalTransform>(), Components.Of<WorldTransform>(), Components.Of<Joint>());
        world.Set(block, new BoxCollider());
        world.Set(block, new RigidBody());
        world.Set(block, LocalTransform.Identity with { Position = new Vector3(0, 5, 0) });
        world.Set(block, new Joint { Kind = JointKind.Fixed, BreakForce = 5 });
        ScheduleBuilder builder = ScheduleBuilder.CreateDefault();
        builder.IncludeGameplaySystems = true;
        ulong now = 1_000_000_000;
        Entity[] broken = new Entity[4];
        FrameLoop loop = new(builder.Build()) { Clock = () => now += 16_666_667 };
        FrameContext context = new() { World = world };
        // The first frame has no time to tick in; the second ticks once, and the weld breaks.
        loop.Run(context, frameLimit: 2);
        await Assert.That(Crucible.Physics.Physics.BrokenJoints(world, broken)).IsEqualTo(1);
        await Assert.That(broken[0]).IsEqualTo(block);
        loop.Run(context, frameLimit: 40);
        await Assert.That(world.Read<Joint>(block).Broken).IsTrue();
        await Assert.That(RigidBody.Pose(world, block).Position.Y).IsLessThan(4.5f);
    }
}
