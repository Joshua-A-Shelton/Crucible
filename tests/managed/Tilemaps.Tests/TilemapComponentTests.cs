using System.Numerics;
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
}
