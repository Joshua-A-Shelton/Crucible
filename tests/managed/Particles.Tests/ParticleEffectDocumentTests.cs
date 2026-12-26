using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using Crucible.Animation;
using Crucible.Assets;
using Crucible.Particles;
using Crucible.Particles.Editor;

namespace Crucible.Tests.Particles;

// What an effect's tab edits and saves (ADR 0185).
public class ParticleEffectDocumentTests
{
    private static readonly AssetId _material = AssetId.Parse("11111111-2222-4333-8444-555555555555");

    private const string Two = """
        { "$guid": "22222222-2222-4333-8444-555555555555", "Emitters": [
          { "Name": "Fire", "Emission": { "Rate": 30 }, "Look": { "Material": "11111111-2222-4333-8444-555555555555" } },
          { "Name": "Smoke", "Look": { "Material": "11111111-2222-4333-8444-555555555555" } } ] }
        """;

    // Every setting other than it would be: none is lost, or it'd be lost on every save.
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task EverySettingIsWrittenAndReadBack(bool is2D)
    {
        string[] only2D = ["Shape2D", "Facing2D", "Texture", "InFront", "Unlit", "MaterialDataOverLife"], only3D = ["Shape", "Facing", "Sorted"];
        EmitterData all = new()
        {
            Is2D = is2D,
            Shape2D = EmitterShape2D.Rectangle,
            Facing2D = EmitterFacing2D.Along,
            Texture = _material,
            InFront = EmitterInFront.Oldest,
            Unlit = true,
            MaterialDataOverLife = new([new(0, 1), new(0.4f, 0.2f)]),
            Name = "Flammes é",
            Space = EmitterSpace.Local,
            MaxParticles = 7,
            Delay = 0.1f,
            Duration = 2.7f,
            Looping = false,
            Rate = 3.3f,
            Bursts = [new(0.5f, 4), new(1, 9)],
            Shape = EmitterShape.Box,
            Radius = 0.7f,
            Angle = -12.5f,
            BoxSize = new(3, 2, is2D ? 1 : 0.3f), // a rectangle has no depth
            SurfaceOnly = true,
            Lifetime = new(0.7f, 1.2f),
            Speed = new(-3, 4),
            Size = 0.31f,
            Turn = new(0, 360),
            Spin = new(-90, 90),
            ColorA = new(1, 0.5f, 0),
            ColorB = new(0, 0.1f, 1),
            SizeOverLife = new([new(0, 0.3f), new(1, 2)]),
            SpeedOverLife = new([new(0, -1), new(1, 1)]),
            SpinOverLife = new([new(0.5f, 3)]),
            OpacityOverLife = new([new(0, 0), new(0.1f, 1)]),
            ColorOverLife = new([new(0, Vector3.One), new(1, new(0.2f, 0, 0))]),
            Gravity = -0.2f,
            Drag = 0.3f,
            Wind = 1,
            Turbulence = 0.4f,
            TurbulenceSize = 2.5f,
            Material = _material,
            Facing = EmitterFacing.Along,
            Stretch = 0.05f,
            Sorted = false,
            Columns = 4,
            Rows = 3,
            FrameRate = 12,
            RandomFrame = true,
        };
        string text = ParticlesImporter.Format([], [all]);
        EmitterData read = ParticlesImporter.Read(Encoding.UTF8.GetBytes(text), is2D).Single();
        EmitterData plain = EmitterData.Plain(is2D);
        foreach (System.Reflection.FieldInfo field in typeof(EmitterData).GetFields())
        {
            if (field.IsStatic || (is2D ? only3D : only2D).Contains(field.Name))
            {
                await Assert.That(field.IsStatic || Say(field.GetValue(read)) == Say(field.GetValue(plain))).IsTrue().Because($"{field.Name} is the other's");
                continue;
            }
            object? expected = field.GetValue(all), got = field.GetValue(read);
            await Assert.That(Say(field.GetValue(plain))).IsNotEqualTo(Say(expected)).Because($"{field.Name} is one that tells");
            await Assert.That(Say(got)).IsEqualTo(Say(expected)).Because(field.Name);
        }
        await Assert.That(text).Contains("Flammes é");
        await Assert.That(text).Contains("0.7");
        await Assert.That(text).DoesNotContain("0.69999");
    }

    private static string Say(object? value) => value switch
    {
        Curve curve => string.Join(' ', curve.Points.ToArray()),
        ColorRamp ramp => string.Join(' ', ramp.Stops.ToArray()),
        IReadOnlyList<EmitterBurstData> bursts => string.Join(' ', bursts),
        _ => $"{value}",
    };

