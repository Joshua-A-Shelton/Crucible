using System.Numerics;
using Crucible.Serialization;

namespace Crucible.Render;

// The light components (ADR 0053), declared in C++ (crucible/Lights.h);
// these halves add saving, and the values a component starts with when it's
// added (ADR 0077's by-hand run: all zeros is a light that lights nothing).

/// <summary>A light from far away, shining along its entity's +Z: the sun.</summary>
[System.ComponentModel.Category("Lights"), System.ComponentModel.Description("Light from far away along the entity's direction, as the sun's.")]
[Serialized]
[Crucible.Scenes.ComponentIcon("sun")]
public partial struct DirectionalLight
{
    public DirectionalLight()
    {
        Color = new Vector3(1, 0.95f, 0.88f);
        Intensity = 1;
        CastsShadows = true;
        ShadowDistance = 50;
    }
}

/// <summary>A light at its entity's position, fading to nothing at its range.</summary>
[System.ComponentModel.Category("Lights"), System.ComponentModel.Description("Light from a point, fading out at its range.")]
[Serialized]
[Crucible.Scenes.ComponentIcon("lightbulb")]
public partial struct PointLight
{
    public PointLight()
    {
        Color = Vector3.One;
        Intensity = 5;
        Range = 5;
    }
}

/// <summary>A cone of light along its entity's +Z, fading to nothing at its range.</summary>
[System.ComponentModel.Category("Lights"), System.ComponentModel.Description("A cone of light, fading out at its range.")]
[Serialized]
[Crucible.Scenes.ComponentIcon("flashlight")]
public partial struct SpotLight
{
    public SpotLight()
    {
        Color = Vector3.One;
        Intensity = 10;
        Range = 10;
        InnerConeAngle = 0.4f;
        OuterConeAngle = 0.6f;
    }
}

/// <summary>Light that isn't from a light: sky above, ground below. One per world.</summary>
[System.ComponentModel.Category("Lights"), System.ComponentModel.Description("Light from everywhere: the sky's color above, the ground's below.")]
[Serialized]
[Crucible.Scenes.ComponentIcon("sun-dim")]
public partial struct AmbientLight
{
    public AmbientLight()
    {
        SkyColor = new Vector3(0.35f, 0.4f, 0.55f);
        GroundColor = new Vector3(0.22f, 0.2f, 0.16f);
        Intensity = 0.75f;
    }
}

/// <summary>The sky drawn behind everything (ADR 0055): a gradient and the sun's disk. One per world.</summary>
[System.ComponentModel.Category("Rendering"), System.ComponentModel.Description("The sky drawn behind everything, and the sun's disk.")]
[Serialized]
[Crucible.Scenes.ComponentIcon("cloud-sun")]
public partial struct Sky
{
    public Sky()
    {
        ZenithColor = new Vector3(0.18f, 0.32f, 0.7f);
        HorizonColor = new Vector3(0.95f, 0.75f, 0.55f);
        GroundColor = new Vector3(0.3f, 0.26f, 0.22f);
        Intensity = 1;
        SunSize = 0.04f;
        SunIntensity = 6;
    }
}

/// <summary>The wind that materials moving their vertices sway by (ADR 0183). One per world; calm without one.</summary>
[System.ComponentModel.Category("Rendering"), System.ComponentModel.Description("The wind that grass, leaves, and flags sway in.")]
[Serialized]
[Crucible.Scenes.ComponentIcon("wind")]
public partial struct Wind
{
    public Wind()
    {
        Direction = Vector3.UnitX;
        Speed = 3;
        Gusts = 0.5f;
        GustLength = 12;
    }
}
