using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Crucible.Animation;
using Crucible.Assets;
using Crucible.Binary;
using Crucible.Particles;
using Crucible.Particles.Editor;

namespace Crucible.Tests.Particles;

// Effects (ADR 0185): their files read, checked, and imported.
public class ParticlesImporterTests
{
    private const string Material = "11111111-2222-4333-8444-555555555555";
    private const string Look = $"\"Look\": {{ \"Material\": \"{Material}\" }}";

    private static List<EmitterData> Read(string emitters) =>
        ParticlesImporter.Read(Encoding.UTF8.GetBytes($"{{ \"Emitters\": [{emitters}] }}"));

    private static string Error(string settings) =>
        Assert.Throws<InvalidDataException>(() => Read($"{{ {settings}, {Look} }}"))!.Message;

    [Test]
    public async Task AnEmitterNeedsOnlyAMaterial()
    {
        EmitterData one = Read($"{{ {Look} }}").Single();
        await Assert.That(one.Name).IsEqualTo("Emitter 1");
        await Assert.That(one.Material).IsEqualTo(AssetId.Parse(Material));
        await Assert.That((one.Space, one.Shape, one.Facing)).IsEqualTo((EmitterSpace.World, EmitterShape.Cone, EmitterFacing.Camera));
        await Assert.That((one.Looping, one.Rate, one.Duration, one.MaxParticles)).IsEqualTo((true, 10f, 5f, 1000));
        await Assert.That(one.SizeOverLife.Evaluate(0.3f)).IsEqualTo(1f);
        await Assert.That(one.ColorOverLife.Evaluate(0.3f)).IsEqualTo(Vector3.One);
    }

    [Test]
    public async Task ASettingIsAValueOrARange()
    {
        EmitterData one = Read($$"""
            { "Start": { "Lifetime": [0.5, 2], "Speed": -3, "Color": [[1, 0, 0], [0, 0, 1]] },
              "OverLife": { "Size": [[0, 0], [0.5, 1], [1, 0]], "Color": [[0, [1, 1, 1]], [1, [0, 0, 0]]] }, {{Look}} }
            """).Single();
        await Assert.That(one.Lifetime).IsEqualTo(new ValueRange(0.5f, 2));
        await Assert.That(one.Speed).IsEqualTo(new ValueRange(-3, -3));
        await Assert.That((one.ColorA, one.ColorB)).IsEqualTo((Vector3.UnitX, Vector3.UnitZ));
        await Assert.That(one.SizeOverLife.Evaluate(0.5f)).IsEqualTo(1f);
        await Assert.That(one.ColorOverLife.Evaluate(0.25f)).IsEqualTo(new Vector3(0.75f));
    }

    [Test]
    public async Task MistakesSayWhere()
    {
        await Assert.That(Assert.Throws<InvalidDataException>(() => Read("{ \"Name\": \"Fire\" }"))!.Message)
            .Contains("emitter Fire needs a Material");
        await Assert.That(Error("\"Name\": \"Fire\", \"Start\": { \"Sped\": 3 }")).Contains("emitter Fire's Start: there's no Sped");
        await Assert.That(Error("\"Start\": { \"Speed\": [3, 1] }")).Contains("Speed is a number from -1000 to 1000, or two, the lower first");
        await Assert.That(Error("\"Start\": { \"Color\": [1, 2, 0] }")).Contains("Color is [red, green, blue]");
        await Assert.That(Error("\"Shape\": { \"Kind\": \"Cube\" }")).Contains("Kind is one of Point, Sphere, Cone, Box, Ring");
        await Assert.That(Error("\"Shape\": { \"Kind\": \"2\" }")).Contains("Kind is one of");
        await Assert.That(Error("\"OverLife\": { \"Opacity\": [[0, 1], [0, 0]] }")).Contains("Opacity is points");
        await Assert.That(Error("\"OverLife\": { \"Color\": [] }")).Contains("Color is colors");
        await Assert.That(Error("\"Emission\": { \"Duration\": 0 }")).Contains("a loop's Duration is 0.01 or more");
        await Assert.That(Error("\"Emission\": { \"Duration\": 2, \"Bursts\": [{ \"Time\": 2, \"Count\": 5 }] }")).Contains("a burst at 2 is after");
        await Assert.That(Error("\"Emission\": { \"Bursts\": [{ \"Tme\": 2 }] }")).Contains("Emission's Bursts: there's no Tme");
        await Assert.That(Error("\"MaxParticles\": 1.5")).Contains("MaxParticles is a whole number from 1 to 100000");
        await Assert.That(Assert.Throws<InvalidDataException>(() => Read(
            $"{{ \"Look\": {{ \"Material\": \"{Material}\", \"Columns\": 32, \"Rows\": 32 }} }}"))!.Message).Contains("256 frames at most");
    }

