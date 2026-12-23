using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Crucible.Assets;
using Crucible.Assets.Importers;
using Crucible.Binary;
using Crucible.Importers;
using Crucible.Shaders;

namespace Crucible.Tests.Assets;

// The glTF importer (ADR 0043) through the asset database.
public class MeshImporterTests
{
    // One textured triangle: positions, normals, and UVs as floats, then
    // three 32-bit indices.
    private static byte[] TriangleBuffer()
    {
        float[] floats =
        [
            0, 0, 0, 1, 0, 0, 0, 1, 0, // positions
            0, 0, 1, 0, 0, 1, 0, 0, 1, // normals
            0, 1, 1, 1, 0, 0, // UVs
        ];
        uint[] indices = [0, 1, 2];
        return [.. MemoryMarshal.AsBytes(floats.AsSpan()), .. MemoryMarshal.AsBytes(indices.AsSpan())];
    }

    private static string TriangleJson(string bufferUri, string texture) => $$"""
        {
          "asset": { "version": "2.0" },
          "buffers": [ { {{(bufferUri.Length == 0 ? "" : $"\"uri\": \"{bufferUri}\", ")}}"byteLength": 108 } ],
          "bufferViews": [
            { "buffer": 0, "byteOffset": 0, "byteLength": 36 },
            { "buffer": 0, "byteOffset": 36, "byteLength": 36 },
            { "buffer": 0, "byteOffset": 72, "byteLength": 24 },
            { "buffer": 0, "byteOffset": 96, "byteLength": 12 }
          ],
          "accessors": [
            { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3", "min": [0, 0, 0], "max": [1, 1, 0] },
            { "bufferView": 1, "componentType": 5126, "count": 3, "type": "VEC3" },
            { "bufferView": 2, "componentType": 5126, "count": 3, "type": "VEC2" },
            { "bufferView": 3, "componentType": 5125, "count": 3, "type": "SCALAR" }
          ],
          "images": [ { "uri": "{{texture}}" } ],
          "textures": [ { "source": 0 } ],
          "materials": [ { "name": "brick", "pbrMetallicRoughness": { "baseColorTexture": { "index": 0 } } } ],
          "meshes": [ { "name": "triangle", "primitives": [
            { "attributes": { "POSITION": 0, "NORMAL": 1, "TEXCOORD_0": 2 }, "indices": 3, "material": 0 } ] } ],
          "nodes": [ { "name": "root", "mesh": 0 } ]
        }
        """;

    // A .glb: a 12-byte header, then the JSON and binary chunks, each padded
    // to four bytes.
    private static byte[] Glb(string json, byte[] binary)
    {
        byte[] text = Encoding.UTF8.GetBytes(json);
        int jsonLength = (text.Length + 3) & ~3, binLength = (binary.Length + 3) & ~3;
        byte[] file = new byte[12 + 8 + jsonLength + 8 + binLength];
        BitConverter.TryWriteBytes(file.AsSpan(0), 0x46546C67u); // "glTF"
        BitConverter.TryWriteBytes(file.AsSpan(4), 2u);
        BitConverter.TryWriteBytes(file.AsSpan(8), (uint)file.Length);
        BitConverter.TryWriteBytes(file.AsSpan(12), (uint)jsonLength);
        BitConverter.TryWriteBytes(file.AsSpan(16), 0x4E4F534Au); // "JSON"
        file.AsSpan(20, jsonLength).Fill((byte)' ');
        text.CopyTo(file, 20);
        int at = 20 + jsonLength;
        BitConverter.TryWriteBytes(file.AsSpan(at), (uint)binLength);
        BitConverter.TryWriteBytes(file.AsSpan(at + 4), 0x004E4942u); // "BIN\0"
        binary.CopyTo(file, at + 8);
        return file;
    }

    private sealed class Scratch : IDisposable
    {
        public Project Project { get; } =
            Project.Create(Path.Combine(Path.GetTempPath(), "crucible-meshes-" + Guid.NewGuid().ToString("N")), "Game");

        public AssetDatabase Open() => AssetDatabase.Open(Project, [new MeshImporter()]);

        public AssetDatabase Open(params ImportExtension[] extensions) => AssetDatabase.Open(Project, [new MeshImporter()], extensions);

        public string PathOf(string assetPath)
        {
            string path = Path.Combine(Project.AssetsFolder, assetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            return path;
        }

        public void Dispose() => Directory.Delete(Project.Root, recursive: true);
    }

    private static ImportResult Result(AssetDatabase database, string path) =>
        database.ImportAll().Single(result => result.Path == path);

