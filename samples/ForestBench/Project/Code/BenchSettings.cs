using System.Globalization;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Serialization;

namespace ForestBench;

// The forest benchmark (ADR 0183). Forest.crscene holds the ground, trees,
// rocks, and bushes. For each density in turn, Meadow has the Foliage plugin
// grow more grass (or, with grass=entities, plants every tuft as an entity,
// as the plugin was measured against); Flight moves the camera by the frame's number; and
// BenchReport times the frames, then writes the report and quits. Without a
// `report` argument (Play in the editor), there's grass at one density, and
// the camera strolls along its path, by the clock, over and over.

/// <summary>The models the meadow is planted with, named by its scene.</summary>
[Component, Serialized]
public partial struct ForestModels
{
    [AssetKind(".crmesh")] public AssetId GrassShort;
    [AssetKind(".crmesh")] public AssetId GrassTall;
    [AssetKind(".crmesh")] public AssetId GrassDry;
    [AssetKind(".crmesh")] public AssetId Flower;
    [AssetKind(".crmesh")] public AssetId Wanderer; // what walks through them

    // What the ground grows at 1, 2, 4, and 8 tufts per square meter.
    [AssetKind(".crfol")] public AssetId Meadow1;
    [AssetKind(".crfol")] public AssetId Meadow2;
    [AssetKind(".crfol")] public AssetId Meadow4;
    [AssetKind(".crfol")] public AssetId Meadow8;
}

/// <summary>The benchmark's sizes, from <c>--game-arg</c>.</summary>
internal static class BenchSettings
{
    /// <summary>Tufts per square meter, each run's, rising (<c>densities=0/1/2/4/8</c>).</summary>
    public static float[] Densities { get; private set; } = [];

    /// <summary>Every tuft an entity (<c>grass=entities</c>), rather than the Foliage plugin's.</summary>
    public static bool Entities { get; private set; }

    /// <summary>Figures walking through the grass, trampling it; none with <c>wanderers=0</c>.</summary>
    public static bool Wanderers { get; private set; }

    /// <summary>Frames measured in each run: 5/9 walking, 1/9 still, 3/9 rising.</summary>
    public static int Frames { get; private set; }

    /// <summary>Frames before those, unmeasured, after planting.</summary>
    public static int Warmup { get; private set; }
    public static uint Seed { get; private set; }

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
        Entities = arguments.GetValueOrDefault("grass") == "entities";
        // Thick grass to look at, unless each tuft is an entity.
        Densities = [.. arguments.GetValueOrDefault("densities", Report is not null ? "0/1/2/4/8" : Entities ? "2" : "8")
            .Split('/').Select(text => float.Parse(text, CultureInfo.InvariantCulture)).Order()];
        Wanderers = arguments.GetValueOrDefault("wanderers") != "0";
        Frames = Math.Max(9, Int("frames", 540));
        Warmup = Int("warmup", 60);
        Seed = (uint)Int("seed", 183);
    }
}

/// <summary>Where the benchmark is: shared by its systems, moved on by <see cref="BenchReport"/>.</summary>
internal static class BenchRun
{
    /// <summary>The run, into <see cref="BenchSettings.Densities"/>.</summary>
    public static int Index;

    /// <summary>The frame within the run, below zero while warming up.</summary>
    public static int Frame;

    /// <summary>Seconds since the grass was ready, when only looking.</summary>
    public static double Looked;

    public static void Reset()
    {
        Index = 0;
        Frame = -BenchSettings.Warmup;
        Looked = 0;
    }
}
