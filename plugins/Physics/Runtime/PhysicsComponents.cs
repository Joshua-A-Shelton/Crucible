using Crucible.Ecs;
using Crucible.Serialization;

namespace Crucible.Physics;

// The Physics plugin's components (ADR 0075, 0156), declared in C++ (its
// Native/Physics3D.h); these halves add saving and the defaults a
// component starts with when it's added (all zeros would be a body on no
// layer, colliding with nothing). Were the engine's, under the same names.

/// <summary>An entity simulated by physics; it needs a <see cref="Collider"/> too.</summary>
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

/// <summary>The shape physics sees, in the entity's space.</summary>
[System.ComponentModel.Category("Physics"), System.ComponentModel.Description("A shape for physics and queries: a box, sphere, capsule, or a model's mesh.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("shapes")]
public partial struct Collider
{
    /// <summary>
    /// Collision data built now from triangles the game made (facing as
    /// Crucible's meshes do), for a Mesh collider on a static body: set the collider's
    /// <c>Mesh</c> to the ID, <c>MeshIndex</c> 0. Throws if it can't be made.
    /// </summary>
    public static Assets.AssetId CreateMesh(ReadOnlySpan<System.Numerics.Vector3> positions, ReadOnlySpan<uint> indices) =>
        Made(Api.CreateCollisionMesh(positions, indices));

    /// <summary>A convex hull of the points (at most <paramref name="maxVertices"/>, 4 to 128) for a Convex collider.</summary>
    public static Assets.AssetId CreateHull(ReadOnlySpan<System.Numerics.Vector3> points, int maxVertices = 32) =>
        Made(Api.CreateCollisionHull(points, (uint)Math.Clamp(maxVertices, 4, 128)));

    /// <summary>Frees collision data made with <see cref="CreateMesh"/> or <see cref="CreateHull"/>.</summary>
    public static void DestroyShape(Assets.AssetId shape) => Api.DestroyCollisionShape(shape);

    private static Assets.AssetId Made(Assets.AssetId id) =>
        id.IsNone ? throw new ArgumentException("No collision data could be made from that geometry.") : id;

    /// <summary>Debug lines along every collider's outline, this frame (while editing too).</summary>
    public static void DrawColliders(Ecs.World world, System.Numerics.Vector4 color) =>
        Api.DrawColliders(world.Live(), color);

    public Collider()
    {
        Shape = ShapeKind.Box;
        Size = System.Numerics.Vector3.One;
        Friction = 0.5f;
    }
}

/// <summary>Joins its entity's body to another's.</summary>
[System.ComponentModel.Category("Physics"), System.ComponentModel.Description("Connects two bodies: a hinge, a ball joint, a slider, a weld.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("link-2")]
public partial struct Joint;

/// <summary>
/// A capsule the game moves with <c>Api.MoveCharacter</c> (ADR 0091), sliding along what
/// it hits, stepping over what's lower than its step height, and falling; its
/// entity's position is its feet.
/// </summary>
[System.ComponentModel.Category("Physics"), System.ComponentModel.Description("Walks a character over the ground and up steps and slopes.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("footprints")]
public partial struct CharacterController
{
    /// <summary>Sets a character's speed up (a jump), off the ground from its next move.</summary>
    public static void Launch(Ecs.World world, Ecs.Entity character, float upwardSpeed) =>
        Api.LaunchCharacter(world.Live(), character, upwardSpeed);

    public CharacterController()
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
