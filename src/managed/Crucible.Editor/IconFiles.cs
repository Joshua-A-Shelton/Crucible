using System.Buffers.Binary;
using System.IO.Compression;
using Crucible.Importers;
using ImportersApi = Crucible.Importers.Api;

namespace Crucible.Editor;

/// <summary>
/// A game's icon files (ADR 0140), made when it's packaged from the image
/// Build Settings picks: the source's pixels exactly (decoded as a sprite
/// is), centred on a transparent square, scaled down with their alpha
/// premultiplied (so edges don't darken), and written as a PNG (Data/Icon.png,
/// Linux's beside the executable), an ICO of PNGs (Windows' executable), and
/// on macOS an ICNS of PNGs (the app bundle's, ADR 0181).
/// </summary>
internal static class IconFiles
{
    /// <summary>The sizes an ICO holds, largest first.</summary>
    public static readonly int[] IcoSizes = [256, 128, 64, 48, 32, 24, 16];

    /// <summary>A square RGBA8 picture of an image file, its longer side; null if it can't be read.</summary>
    public static (byte[] Pixels, int Side)? SquareOf(ReadOnlySpan<byte> source)
    {
        TextureImportHandle texture;
        try
        {
            texture = ImportersApi.ImportTexture(source, new TextureSettings { Usage = TextureUsage.Sprite });
        }
        catch (CrucibleException)
        {
            return null;
        }
        try
        {
            Crucible.Assets.TextureInfo info = ImportersApi.TextureInfo(texture);
            int width = (int)info.Width, height = (int)info.Height;
            byte[] rgba = new byte[ImportersApi.TextureMipSize(texture, 0)];
            ImportersApi.CopyTextureMip(texture, 0, rgba);
            int side = Math.Max(width, height);
            byte[] square = new byte[side * side * 4];
            int left = (side - width) / 2, top = (side - height) / 2;
            for (int y = 0; y < height; ++y)
            {
                rgba.AsSpan(y * width * 4, width * 4).CopyTo(square.AsSpan(((top + y) * side + left) * 4));
            }
            return (square, side);
        }
        finally
        {
            ImportersApi.DestroyTextureImport(texture);
        }
    }

    /// <summary>A square picture scaled to <paramref name="size"/>: each pixel the area-weighted average of what it covers, alpha premultiplied.</summary>
    public static byte[] Resize(byte[] pixels, int side, int size)
    {
        byte[] result = new byte[size * size * 4];
        double scale = (double)side / size;
        for (int y = 0; y < size; ++y)
        {
            for (int x = 0; x < size; ++x)
            {
                double x0 = x * scale, x1 = x0 + scale, y0 = y * scale, y1 = y0 + scale;
                double r = 0, g = 0, b = 0, a = 0, area = 0;
                for (int sy = (int)y0; sy < Math.Min(side, (int)Math.Ceiling(y1)); ++sy)
                {
                    double wy = Math.Min(y1, sy + 1) - Math.Max(y0, sy);
                    for (int sx = (int)x0; sx < Math.Min(side, (int)Math.Ceiling(x1)); ++sx)
                    {
                        double w = wy * (Math.Min(x1, sx + 1) - Math.Max(x0, sx));
                        int at = (sy * side + sx) * 4;
                        double alpha = pixels[at + 3] / 255.0 * w;
                        r += pixels[at] * alpha;
                        g += pixels[at + 1] * alpha;
                        b += pixels[at + 2] * alpha;
                        a += alpha;
                        area += w;
                    }
                }
                int to = (y * size + x) * 4;
                if (a > 0)
                {
                    result[to] = (byte)Math.Round(r / a);
                    result[to + 1] = (byte)Math.Round(g / a);
                    result[to + 2] = (byte)Math.Round(b / a);
                }
                result[to + 3] = (byte)Math.Round(255 * a / Math.Max(area, 1e-9));
            }
        }
        return result;
    }

