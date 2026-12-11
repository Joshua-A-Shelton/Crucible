using Crucible.Scenes;

namespace Crucible.Tests.Physics2DPlugin;

// Scenes and prefabs saved before ADR 0159: one Collider2D with a Shape,
// read as the collider of its shape (Collider2DUpgrade).
public class Collider2DUpgradeTests
{
    [Before(Class)]
    public static void Register() => PluginSetup.Start();

    private static SceneFile Read(string entities) =>
        SceneFile.Parse(System.Text.Encoding.UTF8.GetBytes($$"""{ "Entities": [ {{entities}} ] }"""));

    private static string Only(SceneFile file, int root)
    {
        ComponentJson component = file.Roots[root].Components.Single();
        return $"{component.Name} {System.Text.Encoding.UTF8.GetString(component.Json.Span)}";
    }

    [Test]
    public async Task AnOldCollider2DBecomesItsShapesComponent()
    {
        SceneFile file = Read("""
            { "Id": "2c0c0c0c0c0c0c01", "Components": { "Crucible.Physics2D.Collider2D": { "Shape": "Box", "Size": [2, 1], "IsTrigger": true } } },
            { "Id": "2c0c0c0c0c0c0c02", "Components": { "Crucible.Physics2D.Collider2D": { "Shape": "Circle", "Size": [0.25, 0], "Friction": 0.1 } } },
            { "Id": "2c0c0c0c0c0c0c03", "Components": { "Crucible.Physics2D.Collider2D": { "Shape": "Capsule", "Size": [0.25, 1], "Offset": [0, 1] } } },
            { "Id": "2c0c0c0c0c0c0c04", "Components": { "Crucible.Physics2D.Collider2D": { "Shape": "Polygon", "Points": [[0, 0], [1, 0], [0, 1]], "PointCount": 3 } } },
            { "Id": "2c0c0c0c0c0c0c05", "Components": { "Crucible.Physics2D.Collider2D": { "Shape": "Chain", "Chain": "56dc8cab-d989-4bc0-87bf-f2754d45a10a", "IsTrigger": true } } },
            { "Id": "2c0c0c0c0c0c0c06", "Components": { "Crucible.Physics2D.Collider2D": {} } }
            """);
        await Assert.That(Only(file, 0)).IsEqualTo(
            """Crucible.Physics2D.BoxCollider2D {"Size":[2,1],"Offset":[0,0],"Friction":0.5,"Restitution":0,"IsTrigger":true}""");
        await Assert.That(Only(file, 1)).IsEqualTo(
            """Crucible.Physics2D.CircleCollider2D {"Radius":0.25,"Offset":[0,0],"Friction":0.1,"Restitution":0,"IsTrigger":false}""");
        // A capsule's height now includes its ends.
        await Assert.That(Only(file, 2)).IsEqualTo(
            """Crucible.Physics2D.CapsuleCollider2D {"Radius":0.25,"Height":1.5,"Offset":[0,1],"Friction":0.5,"Restitution":0,"IsTrigger":false}""");
        await Assert.That(Only(file, 3)).IsEqualTo(
            """Crucible.Physics2D.PolygonCollider2D {"Points":[[0,0],[1,0],[0,1]],"PointCount":3,"Friction":0.5,"Restitution":0,"IsTrigger":false}""");
        // A chain never was a trigger.
        await Assert.That(Only(file, 4)).IsEqualTo(
            """Crucible.Physics2D.ChainCollider2D {"Chain":"56dc8cab-d989-4bc0-87bf-f2754d45a10a","Offset":[0,0],"Friction":0.5,"Restitution":0}""");
        // The old defaults: a 1 m box.
        await Assert.That(Only(file, 5)).StartsWith("""Crucible.Physics2D.BoxCollider2D {"Size":[1,1]""");
    }

    [Test]
    public async Task ATilemapColliderBecomesATilemapCollider2D()
    {
        // Outlines (ADR 0138), and Tilemap, its name before that.
        SceneFile file = Read("""
            { "Id": "2c0c0c0c0c0c0c11", "Components": { "Crucible.Physics2D.Collider2D": { "Shape": "Outlines", "Size": [1, 1], "Friction": 0.2, "Restitution": 0.1 } } },
            { "Id": "2c0c0c0c0c0c0c12", "Components": { "Crucible.Physics2D.Collider2D": { "Shape": "Tilemap" } } }
            """);
        await Assert.That(Only(file, 0)).IsEqualTo("""Crucible.Tilemaps.TilemapCollider2D {"Friction":0.2,"Restitution":0.1}""");
        await Assert.That(Only(file, 1)).IsEqualTo("""Crucible.Tilemaps.TilemapCollider2D {"Friction":0.5,"Restitution":0}""");
    }
}
