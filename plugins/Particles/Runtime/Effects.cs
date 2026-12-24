using System.Numerics;
using Crucible.Assets;
using Crucible.Ecs;

namespace Crucible.Particles;

/// <summary>
/// Plays particle effects from code (ADR 0185): anywhere, for what happens
/// once, or on an entity with a <see cref="ParticleEffect"/>. They run on the
/// game's time. For systems, not their jobs.
/// </summary>
public static class Effects
{
    /// <summary>
    /// Plays an effect (a <c>.crparticles</c>) without an entity for it. One
    /// that loops goes on until it's stopped: keep what this returns. An
    /// effect not used before appears once it has loaded.
    /// </summary>
    /// <param name="effect">The effect; none plays nothing.</param>
    /// <param name="position">Where, in the world.</param>
    /// <param name="rotation">Which way is up for it (its Y); none for the world's.</param>
    /// <param name="seed">The same number plays it the same way; 0, another way each time.</param>
    public static PlayingEffect Play(AssetId effect, Vector3 position, Quaternion? rotation = null, uint seed = 0) =>
        Api.PlayEffect(effect, position, rotation ?? Quaternion.Identity, seed);

    /// <summary>Plays an entity's <see cref="ParticleEffect"/> from its start; if it's playing, what's alive finishes too.</summary>
    public static void Play(World world, Entity entity) => Api.PlayEntityEffect(Live(world), entity);

    /// <summary>Stops an entity's <see cref="ParticleEffect"/>: no more particles, and with <paramref name="clear"/> the living are gone at once.</summary>
    public static void Stop(World world, Entity entity, bool clear = false) => Api.StopEntityEffect(Live(world), entity, clear);

    /// <summary>Whether an entity's <see cref="ParticleEffect"/> is playing, or has particles still alive.</summary>
    public static bool IsPlaying(World world, Entity entity) => Api.IsEntityEffectPlaying(Live(world), entity);

    private static WorldHandle Live(World world) =>
        world.Handle.IsNull ? throw new ObjectDisposedException(nameof(World)) : world.Handle;
}

/// <summary>
/// An effect played by <see cref="Effects.Play(AssetId, Vector3, Quaternion?, uint)"/>.
/// Once it has finished, everything here does nothing.
/// </summary>
public partial struct PlayingEffect
{
    /// <summary>Whether it's making particles, or has any still alive.</summary>
    public readonly bool IsPlaying => Api.IsEffectPlaying(this);

    /// <summary>Moves it: the particles it makes from now on, and all of a Local emitter's.</summary>
    public readonly void Move(Vector3 position, Quaternion? rotation = null) =>
        Api.MoveEffect(this, position, rotation ?? Quaternion.Identity);

    /// <summary>Stops it: no more particles, and with <paramref name="clear"/> the living are gone at once.</summary>
    public readonly void Stop(bool clear = false) => Api.StopEffect(this, clear);
}