    // (Generate Collision is the Physics plugin's import extension: its tests, ADR 0156.)

    // Import extensions (ADR 0156): a plugin's settings under Extensions,
    // its section added to the model from its triangles.
    private const string TriangleSidecar = """
        { "Guid": "7d3f1c2b-5a4e-4b6d-9c8f-0e1d2c3b4a5a", "Importer": "Mesh",
          "Settings": { "Extensions": { "Counting": { "Scale": 3 }, "Elsewhere": { "Kept": true } } } }
        """;

    private static void WriteTriangle(Scratch scratch, string sidecar)
    {
        File.WriteAllBytes(scratch.PathOf("Models/tri.bin"), TriangleBuffer());
        File.WriteAllText(scratch.PathOf("Models/tri.gltf"), TriangleJson("tri.bin", "../Textures/none.png"));
        File.WriteAllText(scratch.PathOf("Models/tri.gltf") + Sidecar.Extension, sidecar);
    }

    [Test]
    public async Task AnExtensionAddsItsSectionFromTheModelsTriangles()
    {
        using Scratch scratch = new();
        WriteTriangle(scratch, TriangleSidecar);
        CountingExtension counting = new();
        ImportResult result = Result(scratch.Open(counting), "Models/tri.gltf");
        await Assert.That(result.Error).IsNull();
        await Assert.That(counting.Runs).IsEqualTo(1);
        using ImportedFile file = ImportedFile.Open(result.OutputPath!, MeshImporter.Kind, MeshImporter.KindVersion);
        int index = file.Find(CountingExtension.Section);
        await Assert.That(index).IsGreaterThanOrEqualTo(0);
        float[] counted = MemoryMarshal.Cast<byte, float>(file.Read(index)).ToArray();
        // One mesh: three positions, three indices, its positions' x and y
        // summed (mirrored on X by the importer), times the setting's scale.
        await Assert.That((counted[0], counted[1], counted[2])).IsEqualTo((1f, 3f, 3f));
        await Assert.That(counted[3]).IsEqualTo(0f);
    }

    [Test]
    public async Task AnExtensionsDefaultsAreLeftOutAndAnotherPluginsSettingsAreKept()
    {
        using Scratch scratch = new();
        WriteTriangle(scratch, TriangleSidecar);
        AssetDatabase database = scratch.Open(new CountingExtension());
        AssetId id = database.Find("Models/tri.gltf")!.Id;
        System.Text.Json.Nodes.JsonObject settings = database.SettingsOf(id)!;
        await Assert.That(string.Join(",", database.ImportExtensionsOf(id).Select(extension => extension.Name))).IsEqualTo("Counting");
        await Assert.That((int)settings["Extensions"]!["Counting"]!["Scale"]!).IsEqualTo(3);

        settings["Extensions"]!["Counting"]!["Scale"] = 1; // its default
        database.SetSettings(id, settings);
        string sidecar = File.ReadAllText(scratch.PathOf("Models/tri.gltf") + Sidecar.Extension);
        await Assert.That(sidecar).DoesNotContain("Counting");
        await Assert.That(sidecar).Contains("\"Elsewhere\"");
        // Shown with its defaults still.
        await Assert.That((int)database.SettingsOf(id)!["Extensions"]!["Counting"]!["Scale"]!).IsEqualTo(1);
    }

    [Test]
    public async Task TurningAnExtensionOnImportsAgain()
    {
        using Scratch scratch = new();
        WriteTriangle(scratch, TriangleSidecar);
        ImportResult without = Result(scratch.Open(), "Models/tri.gltf");
        await Assert.That(without.Outcome).IsEqualTo(ImportOutcome.Imported);
        await Assert.That(Result(scratch.Open(), "Models/tri.gltf").Outcome).IsEqualTo(ImportOutcome.UpToDate);
        ImportResult with = Result(scratch.Open(new CountingExtension()), "Models/tri.gltf");
        await Assert.That(with.Outcome).IsEqualTo(ImportOutcome.Imported);
        using ImportedFile file = ImportedFile.Open(with.OutputPath!, MeshImporter.Kind, MeshImporter.KindVersion);
        await Assert.That(file.Find(CountingExtension.Section)).IsGreaterThanOrEqualTo(0);
    }

