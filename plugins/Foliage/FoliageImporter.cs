using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Crucible.Assets;
using Crucible.Binary;
using Crucible.Serialization;

namespace Crucible.Foliage.Editor;

/// <summary>A set of layers has no import settings: everything is in the file.</summary>
[Serialized]
public partial class FoliageImportSettings;

/// <summary>How a layer's plants grow in clumps: how wide they are, and how much each plant takes from its clump, 0 to 1.</summary>
public sealed class ClumpData
{
    /// <summary>Meters across.</summary>
    public float Size = 2;
    public float Height;
    public float Color;
    public float Turn;

    /// <summary>How far a clump's plants lean together; at 1, about 30 degrees.</summary>
    public float Lean;
}

/// <summary>One layer of plants, as its file holds it.</summary>
public sealed class FoliageLayerData
{
    /// <summary>What a density map knows the layer by, so no two of a file share one.</summary>
    public string Name = "Layer 1";
    public AssetId Model;

    /// <summary>In place of the model's own; none keeps those.</summary>
    public AssetId Material;

    /// <summary>The most plants per square meter.</summary>
    public float Density = 4;
    public float MinScale = 0.8f;
    public float MaxScale = 1.2f;

    /// <summary>The steepest ground it grows on, in degrees.</summary>
    public float MaxSlope = 45;

    /// <summary>Leans with the ground; false stands upright.</summary>
    public bool FollowSlope;

    /// <summary>Each plant is tinted between these two, in sRGB from 0 to 1.</summary>
    public float[] ColorA = [1, 1, 1];
    public float[] ColorB = [1, 1, 1];

    /// <summary>How far it's drawn, in meters: whole to a third of it, then fewer and fewer.</summary>
    public float ViewDistance = 60;
    public bool CastShadows;
    public ClumpData Clumps = new();
}

/// <summary>
/// Imports what a ground grows (ADR 0183): an authored <c>.crfoliage</c>
/// (JSON with its GUID inside), checked so a mistake fails the import saying
/// where, into a <c>.crfol</c>: a FOLI file (FoliageFile.h).
/// </summary>
/// <remarks>
/// <code>
/// {
///   "$guid": "…",
///   "Layers": [
///     {
///       "Name": "Meadow grass",
///       "Model": "…",            the plant's model: its asset ID
///       "Material": null,        in place of the model's own
///       "Density": 4,            the most plants per square meter
///       "MinScale": 0.8,
///       "MaxScale": 1.2,
///       "MaxSlope": 45,          degrees
///       "FollowSlope": false,    or stands upright
///       "ColorA": [1, 1, 1],     each plant is tinted between these
///       "ColorB": [1, 1, 1],
///       "ViewDistance": 60,      meters
///       "CastShadows": false,
///       "Clumps": { "Size": 2, "Height": 0, "Color": 0, "Turn": 0, "Lean": 0 }
///     }
///   ]
/// }
/// </code>
/// All but Model may be left out, for the values shown.
/// </remarks>
public sealed class FoliageImporter : Importer<FoliageImportSettings>
{
    public static readonly uint Kind = Tag.Of("FOLI");
    public const uint KindVersion = 1; // as foliageFileVersion
    public const string FileExtension = ".crfoliage";
    public const string ImportedExtension = ".crfol";

    /// <summary>The furthest a layer may be drawn, in meters: every plant within it is kept in GPU memory.</summary>
    public const float FurthestView = 500;

    public override string Name => "Foliage";

    public override bool IsText => true;

    public override string? Icon => "sprout";

    public override int Version => 1;

    public override IReadOnlyList<string> Extensions => [FileExtension];

    public override string OutputExtension => ImportedExtension;

