using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Crucible.Animation;
using Crucible.Assets;
using Crucible.Binary;
using Crucible.Serialization;

namespace Crucible.Particles.Editor;

/// <summary>An effect has no import settings: everything is in the file.</summary>
[Serialized]
public partial class ParticlesImportSettings;

/// <summary>Which way particles face.</summary>
public enum EmitterFacing
{
    /// <summary>The camera.</summary>
    Camera,

    /// <summary>Along the way they move, turned toward the camera: sparks, rain.</summary>
    Along,

    /// <summary>The effect's up, like a ring on the ground.</summary>
    Flat,
}

/// <summary>Which way 2D particles face, numbered as <see cref="EmitterFacing"/>.</summary>
public enum EmitterFacing2D
{
    /// <summary>As the picture is, standing as the effect does.</summary>
    Camera,

    /// <summary>Along the way they move.</summary>
    Along,
}

/// <summary>A value, or a range each particle takes its own from.</summary>
public readonly record struct ValueRange(float From, float To)
{
    public static implicit operator ValueRange(float value) => new(value, value);
}

/// <summary>Particles made all at once, so many seconds into the emitter's time (each loop's).</summary>
public readonly record struct EmitterBurstData(float Time, int Count);

/// <summary>One emitter, as its file holds it; <see cref="ParticlesImporter"/> says what each setting is.</summary>
public sealed class EmitterData
{
    /// <summary>What a 2D emitter's material gets until it's changed: 0 at birth, 1 at the end.</summary>
    public static readonly Curve Rising = new([new(0, 0), new(1, 1)]);

    /// <summary>One with every setting as it is when a file leaves it out.</summary>
    public static EmitterData Plain(bool is2D) => is2D ? new() { Is2D = true, Size = 1 } : new();

    /// <summary>A 2D effect's (<c>.crparticles2d</c>): some settings are only 2D's, and some only 3D's.</summary>
    public bool Is2D { get; init; }

    public string Name = "Emitter 1";
    public EmitterSpace Space = EmitterSpace.World;
    public int MaxParticles = 1000;

    // Emission
    public float Delay;
    public float Duration = 5;
    public bool Looping = true;
    public float Rate = 10;
    public IReadOnlyList<EmitterBurstData> Bursts = [];

    // Shape
    public EmitterShape Shape = EmitterShape.Cone;
    public float Radius = 0.25f;
    public float Angle = 15;
    public Vector3 BoxSize = Vector3.One;
    public bool SurfaceOnly;

    // Start
    public ValueRange Lifetime = 1;
    public ValueRange Speed = 1;
    public ValueRange Size = 0.25f;
    public ValueRange Turn = 0;
    public ValueRange Spin = 0;
    public Vector3 ColorA = Vector3.One;
    public Vector3 ColorB = Vector3.One;

    // OverLife
    public Curve SizeOverLife;
    public Curve SpeedOverLife;
    public Curve SpinOverLife;
    public Curve OpacityOverLife;
    public ColorRamp ColorOverLife;

    // Forces
    public float Gravity;
    public float Drag;
    public float Wind;
    public float Turbulence;
    public float TurbulenceSize = 1;

    // Look
    public AssetId Material;
    public EmitterFacing Facing = EmitterFacing.Camera;
    public float Stretch;
    public bool Sorted = true;
    public int Columns = 1;
    public int Rows = 1;
    public float FrameRate;
    public bool RandomFrame;

    // Only 2D's. Radius, Angle, SurfaceOnly (its Edge Only), and the X and Y
    // of BoxSize (its Rectangle Size) are both's; Size is times the picture's.
    public EmitterShape2D Shape2D = EmitterShape2D.Fan;
    public EmitterFacing2D Facing2D = EmitterFacing2D.Camera;
    public AssetId Texture;
    public EmitterInFront InFront = EmitterInFront.Newest;
    public bool Unlit;
    public Curve MaterialDataOverLife = Rising;

    /// <summary>The same one through copies, edits, and undos; not in the file.</summary>
    internal object Identity = new();