    [Test]
    public async Task AModelsBoundsAreItsMeshesWhereItsNodesPlaceThem()
    {
        using Scratch scratch = new();
        WriteTriangle(scratch, TriangleSidecar);
        AssetDatabase database = scratch.Open();
        AssetId model = Result(database, "Models/tri.gltf").Id;
        // X is mirrored by the import: the triangle spans -1 to 0.
        await Assert.That(database.BoundsOf(model)).IsEqualTo((new Vector3(-1, 0, 0), new Vector3(0, 1, 0)));
        await Assert.That(database.LengthOf(model)).IsNull();

        // Twice: at the root, and doubled under a moved, turned parent (a
        // quarter turn about Z takes glTF's +X to +Y and +Y to -X).
        string json = TriangleJson("tri.bin", "../Textures/none.png").Replace("""
            "nodes": [ { "name": "root", "mesh": 0 } ]
            """.Trim(), """
            "nodes": [ { "name": "root", "mesh": 0 },
              { "name": "moved", "translation": [10, 0, 5], "rotation": [0, 0, 0.70710678, 0.70710678], "children": [2] },
              { "name": "doubled", "mesh": 0, "scale": [2, 2, 2] } ]
            """, StringComparison.Ordinal);
        File.WriteAllText(scratch.PathOf("Models/tri.gltf"), json);
        database.Refresh();
        await Assert.That(Result(database, "Models/tri.gltf").Outcome).IsEqualTo(ImportOutcome.Imported);
        (Vector3 min, Vector3 max) = database.BoundsOf(model)!.Value;
        // In glTF's space the second spans X 8 to 10, Y 0 to 2, Z 5.
        await Assert.That(Vector3.Distance(min, new Vector3(-10, 0, 0))).IsLessThan(1e-4f);
        await Assert.That(Vector3.Distance(max, new Vector3(0, 2, 5))).IsLessThan(1e-4f);
    }

    [Test]
    public async Task AModelBecomesAMeshFileWithItsTexturesById()
    {
        using Scratch scratch = new();
        File.WriteAllBytes(scratch.PathOf("Models/tri.bin"), TriangleBuffer());
        File.WriteAllText(scratch.PathOf("Models/tri.gltf"), TriangleJson("tri.bin", "../Textures/brick.png"));
        File.WriteAllBytes(scratch.PathOf("Textures/brick.png"), [1, 2, 3]); // any file: it only needs an ID
        AssetDatabase database = scratch.Open();
        ImportResult result = Result(database, "Models/tri.gltf");
        await Assert.That(result.Outcome).IsEqualTo(ImportOutcome.Imported);
        await Assert.That(result.Warnings).IsEmpty();

        using ImportedFile file = ImportedFile.Open(result.OutputPath!, MeshImporter.Kind, MeshImporter.KindVersion);
        foreach (string tag in (string[])["INFO", "MSHS", "LODS", "RNGS", "POSN", "NRML", "TNGT", "UV0_", "INDX", "NODE", "NAME", "MATL"])
        {
            await Assert.That(file.Find(Tag.Of(tag))).IsGreaterThanOrEqualTo(0);
        }
        MeshFileInfo info = MemoryMarshal.Read<MeshFileInfo>(file.Read(file.Find(Tag.Of("INFO"))));
        await Assert.That((info.MeshCount, info.NodeCount, info.MaterialCount, info.VertexCount)).IsEqualTo((1u, 1u, 1u, 3u));

        MaterialEntry material = MemoryMarshal.Read<MaterialEntry>(file.Read(file.Find(MeshImporter.MaterialSection)));
        AssetId brick = database.Find("Textures/brick.png")!.Id;
        await Assert.That(new Guid(MeshImporter.TextureSlot(ref material, TextureRole.BaseColor))).IsEqualTo(brick.Value);
        await Assert.That(new Guid(MeshImporter.TextureSlot(ref material, TextureRole.Normal))).IsEqualTo(Guid.Empty);

        // One generated material per slot (ADR 0052): toon by default, its
        // base-color texture referenced at DefaultMaterial's slot.
        byte[] generated = file.Read(file.Find(MeshImporter.GeneratedMaterialsSection)).ToArray();
        MaterialInfo generatedInfo = MemoryMarshal.Read<MaterialInfo>(generated);
        await Assert.That(generatedInfo.Type).IsEqualTo((uint)DefaultMaterialType.Toon);
        await Assert.That(generatedInfo.ParameterSize).IsEqualTo((uint)Unsafe.SizeOf<DefaultMaterial>());
        await Assert.That(generatedInfo.TextureCount).IsEqualTo(1u);
        MaterialTexture texture = MemoryMarshal.Read<MaterialTexture>(generated.AsSpan((int)generatedInfo.TextureOffset));
        await Assert.That(texture.Offset).IsEqualTo((uint)Marshal.OffsetOf<DefaultMaterial>(nameof(DefaultMaterial.BaseColorTexture)));
        await Assert.That(new Guid(texture.Texture)).IsEqualTo(brick.Value);
        DefaultMaterial parameters = MemoryMarshal.Read<DefaultMaterial>(generated.AsSpan((int)generatedInfo.ParameterOffset));
        await Assert.That(parameters.BaseColor.X).IsEqualTo(material.BaseColor[0]);

        // Mirrored on X: the vertex at glTF x = 1 is at x = -1.
        float[] positions = MemoryMarshal.Cast<byte, float>(file.Read(file.Find(Tag.Of("POSN")))).ToArray();
        await Assert.That(positions.Where((_, i) => i % 3 == 0).Min()).IsEqualTo(-1f);
    }

