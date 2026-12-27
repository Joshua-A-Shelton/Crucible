using System.Numerics;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Render;
using Crucible.Scenes;

namespace SponzaBench;

/// <summary>
/// Moves the camera by the run's frame, not the clock: the length of the
/// courtyard at head height, a stop, then up to the upper floor's height,
/// turning to look back along the building. When only looking, it goes by the
/// clock instead.
/// </summary>
[System(Phases.Update)]
public sealed class Viewpoint : GameSystem
{
    /// <summary>The frames it stands still for.</summary>
    internal static (int From, int To) Still => (BenchSettings.Frames * 5 / 9, BenchSettings.Frames * 6 / 9);

    // When only looking: seconds walking, standing, rising, and looking back.
    private const float Stroll = 16 / 1.4f, Stand = 4, Climb = 6, Above = 6;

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

        // Beside the middle, where the hangings are, swaying a little as it goes.
        Vector3 position = new(-10 + 16 * walk, 1.7f + 4.6f * climb, 0.6f * MathF.Sin(MathF.Tau * walk));
        // Looks ahead, and by the walk's end and while rising turns about to where it came from.
        float turn = MathF.PI * climb;
        Vector3 target = position + new Vector3(MathF.Cos(turn), 0.05f - 0.25f * climb, MathF.Sin(turn));
        Vector3 toward = Vector3.Normalize(target - position);
        // Yaw from +Z, then pitched down (about X, left-handed).
        Quaternion rotation =
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(toward.X, toward.Z)) *
            Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.Asin(toward.Y));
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
