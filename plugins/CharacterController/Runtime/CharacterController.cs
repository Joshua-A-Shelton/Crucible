using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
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

    /// <summary>Sets a character's speed up (a jump), off the ground from its next move.</summary>
    public static void Launch(World world, Entity character, float upwardSpeed) =>
        CharacterApi.LaunchCharacter(Live(world), character, upwardSpeed);

    private static WorldHandle Live(World world) =>
        world.Handle.IsNull ? throw new ObjectDisposedException(nameof(World)) : world.Handle;

    /// <summary>A capsule Collider for a character: a radius, and a height between its caps' centers; its feet at the entity's origin.</summary>
    public static Collider Capsule(float radius, float height) => new()
    {
        Shape = ShapeKind.Capsule,
        Size = new Vector3(radius, height, 0),
        Offset = new Vector3(0, radius + height / 2, 0),
    };

    /// <summary>A character's Kinematic RigidBody, on <paramref name="layers"/>, colliding with <paramref name="mask"/>.</summary>
    public static RigidBody Body(uint layers = 1, uint mask = uint.MaxValue) => new()
    {
        Kind = BodyKind.Kinematic,
        Layers = layers,
        Mask = mask,
    };

    internal const string SavedName = "Crucible.Physics.CharacterController";

    // A controller saved before ADR 0156 had its own radius, height (between
    // its caps above the step height), layers, and mask: they become its
    // capsule Collider and Kinematic RigidBody, the capsule reaching down to
    // the feet as its body did.
    internal static bool Upgrade(JsonObject component, IDictionary<string, JsonObject> companions)
    {
        if (!component.ContainsKey("Radius") && !component.ContainsKey("Height") &&
            !component.ContainsKey("Layers") && !component.ContainsKey("Mask"))
        {
            return false;
        }
        float radius = (float)Number(component, "Radius", 0.4);
        float height = (float)(Number(component, "Height", 1) + Number(component, "StepHeight", 0.3));
        uint layers = (uint)Number(component, "Layers", 1);
        uint mask = (uint)Number(component, "Mask", uint.MaxValue);
        foreach (string gone in (string[])["Radius", "Height", "Layers", "Mask"])
        {
            component.Remove(gone);
        }
        companions["Crucible.Physics.Collider"] = new JsonObject
        {
            ["Shape"] = "Capsule",
            ["Size"] = new JsonArray(radius, height, 0),
            ["Offset"] = new JsonArray(0, radius + height / 2, 0),
        };
        companions["Crucible.Physics.RigidBody"] = new JsonObject
        {
            ["Kind"] = "Kinematic",
            ["Layers"] = layers,
            ["Mask"] = mask,
        };
        return true;
    }

    private static double Number(JsonObject json, string name, double fallback) =>
        json[name] is JsonValue value && value.TryGetValue(out double number) ? number : fallback;

    // Before anything in the assembly runs (its component registration
    // included), in the editor and in games alike: a plugin's runtime has no
    // start of its own, and scenes are read once the plugins' components are
    // registered.
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void AddUpgrade() => Scene.AddComponentUpgrade(SavedName, Upgrade);
}
