using System.Numerics;
using Crucible.Ecs;
using Crucible.Loop;

namespace PhysicsBench;

/// <summary>
/// Walks every character round its ring each frame (gravity included),
/// pushing the bodies in its way: the character controller's work, timed.
/// </summary>
[System(Phases.Update)]
public sealed class BenchRunners : GameSystem
{
    private const float Speed = 2.5f; // meters a second

    public override void Run(FrameContext context)
    {
        World world = context.World;
        float seconds = (float)context.DeltaSeconds;
        foreach (Entity runner in BenchSpawner.Runners)
        {
            Vector3 at = world.Read<Crucible.Scenes.LocalTransform>(runner).Position;
            Vector3 flat = new(at.X, 0, at.Z);
            float radius = flat.Length();
            // Round the middle, counterclockwise; from the very middle, out.
            Vector3 along = radius > 0.01f ? new Vector3(-flat.Z, 0, flat.X) / radius : Vector3.UnitX;
            Crucible.Physics.CharacterController.Move(world, runner, along * (Speed * seconds), seconds);
        }
    }
}