    /// <summary>Hidden in its tab's preview; not in the file.</summary>
    internal bool Hidden;

    internal EmitterData Clone() => (EmitterData)MemberwiseClone(); // its list and curves never change
}

/// <summary>Emitters as the runtime has them (ParticlesFile.h); <c>Flat</c> is empty for a 3D effect.</summary>
internal sealed record EffectTables(EmitterInfo[] Emitters, EmitterBurst[] Bursts, LifeRow[] Life, byte[] Names, Emitter2DInfo[] Flat);

/// <summary>
/// Imports an effect (ADR 0185): an authored <c>.crparticles</c> (JSON with
/// its GUID inside), checked so a mistake fails the import saying where, into
/// a <c>.crpar</c>: a PART file (ParticlesFile.h), its curves sampled.
/// </summary>
/// <remarks>
/// <code>
/// {
///   "$guid": "…",
///   "Emitters": [
///     {
///       "Name": "Flames",
///       "Space": "World",            left behind; Local: carried along with the effect
///       "MaxParticles": 1000,        the most alive at once
///       "Emission": {
///         "Delay": 0,                seconds before it begins
///         "Duration": 5,             seconds, or a loop's length
///         "Looping": true,
///         "Rate": 10,                a second
///         "Bursts": [{ "Time": 0, "Count": 20 }]
///       },
///       "Shape": {
///         "Kind": "Cone",            Point, Sphere, Box, Ring
///         "Radius": 0.25,            Sphere, Cone, Ring: meters
///         "Angle": 15,               Cone: how far it opens; Ring: how far it's raised. Degrees
///         "Size": [1, 1, 1],         Box: meters
///         "SurfaceOnly": false       from its surface, or the cone's rim
///       },
///       "Start": {                   each a value, or [from, to] for one of its own between
///         "Lifetime": 1,             seconds
///         "Speed": 1,                meters per second
///         "Size": 0.25,              meters
///         "Turn": 0,                 degrees, clockwise
///         "Spin": 0,                 degrees a second
///         "Color": [1, 1, 1]         or two of them; sRGB
///       },
///       "OverLife": {                times what it started with, from 0 at birth to 1
///         "Size": [[0, 1], [1, 0]],  points: [time, value]
///         "Speed": …, "Spin": …,
///         "Opacity": …,              0 to 1
///         "Color": [[0, [1, 1, 1]], [1, [1, 0, 0]]]
///       },
///       "Forces": {
///         "Gravity": 0,              1 falls as things do; below 0 rises
///         "Drag": 0,                 how much of its speed it loses, a second
///         "Wind": 0,                 how much of the scene's wind it moves with
///         "Turbulence": 0,           meters per second
///         "TurbulenceSize": 1        meters between eddies
///       },
///       "Look": {
///         "Material": "…",           a blended one, for particles: its asset ID
///         "Facing": "Camera",        Along (the way it moves), Flat (on the ground)
///         "Stretch": 0,              Along: seconds of movement added to its length
///         "Sorted": true,            farthest first; needless for light added to the scene
///         "Columns": 1, "Rows": 1,   the flipbook's, in the material's textures
///         "FrameRate": 0,            frames a second; 0 plays it once over a life
///         "RandomFrame": false       starts on any frame; with FrameRate 0, keeps it
///       }
///     }
///   ]
/// }
/// </code>
/// All but Material may be left out, for the values shown (no bursts, and
/// nothing changing over a life).
/// </remarks>
public sealed partial class ParticlesImporter : Importer<ParticlesImportSettings>
{
    public static readonly uint Kind = Tag.Of("PART");
    public const uint KindVersion = 1; // as particlesFileVersion
    public const string FileExtension = ".crparticles";
    public const string ImportedExtension = ".crpar";

    /// <summary>The curves' samples over a life: ParticlesFile.h's lifeRows.</summary>
    public const int LifeRows = 128;

    public const int MostParticles = 100_000;

    public override string Name => "Particles";

    public override bool IsText => true;

    public override string? Icon => "sparkles";

