using System.Numerics;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Physics;
using Crucible.Scenes;

namespace Crucible.Tests.PhysicsPlugin;

// Contacts from C# (ADR 0085), on the Physics plugin (ADR 0156): a block landing on
// the floor begins a contact where it lands, and one falling through a trigger
// is reported entering it and leaving.
[NotInParallel("jobs")]
public class ContactTests
{
    [Before(Class)]
    public static void Register() => PluginSetup.Start();

    [Test]
    public async Task ABlockLandingBeginsAContactWhereItLands()
    {
        using World world = new();
        Entity floor = Box(world, new Vector3(20, 1, 20), new Vector3(0, -0.5f, 0), trigger: false, dynamic: false);
        Entity block = Box(world, Vector3.One, new Vector3(2, 2, 0), trigger: false, dynamic: true);
        List<ContactEvent> events = Run(world, 90);
        ContactEvent landing = events.FirstOrDefault(e => e.Kind == ContactKind.Begin && Between(e, floor, block));
        await Assert.That(Between(landing, floor, block)).IsTrue();
        await Assert.That(landing.Trigger).IsFalse();
        await Assert.That(landing.Point.Y).IsEqualTo(0f).Within(0.1f);
        await Assert.That(MathF.Abs(landing.Normal.Y)).IsEqualTo(1f).Within(0.01f);
    }

    [Test]
    public async Task ATriggerReportsWhatPassesThrough()
    {
        using World world = new();
        Entity zone = Box(world, new Vector3(4, 1, 4), new Vector3(0, 3, 0), trigger: true, dynamic: false);
        Entity block = Box(world, new Vector3(0.5f, 0.5f, 0.5f), new Vector3(0, 6, 0), trigger: false, dynamic: true);
        List<ContactEvent> events = Run(world, 90);
        await Assert.That(events.Any(e => e.Trigger && e.Kind == ContactKind.Begin && Between(e, zone, block))).IsTrue();
        await Assert.That(events.Any(e => e.Trigger && e.Kind == ContactKind.End && Between(e, zone, block))).IsTrue();
        await Assert.That(RigidBody.Pose(world, block).Position.Y).IsLessThan(2f);
    }

    private static Entity Box(World world, Vector3 size, Vector3 at, bool trigger, bool dynamic)
    {
        Entity entity = world.CreateEntity(Components.Of<BoxCollider>(), Components.Of<LocalTransform>(), Components.Of<WorldTransform>());
        world.Set(entity, new BoxCollider { Size = size, IsTrigger = trigger });
        world.Set(entity, LocalTransform.Identity with { Position = at });
        if (dynamic)
        {
            world.Add(entity, Components.Of<RigidBody>());
            world.Set(entity, new RigidBody());
        }
        return entity;
    }

    // Each frame's contacts, read once a frame by a system after physics, as a game would.
    private static List<ContactEvent> Run(World world, int frames)
    {
        Reader reader = new();
        ScheduleBuilder builder = ScheduleBuilder.CreateDefault();
        builder.IncludeGameplaySystems = true;
        builder.AddSystem(Phases.PostPhysics, reader);
        ulong now = 1_000_000_000;
        new FrameLoop(builder.Build()) { Clock = () => now += 16_666_667 }.Run(new FrameContext { World = world }, frameLimit: (uint)frames);
        return reader.All;
    }

    private sealed class Reader : GameSystem
    {
        private readonly ContactEvent[] _into = new ContactEvent[16];
        public List<ContactEvent> All { get; } = [];

        public override void Run(FrameContext context) =>
            All.AddRange(_into.AsSpan(0, Crucible.Physics.Physics.Contacts(context.World, _into)).ToArray());
    }

    private static bool Between(ContactEvent e, Entity x, Entity y) => e.A.Equals(x) && e.B.Equals(y) || e.A.Equals(y) && e.B.Equals(x);
}