    [Test]
    public async Task AnEffectImportsIntoWhatThePluginReads()
    {
        Project project = Project.Create(Path.Combine(Path.GetTempPath(), "crucible-particles-" + Guid.NewGuid().ToString("N")), "Game");
        try
        {
            AssetId effect = AssetId.New();
            File.WriteAllText(Path.Combine(project.AssetsFolder, "Fire.crparticles"), $$"""
                { "$guid": "{{effect}}", "Emitters": [
                  { "Name": "Flammes é", {{Look}}, "Emission": { "Bursts": [{ "Count": 3 }] } },
                  { "Name": "Sparks", "Space": "Local", "Shape": { "Kind": "Ring", "Angle": 90 },
                    "Emission": { "Looping": false, "Duration": 1, "Bursts": [{ "Time": 0.5, "Count": 7 }, { "Time": 1, "Count": 8 }] },
                    "OverLife": { "Opacity": [[0, 1], [1, 0]] },
                    "Look": { "Material": "{{Material}}", "Facing": "Along", "Sorted": false } }] }
                """);
            AssetDatabase database = AssetDatabase.Open(project, [new ParticlesImporter()]);
            foreach (ImportResult result in database.ImportAll())
            {
                await Assert.That(result.Outcome).IsEqualTo(ImportOutcome.Imported).Because(result.Error ?? "");
            }
            using ImportedFile file = ImportedFile.Open(database.ImportedFile(effect)!, ParticlesImporter.Kind, ParticlesImporter.KindVersion);
            EmitterInfo[] emitters = MemoryMarshal.Cast<byte, EmitterInfo>(file.Read(file.Find(Tag.Of("EMIT")))).ToArray();
            EmitterBurst[] bursts = MemoryMarshal.Cast<byte, EmitterBurst>(file.Read(file.Find(Tag.Of("BRST")))).ToArray();
            LifeRow[] life = MemoryMarshal.Cast<byte, LifeRow>(file.Read(file.Find(Tag.Of("LIFE")))).ToArray();
            await Assert.That((emitters.Length, bursts.Length, life.Length)).IsEqualTo((2, 3, 2 * ParticlesImporter.LifeRows));
            await Assert.That(emitters[0].NameLength).IsEqualTo(10u); // UTF-8
            await Assert.That((emitters[1].FirstBurst, emitters[1].BurstCount, bursts[2].Count)).IsEqualTo((1u, 2u, 8u));
            await Assert.That((emitters[1].Space, emitters[1].Shape, emitters[1].Facing, emitters[1].Sorted, emitters[1].Looping))
                .IsEqualTo((EmitterSpace.Local, EmitterShape.Ring, 1u, 0u, 0u));
            await Assert.That(emitters[1].Angle).IsEqualTo(MathF.PI / 2);
            await Assert.That((life[ParticlesImporter.LifeRows].Opacity, life[^1].Opacity, life[^1].Size, life[^1].Color[2]))
                .IsEqualTo((1f, 0f, 1f, 1f));
        }
        finally
        {
            Directory.Delete(project.Root, recursive: true);
        }
    }

