using Crucible.Ecs;
using Crucible.Serialization;

namespace Crucible.Foliage;

/// <summary>
/// Pushes the plants a <see cref="GroundCover"/> grows outward and down as
/// its entity moves through them (ADR 0183): those within <c>Radius</c>
/// meters of it, which stand again over <c>Recovery</c> seconds once it has
/// gone. Put it at the feet of whatever walks. How far a plant gives way is
/// its material's <c>trample</c>. Declared in C++ (the plugin's
/// Native/Foliage.h); this half adds saving and defaults.
/// </summary>
[System.ComponentModel.Category("Rendering"), System.ComponentModel.Description("Pushes grass and small plants aside as it moves through them.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("footprints")]
public partial struct Trampler
{
    public Trampler()
    {
        Radius = 0.5f;
        Recovery = 1.5f;
    }
}
