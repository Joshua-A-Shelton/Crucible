using System.Globalization;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Serialization;

namespace CrowdBench;

// The crowd benchmark: Crowd.crscene holds a paved square. For each size in
// turn, Crowd adds figures until there are that many and walks them round;
// Viewpoint moves the camera by the frame's number; and BenchReport times the
// frames, then writes the report and quits. Without a `report` argument (Play
// in the editor), there's one crowd, and the camera goes along its path by
// the clock, over and over.

/// <summary>The figures the square is filled with, named by its scene.</summary>
[Component, Serialized]
public partial struct CrowdPrefabs
{
    [AssetKind(".crprefab")] public AssetId Toon;
    [AssetKind(".crprefab")] public AssetId Realistic;
}

/// <summary>The benchmark's sizes, from <c>--game-arg</c>.</summary>
internal static class BenchSettings
{
    /// <summary>How many figures, each run's, rising (<c>crowds=0/100/400/1600</c>).</summary>
    public static int[] Crowds { get; private set; } = [];

    /// <summary>Frames measured in each run: 5/9 among them, 1/9 still, 3/9 rising.</summary>
    public static int Frames { get; private set; }

    /// <summary>Frames before those, unmeasured.</summary>
    public static int Warmup { get; private set; }

    /// <summary>Seconds a run's crowd walks before those, to be in the middle of what it does.</summary>
    public static int Settle { get; private set; }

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
        Crowds = [.. arguments.GetValueOrDefault("crowds", Report is not null ? "0/100/400/1600" : "400")
            .Split('/').Select(text => int.Parse(text, CultureInfo.InvariantCulture)).Order()];
        Frames = Math.Max(9, Int("frames", 540));
        Warmup = Int("warmup", 60);
        Settle = Int("settle", 3);
        Seed = (uint)Int("seed", 191);
    }
}

/// <summary>Where the benchmark is: shared by its systems, moved on by <see cref="BenchReport"/>.</summary>
internal static class BenchRun
{
    /// <summary>The run, into <see cref="BenchSettings.Crowds"/>.</summary>
    public static int Index;

    /// <summary>The frame within the run, below zero while warming up.</summary>
    public static int Frame;

    /// <summary>Seconds since the run's crowd was there.</summary>
    public static double Seconds;

    public static void Reset()
    {
        Index = 0;
        Frame = -BenchSettings.Warmup;
        Seconds = 0;
    }
}
