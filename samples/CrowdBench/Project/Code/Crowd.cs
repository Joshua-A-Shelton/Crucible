using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Crucible.Animation;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Physics;
using Crucible.Scenes;

namespace CrowdBench;

/// <summary>
/// Adds the run's figures and walks them. One in four stands where it is;
/// the rest go round loops of their own, stopping now and then, by the
/// character controller, so they slide past one another. One that hardly
/// moves for a second turns round. A bigger run keeps the last one's and
/// adds more.
/// </summary>
[System(Phases.Update)]
public sealed class Crowd : GameSystem
{
    // The square's half side, less room for a figure, and the walk's speed: as make_crowd.py's.
    private const float Half = 39, Speed = 1.4f;

    private struct Figure
    {
        public Entity Entity;
        public Vector2 Center;   // its loop's
        public float Radius;     // 0 for one that stands
        public float Way;        // 1 or -1 round it
        public float Left;       // seconds until it stops, or walks on
        public bool Walking;
        public bool Told;        // its state machine knows
        public Vector2 Mark;     // where it was when last asked whether it's stuck
        public float Since;      // and how long ago
    }

    private readonly List<Figure> _figures = [];
    private Query? _prefabs;
    private uint _random;

    // Every figure and its step this frame, moved together.
    private readonly List<Entity> _moving = [];
    private readonly List<Vector3> _steps = [];

    /// <summary>How long adding the last run's took.</summary>
    internal static double AddingMs { get; private set; }

    /// <summary>Whether the current run's crowd is there.</summary>
    internal static bool Ready => _added == BenchRun.Index;

    private static int _added;

    public override void Start(FrameContext context)
    {
        BenchSettings.Read(context.GameArguments);
        BenchRun.Reset();
        _added = -1;
        _random = BenchSettings.Seed;
        _figures.Clear();
        _prefabs = context.World.CreateQuery([Components.Of<CrowdPrefabs>()]);
    }

    public override void Stop(FrameContext context) => _prefabs?.Dispose();

    public override void Run(FrameContext context)
    {
        if (!Ready)
        {
            Add(context.World);
            return;
        }
        if (Crucible.Assets.Api.PendingLoads() > 0)
        {
            return;
        }
        float seconds = (float)context.DeltaSeconds;
        _moving.Clear();
        _steps.Clear();
        foreach (ref Figure figure in CollectionsMarshal.AsSpan(_figures))
        {
            _moving.Add(figure.Entity);
            _steps.Add(Walk(context.World, ref figure, seconds));
        }
        CharacterController.MoveAll(context.World, CollectionsMarshal.AsSpan(_moving), CollectionsMarshal.AsSpan(_steps),
            seconds);
    }

    // Its step this frame.
    private Vector3 Walk(World world, ref Figure figure, float seconds)
    {
        if (figure.Radius > 0 && (figure.Left -= seconds) <= 0)
        {
            figure.Walking = !figure.Walking;
            figure.Told = false;
            figure.Left = figure.Walking ? Between(6, 16) : Between(1.5f, 4);
            figure.Since = 0;
        }
        if (!figure.Told)
        {
            Animator.SetFloat(world, figure.Entity, "Speed", figure.Walking ? Speed : 0);
            figure.Told = true;
        }
        Vector3 step = Vector3.Zero;
        if (figure.Walking)
        {
            ref LocalTransform transform = ref world.Get<LocalTransform>(figure.Entity);
            Vector2 at = new(transform.Position.X, transform.Position.Z), out_ = at - figure.Center;
            float far = out_.Length();
            out_ = far > 0.01f ? out_ / far : Vector2.UnitX;
            // Along the loop, leaning back to it when pushed off.
            Vector2 along = new Vector2(-out_.Y, out_.X) * figure.Way + out_ * Math.Clamp(figure.Radius - far, -0.7f, 0.7f);
            along = Vector2.Normalize(along);
            step = new Vector3(along.X, 0, along.Y) * (Speed * seconds);
            Quaternion facing = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(along.X, along.Y));
            transform.Rotation = Quaternion.Slerp(transform.Rotation, facing, Math.Min(1, 8 * seconds));
            if (figure.Since == 0)
            {
                figure.Mark = at;
            }
            if ((figure.Since += seconds) >= 1)
            {
                if (Vector2.Distance(at, figure.Mark) < 0.25f * Speed)
                {
                    figure.Way = -figure.Way;
                }
                figure.Since = 0;
            }
        }
        // Standing ones too: they fall, and are stood on the ground.
        return step;
    }

    private void Add(World world)
    {
        Find find = new() { Found = [] };
        _prefabs!.ForEachChunk(ref find);
        if (find.Found.Count == 0)
        {
            return; // the scene isn't there yet
        }
        CrowdPrefabs prefabs = world.Read<CrowdPrefabs>(find.Found[0]);
        PrefabLibrary library = PrefabLibrary.FromAssetSource();
        long start = Stopwatch.GetTimestamp();
        // Spread evenly for the biggest crowd there will be, in an order that
        // spreads the smaller ones too.
        int cells = (int)MathF.Ceiling(MathF.Sqrt(BenchSettings.Crowds[^1]));
        float cell = 2 * (Half - 1) / Math.Max(1, cells);
        int stride = 1;
        for (int i = cells * cells * 5 / 8; i > 1 && stride == 1; --i)
        {
            stride = (int)BigInteger.GreatestCommonDivisor(i, cells * cells) == 1 ? i : 1;
        }
        while (_figures.Count < BenchSettings.Crowds[BenchRun.Index])
        {
            int i = _figures.Count, place = (int)((long)i * stride % (cells * cells));
            Vector2 at = new((place % cells + 0.5f) * cell - Half + 1, (place / cells + 0.5f) * cell - Half + 1);
            at += new Vector2(Between(-0.25f, 0.25f), Between(-0.25f, 0.25f)) * cell;
            float yaw = Between(0, MathF.Tau);
            Entity entity = Prefab.Instantiate(world, i % 2 == 0 ? prefabs.Toon : prefabs.Realistic, library);
            ref LocalTransform transform = ref world.Get<LocalTransform>(entity);
            transform.Position = new Vector3(at.X, 0, at.Y);
            transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
            Figure figure = new() { Entity = entity };
            if (Next() % 4 != 0)
            {
                // Its loop's middle toward the square's, so that it stays inside.
                figure.Radius = Between(3, 7);
                float angle = MathF.Atan2(-at.Y, -at.X) + Between(-0.7f, 0.7f);
                figure.Center = at + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * figure.Radius;
                figure.Way = Next() % 2 == 0 ? 1 : -1;
                figure.Walking = Next() % 5 != 0;
                figure.Left = Between(0.5f, figure.Walking ? 16 : 4);
            }
            _figures.Add(figure);
        }
        AddingMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        _added = BenchRun.Index;
        BenchRun.Seconds = 0;
    }

    // Its own numbers, so every machine has the same crowd (PCG).
    private uint Next()
    {
        uint state = _random;
        _random = state * 747796405 + 2891336453;
        uint word = ((state >> (int)((state >> 28) + 4)) ^ state) * 277803737;
        return (word >> 22) ^ word;
    }

    private float Between(float low, float high) => low + (high - low) * (Next() / (float)uint.MaxValue);

    private struct Find : IChunkJob
    {
        public List<Entity> Found;

        public readonly void Execute(in ChunkView chunk) => Found.AddRange(chunk.Entities);
    }
}
