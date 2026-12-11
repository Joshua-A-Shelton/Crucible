using System.Numerics;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Physics2D;
using Crucible.Scenes;

namespace PhysicsBench;

/// <summary>
/// Walks every 2D character to and fro along the arena (gravity included),
/// turning every four seconds, pushing the bodies in its way, and swings its
/// hitbox round it; counts the hitboxes' hits since the last frame. The 2D
/// character controller's and hitboxes' work, timed.
/// </summary>
[System(Phases.Update)]
public sealed class BenchRunners2D : GameSystem
{
    private const float Speed = 2.5f; // meters a second
    private const float SwingSpeed = 6; // radians a second
    private const int Turn = 240; // frames between turns

    /// <summary>Hitbox hits since the benchmark started, for the checksum.</summary>
    internal static long Hits { get; private set; }

    private readonly HitboxHit2D[] _hits = new HitboxHit2D[256];
    private int _frame;

    public override void Start(FrameContext context)
    {
        Hits = 0;
        _frame = 0;
    }

    public override void Run(FrameContext context)
    {
        if (!BenchSpawner2D.Spawned)
        {
            return;
        }
        World world = context.World;
        float seconds = (float)context.DeltaSeconds;
        Hits += Physics2D.HitboxHits(world, _hits);
        bool back = _frame / Turn % 2 == 1;
        float swing = _frame * seconds * SwingSpeed;
        ++_frame;
        for (int i = 0; i < BenchSpawner2D.Runners.Count; ++i)
        {
            float direction = (i % 2 == 0) != back ? 1 : -1;
            CharacterController2D.Move(world, BenchSpawner2D.Runners[i], new Vector2(direction * Speed * seconds, 0), seconds);
            Entity hitbox = BenchSpawner2D.Swings[i];
            Transform2D transform = world.Read<Transform2D>(hitbox);
            transform.Position = new Vector2(MathF.Cos(swing + i), 0.5f + MathF.Sin(swing + i)) * 0.7f;
            world.Set(hitbox, transform);
        }
    }
}
