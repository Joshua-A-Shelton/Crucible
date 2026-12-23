using System.Numerics;
using Crucible.Ecs;
using Crucible.Foliage;
using Crucible.Loop;
using Crucible.Scenes;

namespace ForestBench;

/// <summary>
/// Figures pacing to and fro beside the camera's path, each with a Trampler,
/// so the grass parts around them and stands up behind. They move by the
/// clock, as the grass recovers, so a trail is as long at any frame rate.
/// </summary>
[System(Phases.Update)]
public sealed class Wanderers : GameSystem
{
    // Where along the camera's path each one's beat is centered; the last
    // are ahead of where it stops.
    private static readonly float[] _beats = [0.15f, 0.4f, 0.6f, 0.85f, 1.06f, 1.14f];

    // Half a beat's length, in the path's own measure (40 m to 1): 3 m.
    private const float HalfBeat = 0.075f, Speed = 1.4f / 40;

    private readonly List<Entity> _figures = [];
    private Query? _models;
    private double _seconds;

    public override void Start(FrameContext context) =>
        _models = context.World.CreateQuery([Components.Of<ForestModels>()]);

    public override void Run(FrameContext context)
    {
        if (!BenchSettings.Wanderers || _models is null)
        {
            return;
        }
        if (_figures.Count == 0)
        {
            Find find = new() { Found = [] };
            _models.ForEachChunk(ref find);
            if (find.Found.Count == 0)
            {
                return; // the scene isn't there yet
            }
            ForestModels models = context.World.Read<ForestModels>(find.Found[0]);
            foreach (float _ in _beats)
            {
                Entity figure = context.World.CreateEntity(Components.Of<LocalTransform>(), Components.Of<MeshInstance>(), Components.Of<Trampler>());
                context.World.Set(figure, new MeshInstance { Model = models.Wanderer });
                context.World.Set(figure, new Trampler());
                _figures.Add(figure);
            }
        }
        _seconds += context.DeltaSeconds;
        for (int i = 0; i < _figures.Count; ++i)
        {
            // There and back, each from its own place in the beat.
            float walked = (float)((_seconds * Speed / (2 * HalfBeat) + i * 0.37) % 2);
            float along = walked < 1 ? walked : 2 - walked;
            float t = _beats[i] + (along * 2 - 1) * HalfBeat;
            Vector2 ahead = Vector2.Normalize(Flight.Path(t + 0.01f) - Flight.Path(t));
            Vector2 at = Flight.Path(t) + new Vector2(-ahead.Y, ahead.X) * (i % 2 == 0 ? 1.6f : -1.6f);
            Vector2 facing = walked < 1 ? ahead : -ahead;
            context.World.Set(_figures[i], new LocalTransform
            {
                Position = new Vector3(at.X, Ground.Height(at.X, at.Y), at.Y),
                Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(facing.X, facing.Y)),
                Scale = Vector3.One,
            });
        }
    }

    public override void Stop(FrameContext context) => _models?.Dispose();

    private struct Find : IChunkJob
    {
        public List<Entity> Found;

        public readonly void Execute(in ChunkView chunk) => Found.AddRange(chunk.Entities);
    }
}
