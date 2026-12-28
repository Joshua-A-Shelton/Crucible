using System.Numerics;
using Crucible.Ecs;
using Crucible.Serialization;
using Crucible.Scenes;
using CharacterApi = Crucible.Physics.Controller.Api;

namespace Crucible.Physics;

/// <summary>
/// A character the game moves with <see cref="Move"/> (ADR 0091, 0156),
/// sliding along what it hits, stepping over what's lower than its step
/// height, and falling; its entity's position is its feet. Its body is a
/// Kinematic <see cref="RigidBody"/> (its layers and mask) and a capsule
/// <see cref="Collider"/> (its size) beside it, which the editor adds with it.
/// </summary>
[System.ComponentModel.Category("Physics"), System.ComponentModel.Description("Walks a character over the ground and up steps and slopes.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("footprints")]
public partial struct CharacterController
{
    public CharacterController()
    {
        StepHeight = 0.3f;
        SlopeLimit = 0.785f; // 45 degrees
        GravityScale = 1;
        StepSmoothing = 0.1f;
    }

    /// <summary>
    /// Moves a character by <paramref name="displacement"/> over
    /// <paramref name="seconds"/>: sliding, stepping, falling under gravity,
    /// pushing dynamic bodies; writes its LocalTransform. An entity without a
    /// CharacterController and its body just moves.
    /// </summary>
    public static CharacterMove Move(World world, Entity character, Vector3 displacement, float seconds) =>
        CharacterApi.MoveCharacter(Live(world), character, displacement, seconds);

    /// <summary>
    /// Moves many characters at once, each by its own displacement: the same
    /// as <see cref="Move"/> on each in turn, worked out on every core.
    /// <paramref name="results"/>, if given, takes how each went.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The lists' lengths don't match, or a character is listed twice;
    /// nothing has moved.
    /// </exception>
    public static void MoveAll(World world, ReadOnlySpan<Entity> characters, ReadOnlySpan<Vector3> displacements,
        float seconds, Span<CharacterMove> results = default)
    {
        if (characters.Length != displacements.Length)
        {
            throw new ArgumentException(
                $"{characters.Length} characters but {displacements.Length} displacements: each character needs its own",
                nameof(displacements));
        }
        if (!results.IsEmpty && results.Length < characters.Length)
        {
            throw new ArgumentException($"{characters.Length} characters but room for {results.Length} results",
                nameof(results));
        }
        Entity twice = CharacterApi.MoveAll(Live(world), characters, displacements, seconds, results);
        if (!twice.IsNull)
        {
            throw new ArgumentException($"entity {twice.Value} is listed twice: a character moves once in a call",
                nameof(characters));
        }
    }

    /// <summary>Sets a character's speed up (a jump), off the ground from its next move.</summary>
    public static void Launch(World world, Entity character, float upwardSpeed) =>
        CharacterApi.LaunchCharacter(Live(world), character, upwardSpeed);

    private static WorldHandle Live(World world) =>
        world.Handle.IsNull ? throw new ObjectDisposedException(nameof(World)) : world.Handle;

    /// <summary>A CapsuleCollider for a character: a radius, and a height from end to end; its feet at the entity's origin.</summary>
    public static CapsuleCollider Capsule(float radius, float height) => new()
    {
        Radius = radius,
        Height = height,
        Offset = new Vector3(0, height / 2, 0),
    };

    /// <summary>A character's Kinematic RigidBody, on <paramref name="layers"/>, colliding with <paramref name="mask"/>.</summary>
    public static RigidBody Body(uint layers = 1, uint mask = uint.MaxValue) => new()
    {
        Kind = BodyKind.Kinematic,
        Layers = layers,
        Mask = mask,
    };
}
