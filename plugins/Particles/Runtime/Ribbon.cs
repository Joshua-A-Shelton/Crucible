using System.Numerics;
using Crucible.Animation;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Serialization;

namespace Crucible.Particles;

/// <summary>
/// Leaves a trail where its entity has been (ADR 0185): behind a sword's tip
/// while it swings, a missile, a dash. Each part of it lasts <c>Duration</c>
/// seconds of the game's time. If the entity or this goes, what's there
/// finishes fading. Move the entity somewhere else at once with
/// <see cref="Ribbons.Clear"/>. Declared in C++ (the plugin's
/// Native/Particles.h); this half adds saving and defaults.
/// </summary>
[System.ComponentModel.Category("Rendering"), System.ComponentModel.Description("Leaves a trail where its entity has been: sword swings, missiles, dashes.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("line-squiggle")]
public partial struct Ribbon
{
    private static readonly AssetId _plainMaterial = AssetId.Parse("9a871c1e-0185-4000-8000-000000000002"); // ParticleUnlit

    public Ribbon()
    {
        Material = _plainMaterial;
        Duration = 0.3f;
        Width = 0.2f;
        Color = Vector4.One;
        Tint = Vector4.One;
        Emitting = true;
        WidthOverLife = OpacityOverLife = new SmallCurve(new(0, 1), new(1, 0));
    }
}

/// <summary>What code does with ribbons (ADR 0185). For systems, not their jobs.</summary>
public static class Ribbons
{
    /// <summary>
    /// Removes an entity's trail at once, and begins it again from where the
    /// entity is: for a teleport, which would otherwise draw a streak across
    /// the way it jumped. Without a <see cref="Ribbon"/> or <see cref="Ribbon2D"/>, nothing.
    /// </summary>
    public static void Clear(World world, Entity entity) =>
        Api.ClearRibbon(world.Handle.IsNull ? throw new ObjectDisposedException(nameof(World)) : world.Handle, entity);
}
