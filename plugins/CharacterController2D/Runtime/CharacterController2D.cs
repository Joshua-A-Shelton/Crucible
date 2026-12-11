using System.Numerics;
using Crucible.Ecs;
using Crucible.Physics;
using Crucible.Serialization;
using CharacterApi = Crucible.Physics2D.Controller.Api;

namespace Crucible.Physics2D;

/// <summary>
/// A 2D character the game moves with <see cref="Move"/> (ADR 0094, 0159),
/// sliding along what it hits, stepping over what's lower than its step
/// height, and falling; its entity's position is its feet. Its body is a
/// Kinematic <see cref="RigidBody2D"/> (its layers and mask) and a
/// <see cref="CapsuleCollider2D"/> (its size) beside it, which the editor
/// adds with it. Characters block each other unless their layers and masks
/// say otherwise.
/// </summary>
[System.ComponentModel.Category("Physics/2D"), System.ComponentModel.Description("Walks a 2D character over the ground and up steps and slopes.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("footprints")]
public partial struct CharacterController2D
{
    public CharacterController2D()
    {
        StepHeight = 0.3f;
        SlopeLimit = 0.785f; // 45 degrees
        GravityScale = 1;
        StepSmoothing = 0.1f;
    }

    /// <summary>
    /// Moves a character by <paramref name="displacement"/> over
    /// <paramref name="seconds"/>: sliding, stepping, falling under gravity,
    /// pushing dynamic bodies; writes its Transform2D. An entity without a
    /// CharacterController2D and its body just moves.
    /// </summary>
    public static CharacterMove2D Move(World world, Entity character, Vector2 displacement, float seconds) =>
        CharacterApi.MoveCharacter(Live(world), character, displacement, seconds);

    /// <summary>Sets a character's speed up (a jump), off the ground from its next move.</summary>
    public static void Launch(World world, Entity character, float upwardSpeed) =>
        CharacterApi.LaunchCharacter(Live(world), character, upwardSpeed);

    private static WorldHandle Live(World world) =>
        world.Handle.IsNull ? throw new ObjectDisposedException(nameof(World)) : world.Handle;

    /// <summary>A CapsuleCollider2D for a character: a radius, and a height from end to end; its feet at the entity's origin.</summary>
    public static CapsuleCollider2D Capsule(float radius, float height) => new()
    {
        Radius = radius,
        Height = height,
        Offset = new Vector2(0, height / 2),
    };

    /// <summary>A character's Kinematic RigidBody2D, on <paramref name="layers"/>, colliding with <paramref name="mask"/>.</summary>
    public static RigidBody2D Body(uint layers = 1, uint mask = uint.MaxValue) => new()
    {
        Kind = BodyKind.Kinematic,
        Layers = layers,
        Mask = mask,
    };
}
