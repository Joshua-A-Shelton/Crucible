using System.Numerics;
using Crucible.Animation;
using Crucible.Ecs;
using Crucible.Serialization;

namespace Crucible.Particles;

/// <summary>
/// Leaves a trail among the sprites where its entity has been (ADR 0189):
/// <see cref="Ribbon"/>'s 2D counterpart. Its width is in pixels of its
/// texture, and it sorts by its layer and order, behind its own entity's
/// sprite where they tie. <see cref="Ribbons.Clear"/> removes its trail too.
/// Declared in C++ (the plugin's Native/Particles.h); this half adds saving
/// and defaults.
/// </summary>
[System.ComponentModel.Category("2D"), System.ComponentModel.Description("Leaves a trail among the sprites where its entity has been: sword swings, arrows, dashes.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("line-squiggle")]
public partial struct Ribbon2D
{
    public Ribbon2D()
    {
        Duration = 0.3f;
        Width = 4;
        Color = Vector4.One;
        Tint = Vector4.One;
        Emitting = true;
        UseSpriteLayer = true;
        WidthOverLife = OpacityOverLife = new SmallCurve(new(0, 1), new(1, 0));
        MaterialDataOverLife = new SmallCurve(new(0, 0), new(1, 1));
    }
}
