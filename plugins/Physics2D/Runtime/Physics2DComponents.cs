using System.Numerics;
using Crucible.Ecs;
using Crucible.Physics;
using Crucible.Serialization;

namespace Crucible.Physics2D;

// The Physics2D plugin's components (ADR 0093, 0159), declared in C++ (its
// Native/Physics2D.h); these halves add saving and the defaults a component
// starts with when it's added, as the Physics plugin's do. Were the
// engine's, under the same names.

/// <summary>An entity simulated by 2D physics; it needs a 2D collider (<see cref="BoxCollider2D"/> and the rest) and a Transform2D too.</summary>
[System.ComponentModel.Category("Physics/2D"), System.ComponentModel.Description("Moves the entity by 2D physics: dynamic, kinematic, or static.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("weight")]
public partial struct RigidBody2D
{
    /// <summary>A body's pose as of the last tick, in the world (its Transform2D is interpolated).</summary>
    public static BodyPose2D Pose(World world, Entity entity) => Api.BodyPose(world.Live(), entity);

    public RigidBody2D()
    {
        Kind = BodyKind.Dynamic;
        Mass = 1;
        GravityScale = 1;
        Layers = 1;
        Mask = uint.MaxValue;
    }
}

// The colliders (ADR 0159, as 3D's, ADR 0157): one per entity, of one
// kind. Old scenes' and prefabs' Collider2D (one component with a Shape)
// is upgraded as it's read (Collider2DUpgrade).

/// <summary>A box 2D physics sees, in the entity's space.</summary>
[System.ComponentModel.Category("Physics/2D"), System.ComponentModel.Description("A 2D box for physics and queries.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("square")]
public partial struct BoxCollider2D
{
    public BoxCollider2D()
    {
        Size = Vector2.One;
        Friction = 0.5f;
    }
}

/// <summary>A circle 2D physics sees, in the entity's space.</summary>
[System.ComponentModel.Category("Physics/2D"), System.ComponentModel.Description("A 2D circle for physics and queries.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("circle")]
public partial struct CircleCollider2D
{
    public CircleCollider2D()
    {
        Radius = 0.5f;
        Friction = 0.5f;
    }
}

/// <summary>An upright capsule 2D physics sees, in the entity's space; its height includes its rounded ends.</summary>
[System.ComponentModel.Category("Physics/2D"), System.ComponentModel.Description("A 2D capsule for physics and queries: characters, limbs.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("pill")]
public partial struct CapsuleCollider2D
{
    public CapsuleCollider2D()
    {
        Radius = 0.5f;
        Height = 2;
        Friction = 0.5f;
    }
}

/// <summary>The convex hull of 3 to 8 points, in the entity's space.</summary>
[System.ComponentModel.Category("Physics/2D"), System.ComponentModel.Description("A 2D convex shape of up to eight points, for physics and queries.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("hexagon")]
public partial struct PolygonCollider2D
{
    /// <summary>Starts as a 1 m square.</summary>
    public PolygonCollider2D()
    {
        Points[0] = new Vector2(-0.5f, -0.5f);
        Points[1] = new Vector2(0.5f, -0.5f);
        Points[2] = new Vector2(0.5f, 0.5f);
        Points[3] = new Vector2(-0.5f, 0.5f);
        PointCount = 4;
        Friction = 0.5f;
    }
}

/// <summary>An imported chain's segments (ADR 0095), solid on the right of its points' direction: for static and kinematic bodies.</summary>
[System.ComponentModel.Category("Physics/2D"), System.ComponentModel.Description("Ground and walls along a chain of points, for static and kinematic bodies.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("spline")]
public partial struct ChainCollider2D
{
    public ChainCollider2D() => Friction = 0.5f;
}

/// <summary>Joins its entity's body to another's, or (Other none) to the world (ADR 0094).</summary>
[System.ComponentModel.Category("Physics/2D"), System.ComponentModel.Description("Connects two 2D bodies: a hinge, a distance, a slider, a weld.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("link-2")]
public partial struct Joint2D;

/// <summary>
/// A capsule the game moves with <see cref="Move"/> (ADR 0094), sliding, stepping, and
/// falling as 3D's does; its entity's position is its feet.
/// </summary>
[System.ComponentModel.Category("Physics/2D"), System.ComponentModel.Description("Walks a 2D character over the ground and up steps and slopes.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("footprints")]
public partial struct CharacterController2D
{
    /// <summary>Moves a character by a displacement over a time; where it ended up, and whether it's on the ground.</summary>
    public static CharacterMove2D Move(World world, Entity character, Vector2 displacement, float seconds) =>
        Api.MoveCharacter2D(world.Live(), character, displacement, seconds);

    /// <summary>Sets a character's speed up (a jump), off the ground from its next move.</summary>
    public static void Launch(World world, Entity character, float upwardSpeed) =>
        Api.LaunchCharacter2D(world.Live(), character, upwardSpeed);

    public CharacterController2D()
    {
        Radius = 0.4f;
        Height = 1;
        StepHeight = 0.3f;
        SlopeLimit = 0.785f; // 45 degrees
        Layers = 1;
        Mask = uint.MaxValue;
        GravityScale = 1;
        StepSmoothing = 0.1f;
    }
}

/// <summary>A 2D shape that strikes (ADR 0096), swept as 3D's <c>Hitbox</c> is.</summary>
[System.ComponentModel.Category("Physics/2D"), System.ComponentModel.Description("A 2D shape that finds what it overlaps, for attacks and triggers.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("swords")]
public partial struct Hitbox2D
{
    public Hitbox2D()
    {
        Shape = ShapeKind2D.Circle;
        Size = new Vector2(0.25f, 0);
        Mask = uint.MaxValue;
        Enabled = true;
    }
}

/// <summary>
/// 2D physics queries (ADR 0093), as 3D's (the Physics plugin's): on the
/// last tick's world, filtered by a <see cref="QueryFilter"/>.
/// </summary>
public static class Physics2D
{
    // The world's handle, or an error once it's disposed.
    internal static WorldHandle Live(this World world) =>
        world.Handle.IsNull ? throw new ObjectDisposedException(nameof(World)) : world.Handle;

    // Each collider's type and its ID, asked for when it's needed (a plugin
    // using this one may add its collider before these are registered).
    private static readonly List<(Type Type, Func<ComponentId> Id)> ColliderTypes =
    [
        (typeof(BoxCollider2D), Components.Of<BoxCollider2D>),
        (typeof(CircleCollider2D), Components.Of<CircleCollider2D>),
        (typeof(CapsuleCollider2D), Components.Of<CapsuleCollider2D>),
        (typeof(PolygonCollider2D), Components.Of<PolygonCollider2D>),
        (typeof(ChainCollider2D), Components.Of<ChainCollider2D>),
    ];

    /// <summary>
    /// The entity's 2D colliders' types (ADR 0159), in the order physics
    /// picks one: it uses the first. More than one is a mistake the editor
    /// warns about. Plugins' colliders (<see cref="AddCollider{T}"/>) come last.
    /// </summary>
    public static IReadOnlyList<Type> CollidersOf(World world, Entity entity)
    {
        List<Type> found = [];
        lock (ColliderTypes)
        {
            foreach ((Type type, Func<ComponentId> id) in ColliderTypes)
            {
                if (world.Has(entity, id()))
                {
                    found.Add(type);
                }
            }
        }
        return found;
    }

    /// <summary>
    /// Counts a plugin's collider component as a 2D collider, after the
    /// others, for <see cref="CollidersOf"/> (its native half registers it
    /// with the physics; Tilemaps' TilemapCollider2D, say).
    /// </summary>
    public static void AddCollider<T>() where T : unmanaged
    {
        lock (ColliderTypes)
        {
            if (!ColliderTypes.Any(entry => entry.Type == typeof(T)))
            {
                ColliderTypes.Add((typeof(T), Components.Of<T>));
            }
        }
    }

    /// <summary>Debug lines along every 2D collider's outline, this frame (while editing too).</summary>
    public static void DrawColliders(World world, Vector4 color) => Api.DrawColliders2D(world.Live(), color);

    /// <summary>The first hit along a ray (<paramref name="direction"/> normalized here), or one whose <c>Hit</c> is false.</summary>
    public static RayHit2D Raycast(World world, Vector2 from, Vector2 direction, float distance, QueryFilter? filter = null) =>
        Api.Raycast(world.Live(), from, Vector2.Normalize(direction), distance, filter ?? QueryFilter.Default);

    /// <summary>The first hit of a box, circle, or capsule swept along a ray; one touching at its start hits at 0.</summary>
    public static RayHit2D ShapeCast(World world, QueryShape2D shape, Vector2 from, float angle, Vector2 direction,
        float distance, QueryFilter? filter = null) =>
        Api.ShapeCast(world.Live(), shape, from, angle, Vector2.Normalize(direction), distance, filter ?? QueryFilter.Default);

    /// <summary>Every hit of a box, circle, or capsule swept along a ray, nearest first, each entity once, as many as fit; returns how many there are.</summary>
    public static int ShapeCastAll(World world, QueryShape2D shape, Vector2 from, float angle, Vector2 direction,
        float distance, Span<RayHit2D> into, QueryFilter? filter = null) =>
        (int)Api.ShapeCastAll(world.Live(), shape, from, angle, Vector2.Normalize(direction), distance,
            filter ?? QueryFilter.Default, into);

    /// <summary>What 2D hitboxes touched this frame (ADR 0096), by timestamp, as many as fit; returns how many there are.</summary>
    public static int HitboxHits(World world, Span<HitboxHit2D> into) => (int)Api.HitboxHits(world.Live(), into);

    /// <summary>The entities whose 2D colliders overlap a shape, each once, as many as fit; returns how many there are.</summary>
    public static int Overlap(World world, QueryShape2D shape, Vector2 at, float angle, Span<Entity> into,
        QueryFilter? filter = null) =>
        (int)Api.Overlap(world.Live(), shape, at, angle, filter ?? QueryFilter.Default, into);

    /// <summary>The contact events of every tick since the last frame, as many as fit; returns how many there are.</summary>
    public static int Contacts(World world, Span<ContactEvent2D> into) => (int)Api.Contacts(world.Live(), into);
}
