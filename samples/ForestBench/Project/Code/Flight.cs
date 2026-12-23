using System.Numerics;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Render;
using Crucible.Scenes;

namespace ForestBench;

/// <summary>
/// Moves the camera by the run's frame, not the clock, so every machine
/// draws the same frames: 40 m through the trees at head height, a stop,
/// then a climb over the treetops looking down. When only looking, it goes
/// by the clock instead: a stroll, and a longer stop among the figures.
/// </summary>
[System(Phases.Update)]
public sealed class Flight : GameSystem
{
    /// <summary>The frames it stands still for.</summary>
    internal static (int From, int To) Still => (BenchSettings.Frames * 5 / 9, BenchSettings.Frames * 6 / 9);

    // When only looking: seconds walking, at the figures' pace, then standing, then climbing.
    private const float Stroll = 40 / 1.4f, Stand = 12, Climb = 8;

    private Query? _cameras;

    public override void Start(FrameContext context) =>
        _cameras = context.World.CreateQuery([Components.Of<Camera>(), Components.Of<LocalTransform>()]);

    public override void Run(FrameContext context)
    {
        int frame = Math.Max(0, BenchRun.Frame);
        (int still, int rise) = Still;
        float walk = Math.Min(1, frame / (float)still);
        float climb = frame <= rise ? 0 : Math.Min(1, (frame - rise) / (float)(BenchSettings.Frames - rise));
        float down = 0.08f, height = 1.7f;
        if (BenchSettings.Report is null)
        {
            float seconds = (float)(BenchRun.Looked % (Stroll + Stand + Climb));
            walk = Math.Min(1, seconds / Stroll);
            climb = Math.Max(0, (seconds - Stroll - Stand) / Climb);
            // Up a little and looking down where it stops, at the grass around the figures' feet.
            float lean = Math.Clamp((seconds - Stroll) / 2, 0, 1);
            lean = lean * lean * (3 - 2 * lean);
            down = 0.3f + lean * 0.25f;
            height += lean * 1.1f;
        }
        climb = climb * climb * (3 - 2 * climb);

        Vector2 at = Path(walk), ahead = Vector2.Normalize(Path(walk + 0.01f) - at);
        at += ahead * climb * 15;
        Vector3 position = new(at.X, Ground.Height(at.X, at.Y) + height + climb * 20, at.Y);
        // Yaw from +Z toward the path, then pitched down (about X, left-handed).
        Quaternion rotation =
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(ahead.X, ahead.Y)) *
            Quaternion.CreateFromAxisAngle(Vector3.UnitX, down + climb * 0.4f);
        Place place = new() { Position = position, Rotation = rotation };
        _cameras?.ForEachChunk(ref place);
    }

    public override void Stop(FrameContext context) => _cameras?.Dispose();

    // As make_forest.py's path(), which keeps trees off it.
    internal static Vector2 Path(float t) => new(-20 + 40 * t, 8 * MathF.Sin(MathF.PI * 1.5f * t));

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
