using System.Numerics;
using Crucible.Ecs;

namespace Crucible.Scenes;

/// <summary>
/// Moves entities somewhere else at once (ADR 0187), rather than along the
/// way there. Writing an entity's transform says it went from one place to
/// the other: a ribbon draws the way, a trampler presses the grass along it,
/// an effect spreads its particles over it. After a teleport they start again
/// where it lands, and so does whatever follows an entity attached under it.
/// Places are in the world, whatever the entity's parent; its scale and depth
/// stay as they are. For systems, not their jobs.
/// </summary>
public static class Transforms
{
    /// <summary>Puts an entity with a <see cref="LocalTransform"/> somewhere in the world, turned as it is.</summary>
    /// <exception cref="InvalidOperationException">It's dead, or has none.</exception>
    public static void Teleport(World world, Entity entity, Vector3 position) =>
        Check<LocalTransform>(Api.TeleportLocal(HandleOf(world), entity, position, default, false), entity);

    /// <summary>Puts an entity with a <see cref="LocalTransform"/> somewhere in the world, facing another way.</summary>
    /// <exception cref="InvalidOperationException">It's dead, or has none.</exception>
    public static void Teleport(World world, Entity entity, Vector3 position, Quaternion rotation) =>
        Check<LocalTransform>(Api.TeleportLocal(HandleOf(world), entity, position, rotation, true), entity);

    /// <summary>Puts an entity with a <see cref="Transform2D"/> somewhere in the world, turned as it is.</summary>
    /// <exception cref="InvalidOperationException">It's dead, or has none.</exception>
    public static void Teleport(World world, Entity entity, Vector2 position) =>
        Check<Transform2D>(Api.Teleport2D(HandleOf(world), entity, position, 0, false), entity);

    /// <summary>Puts an entity with a <see cref="Transform2D"/> somewhere in the world, at another angle, in radians.</summary>
    /// <exception cref="InvalidOperationException">It's dead, or has none.</exception>
    public static void Teleport(World world, Entity entity, Vector2 position, float angle) =>
        Check<Transform2D>(Api.Teleport2D(HandleOf(world), entity, position, angle, true), entity);

    private static WorldHandle HandleOf(World world) =>
        world.Handle.IsNull ? throw new ObjectDisposedException(nameof(World)) : world.Handle;

    private static void Check<T>(bool found, Entity entity)
    {
        if (!found)
        {
            throw new InvalidOperationException($"{entity} is dead or has no {typeof(T).Name}");
        }
    }
}