    /// <summary>A PNG of RGBA8 pixels, rows top first.</summary>
    public static byte[] Png(byte[] pixels, int width, int height)
    {
        using MemoryStream raw = new();
        using (ZLibStream zlib = new(raw, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            for (int y = 0; y < height; ++y)
            {
                zlib.WriteByte(0); // no filter
                zlib.Write(pixels, y * width * 4, width * 4);
            }
        }
        using MemoryStream png = new();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        byte[] header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; // bits per channel
        header[9] = 6; // RGBA
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", raw.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    /// <summary>An ICO of PNGs, one per size given.</summary>
    public static byte[] Ico(IReadOnlyList<(int Size, byte[] Png)> images)
    {
        using MemoryStream ico = new();
        using BinaryWriter writer = new(ico);
        writer.Write((ushort)0);
        writer.Write((ushort)1); // an icon
        writer.Write((ushort)images.Count);
        int offset = 6 + 16 * images.Count;
        foreach ((int size, byte[] png) in images)
        {
            writer.Write((byte)(size % 256)); // 0 means 256
            writer.Write((byte)(size % 256));
            writer.Write((byte)0); // no palette
            writer.Write((byte)0);
            writer.Write((ushort)1); // planes
            writer.Write((ushort)32); // bits per pixel
            writer.Write(png.Length);
            writer.Write(offset);
            offset += png.Length;
        }
        foreach ((int _, byte[] png) in images)
        {
            writer.Write(png);
        }
        writer.Flush();
        return ico.ToArray();
    }

    /// <summary>A game's icon from its image file: its 256 px PNG and its ICO; null if the image can't be read.</summary>
    public static (byte[] Png, byte[] Ico)? Make(ReadOnlySpan<byte> source)
    {
        if (SquareOf(source) is not var (pixels, side))
        {
            return null;
        }
        (int Size, byte[] Png)[] images = [.. IcoSizes.Select(size => (size, Png(Resize(pixels, side, size), size, size)))];
        return (images[0].Png, Ico(images));
    }

    /// <summary>
    /// The ICNS types of PNG icons (ADR 0181) by pixel size, as macOS reads
    /// them: 16 to 512 px each once, and 1024 px (512 at 2x) when the source
    /// is that large. The 2x types of smaller sizes are left out; macOS picks
    /// the same pixel sizes by their 1x types.
    /// </summary>
    public static readonly (string Type, int Size)[] IcnsTypes =
        [("icp4", 16), ("icp5", 32), ("icp6", 64), ("ic07", 128), ("ic08", 256), ("ic09", 512), ("ic10", 1024)];

    /// <summary>An ICNS of PNGs (ADR 0181), one per type given: its header, then each image with its type and length.</summary>
    public static byte[] Icns(IReadOnlyList<(string Type, byte[] Png)> images)
    {
        using MemoryStream icns = new();
        Span<byte> length = stackalloc byte[4];
        icns.Write("icns"u8);
        BinaryPrimitives.WriteInt32BigEndian(length, 8 + images.Sum(image => 8 + image.Png.Length));
        icns.Write(length);
        foreach ((string type, byte[] png) in images)
        {
            icns.Write(System.Text.Encoding.ASCII.GetBytes(type));
            BinaryPrimitives.WriteInt32BigEndian(length, 8 + png.Length);
            icns.Write(length);
            icns.Write(png);
        }
        return icns.ToArray();
    }

    /// <summary>A macOS app bundle's icon from an image file (ADR 0181); null if the image can't be read.</summary>
    public static byte[]? MakeIcns(ReadOnlySpan<byte> source)
    {
        if (SquareOf(source) is not var (pixels, side))
        {
            return null;
        }
        return Icns([.. IcnsTypes.Where(type => type.Size <= Math.Max(side, 512))
            .Select(type => (type.Type, Png(Resize(pixels, side, type.Size), type.Size, type.Size)))]);
    }

    /// <summary>
    /// The editor's icon as a texture for its title bar (ADR 0140): the
    /// picture of Crucible.ico beside the editor nearest 32 px (cut close to
    /// the crucible), with its mips; none if it isn't there or can't be read.
    /// Kept while the editor runs.
    /// </summary>
    public static Crucible.Render.TextureHandle TitleBarTexture()
    {
        string ico = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath ?? "") ?? "", "Crucible.ico");
        try
        {
            byte[] file = File.ReadAllBytes(ico);
            int count = BitConverter.ToUInt16(file, 4), best = -1, bestSize = 0;
            for (int i = 0; i < count; ++i)
            {
                int size = file[6 + 16 * i] == 0 ? 256 : file[6 + 16 * i];
                if (best < 0 || Math.Abs(size - 32) < Math.Abs(bestSize - 32))
                {
                    (best, bestSize) = (i, size);
                }
            }
            int length = BitConverter.ToInt32(file, 6 + 16 * best + 8), offset = BitConverter.ToInt32(file, 6 + 16 * best + 12);
            return best >= 0 && SquareOf(file.AsSpan(offset, length)) is { } square ? TextureOf(square.Pixels, square.Side) : default;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
                                              or IndexOutOfRangeException)
        {
            return default;
        }
    }

