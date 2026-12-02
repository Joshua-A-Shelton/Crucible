using System.Buffers.Binary;
using System.IO.Compression;
using Crucible.Binary;
using Crucible.Render;

namespace Crucible.Steam;

/// <summary>
/// Steam's glyphs as textures (ADR 0145): Steam hands out PNG files, and a
/// game has no image decoder (importing is the editor's), so this reads the
/// PNGs it makes, 8-bit, not interlaced, grey or colour with or without
/// alpha, into an RGBA texture.
/// </summary>
internal static class PngTexture
{
    private static readonly byte[] _signature = [137, 80, 78, 71, 13, 10, 26, 10];

    /// <summary>A PNG file as a texture; none if it can't be read.</summary>
    public static TextureHandle Load(string path)
    {
        try
        {
            if (Decode(File.ReadAllBytes(path)) is not var (pixels, width, height))
            {
                return default;
            }
            string temporary = Path.Combine(Path.GetTempPath(), $"crucible-glyph-{Environment.ProcessId}-{Guid.NewGuid():N}");
            try
            {
                using (ImportedFileWriter writer = new(Tag.Of("TXTR"), 1))
                {
                    Assets.TextureInfo info = new()
                    {
                        Format = Assets.TextureFormat.Rgba8,
                        Width = (uint)width,
                        Height = (uint)height,
                        MipCount = 1,
                        Srgb = 1,
                    };
                    writer.Add(Tag.Of("INFO"), 1, System.Runtime.InteropServices.MemoryMarshal.AsBytes(new ReadOnlySpan<Assets.TextureInfo>(in info)));
                    writer.Add(Tag.Of("MIP0"), 1, pixels);
                    writer.Write(temporary, Compression.None);
                }
                return Crucible.Render.Api.LoadTexture(File.ReadAllBytes(temporary));
            }
            finally
            {
                File.Delete(temporary);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CrucibleException or InvalidDataException)
        {
            return default;
        }
    }

    /// <summary>A PNG's pixels as RGBA, top row first; null for one it doesn't read.</summary>
    public static (byte[] Pixels, int Width, int Height)? Decode(ReadOnlySpan<byte> png)
    {
        if (png.Length < 8 || !png[..8].SequenceEqual(_signature))
        {
            return null;
        }
        int width = 0, height = 0, channels = 0;
        using MemoryStream compressed = new();
        for (int at = 8; at + 12 <= png.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png[at..]);
            if (length < 0 || at + 12 + length > png.Length)
            {
                return null;
            }
            ReadOnlySpan<byte> type = png.Slice(at + 4, 4);
            ReadOnlySpan<byte> data = png.Slice(at + 8, length);
            if (type.SequenceEqual("IHDR"u8))
            {
                width = BinaryPrimitives.ReadInt32BigEndian(data);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                int depth = data[8], colour = data[9], interlace = data[12];
                channels = colour switch { 0 => 1, 2 => 3, 4 => 2, 6 => 4, _ => 0 };
                if (depth != 8 || interlace != 0 || channels == 0 || width <= 0 || height <= 0 || width > 4096 || height > 4096)
                {
                    return null;
                }
            }
            else if (type.SequenceEqual("IDAT"u8))
            {
                compressed.Write(data);
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                break;
            }
            at += 12 + length;
        }
        if (channels == 0)
        {
            return null;
        }
        int stride = width * channels;
        byte[] raw = new byte[(stride + 1) * height];
        compressed.Position = 0;
        using (ZLibStream inflate = new(compressed, CompressionMode.Decompress))
        {
            inflate.ReadExactly(raw);
        }
        byte[] rows = new byte[stride * height];
        for (int y = 0; y < height; ++y)
        {
            int filter = raw[y * (stride + 1)];
            ReadOnlySpan<byte> line = raw.AsSpan(y * (stride + 1) + 1, stride);
            Span<byte> row = rows.AsSpan(y * stride, stride);
            ReadOnlySpan<byte> above = y > 0 ? rows.AsSpan((y - 1) * stride, stride) : new byte[stride];
            for (int x = 0; x < stride; ++x)
            {
                int left = x >= channels ? row[x - channels] : 0;
                int up = above[x];
                int corner = x >= channels ? above[x - channels] : 0;
                int predicted = filter switch
                {
                    0 => 0,
                    1 => left,
                    2 => up,
                    3 => (left + up) / 2,
                    4 => Paeth(left, up, corner),
                    _ => -1,
                };
                if (predicted < 0)
                {
                    return null;
                }
                row[x] = (byte)(line[x] + predicted);
            }
        }
        byte[] rgba = new byte[width * height * 4];
        for (int i = 0; i < width * height; ++i)
        {
            ReadOnlySpan<byte> pixel = rows.AsSpan(i * channels, channels);
            (byte r, byte g, byte b, byte a) = channels switch
            {
                1 => (pixel[0], pixel[0], pixel[0], (byte)255),
                2 => (pixel[0], pixel[0], pixel[0], pixel[1]),
                3 => (pixel[0], pixel[1], pixel[2], (byte)255),
                _ => (pixel[0], pixel[1], pixel[2], pixel[3]),
            };
            rgba[i * 4] = r;
            rgba[i * 4 + 1] = g;
            rgba[i * 4 + 2] = b;
            rgba[i * 4 + 3] = a;
        }
        return (rgba, width, height);
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}
