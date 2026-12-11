using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Crucible.Scenes;

namespace Crucible.Physics2D;

/// <summary>
/// A CharacterController2D saved before ADR 0159 had its own radius, height
/// (between its caps above the step height), layers, and mask: read, they
/// become its CapsuleCollider2D (its height from end to end, reaching down
/// to the feet as its body did, with that body's friction) and Kinematic
/// RigidBody2D.
/// </summary>
internal static class CharacterController2DUpgrade
{
    internal const string SavedName = "Crucible.Physics2D.CharacterController2D";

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
        float full = height + 2 * radius;
        companions["Crucible.Physics2D.CapsuleCollider2D"] = new JsonObject
        {
            ["Radius"] = radius,
            ["Height"] = full,
            ["Offset"] = new JsonArray(0, full / 2),
            // Box2D's default, which its own capsule had.
            ["Friction"] = 0.6f,
            ["Restitution"] = 0,
            ["IsTrigger"] = false,
        };
        companions["Crucible.Physics2D.RigidBody2D"] = new JsonObject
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
    // included), in the editor and in games alike.
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void AddUpgrade() => Scene.AddComponentUpgrade(SavedName, Upgrade);
}
