using System.Globalization;

namespace GlassBench;

// The glass benchmark: Greenhouse.crscene holds a greenhouse without glass.
// For each count of panes in turn, Panes glazes it with that many; Viewpoint
// moves the camera round it by the frame's number; and BenchReport times the
// frames, then writes the report and quits. Without a `report` argument
// (Play in the editor), there's one count, and the camera goes round by the
// clock, over and over.

/// <summary>The benchmark's sizes, from <c>--game-arg</c>.</summary>
internal static class BenchSettings
{
    /// <summary>How many panes, each run's, rising (<c>panes=0/250/1000/4000</c>, and no others).</summary>
    public static int[] Panes { get; private set; } = [];

    /// <summary>Frames measured in each run: once round.</summary>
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
        Panes = [.. arguments.GetValueOrDefault("panes", Report is not null ? "0/250/1000/4000" : "1000")
            .Split('/').Select(text => int.Parse(text, CultureInfo.InvariantCulture)).Order()];
        if (Panes.FirstOrDefault(count => count is not (0 or 250 or 1000 or 4000), -1) is var wrong and not -1)
        {
            throw new ArgumentException($"GlassBench: panes={wrong}, but each is 0, 250, 1000, or 4000");
        }
        Frames = Math.Max(4, Int("frames", 540));
        Warmup = Int("warmup", 60);
    }
}

/// <summary>Where the benchmark is: shared by its systems, moved on by <see cref="BenchReport"/>.</summary>
internal static class BenchRun
{
    /// <summary>The run, into <see cref="BenchSettings.Panes"/>.</summary>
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