    public override void Import(ImportContext context, FoliageImportSettings settings)
    {
        List<FoliageLayerData> layers = Read(context.ReadSource());
        List<FoliageLayer> baked = [];
        List<byte> names = [];
        foreach (FoliageLayerData layer in layers)
        {
            byte[] name = Encoding.UTF8.GetBytes(layer.Name);
            FoliageLayer one = new()
            {
                Model = layer.Model,
                Material = layer.Material,
                Density = layer.Density,
                MinScale = layer.MinScale,
                MaxScale = layer.MaxScale,
                MaxSlope = layer.MaxSlope,
                FollowSlope = layer.FollowSlope ? 1u : 0u,
                ViewDistance = layer.ViewDistance,
                CastShadows = layer.CastShadows ? 1u : 0u,
                ClumpSize = layer.Clumps.Size,
                ClumpHeight = layer.Clumps.Height,
                ClumpColor = layer.Clumps.Color,
                ClumpTurn = layer.Clumps.Turn,
                ClumpLean = layer.Clumps.Lean,
                NameOffset = (uint)names.Count,
                NameLength = (uint)name.Length,
            };
            for (int c = 0; c < 3; ++c)
            {
                one.ColorA[c] = layer.ColorA[c];
                one.ColorB[c] = layer.ColorB[c];
            }
            baked.Add(one);
            names.AddRange(name);
            context.Reference(layer.Model);
            if (!layer.Material.IsNone)
            {
                context.Reference(layer.Material);
            }
        }
        ImportedFileWriter output = context.CreateOutput(Kind, KindVersion);
        output.Add(Tag.Of("LAYR"), 1, MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(baked)));
        output.Add(Tag.Of("NAME"), 1, CollectionsMarshal.AsSpan(names));
    }

    private static readonly string[] LayerKeys =
    [
        "Name", "Model", "Material", "Density", "MinScale", "MaxScale", "MaxSlope", "FollowSlope", "ColorA", "ColorB",
        "ViewDistance", "CastShadows", "Clumps",
    ];

    private static readonly string[] ClumpKeys = ["Size", "Height", "Color", "Turn", "Lean"];

    /// <summary>The layers from a file's JSON; throws, saying where, if it's wrong.</summary>
    public static List<FoliageLayerData> Read(ReadOnlySpan<byte> json)
    {
        using JsonDocument document = JsonDocument.Parse(json.ToArray());
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Layers", out JsonElement list) ||
            list.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("foliage is a JSON object with Layers, an array");
        }
        List<FoliageLayerData> layers = [];
        foreach (JsonElement element in list.EnumerateArray())
        {
            string where = $"layer {layers.Count + 1}";
            Known(element, LayerKeys, where);
            FoliageLayerData layer = new() { Name = $"Layer {layers.Count + 1}" };
            if (element.TryGetProperty("Name", out JsonElement name))
            {
                layer.Name = name.ValueKind == JsonValueKind.String && name.GetString() is { Length: > 0 } text
                    ? text
                    : throw new InvalidDataException($"{where}: Name is some text");
            }
            if (layers.Any(other => other.Name == layer.Name))
            {
                throw new InvalidDataException($"two layers are named {layer.Name}; a density map tells them apart by name");
            }
            where = $"layer {layer.Name}";
            layer.Model = Asset(element, "Model", where);
            if (layer.Model.IsNone)
            {
                throw new InvalidDataException($"{where} needs a Model, the plant's asset ID");
            }
            layer.Material = Asset(element, "Material", where);
            layer.Density = Number(element, "Density", layer.Density, 0.001f, 256, where);
            layer.MinScale = Number(element, "MinScale", layer.MinScale, 0.001f, 1000, where);
            layer.MaxScale = Number(element, "MaxScale", Math.Max(layer.MaxScale, layer.MinScale), 0.001f, 1000, where);
            if (layer.MinScale > layer.MaxScale)
            {
                throw new InvalidDataException($"{where}: MinScale is more than MaxScale");
            }
            layer.MaxSlope = Number(element, "MaxSlope", layer.MaxSlope, 0, 90, where);
            layer.FollowSlope = Flag(element, "FollowSlope", layer.FollowSlope, where);
            layer.ColorA = Color(element, "ColorA", layer.ColorA, where);
            layer.ColorB = Color(element, "ColorB", layer.ColorB, where);
            layer.ViewDistance = Number(element, "ViewDistance", layer.ViewDistance, 1, FurthestView, where);
            layer.CastShadows = Flag(element, "CastShadows", layer.CastShadows, where);
            if (element.TryGetProperty("Clumps", out JsonElement clumps))
            {
                where += "'s Clumps";
                Known(clumps, ClumpKeys, where);
                layer.Clumps.Size = Number(clumps, "Size", layer.Clumps.Size, 0.05f, 1000, where);
                layer.Clumps.Height = Number(clumps, "Height", 0, 0, 1, where);
                layer.Clumps.Color = Number(clumps, "Color", 0, 0, 1, where);
                layer.Clumps.Turn = Number(clumps, "Turn", 0, 0, 1, where);
                layer.Clumps.Lean = Number(clumps, "Lean", 0, 0, 1, where);
            }
            layers.Add(layer);
        }
        return layers;
    }

    // A mistyped key would otherwise be as if it weren't there.
    private static void Known(JsonElement element, string[] keys, string where)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"{where} is a JSON object");
        }
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!keys.Contains(property.Name))
            {
                throw new InvalidDataException($"{where}: there's no {property.Name}; there are {string.Join(", ", keys)}");
            }
        }
    }

    private static AssetId Asset(JsonElement element, string name, string where)
    {
        if (!element.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
        {
            return AssetId.None;
        }
        return value.ValueKind == JsonValueKind.String && AssetId.TryParse(value.GetString(), out AssetId id)
            ? id
            : throw new InvalidDataException($"{where}: {name} is an asset ID");
    }

    private static float Number(JsonElement element, string name, float fallback, float least, float most, string where)
    {
        if (!element.TryGetProperty(name, out JsonElement value))
        {
            return fallback;
        }
        return value.ValueKind == JsonValueKind.Number && value.TryGetSingle(out float number) && number >= least && number <= most
            ? number
            : throw new InvalidDataException(FormattableString.Invariant($"{where}: {name} is a number from {least} to {most}"));
    }

    private static bool Flag(JsonElement element, string name, bool fallback, string where)
    {
        if (!element.TryGetProperty(name, out JsonElement value))
        {
            return fallback;
        }
        return value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : throw new InvalidDataException($"{where}: {name} is true or false");
    }

    private static float[] Color(JsonElement element, string name, float[] fallback, string where)
    {
        if (!element.TryGetProperty(name, out JsonElement value))
        {
            return fallback;
        }
        if (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 3 &&
            value.EnumerateArray().All(c => c.ValueKind == JsonValueKind.Number && c.GetSingle() is >= 0 and <= 1))
        {
            return [.. value.EnumerateArray().Select(c => c.GetSingle())];
        }
        throw new InvalidDataException($"{where}: {name} is [red, green, blue], each from 0 to 1");
    }
}
