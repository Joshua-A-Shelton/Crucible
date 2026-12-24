using System.Numerics;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Render;
using Crucible.Scenes;

namespace EffectsBench;

/// <summary>
/// Stands the camera where everything is in view, for the run's first half,
/// then a few steps from a campfire, where smoke fills much of the picture:
/// few large particles over one another cost the GPU more than many small
/// ones. When only looking, it goes between the two by the clock.
/// </summary>
[System(Phases.BeginFrame)]
public sealed class Viewpoint : GameSystem
{
    /// <summary>The first frame close up.</summary>
    internal static int Near => BenchSettings.Frames / 2;

    /// <summary>Which way the camera faces, for the entities to face it.</summary>
    internal static Quaternion Rotation { get; private set; } = Quaternion.Identity;

    private Query? _cameras;

    public override void Start(FrameContext context)
    {
        // The first of the benchmark's systems.
        BenchSettings.Read(context.GameArguments);
        BenchRun.Reset();
        _cameras = context.World.CreateQuery([Components.Of<Camera>(), Components.Of<LocalTransform>()]);
    }

    public override void Run(FrameContext context)
    {
        float near = BenchRun.Frame >= Near ? 1 : 0;
        if (BenchSettings.Report is null)
        {
            // Ten seconds at each, and three on the way.
            float seconds = (float)(BenchRun.Seconds % 26);
            near = seconds < 13 ? Math.Clamp((seconds - 10) / 3, 0, 1) : Math.Clamp((26 - seconds) / 3, 0, 1);
            near = near * near * (3 - 2 * near);
        }
        Vector3 position = Vector3.Lerp(new Vector3(0, 5, -21), new Vector3(0.6f, 1.5f, -3.2f), near);
        Vector3 ahead = Vector3.Normalize(Vector3.Lerp(new Vector3(0, 1.5f, 0), new Vector3(0.4f, 1.9f, 0), near) - position);
        // Yaw from +Z, then pitched (about X, left-handed).
        Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(ahead.X, ahead.Z)) *
            Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.Asin(ahead.Y));
        Place place = new() { Position = position, Rotation = Rotation };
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
