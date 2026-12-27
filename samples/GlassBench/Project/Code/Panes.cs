using System.Numerics;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Scenes;

namespace GlassBench;

/// <summary>
/// Glazes the greenhouse with the run's panes, each an entity of its own, so
/// each is sorted and drawn on its own. More panes are smaller ones: the
/// glass covers the same.
/// </summary>
[System(Phases.Update)]
public sealed class Panes : GameSystem
{
    // As make_glass.py has them: half the length and width, the walls' and the ridge's heights.
    private const float X = 6, Z = 3, Wall = 2.5f, Ridge = 4;
    private const float Gap = 0.005f;

    // make_glass.py's Pane, in the project's Always Include.
    private static readonly AssetId _pane = new(new Guid("61a55000-0195-4000-8000-000000000020"));

    private readonly List<Entity> _panes = [];

    /// <summary>Whether the current run's panes are there.</summary>
    internal static bool Ready => _added == BenchRun.Index;

    private static int _added;

    public override void Start(FrameContext context)
    {
        BenchSettings.Read(context.GameArguments);
        BenchRun.Reset();
        _added = -1;
        _panes.Clear();
    }

    public override void Run(FrameContext context)
    {
        if (Ready)
        {
            return;
        }
        World world = context.World;
        foreach (Entity pane in _panes)
        {
            world.Destroy(pane);
        }
        _panes.Clear();
        int count = BenchSettings.Panes[BenchRun.Index];
        // Each step up cuts every pane in four.
        int cut = count switch { 0 => 0, 250 => 1, 1000 => 2, _ => 4 };
        foreach (int s in (int[])[-1, 1])
        {
            Glaze(world, new(-X, 0, s * Z), new(2 * X, 0, 0), new(0, Wall, 0), 15 * cut, 3 * cut);
            Glaze(world, new(s * X, 0, -Z), new(0, 0, 2 * Z), new(0, Wall, 0), 8 * cut, 3 * cut);
            Glaze(world, new(-X, Wall, s * Z), new(2 * X, 0, 0), new(0, Ridge - Wall, -s * Z), 14 * cut, 4 * cut);
        }
        _added = BenchRun.Index;
    }

    // One flat part: from a corner, along and up it, in so many panes.
    private void Glaze(World world, Vector3 corner, Vector3 along, Vector3 up, int columns, int rows)
    {
        Vector3 x = Vector3.Normalize(along), y = Vector3.Normalize(up), z = Vector3.Cross(x, y);
        Quaternion rotation = Quaternion.CreateFromRotationMatrix(new Matrix4x4(
            x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1));
        for (int i = 0; i < columns * rows; ++i)
        {
            Entity pane = world.CreateEntity(Components.Of<LocalTransform>(), Components.Of<MeshInstance>());
            world.Set(pane, new LocalTransform
            {
                Position = corner + along * ((i % columns + 0.5f) / columns) + up * ((i / columns + 0.5f) / rows),
                Rotation = rotation,
                Scale = new Vector3(along.Length() / columns - Gap, up.Length() / rows - Gap, 1),
            });
            world.Set(pane, new MeshInstance { Model = _pane, Mesh = 0 });
            _panes.Add(pane);
        }
    }
}
