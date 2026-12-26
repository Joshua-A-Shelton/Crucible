using System.Runtime.InteropServices;
using Crucible.Assets;
using Crucible.Assets.Importers;
using Crucible.Binary;

namespace Crucible.Tests;

// The material importer (ADR 0052): .crmaterial files laid out with their
// shader's reflection into .crmat records.

public class MaterialImporterTests
{
    private const string Bricks = """
        import crucible.material;

        public struct Brick : IMaterial
        {
            public float4 tint = float4(1, 0.5, 0.25, 1);
            public TextureSlot albedo;
            public float roughness = 0.75;
            public uint flags;
            public bool wet = true;
            public bool mossy;
            public typealias Shading = ToonShading;
            public SurfaceData surface(SurfaceInput input)
            {
                SurfaceData s = SurfaceData.defaults(input);
                s.albedo = tint.rgb * albedo.sample(input.uv0, float4(1, 1, 1, 1)).rgb;
                s.roughness = roughness;
                return s;
            }
            public ToonData shading(SurfaceInput input) { return ToonData.defaults(); }
        }
        """;

    private sealed class Scratch : IDisposable
    {
        public Project Project { get; } =
            Project.Create(Path.Combine(Path.GetTempPath(), "crucible-materials-" + Guid.NewGuid().ToString("N")), "Game");

        public AssetDatabase Open() => AssetDatabase.Open(Project, [new ShaderImporter(), new MaterialImporter()]);

        public string PathOf(string assetPath)
        {
            string path = Path.Combine(Project.AssetsFolder, assetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            return path;
        }

        public void Dispose() => Directory.Delete(Project.Root, recursive: true);
    }

    // A project with the shader and a texture (any file has an ID), then the
    // material written against their IDs.
    private static (AssetDatabase Database, AssetId Shader, AssetId Texture) Setup(Scratch scratch, string material)
    {
        File.WriteAllText(scratch.PathOf("Materials/Bricks.slang"), Bricks);
        File.WriteAllBytes(scratch.PathOf("Textures/brick.png"), [1, 2, 3]);
        AssetDatabase database = scratch.Open();
        AssetId shader = database.Find("Materials/Bricks.slang")!.Id;
        AssetId texture = database.Find("Textures/brick.png")!.Id;
        File.WriteAllText(scratch.PathOf("Materials/wall.crmaterial"),
            material.Replace("SHADER", shader.ToString()).Replace("TEXTURE", texture.ToString()));
        database.Refresh();
        return (database, shader, texture);
    }

    private const string Wall = """
        {
          "$guid": "2f1e1c3a-6b5d-4e7f-8a9b-0c1d2e3f4a5b",
          "Shader": "SHADER",
          "Type": "Brick",
          "AlphaMode": "Mask",
          "DoubleSided": true,
          "AlphaCutoff": 0.3,
          "Values": { "roughness": 0.25, "flags": 9, "wet": false, "mossy": 1 },
          "Textures": { "albedo": "TEXTURE" },
          "Outline": { "Width": 2.5, "Color": [0.2, 0.1, 0.05], "Tint": 0.5 }
        }
        """;

    [Test]
    public async Task AMaterialIsLaidOutByItsShader()
    {
        using Scratch scratch = new();
        (AssetDatabase database, AssetId shader, AssetId texture) = Setup(scratch, Wall);
        ImportResult result = database.ImportAll().Single(r => r.Path == "Materials/wall.crmaterial");
        await Assert.That(result.Error).IsNull();
        await Assert.That(result.Outcome).IsEqualTo(ImportOutcome.Imported);

        using ImportedFile file = ImportedFile.Open(result.OutputPath!, MaterialImporter.Kind, MaterialImporter.KindVersion);
        byte[] record = file.Read(file.Find(MaterialImporter.RecordSection));
        MaterialInfo info = MemoryMarshal.Read<MaterialInfo>(record);
        await Assert.That(new Guid(info.Shader)).IsEqualTo(shader.Value);
        await Assert.That((info.Type, info.AlphaMode, info.DoubleSided, info.AlphaCutoff))
            .IsEqualTo((0u, AlphaMode.Mask, 1u, 0.3f));
        await Assert.That(info.ParameterSize).IsEqualTo(36u);
        float[] floats = MemoryMarshal.Cast<byte, float>(record.AsSpan((int)info.ParameterOffset, 24)).ToArray();
        await Assert.That(floats[0]).IsEqualTo(1f);    // tint: the default
        await Assert.That(floats[5]).IsEqualTo(0.25f); // roughness
        await Assert.That(MemoryMarshal.Read<uint>(record.AsSpan((int)info.ParameterOffset + 24))).IsEqualTo(9u);
        await Assert.That(MemoryMarshal.Read<uint>(record.AsSpan((int)info.ParameterOffset + 28))).IsEqualTo(0u); // false over its default
        await Assert.That(MemoryMarshal.Read<uint>(record.AsSpan((int)info.ParameterOffset + 32))).IsEqualTo(1u); // as a number still
        await Assert.That(info.TextureCount).IsEqualTo(1u);
        MaterialTexture slot = MemoryMarshal.Read<MaterialTexture>(record.AsSpan((int)info.TextureOffset));
        await Assert.That(slot.Offset).IsEqualTo(16u);
        await Assert.That(new Guid(slot.Texture)).IsEqualTo(texture.Value);
        await Assert.That((info.OutlineWidth, info.OutlineColor[0], info.OutlineColor[1], info.OutlineColor[2],
            info.OutlineTint)).IsEqualTo((2.5f, 0.2f, 0.1f, 0.05f, 0.5f));
    }

