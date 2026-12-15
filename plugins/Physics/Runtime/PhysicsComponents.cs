using Crucible.Ecs;
using Crucible.Serialization;

namespace Crucible.Physics;

// The Physics plugin's components (ADR 0075, 0156), declared in C++ (its
// Native/Physics3D.h); these halves add saving and the defaults a
// component starts with when it's added (all zeros would be a body on no
// layer, colliding with nothing). Were the engine's, under the same names.

/// <summary>An entity simulated by physics; it needs a collider too (<see cref="BoxCollider"/> and the rest).</summary>
[System.ComponentModel.Category("Physics"), System.ComponentModel.Description("Moves the entity by physics: dynamic, kinematic, or static.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("weight")]
public partial struct RigidBody
{
    /// <summary>
    /// A body's pose as of the last tick, in world space: its transform is
    /// interpolated between ticks, up to a tick behind. <c>Found</c> is false
    /// without a body.
    /// </summary>
    public static BodyPose Pose(Ecs.World world, Ecs.Entity entity) => Api.BodyPose(world.Live(), entity);

    public RigidBody()
    {
        Kind = BodyKind.Dynamic;
        Mass = 1;
        GravityScale = 1;
        Layers = 1;
        Mask = uint.MaxValue;
    }
}

// The colliders (ADR 0157): one per entity, of one kind.

/// <summary>A box physics sees, in the entity's space.</summary>
[System.ComponentModel.Category("Physics"), System.ComponentModel.Description("A box for physics and queries.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("box")]
public partial struct BoxCollider
{
    public BoxCollider()
    {
        Size = System.Numerics.Vector3.One;
        Friction = 0.5f;
    }
}

/// <summary>A sphere physics sees, in the entity's space.</summary>
[System.ComponentModel.Category("Physics"), System.ComponentModel.Description("A sphere for physics and queries.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("circle")]
public partial struct SphereCollider
{
    public SphereCollider()
    {
        Radius = 0.5f;
        Friction = 0.5f;
    }
}

/// <summary>An upright capsule physics sees, in the entity's space; its height includes its rounded ends.</summary>
[System.ComponentModel.Category("Physics"), System.ComponentModel.Description("A capsule for physics and queries: characters, limbs.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("pill")]
public partial struct CapsuleCollider
{
    public CapsuleCollider()
    {
        Radius = 0.5f;
        Height = 2;
        Friction = 0.5f;
    }
}

/// <summary>The convex hull of a model's mesh, for any body.</summary>
[System.ComponentModel.Category("Physics"), System.ComponentModel.Description("A model's mesh, wrapped as a convex hull: for any body.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("gem")]
public partial struct ConvexCollider
{
    /// <summary>A convex hull of the points (at most <paramref name="maxVertices"/>, 4 to 128): set the collider's <c>Mesh</c> to the ID, <c>MeshIndex</c> 0. Throws if it can't be made.</summary>
    public static Assets.AssetId CreateHull(ReadOnlySpan<System.Numerics.Vector3> points, int maxVertices = 32) =>
        Physics.Made(Api.CreateCollisionHull(points, (uint)Math.Clamp(maxVertices, 4, 128)));

    public ConvexCollider() => Friction = 0.5f;
}

/// <summary>A model's triangles, for static bodies only.</summary>
[System.ComponentModel.Category("Physics"), System.ComponentModel.Description("A model's triangles as they are: for static bodies only.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("mountain")]
public partial struct MeshCollider
{
    /// <summary>
    /// Collision data built now from triangles the game made (facing as
    /// Crucible's meshes do): set the collider's <c>Mesh</c> to the ID,
    /// <c>MeshIndex</c> 0. Throws if it can't be made.
    /// </summary>
    public static Assets.AssetId CreateMesh(ReadOnlySpan<System.Numerics.Vector3> positions, ReadOnlySpan<uint> indices) =>
        Physics.Made(Api.CreateCollisionMesh(positions, indices));

    public MeshCollider() => Friction = 0.5f;
}

/// <summary>Joins its entity's body to another's.</summary>
[System.ComponentModel.Category("Physics"), System.ComponentModel.Description("Connects two bodies: a hinge, a ball joint, a slider, a weld.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("link-2")]
public partial struct Joint
{
    // A spring, once given a stiffness, settles without bouncing (ADR 0169).
    public Joint() => SpringDamping = 1;
}

/// <summary>
/// A shape that strikes (ADR 0096), swept each frame while active, from where it was
/// to where it is; read what it touched with <see cref="Physics.HitboxHits"/>.
/// </summary>
[System.ComponentModel.Category("Physics"), System.ComponentModel.Description("A shape that finds what it overlaps, for attacks and triggers.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("swords")]
public partial struct Hitbox
{
    public Hitbox()
    {
        Shape = ShapeKind.Sphere;
        Size = new System.Numerics.Vector3(0.15f, 0, 0);
        Mask = uint.MaxValue;
        Enabled = true;
    }
}
