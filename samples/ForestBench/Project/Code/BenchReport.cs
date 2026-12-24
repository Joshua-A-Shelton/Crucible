using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Crucible;
using Crucible.Loop;
using Crucible.Render;

namespace ForestBench;

/// <summary>
/// Times each run's frames and moves on to the next; after the last, writes
/// <c>report</c> as JSON (whole microseconds) with a table beside it (.txt),
/// and quits. The moving and still frames are told apart: standing still
/// should cost little, whatever is planted.
/// </summary>
[System(Phases.EndFrame)]
public sealed class BenchReport : GameSystem
{
    private const int Width = 1920, Height = 1080;

    // Frames drawn after the last measured one, so the GPU finishes it.
    private const int Tail = 8;

    private struct Sample
    {
        public ulong Start;     // the frame's start, and when its work was all submitted
        public ulong Submitted;
        public ulong Index;     // Render.Api.FramesSubmitted after it
        public ulong GpuDone;   // 0 until known
        public long Paced, Transforms, Render; // ticks
        public ulong Foliage;   // the plugin's part of Render
    }

    private Sample[] _samples = [];
    private double _longestWarmup;
    private ulong _lastStart;
    private GameSystem? _pacing, _transforms, _render;
    private readonly StringBuilder _table = new();
    private readonly MemoryStream _json = new();
    private Utf8JsonWriter? _writer;

