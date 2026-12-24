using System.Globalization;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Serialization;

namespace EffectsBench;

// The particle benchmark (ADR 0185): campfires, their smoke, rain, and bursts
// of sparks. For each number of particles in turn, EffectParticles plays the
// Particles plugin's effects until about that many are alive, or, to compare,
// EntityParticles makes each an entity; Viewpoint shows them from afar and
// then from close up, by the frame's number; and BenchReport times the
// frames, then writes the report and quits.
// Without a `report` argument (Play in the editor) there's one number of
// them, everything moves by the clock, and it goes on and on.

/// <summary>What each kind of particle is as an entity, named by the scene.</summary>
[Component, Serialized]
public partial struct EffectModels
{
    [AssetKind(".crmesh")] public AssetId Fire;
    [AssetKind(".crmesh")] public AssetId Smoke;
    [AssetKind(".crmesh")] public AssetId Rain;
    [AssetKind(".crmesh")] public AssetId Spark;
}

/// <summary>The effects the plugin plays, named by the scene.</summary>
[Component, Serialized]
public partial struct EffectAssets
{
    [AssetKind(".crpar")] public AssetId Campfire;
    [AssetKind(".crpar")] public AssetId Rain;
    [AssetKind(".crpar")] public AssetId Sparks;
}

/// <summary>The benchmark's sizes, from <c>--game-arg</c>.</summary>
internal static class BenchSettings
{
    /// <summary>Living particles in each run, rising (<c>particles=0/1000/4000/10000</c>).</summary>
    public static int[] Particles { get; private set; } = [];

    /// <summary>Frames measured in each run: half from afar, half close up.</summary>
    public static int Frames { get; private set; }

    /// <summary>Seconds before a run's frames, for as many effects' particles to have died as are born; entities need none.</summary>
    public static int Settle { get; private set; }

    /// <summary>Frames after that, unmeasured too.</summary>
    public static int Warmup { get; private set; }

    /// <summary>Each particle an entity (<c>as=entities</c>), without the Particles plugin: the baseline.</summary>
    public static bool AsEntities { get; private set; }

    /// <summary>Where the report goes; null when only looking.</summary>
    public static string? Report { get; private set; }

    /// <summary>A folder for pictures of each run; reading them back slows the frames, so don't measure too.</summary>
    public static string? Capture { get; private set; }

    public static void Read(IReadOnlyDictionary<string, string> arguments)
    {
        int Int(string key, int fallback) =>
            arguments.TryGetValue(key, out string? text) && int.TryParse(text, CultureInfo.InvariantCulture, out int value)
                ? Math.Max(1, value)
                : fallback;
        Report = arguments.GetValueOrDefault("report");
        Capture = arguments.GetValueOrDefault("capture");
        AsEntities = arguments.GetValueOrDefault("as") == "entities";
        Settle = AsEntities ? 0 : Int("settle", 7); // smoke lives up to 6
        Particles = [.. arguments.GetValueOrDefault("particles", Report is null ? "2000" : "0/1000/4000/10000")
            .Split('/').Select(text => int.Parse(text, CultureInfo.InvariantCulture)).Order()];
        Frames = Math.Max(8, Int("frames", 480));
        Warmup = Int("warmup", 60);
    }
}

/// <summary>Where the benchmark is: shared by its systems, moved on by <see cref="BenchReport"/>.</summary>
internal static class BenchRun
{
    /// <summary>The run, into <see cref="BenchSettings.Particles"/>.</summary>
    public static int Index;

    /// <summary>The frame within the run, below zero while warming up.</summary>
    public static int Frame;

    /// <summary>The run whose particles are placed; -1 for none yet.</summary>
    public static int Placed;

    /// <summary>The effects' own time: the clock's, or a sixtieth a frame when measuring entities.</summary>
    public static double Seconds;

    public static void Reset()
    {
        Index = 0;
        Placed = -1;
        Frame = -BenchSettings.Warmup;
        Seconds = 0;
    }
}
