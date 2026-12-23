using System.Runtime.InteropServices;
using System.Text;
using Crucible.Assets;
using Crucible.Binary;
using Crucible.Foliage;
using Crucible.Foliage.Editor;
using Crucible.Serialization;

namespace Crucible.Tests.Foliage;

// What grows and where (ADR 0183): their files read, checked, and imported.
public class FoliageImporterTests
{
    private const string Model = "11111111-2222-4333-8444-555555555555";

    private static List<FoliageLayerData> Read(string layers) =>
        FoliageImporter.Read(Encoding.UTF8.GetBytes($"{{ \"Layers\": [{layers}] }}"));

    private static string Error(string layers) =>
        Assert.Throws<InvalidDataException>(() => Read(layers))!.Message;

    [Test]
    public async Task ALayerNeedsOnlyAModel()
    {
        FoliageLayerData layer = Read($"{{ \"Model\": \"{Model}\" }}").Single();
        await Assert.That(layer.Name).IsEqualTo("Layer 1");
        await Assert.That(layer.Model).IsEqualTo(AssetId.Parse(Model));
        await Assert.That(layer.Material.IsNone).IsTrue();
        await Assert.That((layer.Density, layer.MinScale, layer.MaxScale, layer.MaxSlope, layer.ViewDistance))
            .IsEqualTo((4f, 0.8f, 1.2f, 45f, 60f));
        await Assert.That(layer.FollowSlope || layer.CastShadows).IsFalse();
        await Assert.That((layer.Clumps.Size, layer.Clumps.Height, layer.Clumps.Lean)).IsEqualTo((2f, 0f, 0f));
    }

    [Test]
    public async Task MistakesSayWhere()
    {
        await Assert.That(Error("{ \"Name\": \"Grass\" }")).Contains("layer Grass needs a Model");
        await Assert.That(Error($"{{ \"Model\": \"{Model}\", \"Densty\": 3 }}")).Contains("layer 1: there's no Densty");
        await Assert.That(Error($"{{ \"Model\": \"{Model}\", \"Density\": -1 }}")).Contains("Density is a number from 0.001 to 256");
        await Assert.That(Error($"{{ \"Model\": \"{Model}\", \"MinScale\": 2, \"MaxScale\": 1 }}")).Contains("MinScale is more than MaxScale");
        await Assert.That(Error($"{{ \"Model\": \"{Model}\", \"ColorA\": [1, 2, 0] }}")).Contains("ColorA is [red, green, blue]");
        await Assert.That(Error($"{{ \"Model\": \"{Model}\", \"Clumps\": {{ \"Lean\": 3 }} }}")).Contains("Clumps: Lean is a number from 0 to 1");
        await Assert.That(Error($"{{ \"Name\": \"A\", \"Model\": \"{Model}\" }}, {{ \"Name\": \"A\", \"Model\": \"{Model}\" }}"))
            .Contains("two layers are named A");
    }

    [Test]
    public async Task ADensityMapReadsBackAsWritten()
    {
        DensityData map = DensityData.Filled(-100, -50, 200, 100, 0.5f, ["Grass", "Flowers"], 255);
        await Assert.That((map.Width, map.Height, map.Layers.Count)).IsEqualTo((400, 200, 2));
        map.Layers[1].Texels[3] = 7;
        string path = Path.GetTempFileName();
        try
        {
            using (ImportedFileWriter writer = new(DensityImporter.Kind, DensityImporter.KindVersion))
            {
                map.Write(writer);
                writer.Write(path, Compression.Fast);
            }
            byte[] bytes = File.ReadAllBytes(path);
            await Assert.That(bytes.Length).IsLessThan(4000); // an even map packs to almost nothing
            DensityData read = DensityData.Read(bytes);
            await Assert.That((read.OriginX, read.OriginZ, read.TexelSize, read.Width, read.Height))
                .IsEqualTo((-100f, -50f, 0.5f, 400, 200));
            await Assert.That(read.Layers[0].Name).IsEqualTo("Grass");
            await Assert.That(read.Layers[1].Name).IsEqualTo("Flowers");
            await Assert.That(read.Layers[1].Texels.SequenceEqual(map.Layers[1].Texels)).IsTrue();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task BothImportIntoWhatThePluginReads()
    {
        Project project = Project.Create(Path.Combine(Path.GetTempPath(), "crucible-foliage-" + Guid.NewGuid().ToString("N")), "Game");
        try
        {
            AssetId foliage = AssetId.New();
            File.WriteAllText(Path.Combine(project.AssetsFolder, "Meadow.crfoliage"),
                $"{{ \"$guid\": \"{foliage}\", \"Layers\": [{{ \"Name\": \"Græs\", \"Model\": \"{Model}\", \"ColorB\": [0.5, 0.25, 0], \"CastShadows\": true, \"Clumps\": {{ \"Size\": 3, \"Lean\": 0.5 }} }}] }}");
            using (ImportedFileWriter writer = new(DensityImporter.Kind, DensityImporter.KindVersion))
            {
                DensityData.Filled(0, 0, 4, 4, 1, ["Græs"], 128).Write(writer);
                writer.Write(Path.Combine(project.AssetsFolder, "Meadow.crdensity"), Compression.Fast);
            }
            AssetDatabase database = AssetDatabase.Open(project, [new FoliageImporter(), new DensityImporter()]);
            foreach (ImportResult result in database.ImportAll())
            {
                await Assert.That(result.Outcome).IsEqualTo(ImportOutcome.Imported).Because(result.Error ?? "");
            }
            using ImportedFile file = ImportedFile.Open(database.ImportedFile(foliage)!, FoliageImporter.Kind, FoliageImporter.KindVersion);
            FoliageLayer layer = MemoryMarshal.Read<FoliageLayer>(file.Read(file.Find(Tag.Of("LAYR"))));
            await Assert.That(layer.Model).IsEqualTo(AssetId.Parse(Model));
            await Assert.That((layer.ColorB[0], layer.ColorB[1], layer.CastShadows, layer.ClumpSize, layer.ClumpLean))
                .IsEqualTo((0.5f, 0.25f, 1u, 3f, 0.5f));
            await Assert.That(layer.NameLength).IsEqualTo(5u); // UTF-8
            DensityData map = DensityData.Read(File.ReadAllBytes(database.ImportedFile(database.Find("Meadow.crdensity")!.Id)!));
            await Assert.That(map.Layers.Single().Texels.All(texel => texel == 128)).IsTrue();
        }
        finally
        {
            Directory.Delete(project.Root, recursive: true);
        }
    }

    [Test]
    public async Task GroundCoverPicksImportedAssets()
    {
        await Assert.That(GroundCover.SerializedFields.Single(field => field.Name == "Foliage").AssetKinds.SequenceEqual([".crfol"])).IsTrue();
        await Assert.That(GroundCover.SerializedFields.Single(field => field.Name == "Density").AssetKinds.SequenceEqual([".crden"])).IsTrue();
    }
}
