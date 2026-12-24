using System.Numerics;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Scenes;

namespace EffectsBench;

/// <summary>One particle: which kind it is, and its number among them.</summary>
[Component]
public struct Mote
{
    public int Kind;
    public uint Number;
}

/// <summary>
/// Places the run's particles and moves them, each an entity with a blended
/// square: the baseline the Particles plugin is measured against. Where one
/// is depends only on its number and the time, so nothing is made or
/// destroyed during a run, and every machine draws the same frames.
/// </summary>
[System(Phases.Update)]
public sealed class Effects : GameSystem
{
    private const int Fire = 0, Smoke = 1, Rain = 2, Spark = 3;

    // Of every 20, 6 are fire, 4 smoke, 8 rain, and 2 sparks. A campfire has
    // 60 and 40 at once, and a burst of sparks 40: more particles are more
    // campfires, not thicker ones.
    private static readonly int[] _shares = [6, 4, 8, 2];
    private const uint FirePerCamp = 60, SmokePerCamp = 40, SparksPerBurst = 40;

    /// <summary>The living particles.</summary>
    internal static int Count { get; private set; }

    /// <summary>Whether the current run's are placed.</summary>
    internal static bool Ready => _placed == BenchRun.Index;

    private static int _placed;
    private readonly uint[] _numbers = new uint[4];
    private Query? _models, _motes;

    public override void Start(FrameContext context)
    {
        BenchSettings.Read(context.GameArguments);
        BenchRun.Reset();
        Count = 0;
        _placed = -1;
        Array.Clear(_numbers);
        _models = context.World.CreateQuery([Components.Of<EffectModels>()]);
        _motes = context.World.CreateQuery([Components.Of<Mote>(), Components.Of<LocalTransform>()]);
    }

    public override void Run(FrameContext context)
    {
        if (_models is null || _motes is null || !(Ready || Place(context.World)))
        {
            return;
        }
        Move move = new() { Seconds = BenchRun.Seconds, Camera = Viewpoint.Rotation };
        _motes.ParallelForEachChunk(ref move);
    }

    public override void Stop(FrameContext context)
    {
        _models?.Dispose();
        _motes?.Dispose();
    }

    private bool Place(World world)
    {
        Find find = new() { Found = [] };
        _models!.ForEachChunk(ref find);
        if (find.Found.Count == 0)
        {
            return false; // the scene isn't there yet
        }
        EffectModels models = world.Read<EffectModels>(find.Found[0]);
        for (; Count < BenchSettings.Particles[BenchRun.Index]; ++Count)
        {
            int kind = 0;
            for (int left = Count * 7 % 20; left >= _shares[kind]; ++kind) // mixed evenly
            {
                left -= _shares[kind];
            }
            Entity mote = world.CreateEntity(Components.Of<Mote>(), Components.Of<LocalTransform>(), Components.Of<MeshInstance>());
            world.Set(mote, new Mote { Kind = kind, Number = _numbers[kind]++ });
            AssetId model = kind switch { Fire => models.Fire, Smoke => models.Smoke, Rain => models.Rain, _ => models.Spark };
            world.Set(mote, new MeshInstance { Model = model, Mesh = 0, NoShadows = true });
        }
        _placed = BenchRun.Index;
        return true;
    }

    /// <summary>Where a campfire is: spiraling out from the middle, 2.6 m or so apart.</summary>
    private static Vector3 Camp(uint number)
    {
        (float sin, float cos) = MathF.SinCos(number * 2.39996f);
        return new Vector3(cos, 0, sin) * (2.6f * MathF.Sqrt(number));
    }

    private struct Move : IChunkJob
    {
        public double Seconds;
        public Quaternion Camera;

        public readonly void Execute(in ChunkView chunk)
        {
            ReadOnlySpan<Mote> motes = chunk.Read<Mote>();
            Span<LocalTransform> transforms = chunk.Write<LocalTransform>();
            for (int i = 0; i < motes.Length; ++i)
            {
                transforms[i] = At(motes[i]);
            }
        }

        private readonly LocalTransform At(Mote mote)
        {
            Numbers own = new(mote.Number * 4 + (uint)mote.Kind); // for as long as it's drawn
            float life = mote.Kind switch
            {
                Fire => 0.7f + 0.5f * own.Next(),
                Smoke => 4 + 2 * own.Next(),
                Rain => 0.9f,
                _ => 1,
            };
            // Each burst's sparks start together; the rest at any time.
            uint group = mote.Kind == Spark ? mote.Number / SparksPerBurst : 0;
            double lives = Seconds / life + (mote.Kind == Spark ? group * 0.37 : own.Next());
            uint which = (uint)lives;
            float age = (float)(lives - which); // 0 to 1
            Numbers mine = new((mote.Number * 4 + (uint)mote.Kind) * 7919 + which * 104729);
            float angle = mine.Next() * MathF.Tau, reach = MathF.Sqrt(mine.Next()), third = mine.Next();
            Vector3 around = new(MathF.Cos(angle) * reach, 0, MathF.Sin(angle) * reach);
            Vector3 position;
            Vector2 size;
            switch (mote.Kind)
            {
                case Fire:
                    position = Camp(mote.Number / FirePerCamp) + around * (0.4f * (1 - 0.7f * age)) + new Vector3(0, 0.1f + (0.9f + third) * age, 0);
                    size = new Vector2((0.6f - 0.5f * age) * Math.Min(1, age * 8));
                    break;
                case Smoke:
                    position = Camp(mote.Number / SmokePerCamp) + around * (0.2f + 0.7f * age) +
                        new Vector3(1.8f * age * age, 1.1f + 5 * age, 0.7f * age * age);
                    size = new Vector2((0.5f + 1.7f * age) * Math.Min(1, Math.Min(age * 6, (1 - age) * 5)));
                    break;
                case Rain:
                    position = new Vector3((third - 0.5f) * 36, 9 * (1 - age), (mine.Next() - 0.5f) * 36);
                    size = new Vector2(0.025f, 0.5f);
                    break;
                default:
                    Numbers burst = new(group * 31 + which);
                    Vector3 from = new((burst.Next() - 0.5f) * 14, 1.2f, (burst.Next() - 0.5f) * 14);
                    position = from + around * (3.5f * age) + new Vector3(0, (2 + 3 * third) * age - 4.9f * age * age, 0);
                    position.Y = MathF.Max(position.Y, 0.03f);
                    size = new Vector2(0.16f * (1 - age));
                    break;
            }
            return new LocalTransform { Position = position, Rotation = Camera, Scale = new Vector3(size, 1) };
        }
    }

    // A few numbers from 0 to 1 that depend only on the seed.
    private struct Numbers(uint seed)
    {
        private uint _state = seed * 747796405u + 2891336453u;

        public float Next()
        {
            _state = _state * 747796405u + 2891336453u;
            uint word = ((_state >> (int)((_state >> 28) + 4)) ^ _state) * 277803737u;
            return (((word >> 22) ^ word) >> 8) / (float)(1 << 24);
        }
    }

    private struct Find : IChunkJob
    {
        public List<Entity> Found;

        public readonly void Execute(in ChunkView chunk) => Found.AddRange(chunk.Entities);
    }
}
