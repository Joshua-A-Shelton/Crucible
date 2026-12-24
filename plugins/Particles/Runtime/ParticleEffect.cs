using Crucible.Ecs;
using Crucible.Serialization;

namespace Crucible.Particles;

/// <summary>
/// Plays an effect (a <c>.crparticles</c>) where its entity is, following it
/// (ADR 0185). It starts when the entity is first seen, or when
/// <see cref="Effects.Play(World, Entity)"/> says so with
/// <c>PlayOnStart</c> off. Giving it another <c>Effect</c> while one plays
/// goes on with that one. If the entity or this goes, no more particles are
/// made, and the living ones finish. Declared in C++ (the plugin's
/// Native/Particles.h); this half adds saving and defaults.
/// </summary>
[System.ComponentModel.Category("Rendering"), System.ComponentModel.Description("Plays a particle effect: fire, smoke, sparks, or weather.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("sparkles")]
public partial struct ParticleEffect
{
    public ParticleEffect()
    {
        PlayOnStart = true;
    }
}