    public override int Version => 1;

    public override IReadOnlyList<string> Extensions => [FileExtension];

    public override string OutputExtension => ImportedExtension;

    public override void Import(ImportContext context, ParticlesImportSettings settings) =>
        Write(context, Read(context.ReadSource()), Kind, KindVersion);

    /// <summary>The imported file, of a 2D effect or a 3D one.</summary>
    internal static void Write(ImportContext context, List<EmitterData> read, uint kind, uint version)
    {
        foreach (EmitterData emitter in read)
        {
            context.Reference(emitter.Material);
            context.Reference(emitter.Texture);
        }
        EffectTables effect = Pack(read);
        ImportedFileWriter output = context.CreateOutput(kind, version);
        output.Add(Tag.Of("EMIT"), 1, MemoryMarshal.AsBytes(effect.Emitters.AsSpan()));
        output.Add(Tag.Of("BRST"), 1, MemoryMarshal.AsBytes(effect.Bursts.AsSpan()));
        output.Add(Tag.Of("LIFE"), 1, MemoryMarshal.AsBytes(effect.Life.AsSpan()));
        output.Add(Tag.Of("NAME"), 1, effect.Names);
        if (kind == Particles2DImporter.Kind)
        {
            output.Add(Tag.Of("EM2D"), 1, MemoryMarshal.AsBytes(effect.Flat.AsSpan()));
        }
    }

    /// <summary>What an import writes, and its tab gives the runtime as it's edited: their curves sampled.</summary>
    internal static EffectTables Pack(IEnumerable<EmitterData> effect)
    {
        List<Emitter2DInfo> flat = [];
        List<EmitterInfo> emitters = [];
        List<EmitterBurst> bursts = [];
        List<LifeRow> life = [];
        List<byte> names = [];
        foreach (EmitterData emitter in effect)
        {
            byte[] name = Encoding.UTF8.GetBytes(emitter.Name);
            EmitterInfo info = new()
            {
                Material = emitter.Material,
                NameOffset = (uint)names.Count,
                NameLength = (uint)name.Length,
                Space = emitter.Space,
                MaxParticles = (uint)emitter.MaxParticles,
                Delay = emitter.Delay,
                Duration = emitter.Duration,
                Looping = emitter.Looping ? 1u : 0u,
                Rate = emitter.Rate,
                FirstBurst = (uint)bursts.Count,
                BurstCount = (uint)emitter.Bursts.Count,
                Shape = emitter.Shape,
                Radius = emitter.Radius,
                Angle = float.DegreesToRadians(emitter.Angle),
                SurfaceOnly = emitter.SurfaceOnly ? 1u : 0u,
                Gravity = emitter.Gravity,
                Drag = emitter.Drag,
                Wind = emitter.Wind,
                Turbulence = emitter.Turbulence,
                TurbulenceSize = emitter.TurbulenceSize,
                Facing = emitter.Is2D ? (uint)emitter.Facing2D : (uint)emitter.Facing,
                Stretch = emitter.Stretch,
                Sorted = emitter.Sorted && !emitter.Is2D ? 1u : 0u,
                Columns = (uint)emitter.Columns,
                Rows = (uint)emitter.Rows,
                FrameRate = emitter.FrameRate,
                RandomFrame = emitter.RandomFrame ? 1u : 0u,
            };
            for (int i = 0; i < 3; ++i)
            {
                info.BoxSize[i] = emitter.BoxSize[i];
                info.ColorA[i] = emitter.ColorA[i];
                info.ColorB[i] = emitter.ColorB[i];
            }
            (info.Lifetime[0], info.Lifetime[1]) = (emitter.Lifetime.From, emitter.Lifetime.To);
            (info.Speed[0], info.Speed[1]) = (emitter.Speed.From, emitter.Speed.To);
            (info.Size[0], info.Size[1]) = (emitter.Size.From, emitter.Size.To);
            (info.Turn[0], info.Turn[1]) = (float.DegreesToRadians(emitter.Turn.From), float.DegreesToRadians(emitter.Turn.To));
            (info.Spin[0], info.Spin[1]) = (float.DegreesToRadians(emitter.Spin.From), float.DegreesToRadians(emitter.Spin.To));
            emitters.Add(info);
            if (emitter.Is2D)
            {
                flat.Add(new Emitter2DInfo { Texture = emitter.Texture, Shape = emitter.Shape2D, InFront = emitter.InFront, Unlit = emitter.Unlit ? 1u : 0u });
            }
            names.AddRange(name);
            bursts.AddRange(emitter.Bursts.Select(burst => new EmitterBurst { Time = burst.Time, Count = (uint)burst.Count }));
            for (int row = 0; row < LifeRows; ++row)
            {
                float age = row / (float)(LifeRows - 1);
                Vector3 color = emitter.ColorOverLife.Evaluate(age);
                LifeRow sampled = new()
                {
                    Size = emitter.SizeOverLife.Evaluate(age),
                    Speed = emitter.SpeedOverLife.Evaluate(age),
                    Spin = emitter.SpinOverLife.Evaluate(age),
                    Opacity = emitter.OpacityOverLife.Evaluate(age),
                    MaterialData = emitter.Is2D ? emitter.MaterialDataOverLife.Evaluate(age) : 0,
                };
                (sampled.Color[0], sampled.Color[1], sampled.Color[2]) = (color.X, color.Y, color.Z);
                life.Add(sampled);
            }
        }
        return new EffectTables([.. emitters], [.. bursts], [.. life], [.. names], [.. flat]);
    }

