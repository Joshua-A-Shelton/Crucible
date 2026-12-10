using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Crucible.Scenes;

namespace Crucible.Physics;

/// <summary>
/// Scenes and prefabs saved before ADR 0157 had one Collider with a Shape:
/// read, it becomes the collider of its shape, its size in that shape's
/// words (a capsule's height now includes its ends).
/// </summary>
internal static class ColliderUpgrade
{
    internal const string OldName = "Crucible.Physics.Collider";

    internal static bool Upgrade(JsonObject component, IDictionary<string, JsonObject> companions)
    {
        string shape = component["Shape"] is JsonValue value && value.TryGetValue(out string? name) ? name : "Box";
        // The old defaults: a 1 m box; friction 0.5.
        JsonArray size = component["Size"] as JsonArray ?? [1, 1, 1];
        float x = Number(size, 0, 1), y = Number(size, 1, 1);
        JsonObject made = shape switch
        {
            "Sphere" => new JsonObject { ["Radius"] = x },
            "Capsule" => new JsonObject { ["Radius"] = x, ["Height"] = y + 2 * x },
            "Mesh" or "Convex" => new JsonObject
            {
                ["Mesh"] = component["Mesh"]?.DeepClone(),
                ["MeshIndex"] = component["MeshIndex"]?.DeepClone() ?? 0,
                ["GenerateIfMissing"] = component["GenerateIfMissing"]?.DeepClone() ?? false,
            },
            _ => new JsonObject { ["Size"] = size.DeepClone() },
        };
        if (shape != "Mesh")
        {
            made["Offset"] = component["Offset"]?.DeepClone() ?? new JsonArray(0, 0, 0);
        }
        made["Friction"] = component["Friction"]?.DeepClone() ?? 0.5f;
        made["Restitution"] = component["Restitution"]?.DeepClone() ?? 0;
        made["IsTrigger"] = component["IsTrigger"]?.DeepClone() ?? false;
        if (made["Mesh"] is null)
        {
            made.Remove("Mesh");
        }
        string kind = shape is "Sphere" or "Capsule" or "Mesh" or "Convex" ? shape : "Box";
        companions[$"Crucible.Physics.{kind}Collider"] = made;
        component.Clear(); // replaced
        return true;
    }

    private static float Number(JsonArray list, int index, float fallback) =>
        index < list.Count && list[index] is JsonValue value && value.TryGetValue(out double number) ? (float)number : fallback;

    // Before anything in the assembly runs, in the editor and in games alike
    // (as the CharacterController plugin's upgrade, ADR 0156).
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void AddUpgrade() => Scene.AddComponentUpgrade(OldName, Upgrade);
}