    [Test]
    public async Task AMaterialRecordsItsShaderAndTexturesForCooking()
    {
        using Scratch scratch = new();
        (AssetDatabase database, AssetId shader, AssetId texture) = Setup(scratch, Wall);
        AssetId material = database.Find("Materials/wall.crmaterial")!.Id;
        await Assert.That(database.Import(material).Error).IsNull();
        await Assert.That(CookerTests.Sorted(database.ReferencesOf(material))).IsEqualTo(CookerTests.Sorted([shader, texture]));
    }

    [Test]
    public async Task ChangingTheShaderReimportsItsMaterials()
    {
        using Scratch scratch = new();
        (AssetDatabase database, _, _) = Setup(scratch, Wall);
        _ = database.ImportAll();
        File.WriteAllText(scratch.PathOf("Materials/Bricks.slang"), Bricks + "\n// changed\n");
        database.Refresh();
        await Assert.That(database.ImportAll().Single(r => r.Path == "Materials/wall.crmaterial").Outcome)
            .IsEqualTo(ImportOutcome.Imported);
    }

    [Test]
    [Arguments("\"Values\": { \"shininess\": 1 }", "has no parameter shininess")]
    [Arguments("\"Values\": { \"albedo\": 1 }", "albedo is a texture")]
    [Arguments("\"Values\": { \"wet\": 2 }", "wet takes true or false")]
    [Arguments("\"Values\": { \"flags\": -1 }", "flags takes whole numbers from 0")]
    [Arguments("\"Textures\": { \"roughness\": \"TEXTURE\" }", "roughness isn't a TextureSlot")]
    [Arguments("\"Outline\": { \"Thickness\": 2 }", "Outline has no Thickness")]
    [Arguments("\"Outline\": { \"Color\": [0, 0] }", "Outline.Color takes an array of 3")]
    public async Task MistakesAreReportedByName(string body, string message)
    {
        using Scratch scratch = new();
        (AssetDatabase database, _, _) = Setup(scratch, $$"""
            { "$guid": "2f1e1c3a-6b5d-4e7f-8a9b-0c1d2e3f4a5b", "Shader": "SHADER", "Type": "Brick", {{body}} }
            """);
        ImportResult result = database.ImportAll().Single(r => r.Path == "Materials/wall.crmaterial");
        await Assert.That(result.Outcome).IsEqualTo(ImportOutcome.Failed);
        await Assert.That(result.Error!).Contains(message);
    }

    [Test]
    public async Task AnUnknownTypeListsTheShadersMaterials()
    {
        using Scratch scratch = new();
        (AssetDatabase database, _, _) = Setup(scratch, """
            { "$guid": "2f1e1c3a-6b5d-4e7f-8a9b-0c1d2e3f4a5b", "Shader": "SHADER", "Type": "Stone" }
            """);
        ImportResult result = database.ImportAll().Single(r => r.Path == "Materials/wall.crmaterial");
        await Assert.That(result.Error!).Contains("no material Stone; it has Brick");
    }

