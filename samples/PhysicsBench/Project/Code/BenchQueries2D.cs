using System.Numerics;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Physics2D;

namespace PhysicsBench;

/// <summary>
/// Asks the 2D physics world <c>queries</c> questions a frame, from places a
/// fixed random sequence picks over the arena: seven in ten rays down, two
/// circle casts down, one circle overlap. Counts what they found, for the
/// report's checksum.
/// </summary>
[System(Phases.Update)]
public sealed class BenchQueries2D : GameSystem
{
    /// <summary>Rays and casts that hit, and entities overlapped, since the benchmark started.</summary>
    internal static long Found { get; private set; }

    private BenchRandom _random;
    private readonly Entity[] _overlapped = new Entity[64];

    public override void Start(FrameContext context)
    {
        Found = 0;
        _random = new BenchRandom(BenchSettings.Seed * 31 + 7);
    }

    public override void Run(FrameContext context)
    {
        if (!BenchSpawner2D.Spawned)
        {
            return;
        }
        World world = context.World;
        QueryShape2D circle = new() { Kind = ShapeKind2D.Circle, Size = new Vector2(0.3f, 0) };
        QueryShape2D reach = new() { Kind = ShapeKind2D.Circle, Size = new Vector2(1, 0) };
        Vector2 down = -Vector2.UnitY;
        long found = 0;
        for (int i = 0; i < BenchSettings.Queries; ++i)
        {
            float x = _random.Range(-49, 49);
            switch (i % 10)
            {
                case < 7:
                    found += Physics2D.Raycast(world, new Vector2(x, 38), down, 40).Hit ? 1 : 0;
                    break;
                case < 9:
                    found += Physics2D.ShapeCast(world, circle, new Vector2(x, 38), 0, down, 40).Hit ? 1 : 0;
                    break;
                default:
                    found += Physics2D.Overlap(world, reach, new Vector2(x, 1), 0, _overlapped);
                    break;
            }
        }
        Found += found;
    }
}
