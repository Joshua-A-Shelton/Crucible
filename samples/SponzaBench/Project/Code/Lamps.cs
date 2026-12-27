using System.Numerics;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Render;
using Crucible.Scenes;

namespace SponzaBench;

/// <summary>
/// Gives the run its lamps: point lights without shadows, spread evenly over
/// the courtyard and the walks round it, half at each floor's height.
/// </summary>
[System(Phases.Update)]
public sealed class Lamps : GameSystem
{
    // The building's inside, in meters: half its length and width, and the floors' lamps' heights.
    private const float HalfLength = 12, HalfWidth = 5.5f, Lower = 2.4f, Upper = 6.4f;

    private static readonly Vector3[] Colors = [new(1, 0.78f, 0.5f), new(1, 0.62f, 0.32f), new(1, 0.88f, 0.7f)];

    private readonly List<Entity> _lamps = [];

    /// <summary>Whether the current run's lamps are there.</summary>
    internal static bool Ready => _added == BenchRun.Index;

    private static int _added;

    public override void Start(FrameContext context)
    {
        BenchSettings.Read(context.GameArguments);
        BenchRun.Reset();
        _added = -1;
        _lamps.Clear();
    }

    public override void Run(FrameContext context)
    {
        if (Ready)
        {
            return;
        }
        World world = context.World;
        foreach (Entity lamp in _lamps)
        {
            world.Destroy(lamp);
        }
        _lamps.Clear();
        int count = BenchSettings.Lights[BenchRun.Index];
        // So many overlap at 4 m that some clusters would have more than the 64 the engine lights them by.
        float range = count > 256 ? 2 : 4;
        for (int floor = 0; floor < 2; ++floor)
        {
            // As near square cells as fill the floor.
            int here = (count + 1 - floor) / 2;
            int rows = Math.Max(1, (int)MathF.Round(MathF.Sqrt(here * HalfWidth / HalfLength)));
            int columns = (here + rows - 1) / rows;
            for (int i = 0; i < here; ++i)
            {
                Vector3 at = new(((i / rows + 0.5f) / columns * 2 - 1) * HalfLength, floor == 0 ? Lower : Upper,
                    ((i % rows + 0.5f) / rows * 2 - 1) * HalfWidth);
                Entity lamp = world.CreateEntity(Components.Of<LocalTransform>(), Components.Of<PointLight>());
                world.Set(lamp, new LocalTransform { Position = at, Rotation = Quaternion.Identity, Scale = Vector3.One });
                world.Set(lamp, new PointLight { Color = Colors[(i + floor) % Colors.Length], Intensity = 2, Range = range });
                _lamps.Add(lamp);
            }
        }
        _added = BenchRun.Index;
    }
}
