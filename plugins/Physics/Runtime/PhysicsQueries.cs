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

    /// <summary>The entities whose colliders overlap a shape, each once, as many as fit in <paramref name="into"/>; returns how many there are.</summary>
    public static int Overlap(World world, QueryShape shape, Vector3 at, Quaternion rotation, Span<Entity> into,
        QueryFilter? filter = null) =>
        (int)Api.Overlap(world.Live(), shape, at, rotation, filter ?? QueryFilter.Default, into);
}
