using System.Globalization;

namespace SponzaBench;

// The Sponza benchmark: Sponza.crscene holds the building and the sun. For
// each count of lamps in turn, Lamps adds point lights until there are that
// many; Viewpoint moves the camera by the frame's number; and BenchReport
// times the frames, then writes the report and quits. Without a `report`
// argument (Play in the editor), there's one count, and the camera goes along
// its path by the clock, over and over.

/// <summary>The benchmark's sizes, from <c>--game-arg</c>.</summary>
internal static class BenchSettings
{
    /// <summary>How many lamps, each run's, rising (<c>lights=0/64/256/1024</c>).</summary>
    public static int[] Lights { get; private set; } = [];

    /// <summary>Frames measured in each run: 5/9 walking, 1/9 still, 3/9 rising.</summary>
    public static int Frames { get; private set; }

    /// <summary>Frames before those, unmeasured.</summary>
    public static int Warmup { get; private set; }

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
        Lights = [.. arguments.GetValueOrDefault("lights", Report is not null ? "0/64/256/1024" : "64")
            .Split('/').Select(text => int.Parse(text, CultureInfo.InvariantCulture)).Order()];
        Frames = Math.Max(9, Int("frames", 540));
        Warmup = Int("warmup", 60);
    }
}

/// <summary>Where the benchmark is: shared by its systems, moved on by <see cref="BenchReport"/>.</summary>
internal static class BenchRun
{
    /// <summary>The run, into <see cref="BenchSettings.Lights"/>.</summary>
    public static int Index;

    /// <summary>The frame within the run, below zero while warming up.</summary>
    public static int Frame;

    /// <summary>Seconds since the scene was ready, when only looking.</summary>
    public static double Seconds;

    public static void Reset()
    {
        Index = 0;
        Frame = -BenchSettings.Warmup;
        Seconds = 0;
    }
}
