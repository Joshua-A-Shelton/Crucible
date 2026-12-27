using System.Numerics;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Render;
using Crucible.Scenes;

namespace CrowdBench;

/// <summary>
/// Moves the camera by the run's frame, not the clock: 40 m among the
/// figures at head height, a stop, then up and back until all of them are
/// in view. When only looking, it goes by the clock instead.
/// </summary>
[System(Phases.Update)]
public sealed class Viewpoint : GameSystem
{
    /// <summary>The frames it stands still for.</summary>
    internal static (int From, int To) Still => (BenchSettings.Frames * 5 / 9, BenchSettings.Frames * 6 / 9);

    // When only looking: seconds walking, standing, rising, and looking down.
    private const float Stroll = 40 / 1.4f, Stand = 6, Climb = 8, Above = 8;

    private Query? _cameras;

    public override void Start(FrameContext context) =>
        _cameras = context.World.CreateQuery([Components.Of<Camera>(), Components.Of<LocalTransform>()]);

    public override void Run(FrameContext context)
    {
        int frame = Math.Max(0, BenchRun.Frame);
        (int still, int rise) = Still;
        float walk = Math.Min(1, frame / (float)still);
        float climb = frame <= rise ? 0 : Math.Min(1, (frame - rise) / (float)(BenchSettings.Frames - rise));
        if (BenchSettings.Report is null)
        {
            float seconds = (float)(BenchRun.Seconds % (Stroll + Stand + Climb + Above));
            walk = Math.Min(1, seconds / Stroll);
            climb = Math.Clamp((seconds - Stroll - Stand) / Climb, 0, 1);
        }
        climb = climb * climb * (3 - 2 * climb);

        Vector2 at = Path(walk), ahead = Vector2.Normalize(Path(walk + 0.01f) - at);
        Vector3 position = Vector3.Lerp(new Vector3(at.X, 1.7f, at.Y), new Vector3(0, 52, -56), climb);
        Vector3 target = Vector3.Lerp(new Vector3(at.X + ahead.X * 10, 1.2f, at.Y + ahead.Y * 10), new Vector3(0, 0, -4), climb);
        Vector3 toward = Vector3.Normalize(target - position);
        // Yaw from +Z, then pitched down (about X, left-handed).
        Quaternion rotation =
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(toward.X, toward.Z)) *
            Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.Asin(toward.Y));
        Place place = new() { Position = position, Rotation = rotation };
        _cameras?.ForEachChunk(ref place);
    }

    public override void Stop(FrameContext context) => _cameras?.Dispose();

    private static Vector2 Path(float t) => new(-20 + 40 * t, 8 * MathF.Sin(MathF.PI * 1.5f * t));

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
