using Crucible.Ecs;
using Crucible.Serialization;

namespace Crucible.Particles;

/// <summary>
/// Plays a 2D effect (a <c>.crparticles2d</c>) where its entity is, following
/// it (ADR 0185): <see cref="ParticleEffect"/>'s counterpart among the
/// sprites. All of it sorts as one, by its layer, its order, and in a layer
/// that y-sorts its entity's height. Declared in C++ (the plugin's
/// Native/Particles.h); this half adds saving and defaults.
/// </summary>
[System.ComponentModel.Category("2D"), System.ComponentModel.Description("Plays a 2D particle effect: fire, smoke, sparks, or weather.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("sparkles")]
public partial struct ParticleEffect2D
{
    public ParticleEffect2D()
    {
        PlayOnStart = true;
        UseSpriteLayer = true;
    }
}