    /// <summary>The emitters from a file's JSON, a 2D effect's or a 3D one's; throws, saying where, if it's wrong.</summary>
    public static List<EmitterData> Read(ReadOnlySpan<byte> json, bool is2D = false)
    {
        using JsonDocument document = JsonDocument.Parse(json.ToArray());
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Emitters", out JsonElement list) ||
            list.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("an effect is a JSON object with Emitters, an array");
        }
        List<EmitterData> emitters = [];
        foreach (JsonElement element in list.EnumerateArray())
        {
            string where = $"emitter {emitters.Count + 1}";
            EmitterData one = EmitterData.Plain(is2D);
            one.Name = $"Emitter {emitters.Count + 1}";
            Settings whole = new(element, where, "Name", "Space", "MaxParticles", "Emission", "Shape", "Start", "OverLife", "Forces", "Look");
            one.Name = whole.Text("Name", one.Name);
            where = $"emitter {one.Name}";
            whole = whole.Named(where);
            one.Space = whole.Choice("Space", one.Space);
            one.MaxParticles = whole.Whole("MaxParticles", one.MaxParticles, 1, MostParticles);

            if (whole.Group("Emission", "Delay", "Duration", "Looping", "Rate", "Bursts") is { } emission)
            {
                one.Delay = emission.Number("Delay", one.Delay, 0, 3600);
                one.Duration = emission.Number("Duration", one.Duration, 0, 3600);
                one.Looping = emission.Flag("Looping", one.Looping);
                one.Rate = emission.Number("Rate", one.Rate, 0, MostParticles);
                one.Bursts = emission.List("Bursts", (burst, at) =>
                {
                    Settings settings = new(burst, at, "Time", "Count");
                    return new EmitterBurstData(settings.Number("Time", 0, 0, 3600), settings.Whole("Count", 1, 1, MostParticles));
                });
                if (one.Looping && one.Duration < 0.01f)
                {
                    throw new InvalidDataException($"{emission.Where}: a loop's Duration is 0.01 or more");
                }
                foreach (EmitterBurstData burst in one.Bursts)
                {
                    if (one.Looping ? burst.Time >= one.Duration : burst.Time > one.Duration)
                    {
                        throw new InvalidDataException(FormattableString.Invariant(
                            $"{emission.Where}: a burst at {burst.Time} is after its Duration, {one.Duration}"));
                    }
                }
            }
            if (is2D && whole.Group("Shape", "Kind", "Radius", "Angle", "Size", "EdgeOnly") is { } shape2D)
            {
                one.Shape2D = shape2D.Choice("Kind", one.Shape2D);
                one.Radius = shape2D.Number("Radius", one.Radius, 0, 1000);
                one.Angle = shape2D.Number("Angle", one.Angle, -90, 180);
                one.BoxSize = shape2D.Two("Size", one.BoxSize, 0, 1000, "[x, y], each");
                one.SurfaceOnly = shape2D.Flag("EdgeOnly", one.SurfaceOnly);
            }
            if (!is2D && whole.Group("Shape", "Kind", "Radius", "Angle", "Size", "SurfaceOnly") is { } shape)
            {
                one.Shape = shape.Choice("Kind", one.Shape);
                one.Radius = shape.Number("Radius", one.Radius, 0, 1000);
                one.Angle = shape.Number("Angle", one.Angle, -90, 180);
                one.BoxSize = shape.Three("Size", one.BoxSize, 0, 1000, "[x, y, z], each");
                one.SurfaceOnly = shape.Flag("SurfaceOnly", one.SurfaceOnly);
            }
            if (whole.Group("Start", "Lifetime", "Speed", "Size", "Turn", "Spin", "Color") is { } start)
            {
                one.Lifetime = start.Range("Lifetime", one.Lifetime, 0.01f, 3600);
                one.Speed = start.Range("Speed", one.Speed, -1000, 1000);
                one.Size = start.Range("Size", one.Size, 0, 1000);
                one.Turn = start.Range("Turn", one.Turn, -36000, 36000);
                one.Spin = start.Range("Spin", one.Spin, -36000, 36000);
                (one.ColorA, one.ColorB) = start.Colors("Color", one.ColorA, one.ColorB);
            }
            ReadOnlySpan<string> curves = ["Size", "Speed", "Spin", "Opacity", "Color", "MaterialData"];
            if (whole.Group("OverLife", is2D ? curves : curves[..^1]) is { } over)
            {
                one.MaterialDataOverLife = over.Curve("MaterialData", 0, 1, one.MaterialDataOverLife);
                one.SizeOverLife = over.Curve("Size", 0, 1000);
                one.SpeedOverLife = over.Curve("Speed", -1000, 1000);
                one.SpinOverLife = over.Curve("Spin", -1000, 1000);
                one.OpacityOverLife = over.Curve("Opacity", 0, 1);
                one.ColorOverLife = over.Ramp("Color");
            }
            if (whole.Group("Forces", "Gravity", "Drag", "Wind", "Turbulence", "TurbulenceSize") is { } forces)
            {
                one.Gravity = forces.Number("Gravity", one.Gravity, -100, 100);
                one.Drag = forces.Number("Drag", one.Drag, 0, 1000);
                one.Wind = forces.Number("Wind", one.Wind, -10, 10);
                one.Turbulence = forces.Number("Turbulence", one.Turbulence, 0, 1000);
                one.TurbulenceSize = forces.Number("TurbulenceSize", one.TurbulenceSize, 0.01f, 10000);
            }
            ReadOnlySpan<string> looks = is2D
                ? ["Texture", "Material", "Facing", "Stretch", "InFront", "Unlit", "Columns", "Rows", "FrameRate", "RandomFrame"]
                : ["Material", "Facing", "Stretch", "Sorted", "Columns", "Rows", "FrameRate", "RandomFrame"];
            if (whole.Group("Look", looks) is { } look)
            {
                one.Material = look.Asset("Material");
                one.Stretch = look.Number("Stretch", one.Stretch, 0, 100);
                if (is2D)
                {
                    one.Texture = look.Asset("Texture");
                    one.Facing2D = look.Choice("Facing", one.Facing2D);
                    one.InFront = look.Choice("InFront", one.InFront);
                    one.Unlit = look.Flag("Unlit", one.Unlit);
                }
                else
                {
                    one.Facing = look.Choice("Facing", one.Facing);
                    one.Sorted = look.Flag("Sorted", one.Sorted);
                }
                one.Columns = look.Whole("Columns", one.Columns, 1, 256);
                one.Rows = look.Whole("Rows", one.Rows, 1, 256);
                one.FrameRate = look.Number("FrameRate", one.FrameRate, 0, 1000);
                one.RandomFrame = look.Flag("RandomFrame", one.RandomFrame);
                if (one.Columns * one.Rows > 256)
                {
                    throw new InvalidDataException($"{look.Where}: a flipbook has 256 frames at most");
                }
            }
            if (one.Material.IsNone && !is2D)
            {
                throw new InvalidDataException($"{where} needs a Material in its Look, a blended one's asset ID");
            }
            emitters.Add(one);
        }
        return emitters;
    }

    // A JSON object's settings, with where it is for what's wrong with them.
    private readonly struct Settings
    {
        private readonly JsonElement _element;

        public string Where { get; }

        // A mistyped key would otherwise be as if it weren't there.
        public Settings(JsonElement element, string where, params ReadOnlySpan<string> keys)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException($"{where} is a JSON object");
            }
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (!keys.Contains(property.Name))
                {
                    throw new InvalidDataException($"{where}: there's no {property.Name}; there are {string.Join(", ", keys.ToArray())}");
                }
            }
            (_element, Where) = (element, where);
        }

        private Settings(Settings settings, string where) => (_element, Where) = (settings._element, where);

        public Settings Named(string where) => new(this, where);

        public Settings? Group(string name, params ReadOnlySpan<string> keys) =>
            _element.TryGetProperty(name, out JsonElement value) ? new Settings(value, $"{Where}'s {name}", keys) : null;

        private InvalidDataException Wrong(string name, FormattableString what) =>
            new($"{Where}: {name} is {FormattableString.Invariant(what)}");

        private static bool Within(JsonElement value, float least, float most, out float number)
        {
            number = 0;
            return value.ValueKind == JsonValueKind.Number && value.TryGetSingle(out number) && number >= least && number <= most;
        }

        public string Text(string name, string fallback)
        {
            if (!_element.TryGetProperty(name, out JsonElement value))
            {
                return fallback;
            }
            return value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : throw Wrong(name, $"some text");
        }

        public T Choice<T>(string name, T fallback)
            where T : struct, Enum
        {
            if (!_element.TryGetProperty(name, out JsonElement value))
            {
                return fallback;
            }
            // By name alone: Enum.Parse takes numbers too.
            return value.ValueKind == JsonValueKind.String && Enum.GetNames<T>().Contains(value.GetString())
                ? Enum.Parse<T>(value.GetString()!)
                : throw Wrong(name, $"one of {string.Join(", ", Enum.GetNames<T>())}");
        }

        public bool Flag(string name, bool fallback)
        {
            if (!_element.TryGetProperty(name, out JsonElement value))
            {
                return fallback;
            }
            return value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : throw Wrong(name, $"true or false");
        }

        public float Number(string name, float fallback, float least, float most)
        {
            if (!_element.TryGetProperty(name, out JsonElement value))
            {
                return fallback;
            }
            return Within(value, least, most, out float number) ? number : throw Wrong(name, $"a number from {least} to {most}");
        }

        public int Whole(string name, int fallback, int least, int most)
        {
            if (!_element.TryGetProperty(name, out JsonElement value))
            {
                return fallback;
            }
            return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) && number >= least && number <= most
                ? number
                : throw Wrong(name, $"a whole number from {least} to {most}");
        }

        public ValueRange Range(string name, ValueRange fallback, float least, float most)
        {
            if (!_element.TryGetProperty(name, out JsonElement value))
            {
                return fallback;
            }
            if (Within(value, least, most, out float number))
            {
                return number;
            }
            return value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 2 &&
                Within(value[0], least, most, out float from) && Within(value[1], least, most, out float to) && from <= to
                    ? new ValueRange(from, to)
                    : throw Wrong(name, $"a number from {least} to {most}, or two, the lower first");
        }

        private static bool Three(JsonElement value, float least, float most, out Vector3 three)
        {
            three = default;
            return value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 3 && Within(value[0], least, most, out three.X) &&
                Within(value[1], least, most, out three.Y) && Within(value[2], least, most, out three.Z);
        }

        public Vector3 Three(string name, Vector3 fallback, float least, float most, string what)
        {
            if (!_element.TryGetProperty(name, out JsonElement value))
            {
                return fallback;
            }
            return Three(value, least, most, out Vector3 three) ? three : throw Wrong(name, $"{what} from {least} to {most}");
        }

        // The X and Y; the Z is the fallback's.
        public Vector3 Two(string name, Vector3 fallback, float least, float most, string what)
        {
            if (!_element.TryGetProperty(name, out JsonElement value))
            {
                return fallback;
            }
            return value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 2 && Within(value[0], least, most, out float x) &&
                Within(value[1], least, most, out float y) ? new Vector3(x, y, fallback.Z) : throw Wrong(name, $"{what} from {least} to {most}");
        }

        public (Vector3 A, Vector3 B) Colors(string name, Vector3 a, Vector3 b)
        {
            if (!_element.TryGetProperty(name, out JsonElement value))
            {
                return (a, b);
            }
            if (Three(value, 0, 1, out Vector3 one))
            {
                return (one, one);
            }
            return value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 2 && Three(value[0], 0, 1, out Vector3 from) &&
                Three(value[1], 0, 1, out Vector3 to)
                    ? (from, to)
                    : throw Wrong(name, $"[red, green, blue], each from 0 to 1, or two of those");
        }

        public IReadOnlyList<T> List<T>(string name, Func<JsonElement, string, T> read)
        {
            if (!_element.TryGetProperty(name, out JsonElement value))
            {
                return [];
            }
            string where = $"{Where}'s {name}";
            return value.ValueKind == JsonValueKind.Array ? [.. value.EnumerateArray().Select(one => read(one, where))] : throw Wrong(name, $"an array");
        }

        public Curve Curve(string name, float least, float most, Curve fallback = default)
        {
            if (!_element.TryGetProperty(name, out JsonElement value))
            {
                return fallback;
            }
            InvalidDataException wrong = Wrong(name,
                $"points, [time, value], each time from 0 to 1 and later than the last, each value from {least} to {most}");
            List<CurvePoint> points = [];
            foreach (JsonElement point in Items(value, wrong))
            {
                if (point.ValueKind != JsonValueKind.Array || point.GetArrayLength() != 2 || !Within(point[0], 0, 1, out float time) ||
                    !Within(point[1], least, most, out float at) || (points.Count > 0 && time <= points[^1].Time))
                {
                    throw wrong;
                }
                points.Add(new CurvePoint(time, at));
            }
            return new Curve([.. points]);
        }

        public ColorRamp Ramp(string name)
        {
            if (!_element.TryGetProperty(name, out JsonElement value))
            {
                return default;
            }
            InvalidDataException wrong = Wrong(name,
                $"colors, [time, [red, green, blue]], each time from 0 to 1 and later than the last, each color from 0 to 1");
            List<ColorStop> stops = [];
            foreach (JsonElement stop in Items(value, wrong))
            {
                if (stop.ValueKind != JsonValueKind.Array || stop.GetArrayLength() != 2 || !Within(stop[0], 0, 1, out float time) ||
                    !Three(stop[1], 0, 1, out Vector3 color) || (stops.Count > 0 && time <= stops[^1].Time))
                {
                    throw wrong;
                }
                stops.Add(new ColorStop(time, color));
            }
            return new ColorRamp([.. stops]);
        }

        private static IEnumerable<JsonElement> Items(JsonElement value, InvalidDataException wrong) =>
            value.ValueKind == JsonValueKind.Array && value.GetArrayLength() > 0 ? value.EnumerateArray() : throw wrong;

        public AssetId Asset(string name)
        {
            if (!_element.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            {
                return AssetId.None;
            }
            return value.ValueKind == JsonValueKind.String && AssetId.TryParse(value.GetString(), out AssetId id) ? id : throw Wrong(name, $"an asset ID");
        }
    }
}