    [Test]
    public async Task A2DEmitterNeedsNothing()
    {
        EmitterData one = ParticlesImporter.Read("{ \"Emitters\": [{}] }"u8, is2D: true).Single();
        await Assert.That((one.Shape2D, one.Facing2D, one.InFront, one.Unlit)).IsEqualTo((EmitterShape2D.Fan, EmitterFacing2D.Camera, EmitterInFront.Newest, false));
        await Assert.That((one.Size, one.Texture, one.Material)).IsEqualTo((new ValueRange(1, 1), AssetId.None, AssetId.None));
        await Assert.That(one.MaterialDataOverLife.Evaluate(0.25f)).IsEqualTo(0.25f);
        string Wrong(string settings) => Assert.Throws<InvalidDataException>(() =>
            ParticlesImporter.Read(Encoding.UTF8.GetBytes($"{{ \"Emitters\": [{{ {settings} }}] }}"), is2D: true))!.Message;
        await Assert.That(Wrong("\"Shape\": { \"Kind\": \"Cone\" }")).Contains("Kind is one of Point, Circle, Fan, Rectangle");
        await Assert.That(Wrong("\"Shape\": { \"Size\": [1, 1, 1] }")).Contains("Size is [x, y]");
        await Assert.That(Wrong("\"Look\": { \"Facing\": \"Flat\" }")).Contains("Facing is one of Camera, Along");
        await Assert.That(Wrong("\"Look\": { \"Sorted\": true }")).Contains("there's no Sorted");
        await Assert.That(Error("\"OverLife\": { \"MaterialData\": [[0, 0]] }")).Contains("there's no MaterialData");
    }

    [Test]
    public async Task A2DEffectImportsIntoWhatThePluginReads()
    {
        Project project = Project.Create(Path.Combine(Path.GetTempPath(), "crucible-particles-" + Guid.NewGuid().ToString("N")), "Game");
        try
        {
            AssetId effect = AssetId.New();
            File.WriteAllText(Path.Combine(project.AssetsFolder, "Leaves.crparticles2d"), $$"""
                { "$guid": "{{effect}}", "Emitters": [ {},
                  { "Shape": { "Kind": "Rectangle", "Size": [8, 0.5] }, "OverLife": { "MaterialData": [[0, 1], [1, 0]] },
                    "Look": { "Texture": "{{Material}}", "Facing": "Along", "InFront": "Oldest", "Unlit": true } }] }
                """);
            AssetDatabase database = AssetDatabase.Open(project, [new ParticlesImporter(), new Particles2DImporter()]);
            foreach (ImportResult result in database.ImportAll())
            {
                await Assert.That(result.Outcome).IsEqualTo(ImportOutcome.Imported).Because(result.Error ?? "");
            }
            await Assert.That(database.KindOf(effect)).IsEqualTo(".crpar2d");
            using ImportedFile file = ImportedFile.Open(database.ImportedFile(effect)!, Particles2DImporter.Kind, Particles2DImporter.KindVersion);
            EmitterInfo[] emitters = MemoryMarshal.Cast<byte, EmitterInfo>(file.Read(file.Find(Tag.Of("EMIT")))).ToArray();
            Emitter2DInfo[] flat = MemoryMarshal.Cast<byte, Emitter2DInfo>(file.Read(file.Find(Tag.Of("EM2D")))).ToArray();
            LifeRow[] life = MemoryMarshal.Cast<byte, LifeRow>(file.Read(file.Find(Tag.Of("LIFE")))).ToArray();
            await Assert.That((emitters.Length, flat.Length)).IsEqualTo((2, 2));
            await Assert.That((flat[0].Shape, flat[0].Texture, flat[0].InFront, flat[0].Unlit)).IsEqualTo((EmitterShape2D.Fan, AssetId.None, EmitterInFront.Newest, 0u));
            await Assert.That((flat[1].Shape, flat[1].Texture, flat[1].InFront, flat[1].Unlit))
                .IsEqualTo((EmitterShape2D.Rectangle, AssetId.Parse(Material), EmitterInFront.Oldest, 1u));
            await Assert.That(emitters[1].Facing).IsEqualTo(1u);
            await Assert.That((life[0].MaterialData, life[ParticlesImporter.LifeRows - 1].MaterialData, life[ParticlesImporter.LifeRows].MaterialData, life[^1].MaterialData))
                .IsEqualTo((0f, 1f, 1f, 0f));
        }
        finally
        {
            Directory.Delete(project.Root, recursive: true);
        }
    }

    [Test]
    public async Task ParticleEffectPicksEffectsAndPlaysAtOnce()
    {
        await Assert.That(ParticleEffect2D.SerializedFields.Single(field => field.Name == "Effect").AssetKinds.SequenceEqual([".crpar2d"])).IsTrue();
        await Assert.That(new ParticleEffect2D().PlayOnStart).IsTrue();
        await Assert.That(ParticleEffect.SerializedFields.Single(field => field.Name == "Effect").AssetKinds.SequenceEqual([".crpar"])).IsTrue();
        await Assert.That(new ParticleEffect().PlayOnStart).IsTrue();
    }
}
