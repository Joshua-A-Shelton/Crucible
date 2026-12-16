using System.Numerics;
using Crucible.Ecs;

namespace Crucible.Physics;

/// <summary>
/// Physics queries (ADR 0090), on the world the game plays in: they see
/// where bodies were at the last tick, so a body moved this frame is seen
/// there after the next Physics.Sync; while editing there's nothing to hit.
/// </summary>
public static class Physics
{
    // The world's handle, or an error once it's disposed.
    internal static WorldHandle Live(this World world) =>
        world.Handle.IsNull ? throw new ObjectDisposedException(nameof(World)) : world.Handle;

    /// <summary>
    /// The entity's colliders' types (ADR 0157), in the order physics picks
    /// one: it uses the first. More than one is a mistake the editor warns about.
    /// </summary>
    public static IReadOnlyList<Type> CollidersOf(World world, Entity entity)
    {
        List<Type> found = [];
        foreach ((Type type, ComponentId id) in ColliderTypes)
        {
            if (world.Has(entity, id))
            {
                found.Add(type);
            }
        }
        return found;
    }

    private static readonly (Type Type, ComponentId Id)[] ColliderTypes =
    [
        (typeof(BoxCollider), Components.Of<BoxCollider>()),
        (typeof(SphereCollider), Components.Of<SphereCollider>()),
        (typeof(CapsuleCollider), Components.Of<CapsuleCollider>()),
        (typeof(ConvexCollider), Components.Of<ConvexCollider>()),
        (typeof(MeshCollider), Components.Of<MeshCollider>()),
    ];

    /// <summary>Frees collision data made with <see cref="MeshCollider.CreateMesh"/> or <see cref="ConvexCollider.CreateHull"/>.</summary>
    public static void DestroyShape(Assets.AssetId shape) => Api.DestroyCollisionShape(shape);

    /// <summary>Debug lines along every collider's outline, this frame (while editing too).</summary>
    public static void DrawColliders(World world, Vector4 color) => Api.DrawColliders(world.Live(), color);

    internal static Assets.AssetId Made(Assets.AssetId id) =>
        id.IsNone ? throw new ArgumentException("No collision data could be made from that geometry.") : id;

    /// <summary>
    /// Pushes a dynamic body: an impulse in newton-seconds at a point in world
    /// space, waking it. Any other body isn't pushed. A character controller
    /// pushes what it walks into this way (ADR 0156).
    /// </summary>
    public static void ApplyImpulse(World world, Entity entity, Vector3 impulse, Vector3 at) =>
        Api.ApplyImpulse(world.Live(), entity, impulse, at);

    /// <summary>The first hit along a ray (<paramref name="direction"/> normalized here), or one whose <c>Hit</c> is false.</summary>
    public static RayHit Raycast(World world, Vector3 from, Vector3 direction, float distance, QueryFilter? filter = null) =>
        Api.Raycast(world.Live(), from, Vector3.Normalize(direction), distance, filter ?? QueryFilter.Default);

    /// <summary>The first hit of a box, sphere, or capsule swept along a ray; one touching something at the start hits at distance 0.</summary>
    public static RayHit ShapeCast(World world, QueryShape shape, Vector3 from, Quaternion rotation, Vector3 direction,
        float distance, QueryFilter? filter = null) =>
        Api.ShapeCast(world.Live(), shape, from, rotation, Vector3.Normalize(direction), distance, filter ?? QueryFilter.Default);

    /// <summary>
    /// Every hit of a box, sphere, or capsule swept along a ray, nearest first, each entity
    /// once, as many as fit in <paramref name="into"/>; returns how many there are.
    /// </summary>
    public static int ShapeCastAll(World world, QueryShape shape, Vector3 from, Quaternion rotation, Vector3 direction,
        float distance, Span<RayHit> into, QueryFilter? filter = null) =>
        (int)Api.ShapeCastAll(world.Live(), shape, from, rotation, Vector3.Normalize(direction), distance,
            filter ?? QueryFilter.Default, into);

    /// <summary>
    /// What hitboxes touched this frame (ADR 0096), by timestamp, as many as fit in
    /// <paramref name="into"/>; returns how many there are.
    /// </summary>
    public static int HitboxHits(World world, Span<HitboxHit> into) => (int)Api.HitboxHits(world.Live(), into);

    /// <summary>
    /// The contacts that began or ended during this frame's ticks, as many as fit in
    /// <paramref name="into"/>; returns how many there are. Triggers' are marked <c>Trigger</c>.
    /// </summary>
    public static int Contacts(World world, Span<ContactEvent> into) => (int)Api.Contacts(world.Live(), into);

    /// <summary>
    /// The entities whose joints broke during this frame's ticks (ADR 0169), their
    /// <c>Broken</c> now set, as many as fit; returns how many there are.
    /// </summary>
    public static int BrokenJoints(World world, Span<Entity> into) => (int)Api.BrokenJoints(world.Live(), into);

    /// <summary>The entities whose colliders overlap a shape, each once, as many as fit in <paramref name="into"/>; returns how many there are.</summary>
    public static int Overlap(World world, QueryShape shape, Vector3 at, Quaternion rotation, Span<Entity> into,
        QueryFilter? filter = null) =>
        (int)Api.Overlap(world.Live(), shape, at, rotation, filter ?? QueryFilter.Default, into);
}