    // A material that moves its vertices (ADR 0183) says how far; others can't.
    [Test]
    public async Task OnlyAMaterialThatMovesItsVerticesHasAMaxOffset()
    {
        using Scratch scratch = new();
        string leaves = Bricks.Replace("Brick : IMaterial", "Leaves : IMaterial, IVertexMaterial")
            .Replace("public uint flags;", "public uint flags;\n    public float3 offset(VertexInput input) { return input.wind; }");
        File.WriteAllText(scratch.PathOf("Materials/Leaves.slang"), leaves);
        File.WriteAllText(scratch.PathOf("Materials/Bricks.slang"), Bricks);
        AssetDatabase database = scratch.Open();
        AssetId moving = database.Find("Materials/Leaves.slang")!.Id;
        AssetId still = database.Find("Materials/Bricks.slang")!.Id;
        void Write(string name, AssetId shader, string type, string rest) =>
            File.WriteAllText(scratch.PathOf($"Materials/{name}.crmaterial"),
                $$"""{ "$guid": "{{AssetId.New()}}", "Shader": "{{shader}}", "Type": "{{type}}"{{rest}} }""");
        Write("given", moving, "Leaves", ", \"MaxOffset\": 1.25");
        Write("left", moving, "Leaves", "");
        Write("negative", moving, "Leaves", ", \"MaxOffset\": -1");
        Write("wall", still, "Brick", "");
        Write("refused", still, "Brick", ", \"MaxOffset\": 1");
        database.Refresh();
        List<ImportResult> results = [.. database.ImportAll()];
        ImportResult Of(string name) => results.Single(r => r.Path == $"Materials/{name}.crmaterial");
        float MaxOffset(string name)
        {
            using ImportedFile file = ImportedFile.Open(Of(name).OutputPath!, MaterialImporter.Kind, MaterialImporter.KindVersion);
            return MemoryMarshal.Read<MaterialInfo>(file.Read(file.Find(MaterialImporter.RecordSection))).MaxOffset;
        }

        await Assert.That(database.MaterialTypesOf(moving).Single().MovesVertices).IsTrue();
        await Assert.That(MaxOffset("given")).IsEqualTo(1.25f);
        await Assert.That(MaxOffset("left")).IsEqualTo(0.5f);
        await Assert.That(MaxOffset("wall")).IsEqualTo(0f);
        await Assert.That(Of("negative").Error).Contains("MaxOffset is a distance in meters");
        await Assert.That(Of("refused").Error).Contains("Brick doesn't implement IVertexMaterial");
    }

    private const string Glints = """
        import crucible.sprite;

        public struct Glint : ISpriteMaterial
        {
            [Color] public float4 shine = float4(1, 1, 1, 1);
            public float4 color(SpriteInput input) { return input.sampleSprite(input.uv) * shine; }
        }
        """;

    // A sprite material (ADR 0171): its blend mode read, and either kind's
    // settings refused on the other.
    [Test]
    public async Task ASpriteMaterialHasABlendModeAndNoThreeDSettings()
    {
        using Scratch scratch = new();
        File.WriteAllText(scratch.PathOf("Materials/Glints.slang"), Glints);
        File.WriteAllText(scratch.PathOf("Materials/Bricks.slang"), Bricks);
        AssetDatabase database = scratch.Open();
        AssetId glints = database.Find("Materials/Glints.slang")!.Id;
        AssetId bricks = database.Find("Materials/Bricks.slang")!.Id;
        File.WriteAllText(scratch.PathOf("Materials/glow.crmaterial"),
            $$"""{ "$guid": "{{AssetId.New()}}", "Shader": "{{glints}}", "Type": "Glint", "BlendMode": "Additive" }""");
        File.WriteAllText(scratch.PathOf("Materials/masked.crmaterial"),
            $$"""{ "$guid": "{{AssetId.New()}}", "Shader": "{{glints}}", "Type": "Glint", "AlphaMode": "Mask" }""");
        File.WriteAllText(scratch.PathOf("Materials/blended.crmaterial"),
            $$"""{ "$guid": "{{AssetId.New()}}", "Shader": "{{bricks}}", "Type": "Brick", "BlendMode": "Additive" }""");
        database.Refresh();
        List<ImportResult> results = [.. database.ImportAll()];
        await Assert.That(database.MaterialTypesOf(glints).Single().Kind).IsEqualTo(MaterialKind.Sprite);

        ImportResult glow = results.Single(r => r.Path == "Materials/glow.crmaterial");
        await Assert.That(glow.Error).IsNull();
        using ImportedFile file = ImportedFile.Open(glow.OutputPath!, MaterialImporter.Kind, MaterialImporter.KindVersion);
        MaterialInfo info = MemoryMarshal.Read<MaterialInfo>(file.Read(file.Find(MaterialImporter.RecordSection)));
        await Assert.That(info.BlendMode).IsEqualTo(SpriteBlendMode.Additive);
        await Assert.That(results.Single(r => r.Path == "Materials/masked.crmaterial").Error)
            .Contains("AlphaMode is a 3D material's, and Glint is a sprite material");
        await Assert.That(results.Single(r => r.Path == "Materials/blended.crmaterial").Error)
            .Contains("BlendMode is a sprite material's, and Brick is a 3D material");
    }
}