    [Test]
    public async Task GeneratedMaterialsFollowTheShadingSettingAndAlphaMode()
    {
        MaterialEntry masked = new() { AlphaMode = (uint)AlphaMode.Mask, AlphaCutoff = 0.3f, DoubleSided = 1 };
        MaterialEntry opaque = new() { AlphaCutoff = 0.5f };
        byte[] section = MeshImporter.GeneratedMaterials([masked, opaque], ShadingModel.Pbr);
        MaterialInfo[] infos = MemoryMarshal.Cast<byte, MaterialInfo>(section.AsSpan(0, 2 * Unsafe.SizeOf<MaterialInfo>())).ToArray();
        await Assert.That(infos.All(info => info.Type == (uint)DefaultMaterialType.Pbr)).IsTrue();
        await Assert.That((infos[0].AlphaMode, infos[0].DoubleSided, infos[0].TextureCount)).IsEqualTo((AlphaMode.Mask, 1u, 0u));
        await Assert.That(infos[0].AlphaCutoff).IsEqualTo(0.3f);
        await Assert.That(infos[1].AlphaMode).IsEqualTo(AlphaMode.Opaque);
        await Assert.That(infos[1].OutlineWidth).IsEqualTo(0f); // none unless asked
    }

    [Test]
    public async Task GeneratedMaterialsTakeTheOutlineSetting()
    {
        MaterialEntry opaque = new() { AlphaCutoff = 0.5f };
        OutlineSettings outline = new() { Width = 3, Color = new System.Numerics.Vector3(0.1f, 0.2f, 0.3f), Tint = 2 };
        byte[] section = MeshImporter.GeneratedMaterials([opaque], ShadingModel.Toon, outline);
        MaterialInfo info = MemoryMarshal.Read<MaterialInfo>(section);
        await Assert.That((info.OutlineWidth, info.OutlineColor[0], info.OutlineColor[1], info.OutlineColor[2]))
            .IsEqualTo((3f, 0.1f, 0.2f, 0.3f));
        await Assert.That(info.OutlineTint).IsEqualTo(1f); // clamped
    }

    [Test]
    public async Task SlotsRemapToAuthoredMaterials()
    {
        using Scratch scratch = new();
        File.WriteAllBytes(scratch.PathOf("Models/tri.bin"), TriangleBuffer());
        File.WriteAllText(scratch.PathOf("Models/tri.gltf"), TriangleJson("tri.bin", "../Textures/brick.png"));
        File.WriteAllBytes(scratch.PathOf("Textures/brick.png"), [1, 2, 3]);
        AssetDatabase database = scratch.Open();
        database.ImportAll();
        string sidecar = scratch.PathOf("Models/tri.gltf.crmeta");
        await Assert.That(File.ReadAllText(sidecar)).Contains("\"Materials\": []");
        AssetId wall = AssetId.New();
        File.WriteAllText(sidecar, File.ReadAllText(sidecar).Replace("\"Materials\": []", $"\"Materials\": [\"{wall}\"]"));
        database.Refresh();
        ImportResult result = database.ImportAll().Single(r => r.Path == "Models/tri.gltf");
        await Assert.That(result.Error).IsNull();
        using ImportedFile file = ImportedFile.Open(result.OutputPath!, MeshImporter.Kind, MeshImporter.KindVersion);
        byte[] remap = file.Read(file.Find(MeshImporter.RemappedMaterialsSection));
        await Assert.That(new Guid(remap.AsSpan(0, 16))).IsEqualTo(wall.Value);
    }

