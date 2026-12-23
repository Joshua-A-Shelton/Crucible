using Crucible.Assets;
using Crucible.Assets.Importers;
using Crucible.Binary;

namespace Crucible.Tests;

// The Shader importer (ADR 0052): material shaders in a project, their
// material types, the C# written for them, and their imports as
// dependencies.

public class ShaderImporterTests
{
    private const string Common = """
        public float3 tinted(float3 color, float amount) { return color * amount; }
        """;

    private const string Bricks = """
        import crucible.material;
        import common;

        public struct Brick : IMaterial
        {
            public float4 tint = float4(1, 0.5, 0.25, 1);
            public TextureSlot albedo;
            public float roughness = 0.75;
            public typealias Shading = ToonShading;
            public SurfaceData surface(SurfaceInput input)
            {
                SurfaceData s = SurfaceData.defaults(input);
                s.albedo = tinted(tint.rgb * albedo.sample(input.uv0, float4(1, 1, 1, 1)).rgb, 2.0);
                s.roughness = roughness;
                return s;
            }
            public ToonData shading(SurfaceInput input) { return ToonData.defaults(); }
        }
        """;

    private sealed class Scratch : IDisposable
    {
        public Project Project { get; } =
            Project.Create(Path.Combine(Path.GetTempPath(), "crucible-shaders-" + Guid.NewGuid().ToString("N")), "Game");

        public AssetDatabase Open() => AssetDatabase.Open(Project, [new ShaderImporter()]);

        public string PathOf(string assetPath)
        {
            string path = Path.Combine(Project.AssetsFolder, assetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            return path;
        }

        public void Dispose() => Directory.Delete(Project.Root, recursive: true);
    }

    [Test]
    public async Task AShaderImportsAPluginsModule()
    {
        using Scratch scratch = new();
        string plugin = Path.Combine(scratch.Project.PluginsFolder, "Tints");
        Directory.CreateDirectory(Path.Combine(plugin, "Assets", "Shaders"));
        File.WriteAllText(Path.Combine(plugin, "Tints.crplugin"), """{ "Name": "Tints", "Version": "1.0.0", "Uses": [] }""");
        string module = Path.Combine(plugin, "Assets", "common.slang");
        File.WriteAllText(module, Common);
        scratch.Project.RefreshPlugins();
        File.WriteAllText(scratch.PathOf("Bricks.slang"), Bricks);
        AssetDatabase database = scratch.Open();
        ImportResult result = database.ImportAll().Single(r => r.Path == "Bricks.slang");
        await Assert.That(result.Error).IsNull();

        // It's a dependency like any other.
        File.WriteAllText(module, Common.Replace("amount;", "amount * 2.0;"));
        database.Refresh();
        await Assert.That(database.ImportAll().Single(r => r.Path == "Bricks.slang").Outcome).IsEqualTo(ImportOutcome.Imported);

        // What the shader tab says as you type agrees.
        (string errors, _) = ShaderImporter.Check(scratch.PathOf("Bricks.slang"), Bricks,
            [scratch.Project.AssetsFolder, Path.Combine(plugin, "Assets")]);
        await Assert.That(errors).IsEqualTo("");
        (errors, _) = ShaderImporter.Check(scratch.PathOf("Bricks.slang"), Bricks, [scratch.Project.AssetsFolder]);
        await Assert.That(errors).Contains("common");
    }

    [Test]
    public async Task AMaterialShaderImportsWithItsTypesAndGeneratedCode()
    {
        using Scratch scratch = new();
        File.WriteAllText(scratch.PathOf("Materials/common.slang"), Common);
        File.WriteAllText(scratch.PathOf("Materials/Bricks.slang"), Bricks);
        AssetDatabase database = scratch.Open();
        ImportResult result = database.ImportAll().Single(r => r.Path == "Materials/Bricks.slang");
        await Assert.That(result.Error).IsNull();
        await Assert.That(result.Outcome).IsEqualTo(ImportOutcome.Imported);

        using ImportedFile file = ImportedFile.Open(result.OutputPath!, ShaderImporter.Kind, ShaderImporter.KindVersion);
        List<MaterialTypes.Type> types = MaterialTypes.Read(file.Read(file.Find(MaterialTypes.Tag)));
        await Assert.That(string.Join(",", types.Select(type => type.Name))).IsEqualTo("Brick");
        await Assert.That(types[0].Size).IsEqualTo(24u);

        string generated = File.ReadAllText(Path.Combine(scratch.Project.CodeFolder, "Generated", "Materials", "Brick.g.cs"));
        AssetId shader = database.Find("Materials/Bricks.slang")!.Id;
        await Assert.That(generated).Contains($"AssetId.Parse(\"{shader}\")");
        await Assert.That(generated).Contains("[FieldOffset(16)] public TextureSlot Albedo;");
        await Assert.That(generated).Contains("value.Tint = new Vector4(1f, 0.5f, 0.25f, 1f);");
        await Assert.That(generated).Contains("[FieldOffset(20)] public float Roughness;");
    }

    [Test]
    public async Task ChangingAnImportedModuleReimportsTheShader()
    {
        using Scratch scratch = new();
        File.WriteAllText(scratch.PathOf("Materials/common.slang"), Common);
        File.WriteAllText(scratch.PathOf("Materials/Bricks.slang"), Bricks);
        AssetDatabase database = scratch.Open();
        _ = database.ImportAll();
        await Assert.That(database.ImportAll().Single(r => r.Path == "Materials/Bricks.slang").Outcome)
            .IsEqualTo(ImportOutcome.UpToDate);

        File.WriteAllText(scratch.PathOf("Materials/common.slang"), Common + "\n// changed\n");
        database.Refresh();
        await Assert.That(database.ImportAll().Single(r => r.Path == "Materials/Bricks.slang").Outcome)
            .IsEqualTo(ImportOutcome.Imported);
    }

    // Slang reports files with links followed. macOS's temporary folder is
    // always under one, so the test above covers it there.
    [Test]
    public async Task AnImportedModuleIsADependencyInAProjectUnderALinkedFolder()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // making a link needs Developer Mode or an administrator
        }
        string root = Path.Combine(Path.GetTempPath(), "crucible-linked-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "real"));
            string link = Path.Combine(root, "link");
            Directory.CreateSymbolicLink(link, Path.Combine(root, "real"));
            Project project = Project.Create(Path.Combine(link, "Game"), "Game");
            string materials = Path.Combine(project.AssetsFolder, "Materials");
            Directory.CreateDirectory(materials);
            File.WriteAllText(Path.Combine(materials, "common.slang"), Common);
            File.WriteAllText(Path.Combine(materials, "Bricks.slang"), Bricks);
            AssetDatabase database = AssetDatabase.Open(project, [new ShaderImporter()]);
            _ = database.ImportAll();

            File.WriteAllText(Path.Combine(materials, "common.slang"), Common + "\n// changed\n");
            database.Refresh();
            await Assert.That(database.ImportAll().Single(r => r.Path == "Materials/Bricks.slang").Outcome)
                .IsEqualTo(ImportOutcome.Imported);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public async Task AShaderThatDoesntCompileFailsWithSlangsMessage()
    {
        using Scratch scratch = new();
        File.WriteAllText(scratch.PathOf("Broken.slang"), "public struct Broken { float x }");
        ImportResult result = scratch.Open().ImportAll().Single(r => r.Path == "Broken.slang");
        await Assert.That(result.Outcome).IsEqualTo(ImportOutcome.Failed);
        await Assert.That(result.Error!).Contains("doesn't compile");
    }
}
