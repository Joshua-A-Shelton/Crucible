using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Crucible.Scenes;

namespace Crucible.Physics2D;

/// <summary>
/// Scenes and prefabs saved before ADR 0159 had one Collider2D with a Shape:
/// read, it becomes the collider of its shape, its size in that shape's
/// words (a capsule's height now includes its ends); one of shape Outlines
/// (or Tilemap, its older name) becomes the Tilemaps plugin's
/// TilemapCollider2D.
/// </summary>
internal static class Collider2DUpgrade
{
    internal const string OldName = "Crucible.Physics2D.Collider2D";
    internal const string TilemapColliderName = "Crucible.Tilemaps.TilemapCollider2D";

    internal static bool Upgrade(JsonObject component, IDictionary<string, JsonObject> companions)
    {
        string shape = component["Shape"] is JsonValue value && value.TryGetValue(out string? name) ? name : "Box";
        // The old defaults: a 1 m box; friction 0.5.
        JsonArray size = component["Size"] as JsonArray ?? [1, 1];
        float x = Number(size, 0, 1), y = Number(size, 1, 1);
        JsonObject made = shape switch
        {
            "Circle" => new JsonObject { ["Radius"] = x },
            "Capsule" => new JsonObject { ["Radius"] = x, ["Height"] = y + 2 * x },
            "Polygon" => new JsonObject
            {
                ["Points"] = component["Points"]?.DeepClone(),
                ["PointCount"] = component["PointCount"]?.DeepClone() ?? 0,
            },
            "Chain" => new JsonObject { ["Chain"] = component["Chain"]?.DeepClone() },
            "Outlines" or "Tilemap" => [],
            _ => new JsonObject { ["Size"] = size.DeepClone() },
        };
        if (shape is not ("Polygon" or "Outlines" or "Tilemap"))
        {
            made["Offset"] = component["Offset"]?.DeepClone() ?? new JsonArray(0, 0);
        }
        made["Friction"] = component["Friction"]?.DeepClone() ?? 0.5f;
        made["Restitution"] = component["Restitution"]?.DeepClone() ?? 0;
        if (shape is not ("Chain" or "Outlines" or "Tilemap"))
        {
            made["IsTrigger"] = component["IsTrigger"]?.DeepClone() ?? false;
        }
        foreach (string key in made.Where(entry => entry.Value is null).Select(entry => entry.Key).ToList())
        {
            made.Remove(key);
        }
        companions[shape switch
        {
            "Circle" or "Capsule" or "Polygon" or "Chain" => $"Crucible.Physics2D.{shape}Collider2D",
            "Outlines" or "Tilemap" => TilemapColliderName,
            _ => "Crucible.Physics2D.BoxCollider2D",
        }] = made;
        component.Clear(); // replaced
        return true;
    }

    private static float Number(JsonArray list, int index, float fallback) =>
        index < list.Count && list[index] is JsonValue value && value.TryGetValue(out double number) ? (float)number : fallback;

    // Before anything in the assembly runs, in the editor and in games alike
    // (as the Physics plugin's ColliderUpgrade, ADR 0157).
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void AddUpgrade() => Scene.AddComponentUpgrade(OldName, Upgrade);
}
