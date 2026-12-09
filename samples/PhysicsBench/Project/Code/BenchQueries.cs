using System.Numerics;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Physics;

namespace PhysicsBench;

/// <summary>
/// Asks the physics world <c>queries</c> questions a frame, from places a
/// fixed random sequence picks over the arena: seven in ten rays down, two
/// sphere casts down, one sphere overlap. Counts what they found, for the
/// report's checksum.
/// </summary>
[System(Phases.Update)]
public sealed class BenchQueries : GameSystem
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
        if (!BenchSpawner.Spawned)
        {
            return;
        }
        World world = context.World;
        QueryShape sphere = new() { Kind = ShapeKind.Sphere, Size = new Vector3(0.3f, 0, 0) };
        QueryShape reach = new() { Kind = ShapeKind.Sphere, Size = new Vector3(1, 0, 0) };
        long found = 0;
        for (int i = 0; i < BenchSettings.Queries; ++i)
        {
            Vector3 at = new(_random.Range(-19, 19), 0, _random.Range(-19, 19));
            switch (i % 10)
            {
                case < 7:
                    found += Physics.Raycast(world, at + new Vector3(0, 20, 0), -Vector3.UnitY, 30).Hit ? 1 : 0;
                    break;
                case < 9:
                    found += Physics.ShapeCast(world, sphere, at + new Vector3(0, 20, 0), Quaternion.Identity,
                        -Vector3.UnitY, 30).Hit ? 1 : 0;
                    break;
                default:
                    found += Physics.Overlap(world, reach, at + new Vector3(0, 1, 0), Quaternion.Identity, _overlapped);
                    break;
            }
        }
        Found += found;
    }
}
