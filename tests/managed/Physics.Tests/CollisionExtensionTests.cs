using System.Runtime.InteropServices;
using Crucible.Assets;
using Crucible.Assets.Importers;
using Crucible.Binary;
using Crucible.Physics.Editor;

namespace Crucible.Tests.PhysicsPlugin;

// Generate Collision, the plugin's import extension (ADR 0086, 0156): each
// mesh cooked into the model, and an old sidecar's top-level settings
// moved under Extensions.Physics.
[NotInParallel("jobs")]
public class CollisionExtensionTests
{
    [Before(Class)]
    public static void Register() => PluginSetup.Start();

    // One triangle: positions, then three 32-bit indices.
    private static byte[] TriangleBuffer()
    {
        float[] positions = [0, 0, 0, 1, 0, 0, 0, 1, 0];
        uint[] indices = [0, 1, 2];
        return [.. MemoryMarshal.AsBytes(positions.AsSpan()), .. MemoryMarshal.AsBytes(indices.AsSpan())];
    }

    private const string TriangleJson = """
        {
          "asset": { "version": "2.0" },
          "buffers": [ { "uri": "tri.bin", "byteLength": 48 } ],
          "bufferViews": [
            { "buffer": 0, "byteOffset": 0, "byteLength": 36 },
            { "buffer": 0, "byteOffset": 36, "byteLength": 12 }
          ],
          "accessors": [
            { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3", "min": [0, 0, 0], "max": [1, 1, 0] },
            { "bufferView": 1, "componentType": 5125, "count": 3, "type": "SCALAR" }
          ],
          "meshes": [ { "name": "triangle", "primitives": [ { "attributes": { "POSITION": 0 }, "indices": 1 } ] } ],
          "nodes": [ { "name": "root", "mesh": 0 } ]
        }
        """;

    private sealed class Scratch : IDisposable
    {
        public Project Project { get; } =
            Project.Create(Path.Combine(Path.GetTempPath(), "crucible-collision-" + Guid.NewGuid().ToString("N")), "Game");

        public AssetDatabase Open() => AssetDatabase.Open(Project, [new MeshImporter()], [new CollisionExtension()]);

        public string WriteTriangle(string settings)
        {
            string folder = Path.Combine(Project.AssetsFolder, "Models");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "tri.bin"), TriangleBuffer());
            File.WriteAllText(Path.Combine(folder, "tri.gltf"), TriangleJson);
            string sidecar = Path.Combine(folder, "tri.gltf" + Sidecar.Extension);
            File.WriteAllText(sidecar, $$"""
                { "Guid": "7d3f1c2b-5a4e-4b6d-9c8f-0e1d2c3b4a59", "Importer": "Mesh", "Settings": {{settings}} }
                """);
            return sidecar;
        }

        public void Dispose() => Directory.Delete(Project.Root, recursive: true);
    }

    private static async Task CheckCooked(ImportResult result, string section, bool made)
    {
        await Assert.That(result.Error).IsNull();
        using ImportedFile file = ImportedFile.Open(result.OutputPath!, MeshImporter.Kind, MeshImporter.KindVersion);
        int index = file.Find(Tag.Of(section));
        await Assert.That(index).IsGreaterThanOrEqualTo(0);
        CollisionEntry entry = MemoryMarshal.Read<CollisionEntry>(file.Read(index));
        await Assert.That(entry.Size > 0).IsEqualTo(made);
        await Assert.That(result.Warnings.Any(warning => warning.Contains("no collision", StringComparison.Ordinal)))
            .IsEqualTo(!made);
    }

    [Test]
    [Arguments("Mesh", "COLM", true)]
    [Arguments("Convex", "COLH", false)] // a single triangle has no solid hull
    public async Task GenerateCollisionCooksEachMesh(string collision, string section, bool made)
    {
        using Scratch scratch = new();
        scratch.WriteTriangle($$"""{ "Extensions": { "Physics": { "Collision": "{{collision}}", "MaxHullVertices": 16 } } }""");
        AssetDatabase database = scratch.Open();
        await CheckCooked(database.ImportAll().Single(result => result.Path == "Models/tri.gltf"), section, made);
    }

    [Test]
    public async Task OldCollisionSettingsMoveUnderThePlugin()
    {
        using Scratch scratch = new();
        scratch.WriteTriangle("""{ "Collision": "Mesh", "MaxHullVertices": 16, "Optimize": false }""");
        AssetDatabase database = scratch.Open();
        await CheckCooked(database.ImportAll().Single(result => result.Path == "Models/tri.gltf"), "COLM", true);
        AssetId model = database.Find("Models/tri.gltf")!.Id;
        System.Text.Json.Nodes.JsonObject settings = database.SettingsOf(model)!;
        await Assert.That(settings.ContainsKey("Collision")).IsFalse();
        await Assert.That(settings["Extensions"]?["Physics"]?["Collision"]?.GetValue<string>()).IsEqualTo("Mesh");
        await Assert.That(settings["Extensions"]?["Physics"]?["MaxHullVertices"]?.GetValue<int>()).IsEqualTo(16);
        await Assert.That(settings["Optimize"]?.GetValue<bool>()).IsFalse();
    }

    [Test]
    public async Task AModelWithoutCollisionHasNoSection()
    {
        using Scratch scratch = new();
        scratch.WriteTriangle("{}");
        AssetDatabase database = scratch.Open();
        ImportResult result = database.ImportAll().Single(found => found.Path == "Models/tri.gltf");
        using ImportedFile file = ImportedFile.Open(result.OutputPath!, MeshImporter.Kind, MeshImporter.KindVersion);
        await Assert.That(file.Find(Tag.Of("COLM")) < 0 && file.Find(Tag.Of("COLH")) < 0).IsTrue();
    }
}