    [Test]
    public async Task WhatIsAsItWouldBeIsLeftOut()
    {
        JsonObject emitter = (JsonObject)JsonNode.Parse(ParticlesImporter.Format(new JsonObject { ["$guid"] = "kept", ["Emitters"] = new JsonArray() },
            [new EmitterData { Material = _material }]))!["Emitters"]![0]!;
        await Assert.That(string.Join(", ", emitter.Select(setting => setting.Key))).IsEqualTo("Name, Look");
        await Assert.That(emitter.Root["$guid"]!.GetValue<string>()).IsEqualTo("kept");
    }

    [Test]
    public async Task EditsUndoAndRedo()
    {
        ParticleEffectDocument document = ParticleEffectDocument.Parse(Two);
        document.Edit("Change Rate", "0 Rate", emitters => emitters[0].Rate = 40);
        document.Edit("Delete Emitter", "", emitters => emitters.RemoveAt(1));
        await Assert.That((document.Emitters.Count, document.IsDirty, document.History.UndoCount)).IsEqualTo((1, true, 2));
        document.History.Undo(null!);
        await Assert.That((document.Emitters.Count, document.Emitters[0].Rate)).IsEqualTo((2, 40f));
        document.History.Undo(null!);
        await Assert.That((document.Emitters[0].Rate, document.IsDirty)).IsEqualTo((30f, false));
        document.History.Redo(null!);
        await Assert.That((document.Emitters[0].Rate, document.IsDirty)).IsEqualTo((40f, true));
        document.Edit("Nothing", "", _ => { });
        await Assert.That(document.History.CanRedo).IsTrue(); // no edit
    }

    [Test]
    public async Task ADragIsOneStepAndTheNextAnother()
    {
        ParticleEffectDocument document = ParticleEffectDocument.Parse(Two);
        for (int i = 1; i <= 5; ++i)
        {
            document.Edit("Change Rate", "0 Rate", emitters => emitters[0].Rate = 30 + i, held: true);
        }
        document.EndHeld();
        document.Edit("Change Rate", "0 Rate", emitters => emitters[0].Rate = 50, held: true);
        await Assert.That(document.History.UndoCount).IsEqualTo(2);
        document.History.Undo(null!);
        await Assert.That(document.Emitters[0].Rate).IsEqualTo(35f);
        document.History.Undo(null!);
        await Assert.That((document.Emitters[0].Rate, document.IsDirty)).IsEqualTo((30f, false));
    }

    [Test]
    public async Task HidingIsNoEditAndOutlivesAnUndo()
    {
        ParticleEffectDocument document = ParticleEffectDocument.Parse(Two);
        document.Edit("Change Rate", "", emitters => emitters[0].Rate = 40);
        document.Hide(1, true);
        document.History.Undo(null!);
        await Assert.That((document.Emitters[1].Hidden, document.IsDirty)).IsEqualTo((true, false));
        await Assert.That(document.Text()).DoesNotContain("Hidden");
    }

    [Test]
    public async Task AHiddenEmitterStaysHiddenWhereverItsMoved()
    {
        ParticleEffectDocument document = ParticleEffectDocument.Parse(Two);
        document.Hide(1, true);
        document.Edit("Move Emitter", "", emitters => emitters.Reverse());
        await Assert.That((document.Emitters[0].Name, document.Emitters[0].Hidden, document.Emitters[1].Hidden)).IsEqualTo(("Smoke", true, false));
        document.History.Undo(null!);
        await Assert.That((document.Emitters[1].Name, document.Emitters[1].Hidden, document.Emitters[0].Hidden)).IsEqualTo(("Smoke", true, false));
        document.History.Redo(null!);
        await Assert.That((document.Emitters[0].Name, document.Emitters[0].Hidden)).IsEqualTo(("Smoke", true));
    }

    [Test]
    public async Task WhatAnImportWouldFindWrongIsSaid()
    {
        ParticleEffectDocument document = ParticleEffectDocument.Parse(Two);
        document.Edit("Change Material", "", emitters => emitters[1].Material = AssetId.None);
        await Assert.That(document.Problem).Contains("emitter Smoke needs a Material");
        document.History.Undo(null!);
        await Assert.That(document.Problem).IsEmpty();
        await Assert.That(() => ParticleEffectDocument.Parse("{}")).Throws<InvalidDataException>();
    }
}