    public override void Start(FrameContext context)
    {
        if (BenchSettings.Report is null)
        {
            return;
        }
        // Headless frames are the launcher's window size otherwise.
        if (context.Window.Value == 0)
        {
            Status resized = Crucible.Render.Api.ResizeOffscreenSurface(context.Surface, Width, Height);
            if (resized < 0)
            {
                throw new InvalidOperationException($"ForestBench: no {Width} x {Height} surface: {resized}");
            }
        }
        Crucible.Render.Api.SetGpuTiming(context.Surface, true);
        IReadOnlyList<GameSystem> systems = context.Schedule!.Systems;
        GameSystem Find(string name) => systems.First(system => system.Name == name);
        _pacing = Find(typeof(PacingSystem).FullName!);
        _transforms = Find("crucible.TransformPropagation");
        _render = Find(typeof(RenderSystem).FullName!);
        _samples = new Sample[BenchSettings.Frames + Tail];

        _writer = new Utf8JsonWriter(_json, new JsonWriterOptions { Indented = true });
        _writer.WriteStartObject();
        _writer.WriteString("Runtime", RuntimeFeature.IsDynamicCodeSupported ? "Jit" : "NativeAot");
        _writer.WriteNumber("Frames", BenchSettings.Frames);
        _writer.WriteNumber("Workers", Crucible.Jobs.JobSystem.WorkerCount);
        _writer.WriteString("Unit", "microseconds");
        _writer.WriteStartArray("Runs");
        _table.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"ForestBench: {(RuntimeFeature.IsDynamicCodeSupported ? "JIT" : "NativeAOT")}, {Crucible.Jobs.JobSystem.WorkerCount} workers, {BenchSettings.Frames} frames a run after {BenchSettings.Warmup}; ms, median / 95th / longest"));
    }

    public override void Run(FrameContext context)
    {
        ulong submitted = Crucible.Platform.Api.TimestampNow();
        // Loading finishes, and the grass is planted, before a run begins.
        if (!Meadow.Ready || Crucible.Assets.Api.PendingLoads() > 0)
        {
            return;
        }
        if (_writer is null)
        {
            BenchRun.Looked += context.DeltaSeconds; // only looking
            return;
        }
        int frame = BenchRun.Frame++;
        if (frame < 0)
        {
            if (_lastStart != 0)
            {
                _longestWarmup = Math.Max(_longestWarmup, (context.FrameStartNs - _lastStart) / 1e6);
            }
            _lastStart = context.FrameStartNs;
            return;
        }
        _samples[frame] = new Sample
        {
            Start = context.FrameStartNs,
            Submitted = submitted,
            Index = Crucible.Render.Api.FramesSubmitted(context.Surface),
            Paced = _pacing!.LastRunTicks,
            Transforms = _transforms!.LastRunTicks,
            Render = _render!.LastRunTicks,
            Foliage = Crucible.Foliage.Api.FoliageStats().GatherNs,
        };
        for (int i = Math.Max(0, frame - Tail); i < frame; ++i)
        {
            ref Sample sample = ref _samples[i];
            if (sample.GpuDone == 0)
            {
                sample.GpuDone = Crucible.Render.Api.GpuFrameDoneNs(context.Surface, sample.Index);
            }
        }
        if (BenchSettings.Capture is { } folder)
        {
            Picture(context, folder, frame);
        }
        if (frame + 1 < _samples.Length)
        {
            return;
        }
        Finish(context);
        if (++BenchRun.Index < BenchSettings.Densities.Length)
        {
            BenchRun.Frame = -BenchSettings.Warmup;
            _longestWarmup = 0;
            _lastStart = 0;
            return;
        }
        BenchRun.Index = BenchSettings.Densities.Length - 1;
        _writer.WriteEndArray();
        _writer.WriteEndObject();
        _writer.Flush();
        File.WriteAllBytes(BenchSettings.Report!, _json.ToArray());
        File.WriteAllText(Path.ChangeExtension(BenchSettings.Report!, ".txt"), _table.ToString());
        foreach (string line in _table.ToString().TrimEnd().Split('\n'))
        {
            Console.WriteLine(line.TrimEnd()); // a line each: a log line has a limit
        }
        context.QuitRequested = true;
        Enabled = false;
    }

    private void Finish(FrameContext context)
    {
        float density = BenchSettings.Densities[BenchRun.Index];
        long memory = Environment.WorkingSet / (1024 * 1024);
        _writer!.WriteStartObject();
        _writer.WriteString("Density", density.ToString(CultureInfo.InvariantCulture));
        _writer.WriteNumber("Count", Meadow.Tufts);
        _writer.WriteBoolean("GpuTimed", _samples.Take(BenchSettings.Frames).Any(sample => sample.GpuDone != 0));
        _writer.WriteNumber("Entities", context.World.EntityCount);
        _writer.WriteNumber("Planting", (long)(Meadow.PlantingMs * 1000));
        _writer.WriteNumber("LongestWarmupFrame", (long)(_longestWarmup * 1000));
        _writer.WriteNumber("MemoryMegabytes", memory);
        _table.AppendLine().AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"{density} tufts per square meter: {Meadow.Tufts} tufts, {context.World.EntityCount} entities, {memory} MB; planted in {Meadow.PlantingMs:F0} ms, longest frame after {_longestWarmup:F1} ms"));
        (int from, int to) = Flight.Still;
        Rows("Moving", i => i < from || i >= to);
        Rows("Still", i => i >= from && i < to);
        _writer.WriteEndObject();
    }

    private void Rows(string stage, Func<int, bool> inStage)
    {
        int[] frames = [.. Enumerable.Range(0, BenchSettings.Frames).Where(inStage)];
        double Whole(int i) => (_samples[i + 1].Start - _samples[i].Start) / 1e6;
        _writer!.WriteStartArray(stage);
        Row("Frame", Whole);
        // Everything but the wait for the GPU to free a frame.
        Row("CPU", i => Whole(i) - Ms(_samples[i].Paced));
        Row("Transforms", i => Ms(_samples[i].Transforms));
        Row("Render", i => Ms(_samples[i].Render));
        Row("Foliage", i => _samples[i].Foliage / 1e6); // choosing what to draw; within Render
        // From when it could start: submitted, and the last frame done.
        Row("GPU", i =>
        {
            ulong start = i > 0 ? Math.Max(_samples[i].Submitted, _samples[i - 1].GpuDone) : _samples[i].Submitted;
            return _samples[i].GpuDone > start ? (_samples[i].GpuDone - start) / 1e6 : 0;
        });
        _writer.WriteEndArray();

        void Row(string name, Func<int, double> value)
        {
            double[] sorted = [.. frames.Select(value).Order()];
            double median = sorted[sorted.Length / 2], p95 = sorted[sorted.Length * 95 / 100], max = sorted[^1];
            _table.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"  {stage,-7}{name,-11}{median,9:F3}{p95,9:F3}{max,9:F3}"));
            _writer.WriteStartObject();
            _writer.WriteString("Name", name);
            _writer.WriteNumber("Median", (long)Math.Round(median * 1000));
            _writer.WriteNumber("P95", (long)Math.Round(p95 * 1000));
            _writer.WriteNumber("Max", (long)Math.Round(max * 1000));
            _writer.WriteEndObject();
        }
    }

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    // The walk's middle, the stop, and the climb's end, as .bmp files: what
    // the surface holds (BGRA, top row first), behind a header saying so.
    private static void Picture(FrameContext context, string folder, int frame)
    {
        string? name = frame == Flight.Still.From / 2 ? "walk"
            : frame == Flight.Still.From + 1 ? "still"
            : frame == BenchSettings.Frames ? "above" : null;
        if (name is null || context.Window.Value != 0)
        {
            return;
        }
        const int header = 54;
        byte[] file = new byte[header + Width * Height * 4];
        Crucible.Render.Api.ReadSurfacePixels(context.Surface, file.AsSpan(header));
        file[0] = (byte)'B';
        file[1] = (byte)'M';
        BitConverter.TryWriteBytes(file.AsSpan(2), file.Length);
        BitConverter.TryWriteBytes(file.AsSpan(10), header);
        BitConverter.TryWriteBytes(file.AsSpan(14), 40);
        BitConverter.TryWriteBytes(file.AsSpan(18), Width);
        BitConverter.TryWriteBytes(file.AsSpan(22), -Height); // negative: from the top
        file[26] = 1;
        file[28] = 32;
        Directory.CreateDirectory(folder);
        string density = BenchSettings.Densities[BenchRun.Index].ToString(CultureInfo.InvariantCulture);
        File.WriteAllBytes(Path.Combine(folder, $"{density}-{name}.bmp"), file);
    }
}
