using System.Diagnostics;
using System.Numerics;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Scenes;

namespace ForestBench;

/// <summary>
/// Plants the run's grass: tufts at random over the whole ground, from a
/// seed, each an entity of its own. A denser run keeps the last one's tufts
/// and adds more.
/// </summary>
[System(Phases.BeginFrame)]
public sealed class Meadow : GameSystem
{
    /// <summary>The tufts standing.</summary>
    internal static int Tufts { get; private set; }

    /// <summary>How long the last planting took.</summary>
    internal static double PlantingMs { get; private set; }

    /// <summary>Whether the current run's grass is planted.</summary>
    internal static bool Ready => _planted == BenchRun.Index;

    private static int _planted;
    private Query? _models;
    private uint _random;

    public override void Start(FrameContext context)
    {
        BenchSettings.Read(context.GameArguments);
        BenchRun.Reset();
        Tufts = 0;
        _planted = -1;
        _random = BenchSettings.Seed;
        _models = context.World.CreateQuery([Components.Of<ForestModels>()]);
    }

    public override void Run(FrameContext context)
    {
        if (Ready || _models is null)
        {
            return;
        }
        Find find = new() { Found = [] };
        _models.ForEachChunk(ref find);
        if (find.Found.Count == 0)
        {
            return; // the scene isn't there yet
        }
        ForestModels models = context.World.Read<ForestModels>(find.Found[0]);
        long start = Stopwatch.GetTimestamp();
        const float side = 2 * Ground.Half - 1;
        int wanted = (int)(BenchSettings.Densities[BenchRun.Index] * (2 * Ground.Half) * (2 * Ground.Half));
        for (; Tufts < wanted; ++Tufts)
        {
            uint kind = Next() % 100;
            AssetId model = kind < 50 ? models.GrassShort : kind < 80 ? models.GrassTall
                : kind < 92 ? models.GrassDry : models.Flower;
            float x = (Unit() - 0.5f) * side, z = (Unit() - 0.5f) * side;
            Entity tuft = context.World.CreateEntity(Components.Of<LocalTransform>(), Components.Of<MeshInstance>());
            context.World.Set(tuft, new LocalTransform
            {
                Position = new Vector3(x, Ground.Height(x, z), z),
                Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, Unit() * MathF.Tau),
                Scale = new Vector3(0.75f + Unit() * 0.6f),
            });
            // No shadows, as the foliage plugin's layers default to.
            context.World.Set(tuft, new MeshInstance { Model = model, Mesh = 0, NoShadows = true });
        }
        PlantingMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        _planted = BenchRun.Index;
    }

    public override void Stop(FrameContext context) => _models?.Dispose();

    // A small, fixed sequence (xorshift32): the same meadow every run.
    private uint Next()
    {
        _random ^= _random << 13;
        _random ^= _random >> 17;
        _random ^= _random << 5;
        return _random;
    }

    private float Unit() => (Next() >> 8) / (float)(1 << 24);

    private struct Find : IChunkJob
    {
        public List<Entity> Found;

        public readonly void Execute(in ChunkView chunk) => Found.AddRange(chunk.Entities);
    }
}
