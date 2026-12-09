using System.Globalization;
using System.Numerics;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Scenes;
using Crucible.Serialization;

namespace PhysicsBench;

// The physics benchmark (ADR 0155): Arena.crscene names the prefabs, and
// this spawns them once the scene is there, from a seed, as many as the
// game arguments ask for. BenchRunners and BenchQueries give physics work
// each step; BenchReport times it, writes the report, and quits.

/// <summary>The prefabs the benchmark spawns, named by its scene.</summary>
[Component, Serialized]
public partial struct BenchPrefabs
{
    [AssetKind(".crprefab")] public AssetId Box;
    [AssetKind(".crprefab")] public AssetId Ball;
    [AssetKind(".crprefab")] public AssetId Pill;
    [AssetKind(".crprefab")] public AssetId Rock;
    [AssetKind(".crprefab")] public AssetId Chain;
    [AssetKind(".crprefab")] public AssetId Runner;
}

/// <summary>The benchmark's sizes, from <c>--game-arg</c>.</summary>
internal static class BenchSettings
{
    public static int Bodies { get; private set; } = 2000;
    public static int Characters { get; private set; } = 50;
    public static int Queries { get; private set; } = 1000;
    public static int Steps { get; private set; } = 600;
    public static int Warmup { get; private set; } = 60;
    public static uint Seed { get; private set; } = 155;
    public static string? Report { get; private set; }

    public static void Read(IReadOnlyDictionary<string, string> arguments)
    {
        int Int(string key, int fallback) =>
            arguments.TryGetValue(key, out string? text) && int.TryParse(text, CultureInfo.InvariantCulture, out int value)
                ? Math.Max(0, value)
                : fallback;
        Bodies = Int("bodies", Bodies);
        Characters = Int("characters", Characters);
        Queries = Int("queries", Queries);
        Steps = Math.Max(1, Int("steps", Steps));
        Warmup = Int("warmup", Warmup);
        Seed = (uint)Int("seed", (int)Seed);
        Report = arguments.GetValueOrDefault("report");
    }
}

/// <summary>
/// A small, fixed random sequence (xorshift32), so every run spawns and asks
/// the same, under JIT and NativeAOT alike.
/// </summary>
internal struct BenchRandom(uint seed)
{
    private uint _state = seed == 0 ? 0x9E3779B9u : seed;

    public uint Next()
    {
        _state ^= _state << 13;
        _state ^= _state >> 17;
        _state ^= _state << 5;
        return _state;
    }

    /// <summary>Between <paramref name="low"/> and <paramref name="high"/>.</summary>
    public float Range(float low, float high) => low + (high - low) * (Next() >> 8) / (float)(1 << 24);
}

/// <summary>Spawns the bodies, chains, and characters once the scene has loaded.</summary>
[System(Phases.BeginFrame)]
public sealed class BenchSpawner : GameSystem
{
    /// <summary>The characters spawned, in order, for BenchRunners.</summary>
    internal static List<Entity> Runners { get; } = [];

    /// <summary>Whether they've been spawned.</summary>
    internal static bool Spawned { get; private set; }

    private Query? _prefabs;

    public override void Start(FrameContext context)
    {
        BenchSettings.Read(context.GameArguments);
        Runners.Clear();
        Spawned = false;
        _prefabs = context.World.CreateQuery([Components.Of<BenchPrefabs>()]);
    }

    public override void Run(FrameContext context)
    {
        if (Spawned || _prefabs is null)
        {
            return;
        }
        Find find = new() { Found = [] };
        _prefabs.ForEachChunk(ref find);
        if (find.Found.Count == 0)
        {
            return; // the scene isn't there yet
        }
        World world = context.World;
        BenchPrefabs prefabs = world.Read<BenchPrefabs>(find.Found[0]);
        PrefabLibrary library = PrefabLibrary.FromAssetSource();
        BenchRandom random = new(BenchSettings.Seed);

        // Chains: one for every 200 bodies, each ten of them, hung round the middle.
        int chains = BenchSettings.Bodies / 200;
        for (int i = 0; i < chains; ++i)
        {
            float angle = MathF.Tau * i / Math.Max(1, chains);
            Place(world, Prefab.Instantiate(world, prefabs.Chain, library),
                new Vector3(MathF.Cos(angle) * 3, 7, MathF.Sin(angle) * 3), Quaternion.Identity);
        }

        // The rest dropped in layers over the arena, turned at random.
        AssetId[] loose = [prefabs.Box, prefabs.Ball, prefabs.Pill, prefabs.Rock];
        int count = BenchSettings.Bodies - chains * 10;
        const int perLayer = 400; // 20 by 20, 1.6 m apart
        for (int i = 0; i < count; ++i)
        {
            int layer = i / perLayer;
            int cell = i % perLayer;
            Vector3 at = new((cell % 20 - 9.5f) * 1.6f + random.Range(-0.3f, 0.3f), 4 + layer * 1.5f,
                (cell / 20 - 9.5f) * 1.6f + random.Range(-0.3f, 0.3f));
            Quaternion turn = Quaternion.Normalize(new Quaternion(random.Range(-1, 1), random.Range(-1, 1),
                random.Range(-1, 1), random.Range(0.1f, 1)));
            Place(world, Prefab.Instantiate(world, loose[random.Next() % (uint)loose.Length], library), at, turn);
        }

        // Characters on rings round the middle, BenchRunners walking each round its ring.
        for (int i = 0; i < BenchSettings.Characters; ++i)
        {
            float angle = MathF.Tau * i / BenchSettings.Characters;
            float radius = 4 + 12 * (i % 4) / 3f;
            Entity runner = Prefab.Instantiate(world, prefabs.Runner, library);
            Place(world, runner, new Vector3(MathF.Cos(angle) * radius, 0, MathF.Sin(angle) * radius), Quaternion.Identity);
            Runners.Add(runner);
        }
        Spawned = true;
    }

    public override void Stop(FrameContext context) => _prefabs?.Dispose();

    private static void Place(World world, Entity entity, Vector3 position, Quaternion rotation)
    {
        LocalTransform local = world.Read<LocalTransform>(entity);
        local.Position = position;
        local.Rotation = rotation;
        world.Set(entity, local);
    }

    private struct Find : IChunkJob
    {
        public List<Entity> Found;

        public readonly void Execute(in ChunkView chunk) => Found.AddRange(chunk.Entities);
    }
}
