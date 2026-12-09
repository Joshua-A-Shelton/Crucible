using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Physics;

namespace PhysicsBench;

/// <summary>
/// Times the physics systems each fixed step once the warm-up is over (their
/// <see cref="GameSystem.LastRunTicks"/>, and the sync points between them),
/// then prints each one's median, 95th percentile, and maximum, writes them
/// to <c>report</c> as JSON if asked (in whole microseconds), and quits. The checksum, of where every
/// body and character ended up and what the queries found, tells whether two
/// runs did the same work.
/// </summary>
[System(Phases.EndFrame)]
public sealed class BenchReport : GameSystem
{
    private readonly List<(string Name, Func<long> Read)> _metrics = [];
    private long[][] _samples = [];
    private int _sampled;
    private int _steps;

    public override void Start(FrameContext context)
    {
        Schedule schedule = context.Schedule ?? throw new InvalidOperationException("No schedule to report on.");
        Dictionary<string, GameSystem> systems = schedule.Systems.ToDictionary(system => system.Name);
        Dictionary<string, FramePhase> phases = schedule.Phases.SelectMany(phase => phase.SubPhases.Prepend(phase))
            .ToDictionary(phase => phase.Name);
        _metrics.Clear();
        void System(string name)
        {
            GameSystem system = systems[name];
            _metrics.Add((name, () => system.LastRunTicks));
        }
        void Sync(string phase)
        {
            FramePhase found = phases[phase];
            _metrics.Add(($"{phase} sync", () => found.LastSyncTicks));
        }
        System("Physics.Sync");
        Sync(Phases.PrePhysics);
        System("Physics.Step");
        Sync(Phases.Physics);
        System("Physics.WriteBack");
        Sync(Phases.PostPhysics);
        System("Physics.Interpolate");
        System(typeof(BenchRunners).FullName!);
        System(typeof(BenchQueries).FullName!);
        _samples = [.. Enumerable.Range(0, _metrics.Count + 1).Select(_ => new long[BenchSettings.Steps])];
        _sampled = 0;
        _steps = 0;
    }

    public override void Run(FrameContext context)
    {
        if (!BenchSpawner.Spawned || context.FixedSteps == 0)
        {
            return;
        }
        _steps += context.FixedSteps;
        if (_steps <= BenchSettings.Warmup)
        {
            return;
        }
        if (_sampled < BenchSettings.Steps)
        {
            long total = 0;
            for (int i = 0; i < _metrics.Count; ++i)
            {
                long ticks = _metrics[i].Read();
                _samples[i][_sampled] = ticks;
                total += ticks;
            }
            _samples[_metrics.Count][_sampled] = total;
            ++_sampled;
        }
        if (_sampled >= BenchSettings.Steps)
        {
            Finish(context);
            context.QuitRequested = true;
            Enabled = false;
        }
    }

