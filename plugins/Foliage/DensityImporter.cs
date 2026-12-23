using System.Runtime.InteropServices;
using System.Text;
using Crucible.Assets;
using Crucible.Binary;
using Crucible.Serialization;

namespace Crucible.Foliage.Editor;

/// <summary>A density map has no import settings: everything is in the file.</summary>
[Serialized]
public partial class DensityImportSettings;

/// <summary>
/// Where a ground's layers grow (ADR 0183): for each, a byte per texel, 0
/// for none to 255 for as many as its Density, seen from above in the ground
/// model's own space. The layers go with a <c>.crfoliage</c>'s by name; one
/// the map lacks grows nowhere.
/// </summary>
public sealed class DensityData
{
    /// <summary>The first texel's lowest corner.</summary>
    public float OriginX;
    public float OriginZ;

    /// <summary>A texel's side in meters, before the ground's scale.</summary>
    public float TexelSize = 0.5f;
    public int Width;
    public int Height;

    /// <summary>Each layer's texels: rows from the lowest Z, each from the lowest X.</summary>
    public List<(string Name, byte[] Texels)> Layers = [];

    /// <summary>A map over a rectangle, every texel of every layer the same.</summary>
    public static DensityData Filled(float originX, float originZ, float sizeX, float sizeZ, float texelSize,
        IEnumerable<string> layers, byte density)
    {
        DensityData map = new()
        {
            OriginX = originX,
            OriginZ = originZ,
            TexelSize = texelSize,
            Width = Math.Max(1, (int)MathF.Ceiling(sizeX / texelSize - 1e-3f)),
            Height = Math.Max(1, (int)MathF.Ceiling(sizeZ / texelSize - 1e-3f)),
        };
        foreach (string layer in layers)
        {
            byte[] texels = new byte[map.Width * map.Height];
            Array.Fill(texels, density);
            map.Layers.Add((layer, texels));
        }
        return map;
    }

    /// <summary>A layer's texels; null if it has none of that name.</summary>
    public byte[]? Layer(string name) => Layers.Find(layer => layer.Name == name).Texels;

    /// <summary>A layer's texels, the layer added with nothing growing if it had none.</summary>
    internal byte[] LayerAdded(string name)
    {
        if (Layer(name) is { } texels)
        {
            return texels;
        }
        byte[] added = new byte[Width * Height];
        Layers.Add((name, added));
        return added;
    }

    /// <summary>Its sections, into an authored or an imported file: they're the same.</summary>
    public void Write(ImportedFileWriter output)
    {
        DensityInfo info = new()
        {
            OriginX = OriginX,
            OriginZ = OriginZ,
            TexelSize = TexelSize,
            Width = (uint)Width,
            Height = (uint)Height,
            LayerCount = (uint)Layers.Count,
        };
        List<DensityLayer> layers = [];
        List<byte> names = [];
        byte[] texels = new byte[Width * Height * Layers.Count];
        foreach ((string name, byte[] own) in Layers)
        {
            byte[] text = Encoding.UTF8.GetBytes(name);
            own.CopyTo(texels, Width * Height * layers.Count);
            layers.Add(new DensityLayer { NameOffset = (uint)names.Count, NameLength = (uint)text.Length });
            names.AddRange(text);
        }
        output.Add(Tag.Of("INFO"), 1, MemoryMarshal.AsBytes(new ReadOnlySpan<DensityInfo>(in info)));
        output.Add(Tag.Of("LAYR"), 1, MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(layers)));
        output.Add(Tag.Of("NAME"), 1, CollectionsMarshal.AsSpan(names));
        output.Add(Tag.Of("TEXL"), 1, texels);
    }

    /// <summary>It as a <c>.crdensity</c>'s bytes, by way of a file in <paramref name="folder"/>.</summary>
    internal byte[] ToFile(string folder)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, $"density-{Guid.NewGuid():N}.tmp");
        try
        {
            using ImportedFileWriter writer = new(DensityImporter.Kind, DensityImporter.KindVersion);
            Write(writer);
            writer.Write(path, Compression.Fast);
            return File.ReadAllBytes(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>A map from its file, authored or imported; throws if it's wrong.</summary>
    public static DensityData Read(ReadOnlySpan<byte> bytes)
    {
        using ImportedFile file = ImportedFile.Parse(bytes, DensityImporter.Kind, DensityImporter.KindVersion);
        byte[] Section(string name) =>
            file.Find(Tag.Of(name)) is >= 0 and int index
                ? file.Read(index)
                : throw new InvalidDataException($"the density map has no {name}");
        byte[] header = Section("INFO"), texels = Section("TEXL"), names = Section("NAME");
        if (header.Length != Marshal.SizeOf<DensityInfo>())
        {
            throw new InvalidDataException("the density map's header is wrong");
        }
        DensityInfo info = MemoryMarshal.Read<DensityInfo>(header);
        DensityLayer[] layers = MemoryMarshal.Cast<byte, DensityLayer>(Section("LAYR")).ToArray();
        ulong size = (ulong)info.Width * info.Height;
        if (!(info.TexelSize > 0) || layers.Length != info.LayerCount || (ulong)texels.Length != size * info.LayerCount)
        {
            throw new InvalidDataException("the density map's sizes don't agree");
        }
        DensityData map = new()
        {
            OriginX = info.OriginX,
            OriginZ = info.OriginZ,
            TexelSize = info.TexelSize,
            Width = (int)info.Width,
            Height = (int)info.Height,
        };
        foreach (DensityLayer layer in layers)
        {
            if ((ulong)layer.NameOffset + layer.NameLength > (ulong)names.Length)
            {
                throw new InvalidDataException("the density map's names are wrong");
            }
            map.Layers.Add((Encoding.UTF8.GetString(names, (int)layer.NameOffset, (int)layer.NameLength),
                texels.AsSpan((int)size * map.Layers.Count, (int)size).ToArray()));
        }
        return map;
    }
}

/// <summary>
/// Imports density maps (ADR 0183): an authored <c>.crdensity</c>, which is
/// already a DENS file (FoliageFile.h), checked and written again as a
/// <c>.crden</c>.
/// </summary>
public sealed class DensityImporter : Importer<DensityImportSettings>
{
    public static readonly uint Kind = Tag.Of("DENS");
    public const uint KindVersion = 1; // as densityFileVersion
    public const string FileExtension = ".crdensity";
    public const string ImportedExtension = ".crden";

    public override string Name => "Density";

    public override string? Icon => "grid-3x3";

    public override int Version => 1;

    public override IReadOnlyList<string> Extensions => [FileExtension];

    public override string OutputExtension => ImportedExtension;

    public override void Import(ImportContext context, DensityImportSettings settings) =>
        DensityData.Read(context.ReadSource()).Write(context.CreateOutput(Kind, KindVersion));
}
