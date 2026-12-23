using System.Diagnostics;
using System.Numerics;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Foliage;
using Crucible.Loop;
using Crucible.Scenes;

namespace ForestBench;

/// <summary>
/// Plants the run's grass. By the Foliage plugin, the ground's GroundCover
/// is given the meadow of that density. As entities, tufts go at random over
/// the whole ground, from a seed; a denser run keeps the last one's and adds
/// more.
/// </summary>
[System(Phases.BeginFrame)]
public sealed class Meadow : GameSystem
{
    /// <summary>The tufts on the whole ground.</summary>
    internal static int Tufts { get; private set; }

    /// <summary>How long the last planting took.</summary>
    internal static double PlantingMs { get; private set; }

    /// <summary>Whether the current run's grass is planted.</summary>
    internal static bool Ready => _planted == BenchRun.Index;

    private static int _planted;
    private Query? _models;
    private Query? _grounds;
    private uint _random;

    public override void Start(FrameContext context)
    {
        BenchSettings.Read(context.GameArguments);
        BenchRun.Reset();
        Tufts = 0;
        _planted = -1;
        _random = BenchSettings.Seed;
        _models = context.World.CreateQuery([Components.Of<ForestModels>()]);
        _grounds = context.World.CreateQuery([Components.Of<GroundCover>()]);
    }

    public override void Run(FrameContext context)
    {
        if (Ready || _models is null || _grounds is null)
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
        float density = BenchSettings.Densities[BenchRun.Index];
        int wanted = (int)(density * (2 * Ground.Half) * (2 * Ground.Half));
        Find grounds = new() { Found = [] };
        _grounds.ForEachChunk(ref grounds);
        foreach (Entity ground in grounds.Found)
        {
            AssetId meadow = BenchSettings.Entities ? AssetId.None : density switch
            {
                0 => AssetId.None,
                1 => models.Meadow1,
                2 => models.Meadow2,
                4 => models.Meadow4,
                8 => models.Meadow8,
                _ => throw new InvalidOperationException($"ForestBench: there's no meadow of density {density}; there are 0, 1, 2, 4, and 8 (or grass=entities)"),
            };
            context.World.Set(ground, new GroundCover { Foliage = meadow });
        }
        if (!BenchSettings.Entities)
        {
            Tufts = wanted;
        }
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

    public override void Stop(FrameContext context)
    {
        _models?.Dispose();
        _grounds?.Dispose();
    }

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
