using System.Numerics;
using Crucible.Ecs;
using Crucible.Scenes;
using Crucible.Serialization;
using Crucible.Tilemaps;

namespace Crucible.Tests.Tilemaps;

// The plugin's components (ADR 0108, 0138), moved out of the engine.
public class TilemapComponentTests
{
    [Test]
    public async Task ANewTilemapIsWhiteAndPicksImportedMaps()
    {
        await Assert.That(new Tilemap().Tint).IsEqualTo(Vector4.One);
        SerializedField? map = Tilemap.SerializedFields.FirstOrDefault(field => field.Name == "Map");
        await Assert.That(map?.AssetKinds.SequenceEqual([".crtmap"])).IsTrue();
    }

    // A scene saved before the move (ADR 0138): the engine's names for the
    // components, and the collider's shape as Tilemap (now a
    // TilemapCollider2D, ADR 0159).
    private const string OldScene = """
        {
          "$guid": "3efc437e-d62b-40bd-9267-ef0a8e51776b",
          "Entities": [
            {
              "Id": "62973dce4e154918",
              "Components": {
                "Crucible.Render2D.TilemapLayers": { "Map": "56794624-b7e4-4ea3-9ccc-478901deb17a" },
                "Crucible.Scenes.Transform2D": { "Position": [0, 0], "Angle": 0, "Scale": [1, 1], "Depth": 0 }
              },
              "Children": [
                {
                  "Id": "05508cac36bef5f4",
                  "Components": {
                    "Crucible.Physics2D.Collider2D": { "Shape": "Tilemap", "Size": [1, 1], "Offset": [0, 0] },
                    "Crucible.Render2D.Tilemap": { "Map": "56794624-b7e4-4ea3-9ccc-478901deb17a", "Layer": 2, "OrderInLayer": 1 },
                    "Crucible.Scenes.Transform2D": { "Position": [0, 0], "Angle": 0, "Scale": [1, 1], "Depth": 0 }
                  }
                }
              ]
            }
          ]
        }
        """;

    [Test]
    public async Task ScenesSavedBeforeTheMoveStillRead()
    {
        Components.Register<Tilemap>();
        SavedComponents.Add<Tilemap>();
        Components.Register<TilemapLayers>();
        SavedComponents.Add<TilemapLayers>();
        Components.Register<TilemapCollider2D>();
        SavedComponents.Add<TilemapCollider2D>();
        // The collider's upgrade is the Physics2D plugin's, which Tilemaps
        // uses (ADR 0159): its assembly's start adds it.
        System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(
            typeof(Crucible.Physics2D.RigidBody2D).Module.ModuleHandle);
        using World world = new();
        SceneLoad load = Scene.Load(world, System.Text.Encoding.UTF8.GetBytes(OldScene));
        await Assert.That(load.SkippedComponents).IsEmpty();
        Entity map = load.Roots.Single();
        Entity[] children = new Entity[4];
        await Assert.That(world.ChildrenOf(map, children)).IsEqualTo(1);
        Entity layer = children[0];
        await Assert.That(world.Has(map, Components.Of<TilemapLayers>())).IsTrue();
        await Assert.That(world.Read<Tilemap>(layer).Layer).IsEqualTo(2u);
        await Assert.That(world.Read<TilemapCollider2D>(layer).Friction).IsEqualTo(0.5f);
        // Saved again, under the new names.
        string saved = System.Text.Encoding.UTF8.GetString(Scene.Save(world, load.Id));
        await Assert.That(saved).Contains("Crucible.Tilemaps.Tilemap");
        await Assert.That(saved).DoesNotContain("Crucible.Render2D.Tilemap");
        await Assert.That(saved).Contains("Crucible.Tilemaps.TilemapCollider2D");
        await Assert.That(saved).DoesNotContain("Crucible.Physics2D.Collider2D");
    }
}
