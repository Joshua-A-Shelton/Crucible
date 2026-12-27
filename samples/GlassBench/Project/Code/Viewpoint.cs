using System.Numerics;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Render;
using Crucible.Scenes;

namespace GlassBench;

/// <summary>
/// Moves the camera by the run's frame, not the clock: once round the
/// greenhouse at head height, looking at its middle, so what's in front of
/// what keeps changing. When only looking, it goes by the clock instead.
/// </summary>
[System(Phases.Update)]
public sealed class Viewpoint : GameSystem
{
    private const float Radius = 11, Height = 1.7f;

    // When only looking: seconds once round.
    private const float Lap = 30;

    private Query? _cameras;

    public override void Start(FrameContext context) =>
        _cameras = context.World.CreateQuery([Components.Of<Camera>(), Components.Of<LocalTransform>()]);

    public override void Run(FrameContext context)
    {
        float round = BenchSettings.Report is null
            ? (float)(BenchRun.Seconds % Lap / Lap)
            : Math.Max(0, BenchRun.Frame) / (float)BenchSettings.Frames;
        // Counterclockwise from above, where X is right and Z up the page.
        (float sin, float cos) = MathF.SinCos(MathF.Tau * round);
        Vector3 position = new(Radius * cos, Height, Radius * sin);
        Quaternion rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(-cos, -sin));
        Place place = new() { Position = position, Rotation = rotation };
        _cameras?.ForEachChunk(ref place);
    }

    public override void Stop(FrameContext context) => _cameras?.Dispose();

    private struct Place : IChunkJob
    {
        public Vector3 Position;
        public Quaternion Rotation;

        public readonly void Execute(in ChunkView chunk)
        {
            foreach (ref LocalTransform transform in chunk.Write<LocalTransform>())
            {
                transform.Position = Position;
                transform.Rotation = Rotation;
            }
        }
    }
}
