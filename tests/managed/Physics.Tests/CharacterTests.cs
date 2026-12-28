using System.Numerics;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Physics;
using Crucible.Scenes;

namespace Crucible.Tests.PhysicsPlugin;

// Characters from C# (ADR 0091), the CharacterController plugin's on the
// Physics plugin's (ADR 0156): a world played a few ticks by the physics, a
// character moved and launched.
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

    // A floor, a wall, balls in the way, and characters in rows close
    // enough to meet; the last entity has no controller. Played a few ticks.
    private static (World World, Entity[] Characters, Entity[] Balls, FrameLoop Loop, FrameContext Context) Crowd()
    {
        World world = new();
        void Box(Vector3 at, Vector3 size)
        {
            Entity box = world.CreateEntity(Components.Of<BoxCollider>(), Components.Of<LocalTransform>(),
                Components.Of<WorldTransform>());
            world.Set(box, new BoxCollider { Size = size });
            world.Set(box, LocalTransform.Identity with { Position = at });
        }
        Entity Ball(Vector3 at)
        {
            Entity ball = world.CreateEntity(Components.Of<SphereCollider>(), Components.Of<RigidBody>(),
                Components.Of<LocalTransform>(), Components.Of<WorldTransform>());
            world.Set(ball, new SphereCollider { Radius = 0.3f });
            world.Set(ball, new RigidBody());
            world.Set(ball, LocalTransform.Identity with { Position = at });
            return ball;
        }
        Box(new Vector3(0, -0.5f, 0), new Vector3(60, 1, 60));
        Box(new Vector3(9, 1, 0), new Vector3(1, 2, 60));
        Entity[] balls = [.. Enumerable.Range(0, 8).Select(i => Ball(new Vector3(6, 0.3f, i * 1.1f)))];
        List<Entity> characters = [];
        for (int i = 0; i < 64; ++i)
        {
            Entity walker = world.CreateEntity(Components.Of<CharacterController>(), Components.Of<RigidBody>(),
                Components.Of<CapsuleCollider>(), Components.Of<LocalTransform>(), Components.Of<WorldTransform>());
            world.Set(walker, new CharacterController());
            world.Set(walker, CharacterController.Body());
            world.Set(walker, CharacterController.Capsule(0.4f, 1.8f));
            world.Set(walker, LocalTransform.Identity with { Position = new Vector3(5 - i / 16, 0.2f, i % 16 * 0.7f) });
            characters.Add(walker);
        }
        Entity plain = world.CreateEntity(Components.Of<LocalTransform>(), Components.Of<WorldTransform>());
        world.Set(plain, LocalTransform.Identity);
        characters.Add(plain);
        ScheduleBuilder builder = ScheduleBuilder.CreateDefault();
        builder.IncludeGameplaySystems = true;
        ulong now = 1_000_000_000;
        FrameLoop loop = new(builder.Build()) { Clock = () => now += 16_666_667 };
        FrameContext context = new() { World = world };
        loop.Run(context, frameLimit: 3);
        return (world, [.. characters], balls, loop, context);
    }

    [Test]
    public async Task MoveAllMatchesMovingEachInTurn()
    {
        var one = Crowd();
        var all = Crowd();
        using World first = one.World, second = all.World;
        int differing = 0;
        CharacterMove[] results = new CharacterMove[all.Characters.Length];
        Vector3[] steps = [.. all.Characters.Select((_, i) => new Vector3(0.05f, 0, i % 3 * 0.01f - 0.01f))];
        for (int frame = 0; frame < 90; ++frame)
        {
            if (frame == 30)
            {
                CharacterController.Launch(first, one.Characters[5], 4);
                CharacterController.Launch(second, all.Characters[5], 4);
            }
            CharacterController.MoveAll(second, all.Characters, steps, 1 / 60f, results);
            for (int i = 0; i < one.Characters.Length; ++i)
            {
                CharacterMove move = CharacterController.Move(first, one.Characters[i], steps[i], 1 / 60f);
                bool same = move.Position == results[i].Position && move.Grounded == results[i].Grounded &&
                            move.GroundNormal == results[i].GroundNormal && move.FallSpeed == results[i].FallSpeed &&
                            second.Read<LocalTransform>(all.Characters[i]).Position == move.Position;
                differing += same ? 0 : 1;
            }
            // The limit counts from the context's first frame; a run's own first
            // takes no time, so two make a physics step.
            uint limit = (uint)one.Context.FrameNumber + 2;
            one.Loop.Run(one.Context, limit);
            all.Loop.Run(all.Context, limit);
        }
        await Assert.That(differing).IsEqualTo(0);
        // The balls were pushed, and ended up in the same places.
        for (int i = 0; i < one.Balls.Length; ++i)
        {
            await Assert.That(second.Read<LocalTransform>(all.Balls[i])).IsEqualTo(first.Read<LocalTransform>(one.Balls[i]));
        }
        await Assert.That(all.Balls.Max(ball => second.Read<LocalTransform>(ball).Position.X)).IsGreaterThan(7f);
    }

    [Test]
    public async Task MoveAllRefusesListsThatDontMatch()
    {
        using World world = new();
        Entity[] entities = new Entity[3];
        foreach (ref Entity entity in entities.AsSpan())
        {
            entity = world.CreateEntity(Components.Of<LocalTransform>());
            world.Set(entity, LocalTransform.Identity);
        }
        Vector3[] steps = [Vector3.UnitX, Vector3.UnitX, Vector3.UnitX];
        await Assert.That(() => CharacterController.MoveAll(world, entities, steps.AsSpan(0, 2), 1))
            .Throws<ArgumentException>().WithMessageMatching("3 characters but 2 displacements: each character needs its own*");
        await Assert.That(() => CharacterController.MoveAll(world, entities, steps, 1, new CharacterMove[2]))
            .Throws<ArgumentException>().WithMessageMatching("3 characters but room for 2 results*");
        await Assert.That(() => CharacterController.MoveAll(world, [entities[0], entities[1], entities[0]], steps, 1))
            .Throws<ArgumentException>()
            .WithMessageMatching($"entity {entities[0].Value} is listed twice: a character moves once in a call*");
        // Nothing moved; then it does, without asking for results.
        await Assert.That(entities.All(entity => world.Read<LocalTransform>(entity).Position == Vector3.Zero)).IsTrue();
        CharacterController.MoveAll(world, entities, steps, 1);
        await Assert.That(entities.All(entity => world.Read<LocalTransform>(entity).Position == Vector3.UnitX)).IsTrue();
        CharacterController.MoveAll(world, [], [], 1);
    }

    [Test]
    public async Task ACapsulesHeightNowIncludesItsEnds()
    {
        // A character's helper sizes one from end to end (ADR 0157), its feet at the origin.
        CapsuleCollider made = CharacterController.Capsule(0.4f, 2.1f);
        await Assert.That(made.Offset.Y).IsEqualTo(1.05f).Within(1e-6f);
    }
}
