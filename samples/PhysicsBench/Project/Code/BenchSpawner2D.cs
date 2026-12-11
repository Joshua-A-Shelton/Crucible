using System.Numerics;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Scenes;
using Crucible.Serialization;

namespace PhysicsBench;

// The 2D physics benchmark (ADR 0158), as the 3D one: Arena2D.crscene
// names the prefabs, and this spawns them once the scene is there, from a
// seed, as many as the game arguments ask for. BenchRunners2D and
// BenchQueries2D give 2D physics work each step; BenchReport times it.

/// <summary>The prefabs the 2D benchmark spawns, named by its scene.</summary>
[Component, Serialized]
public partial struct BenchPrefabs2D
{
    [AssetKind(".crprefab")] public AssetId Box;
    [AssetKind(".crprefab")] public AssetId Ball;
    [AssetKind(".crprefab")] public AssetId Pill;
    [AssetKind(".crprefab")] public AssetId Gem;
    [AssetKind(".crprefab")] public AssetId Chain;
    [AssetKind(".crprefab")] public AssetId Runner;
}

/// <summary>Spawns the 2D bodies, chains, and characters once the scene has loaded.</summary>
[System(Phases.BeginFrame)]
public sealed class BenchSpawner2D : GameSystem
{
    /// <summary>The characters spawned, in order, for BenchRunners2D.</summary>
    internal static List<Entity> Runners { get; } = [];

    /// <summary>Each character's swinging hitbox, in the same order.</summary>
    internal static List<Entity> Swings { get; } = [];

    /// <summary>Whether they've been spawned.</summary>
    internal static bool Spawned { get; private set; }

    private Query? _prefabs;

    public override void Start(FrameContext context)
    {
        BenchSettings.Read(context.GameArguments);
        Runners.Clear();
        Swings.Clear();
        Spawned = false;
        _prefabs = context.World.CreateQuery([Components.Of<BenchPrefabs2D>()]);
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
            return; // the scene isn't there yet, or it's the 3D one
        }
        World world = context.World;
        BenchPrefabs2D prefabs = world.Read<BenchPrefabs2D>(find.Found[0]);
        PrefabLibrary library = PrefabLibrary.FromAssetSource();
        BenchRandom random = new(BenchSettings.Seed);

        // Chains: one for every 200 bodies, each ten of them, hung across the middle.
        int chains = BenchSettings.Bodies / 200;
        for (int i = 0; i < chains; ++i)
        {
            float x = chains == 1 ? 0 : -36 + 72f * i / (chains - 1);
            Place(world, Prefab.Instantiate(world, prefabs.Chain, library), new Vector2(x, 30), 0);
        }

        // The rest dropped in rows over the arena, turned at random.
        AssetId[] loose = [prefabs.Box, prefabs.Ball, prefabs.Pill, prefabs.Gem];
        int count = BenchSettings.Bodies - chains * 10;
        const int perRow = 80; // 1.2 m apart
        for (int i = 0; i < count; ++i)
        {
            int row = i / perRow;
            int cell = i % perRow;
            Vector2 at = new((cell - 39.5f) * 1.2f + random.Range(-0.3f, 0.3f), 3 + row * 1.2f);
            float angle = random.Range(-MathF.PI, MathF.PI);
            Place(world, Prefab.Instantiate(world, loose[random.Next() % (uint)loose.Length], library), at, angle);
        }

        // Characters spread along the floor, BenchRunners2D walking each to and fro.
        Span<Entity> children = stackalloc Entity[1];
        for (int i = 0; i < BenchSettings.Characters; ++i)
        {
            float x = BenchSettings.Characters == 1 ? 0 : -45 + 90f * i / (BenchSettings.Characters - 1);
            Entity runner = Prefab.Instantiate(world, prefabs.Runner, library);
            Place(world, runner, new Vector2(x, 1), 0);
            Runners.Add(runner);
            world.ChildrenOf(runner, children);
            Swings.Add(children[0]);
        }
        Spawned = true;
    }

    public override void Stop(FrameContext context) => _prefabs?.Dispose();

    private static void Place(World world, Entity entity, Vector2 position, float angle)
    {
        Transform2D transform = world.Read<Transform2D>(entity);
        transform.Position = position;
        transform.Angle = angle;
        world.Set(entity, transform);
    }

    private struct Find : IChunkJob
    {
        public List<Entity> Found;

        public readonly void Execute(in ChunkView chunk) => Found.AddRange(chunk.Entities);
    }
}
