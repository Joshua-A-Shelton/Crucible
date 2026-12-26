using System.Numerics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Crucible.Animation;
using Crucible.Assets;

namespace Crucible.Particles.Editor;

// Writing an effect's file (ADR 0185): what its tab saves.
public sealed partial class ParticlesImporter
{
    private static readonly JsonSerializerOptions _json =
        new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// A file's JSON with these emitters: only the settings that aren't what
    /// they'd be left out, and whatever else the file has (its GUID) as it was.
    /// </summary>
    internal static string Format(JsonObject file, IEnumerable<EmitterData> emitters)
    {
        JsonObject root = (JsonObject)file.DeepClone();
        root["Emitters"] = new JsonArray([.. emitters.Select(Json)]);
        return root.ToJsonString(_json).ReplaceLineEndings("\n") + "\n";
    }

    private static JsonObject Json(EmitterData one)
    {
        EmitterData plain = EmitterData.Plain(one.Is2D);
        JsonObject emitter = new() { ["Name"] = one.Name };
        Put(emitter, "Space", one.Space, plain.Space, value => value.ToString());
        Put(emitter, "MaxParticles", one.MaxParticles, plain.MaxParticles, value => value);

        JsonObject emission = [];
        Put(emission, "Delay", one.Delay, plain.Delay, value => value);
        Put(emission, "Duration", one.Duration, plain.Duration, value => value);
        Put(emission, "Looping", one.Looping, plain.Looping, value => value);
        Put(emission, "Rate", one.Rate, plain.Rate, value => value);
        if (one.Bursts.Count > 0)
        {
            emission["Bursts"] = new JsonArray([.. one.Bursts.Select(burst => new JsonObject { ["Time"] = burst.Time, ["Count"] = burst.Count })]);
        }
        Group(emitter, "Emission", emission);

        JsonObject shape = [];
        if (one.Is2D)
        {
            Put(shape, "Kind", one.Shape2D, plain.Shape2D, value => value.ToString());
        }
        else
        {
            Put(shape, "Kind", one.Shape, plain.Shape, value => value.ToString());
        }
        Put(shape, "Radius", one.Radius, plain.Radius, value => value);
        Put(shape, "Angle", one.Angle, plain.Angle, value => value);
        Put(shape, "Size", one.BoxSize, plain.BoxSize, one.Is2D ? value => new JsonArray(value.X, value.Y) : Three);
        Put(shape, one.Is2D ? "EdgeOnly" : "SurfaceOnly", one.SurfaceOnly, plain.SurfaceOnly, value => value);
        Group(emitter, "Shape", shape);

        JsonObject start = [];
        Put(start, "Lifetime", one.Lifetime, plain.Lifetime, Range);
        Put(start, "Speed", one.Speed, plain.Speed, Range);
        Put(start, "Size", one.Size, plain.Size, Range);
        Put(start, "Turn", one.Turn, plain.Turn, Range);
        Put(start, "Spin", one.Spin, plain.Spin, Range);
        Put(start, "Color", (one.ColorA, one.ColorB), (plain.ColorA, plain.ColorB),
            value => value.ColorA == value.ColorB ? Three(value.ColorA) : new JsonArray(Three(value.ColorA), Three(value.ColorB)));
        Group(emitter, "Start", start);

        JsonObject over = [];
        Put(over, "Size", one.SizeOverLife, default, Points);
        Put(over, "Speed", one.SpeedOverLife, default, Points);
        Put(over, "Spin", one.SpinOverLife, default, Points);
        Put(over, "Opacity", one.OpacityOverLife, default, Points);
        Put(over, "Color", one.ColorOverLife, default,
            value => new JsonArray([.. value.Stops.ToArray().Select(stop => new JsonArray(stop.Time, Three(stop.Color)))]));
        if (one.Is2D)
        {
            Put(over, "MaterialData", one.MaterialDataOverLife, plain.MaterialDataOverLife, Points);
        }
        Group(emitter, "OverLife", over);

        JsonObject forces = [];
        Put(forces, "Gravity", one.Gravity, plain.Gravity, value => value);
        Put(forces, "Drag", one.Drag, plain.Drag, value => value);
        Put(forces, "Wind", one.Wind, plain.Wind, value => value);
        Put(forces, "Turbulence", one.Turbulence, plain.Turbulence, value => value);
        Put(forces, "TurbulenceSize", one.TurbulenceSize, plain.TurbulenceSize, value => value);
        Group(emitter, "Forces", forces);

        JsonObject look = [];
        Put(look, "Material", one.Material, AssetId.None, value => value.ToString());
        if (one.Is2D)
        {
            Put(look, "Texture", one.Texture, AssetId.None, value => value.ToString());
            Put(look, "Facing", one.Facing2D, plain.Facing2D, value => value.ToString());
            Put(look, "InFront", one.InFront, plain.InFront, value => value.ToString());
            Put(look, "Unlit", one.Unlit, plain.Unlit, value => value);
        }
        else
        {
            Put(look, "Facing", one.Facing, plain.Facing, value => value.ToString());
            Put(look, "Sorted", one.Sorted, plain.Sorted, value => value);
        }
        Put(look, "Stretch", one.Stretch, plain.Stretch, value => value);
        Put(look, "Columns", one.Columns, plain.Columns, value => value);
        Put(look, "Rows", one.Rows, plain.Rows, value => value);
        Put(look, "FrameRate", one.FrameRate, plain.FrameRate, value => value);
        Put(look, "RandomFrame", one.RandomFrame, plain.RandomFrame, value => value);
        Group(emitter, "Look", look);
        return emitter;
    }

    private static void Put<T>(JsonObject to, string name, T value, T plain, Func<T, JsonNode> json) where T : IEquatable<T>
    {
        if (!value.Equals(plain))
        {
            to[name] = json(value);
        }
    }

    private static void Put(JsonObject to, string name, Enum value, Enum plain, Func<Enum, JsonNode> json)
    {
        if (!value.Equals(plain))
        {
            to[name] = json(value);
        }
    }

    private static void Group(JsonObject emitter, string name, JsonObject group)
    {
        if (group.Count > 0)
        {
            emitter[name] = group;
        }
    }

    private static JsonNode Three(Vector3 value) => new JsonArray(value.X, value.Y, value.Z);

    private static JsonNode Range(ValueRange value) => value.From == value.To ? JsonValue.Create(value.From) : new JsonArray(value.From, value.To);

    private static JsonNode Points(Curve value) =>
        new JsonArray([.. value.Points.ToArray().Select(point => new JsonArray(point.Time, point.Value))]);
}
