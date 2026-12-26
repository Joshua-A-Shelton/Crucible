using System.Numerics;
using Crucible.Assets;
using Crucible.Ecs;

namespace Crucible.Particles;

/// <summary>
/// Plays particle effects from code (ADR 0185): anywhere, for what happens
/// once, or on an entity with a <see cref="ParticleEffect"/> or
/// <see cref="ParticleEffect2D"/>. They run on the game's time. For systems, not their jobs.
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

    /// <summary>
    /// Plays a 2D effect (a <c>.crparticles2d</c>) without an entity for it,
    /// as <see cref="Play(AssetId, Vector3, Quaternion?, uint)"/> does a 3D
    /// one. It's in front of a sprite with the same layer, order, and height.
    /// </summary>
    /// <param name="effect">The effect; none plays nothing.</param>
    /// <param name="position">Where, on the 2D plane.</param>
    /// <param name="sortingLayer">Which of the project's sorting layers it's in.</param>
    /// <param name="orderInLayer">Within the layer, higher is drawn on top.</param>
    /// <param name="rotation">Its angle, in radians, as a <see cref="Scenes.Transform2D"/>'s.</param>
    /// <param name="seed">The same number plays it the same way; 0, another way each time.</param>
    public static PlayingEffect Play2D(AssetId effect, Vector2 position, uint sortingLayer = 0, int orderInLayer = 0, float rotation = 0, uint seed = 0) =>
        Api.PlayEffect2D(effect, position, sortingLayer, orderInLayer, rotation, seed);

    /// <summary>Plays an entity's <see cref="ParticleEffect"/> or <see cref="ParticleEffect2D"/> from its start; if it's playing, what's alive finishes too.</summary>
    public static void Play(World world, Entity entity) => Api.PlayEntityEffect(Live(world), entity);

    /// <summary>Stops an entity's <see cref="ParticleEffect"/> or <see cref="ParticleEffect2D"/>: no more particles, and with <paramref name="clear"/> the living are gone at once.</summary>
    public static void Stop(World world, Entity entity, bool clear = false) => Api.StopEntityEffect(Live(world), entity, clear);

    /// <summary>Whether an entity's <see cref="ParticleEffect"/> or <see cref="ParticleEffect2D"/> is playing, or has particles still alive.</summary>
    public static bool IsPlaying(World world, Entity entity) => Api.IsEntityEffectPlaying(Live(world), entity);

    private static WorldHandle Live(World world) =>
        world.Handle.IsNull ? throw new ObjectDisposedException(nameof(World)) : world.Handle;
}

/// <summary>
/// An effect played by <see cref="Effects.Play(AssetId, Vector3, Quaternion?, uint)"/>
/// or <see cref="Effects.Play2D"/>.
/// Once it has finished, everything here does nothing.
/// </summary>
public partial struct PlayingEffect
{
    /// <summary>Whether it's making particles, or has any still alive.</summary>
    public readonly bool IsPlaying => Api.IsEffectPlaying(this);

    /// <summary>
    /// Moves it: the particles it makes from now on, and all of a Local
    /// emitter's. Without a rotation it keeps the one it has.
    /// </summary>
    public readonly void Move(Vector3 position, Quaternion? rotation = null) =>
        Api.MoveEffect(this, position, rotation ?? Quaternion.Identity, rotation is not null);

    /// <summary>Moves a 2D effect, keeping its angle.</summary>
    public readonly void Move(Vector2 position) => Move(new Vector3(position, 0));

    /// <summary>Moves a 2D effect and turns it to an angle, in radians.</summary>
    public readonly void Move(Vector2 position, float rotation) =>
        Move(new Vector3(position, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, rotation));

    /// <summary>Stops it: no more particles, and with <paramref name="clear"/> the living are gone at once.</summary>
    public readonly void Stop(bool clear = false) => Api.StopEffect(this, clear);
}
