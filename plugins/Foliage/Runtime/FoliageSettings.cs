using Crucible.Assets;
using Crucible.Loop;
using Crucible.Serialization;

namespace Crucible.Foliage;

/// <summary>Foliage's section of Project Settings (ADR 0183, 0186): how far and how much is trampled.</summary>
[ProjectSettings("Foliage")]
public partial struct FoliageSettings
{
    [Header("Trampling")]
    [Range(8, 128), Tooltip("How far from the camera plants are pressed, in meters")]
    public float TrampleDistance = 32;

    [Range(1, 1024), Tooltip("The most trampled squares of 4 x 4 m drawn at once, nearest first; each is 2 KB sent to the graphics card every frame")]
    public int TramplePatches = 64;

    public FoliageSettings()
    {
    }

    /// <summary>Hands the project's values to the plugin's C++.</summary>
    internal static void Apply()
    {
        FoliageSettings settings = ProjectSettings.Get<FoliageSettings>();
        Api.SetTrampling(settings.TrampleDistance, (uint)Math.Max(settings.TramplePatches, 1));
    }
}

/// <summary>Hands the settings over as the game starts; they don't change while it runs.</summary>
[System(Phases.BeginFrame)]
internal sealed class FoliageSettingsSystem : GameSystem
{
    public override void Start(FrameContext context)
    {
        FoliageSettings.Apply();
        Enabled = false;
    }

    public override void Run(FrameContext context)
    {
    }
}