    [Test]
    public async Task ChangingABufferReimportsTheModel()
    {
        using Scratch scratch = new();
        File.WriteAllBytes(scratch.PathOf("tri.bin"), TriangleBuffer());
        File.WriteAllText(scratch.PathOf("tri.gltf"), TriangleJson("tri.bin", "brick.png"));
        AssetDatabase database = scratch.Open();
        await Assert.That(Result(database, "tri.gltf").Outcome).IsEqualTo(ImportOutcome.Imported);
        await Assert.That(Result(database, "tri.gltf").Outcome).IsEqualTo(ImportOutcome.UpToDate);

        byte[] moved = TriangleBuffer();
        BitConverter.TryWriteBytes(moved.AsSpan(4 * 4), 2f); // the second vertex's y
        File.WriteAllBytes(scratch.PathOf("tri.bin"), moved);
        File.SetLastWriteTimeUtc(scratch.PathOf("tri.bin"), DateTime.UtcNow.AddMinutes(5));
        database.Refresh();
        await Assert.That(Result(database, "tri.gltf").Outcome).IsEqualTo(ImportOutcome.Imported);
    }

    [Test]
    public async Task MissingBuffersAndTexturesAreReported()
    {
        using Scratch scratch = new();
        File.WriteAllText(scratch.PathOf("lost.gltf"), TriangleJson("lost.bin", "brick.png"));
        ImportResult lost = Result(scratch.Open(), "lost.gltf");
        await Assert.That(lost.Outcome).IsEqualTo(ImportOutcome.Failed);
        await Assert.That(lost.Error).Contains("lost.bin can't be read");

        File.WriteAllBytes(scratch.PathOf("lost.bin"), TriangleBuffer());
        AssetDatabase database = scratch.Open();
        ImportResult imported = Result(database, "lost.gltf");
        await Assert.That(imported.Outcome).IsEqualTo(ImportOutcome.Imported);
        await Assert.That(imported.Warnings.Single()).Contains("brick.png, isn't in Assets/");
    }

    [Test]
    public async Task BinaryGltfImportsToo()
    {
        using Scratch scratch = new();
        File.WriteAllBytes(scratch.PathOf("tri.glb"), Glb(TriangleJson("", "brick.png"), TriangleBuffer()));
        ImportResult result = Result(scratch.Open(), "tri.glb");
        await Assert.That(result.Error).IsNull();
        using ImportedFile file = ImportedFile.Open(result.OutputPath!, MeshImporter.Kind, MeshImporter.KindVersion);
        await Assert.That(MemoryMarshal.Read<MeshFileInfo>(file.Read(file.Find(Tag.Of("INFO")))).VertexCount).IsEqualTo(3u);
    }

    [Test]
    public async Task PathsResolveRelativeToTheModel()
    {
        using Scratch scratch = new();
        File.WriteAllBytes(scratch.PathOf("Models/Props/a.bin"), TriangleBuffer());
        File.WriteAllText(scratch.PathOf("Models/Props/crate.gltf"), TriangleJson("./a.bin", "../../Textures/wood.png"));
        AssetDatabase database = scratch.Open();
        ImportResult result = Result(database, "Models/Props/crate.gltf");
        await Assert.That(result.Outcome).IsEqualTo(ImportOutcome.Imported);
        await Assert.That(result.Warnings.Single()).Contains("Textures/wood.png");

        File.WriteAllText(scratch.PathOf("escape.gltf"), TriangleJson("../outside.bin", "x.png"));
        database.Refresh();
        await Assert.That(Result(database, "escape.gltf").Error).Contains("outside Assets/");
    }
}

[Crucible.Serialization.Serialized]
public partial class CountingSettings
{
    public int Scale = 1;
}

// An import extension for the tests (ADR 0156): per mesh, how many
// positions and indices it was given, then its positions' x and y summed,
// scaled by its setting.
public sealed class CountingExtension : MeshImportExtension<CountingSettings>
{
    public static readonly uint Section = Tag.Of("CNT_");

    public int Runs { get; private set; }

    public override string Name => "Counting";

    public override int Version => 1;

    public override void Import(ImportContext context, CountingSettings settings, MeshImportInput input, ImportedFileWriter output)
    {
        Runs++;
        List<float> counted = [];
        foreach (MeshTriangles mesh in input.Meshes)
        {
            counted.Add(input.Meshes.Count);
            counted.Add(mesh.Positions.Length);
            counted.Add(mesh.Indices.Length);
            counted.Add(settings.Scale * mesh.Positions.Sum(position => position.X + position.Y));
        }
        output.Add(Section, 1, MemoryMarshal.AsBytes(counted.ToArray().AsSpan()));
    }
}
