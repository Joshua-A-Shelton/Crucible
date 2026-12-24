using System.Numerics;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Particles;
using Crucible.Scenes;

namespace EffectsBench;

/// <summary>
/// Plays the Particles plugin's effects until about the run's number of
/// particles are alive: a campfire is an entity with a
/// <see cref="ParticleEffect"/>, for every 200 particles; rain another, for
/// every 1,000; and bursts of sparks are played by call, one a second for
/// every 400. The same shares as <see cref="EntityParticles"/>.
/// </summary>
[System(Phases.Update)]
public sealed class EffectParticles : GameSystem
{
    private const uint PerCampfire = 200, PerRain = 1000, PerBurst = 400;

    private uint _campfires, _rains, _bursts;
    private double _played;
    private Random _random = new(1);
    private Query? _assets;

    public override void Start(FrameContext context)
    {
        _campfires = _rains = _bursts = 0;
        _played = 0;
        _random = new Random(1);
        _assets = context.World.CreateQuery([Components.Of<EffectAssets>()]);
    }

    public override void Run(FrameContext context)
    {
        Find find = new() { Found = [] };
        _assets?.ForEachChunk(ref find);
        if (BenchSettings.AsEntities || find.Found.Count == 0)
        {
            return;
        }
        EffectAssets assets = context.World.Read<EffectAssets>(find.Found[0]);
        if (BenchRun.Placed != BenchRun.Index)
        {
            Place(context.World, assets);
            BenchRun.Placed = BenchRun.Index;
        }
        // Spread evenly over each second, wherever they land.
        for (; _bursts > 0 && _played < BenchRun.Seconds; _played += 1.0 / _bursts)
        {
            Vector3 position = new((_random.NextSingle() - 0.5f) * 14, 1.2f, (_random.NextSingle() - 0.5f) * 14);
            Effects.Play(assets.Sparks, position, seed: (uint)_random.Next(1, int.MaxValue));
        }
    }

    public override void Stop(FrameContext context) => _assets?.Dispose();

    private void Place(World world, EffectAssets assets)
    {
        uint particles = (uint)BenchSettings.Particles[BenchRun.Index];
        for (; _campfires < particles / PerCampfire; ++_campfires)
        {
            Add(world, new ParticleEffect { Effect = assets.Campfire }, EntityParticles.Camp(_campfires) + new Vector3(0, 0.1f, 0));
        }
        for (; _rains < particles / PerRain; ++_rains)
        {
            Add(world, new ParticleEffect { Effect = assets.Rain }, new Vector3(0, 9, 0));
        }
        _bursts = particles / PerBurst;
        _played = BenchRun.Seconds;
    }

    private static void Add(World world, ParticleEffect effect, Vector3 position)
    {
        Entity entity = world.CreateEntity(Components.Of<ParticleEffect>(), Components.Of<LocalTransform>());
        world.Set(entity, effect);
        world.Set(entity, new LocalTransform { Position = position, Rotation = Quaternion.Identity, Scale = Vector3.One });
    }

    private struct Find : IChunkJob
    {
        public List<Entity> Found;

        public readonly void Execute(in ChunkView chunk) => Found.AddRange(chunk.Entities);
    }
}