    /// <summary>
    /// A project's icon (its Build Settings' Icon, ADR 0140) for the start
    /// screen (ADR 0166), read from its source image without opening the
    /// project; none if it has none or it can't be read. The caller frees it.
    /// </summary>
    public static Crucible.Render.TextureHandle ProjectTexture(string projectFile)
    {
        try
        {
            if (System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllBytes(projectFile))?["Build"]?["Icon"]?.GetValue<string>()
                    is not { Length: > 0 } id || !Guid.TryParse(id, out Guid guid) || guid == Guid.Empty)
            {
                return default;
            }
            // Its sidecar names the ID; the image is beside it.
            string assets = Path.Combine(Path.GetDirectoryName(projectFile) ?? "", "Assets");
            string wanted = guid.ToString("D");
            foreach (string sidecar in Directory.EnumerateFiles(assets, "*" + Crucible.Assets.Sidecar.Extension, SearchOption.AllDirectories))
            {
                if (File.ReadAllText(sidecar).Contains(wanted, StringComparison.OrdinalIgnoreCase))
                {
                    string image = sidecar[..^Crucible.Assets.Sidecar.Extension.Length];
                    return SquareOf(File.ReadAllBytes(image)) is { } square ? TextureOf(square.Pixels, square.Side) : default;
                }
            }
            return default;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
                                              or InvalidOperationException or FormatException
                                              or System.Text.Json.JsonException)
        {
            return default;
        }
    }

    // A texture of a square RGBA8 picture with its mips, through an imported
    // texture file, as the renderer loads them.
    private static Crucible.Render.TextureHandle TextureOf(byte[] pixels, int side)
    {
        string temp = Path.Combine(Path.GetTempPath(), $"crucible-icon-{Environment.ProcessId}-{Guid.NewGuid():N}.crtexture");
        try
        {
            using (Crucible.Binary.ImportedFileWriter writer = new(Crucible.Binary.Tag.Of("TXTR"), 1))
            {
                List<byte[]> mips = [pixels];
                for (int mip = side / 2; mip >= 1; mip /= 2)
                {
                    mips.Add(Resize(pixels, side, mip));
                }
                Crucible.Assets.TextureInfo info = new()
                {
                    Format = Crucible.Assets.TextureFormat.Rgba8, Width = (uint)side, Height = (uint)side, MipCount = (uint)mips.Count, Srgb = 1,
                };
                writer.Add(Crucible.Binary.Tag.Of("INFO"), 1,
                    System.Runtime.InteropServices.MemoryMarshal.AsBytes(new ReadOnlySpan<Crucible.Assets.TextureInfo>(in info)));
                for (int mip = 0; mip < mips.Count; ++mip)
                {
                    writer.Add(Crucible.Binary.Tag.Of($"MIP{mip:X}"), 1, mips[mip]);
                }
                writer.Write(temp, Crucible.Binary.Compression.None);
            }
            return Crucible.Render.Api.LoadTexture(File.ReadAllBytes(temp));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CrucibleException)
        {
            return default;
        }
        finally
        {
            File.Delete(temp);
        }
    }

    private static void Chunk(Stream png, string type, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        png.Write(number);
        byte[] typed = [.. System.Text.Encoding.ASCII.GetBytes(type), .. data];
        png.Write(typed);
        BinaryPrimitives.WriteUInt32BigEndian(number, Crc(typed));
        png.Write(number);
    }

    private static readonly uint[] _crcTable = [.. Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; ++k)
        {
            c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        }
        return c;
    })];

    private static uint Crc(byte[] bytes)
    {
        uint c = 0xFFFFFFFFu;
        foreach (byte b in bytes)
        {
            c = _crcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        }
        return c ^ 0xFFFFFFFFu;
    }
}