    private void Finish(FrameContext context)
    {
        string runtime = RuntimeFeature.IsDynamicCodeSupported ? "Jit" : "NativeAot";
        string checksum = Checksum(context.World).ToString("x16");
        (int bodies, int lost) = CountBodies(context.World);
        StringBuilder text = new();
        text.AppendLine($"BenchReport: {runtime}, {bodies} bodies, {BenchSpawner.Runners.Count} characters, " +
                        $"{BenchSettings.Queries} queries a step; {_sampled} steps after {BenchSettings.Warmup}, " +
                        $"{Crucible.Jobs.JobSystem.WorkerCount} workers; {lost} fell out of the arena");
        text.AppendLine($"  {"per step, in ms",-28} {"median",8} {"p95",8} {"max",8}");

        using MemoryStream json = new();
        using (Utf8JsonWriter writer = new(json, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("Runtime", runtime);
            writer.WriteNumber("Bodies", bodies);
            writer.WriteNumber("Lost", lost);
            writer.WriteNumber("Characters", BenchSpawner.Runners.Count);
            writer.WriteNumber("Queries", BenchSettings.Queries);
            writer.WriteNumber("Warmup", BenchSettings.Warmup);
            writer.WriteNumber("Steps", _sampled);
            writer.WriteNumber("Workers", Crucible.Jobs.JobSystem.WorkerCount);
            writer.WriteString("Checksum", checksum);
            writer.WriteString("Unit", "microseconds");
            writer.WriteStartArray("Systems");
            for (int i = 0; i <= _metrics.Count; ++i)
            {
                string name = i < _metrics.Count ? _metrics[i].Name : "Total";
                long[] sorted = _samples[i][.._sampled];
                Array.Sort(sorted);
                double median = Ms(sorted[sorted.Length / 2]);
                double p95 = Ms(sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.95))]);
                double max = Ms(sorted[^1]);
                text.AppendLine($"  {name,-28} {median,8:F3} {p95,8:F3} {max,8:F3}");
                writer.WriteStartObject();
                writer.WriteString("Name", name);
                writer.WriteNumber("Median", (long)Math.Round(median * 1000));
                writer.WriteNumber("P95", (long)Math.Round(p95 * 1000));
                writer.WriteNumber("Max", (long)Math.Round(max * 1000));
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        text.Append($"  checksum {checksum}");
        Console.WriteLine(text.ToString());
        if (BenchSettings.Report is { } path)
        {
            File.WriteAllBytes(path, json.ToArray());
        }
    }

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    // FNV-1a over every body's pose (in the order the world keeps them, the
    // same for the same spawns), each character's feet, and what the queries found.
    private static ulong Checksum(World world)
    {
        Hash hash = new() { Value = 14695981039346656037ul, World = world };
        using (Query query = world.CreateQuery([Components.Of<RigidBody>()]))
        {
            query.ForEachChunk(ref hash);
        }
        foreach (Entity runner in BenchSpawner.Runners)
        {
            hash.Add(world.Read<Crucible.Scenes.LocalTransform>(runner).Position);
        }
        hash.Add((ulong)BenchQueries.Found);
        return hash.Value;
    }

    // Every body, and those below the floor (fallen through, or out of the arena).
    private static (int Bodies, int Lost) CountBodies(World world)
    {
        Count count = new() { World = world };
        using Query query = world.CreateQuery([Components.Of<RigidBody>()]);
        query.ForEachChunk(ref count);
        return (count.Bodies, count.Lost);
    }

    private struct Hash : IChunkJob
    {
        public ulong Value;
        public World World;

        public void Execute(in ChunkView chunk)
        {
            foreach (Entity entity in chunk.Entities)
            {
                BodyPose pose = RigidBody.Pose(World, entity);
                Add(pose.Position);
                Add(BitConverter.SingleToUInt32Bits(pose.Rotation.X) | (ulong)BitConverter.SingleToUInt32Bits(pose.Rotation.Y) << 32);
                Add(BitConverter.SingleToUInt32Bits(pose.Rotation.Z) | (ulong)BitConverter.SingleToUInt32Bits(pose.Rotation.W) << 32);
            }
        }

        public void Add(System.Numerics.Vector3 value)
        {
            Add(BitConverter.SingleToUInt32Bits(value.X) | (ulong)BitConverter.SingleToUInt32Bits(value.Y) << 32);
            Add(BitConverter.SingleToUInt32Bits(value.Z));
        }

        public void Add(ulong value)
        {
            for (int i = 0; i < 8; ++i)
            {
                Value = (Value ^ ((value >> (i * 8)) & 0xff)) * 1099511628211ul;
            }
        }
    }

    private struct Count : IChunkJob
    {
        public World World;
        public int Bodies;
        public int Lost;

        public void Execute(in ChunkView chunk)
        {
            foreach (Entity entity in chunk.Entities)
            {
                ++Bodies;
                Lost += RigidBody.Pose(World, entity).Position.Y < -1 ? 1 : 0;
            }
        }
    }
}
