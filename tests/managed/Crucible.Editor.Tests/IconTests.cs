using System.IO.Compression;

namespace Crucible.Editor.Tests;

// A game's icon files (ADR 0140): pictures scaled with their alpha
// premultiplied, PNGs that read back as written, ICOs of PNGs, the Linux
// desktop entry, and on Windows the icon written into an executable. The
// packages carrying them are package_game's.
public class IconTests
{
    // A square: its left half opaque red, its right half fully transparent green.
    private static byte[] HalfRed(int side)
    {
        byte[] pixels = new byte[side * side * 4];
        for (int y = 0; y < side; ++y)
        {
            for (int x = 0; x < side; ++x)
            {
                int at = (y * side + x) * 4;
                (pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]) = x < side / 2 ? ((byte)255, (byte)0, (byte)0, (byte)255)
                    : ((byte)0, (byte)255, (byte)0, (byte)0);
            }
        }
        return pixels;
    }

    [Test]
    public async Task ScalingDownKeepsColoursOutOfTransparentPixels()
    {
        // Two pixels across: each covers one half exactly.
        byte[] two = IconFiles.Resize(HalfRed(8), 8, 2);
        await Assert.That(two[0..4].SequenceEqual(new byte[] { 255, 0, 0, 255 })).IsTrue();
        await Assert.That(two[7]).IsEqualTo((byte)0);
        // One pixel: half covered, and red, not a red-green mix.
        byte[] one = IconFiles.Resize(HalfRed(8), 8, 1);
        await Assert.That(one.SequenceEqual(new byte[] { 255, 0, 0, 128 })).IsTrue();
    }

    [Test]
    public async Task APngReadsBackAsItsPixels()
    {
        byte[] pixels = HalfRed(4);
        byte[] png = IconFiles.Png(pixels, 4, 4);
        await Assert.That(png[0..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })).IsTrue();
        // IHDR: 4x4, 8 bits, RGBA.
        await Assert.That(png[16..26].SequenceEqual(new byte[] { 0, 0, 0, 4, 0, 0, 0, 4, 8, 6 })).IsTrue();
        // IDAT after IHDR (8 + 25 bytes): each row a filter byte then its pixels.
        int length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(33));
        using ZLibStream zlib = new(new MemoryStream(png, 41, length), CompressionMode.Decompress);
        using MemoryStream raw = new();
        zlib.CopyTo(raw);
        byte[] rows = raw.ToArray();
        await Assert.That(rows.Length).IsEqualTo(4 * (1 + 16));
        await Assert.That(rows[1..17].SequenceEqual(pixels[0..16])).IsTrue();
    }

    [Test]
    public async Task AnIcoListsEachSizeWithItsPng()
    {
        byte[] small = IconFiles.Png(HalfRed(16), 16, 16), large = IconFiles.Png(HalfRed(256), 256, 256);
        byte[] ico = IconFiles.Ico([(256, large), (16, small)]);
        await Assert.That(BitConverter.ToUInt16(ico, 2)).IsEqualTo((ushort)1);
        await Assert.That(BitConverter.ToUInt16(ico, 4)).IsEqualTo((ushort)2);
        await Assert.That(ico[6]).IsEqualTo((byte)0); // 256 is written as 0
        await Assert.That(ico[22]).IsEqualTo((byte)16);
        int offset = BitConverter.ToInt32(ico, 22 + 12), size = BitConverter.ToInt32(ico, 22 + 8);
        await Assert.That(ico[offset..(offset + size)].SequenceEqual(small)).IsTrue();
    }

    [Test]
    public async Task TheDesktopEntryNamesTheExecutableAndItsIcon()
    {
        string entry = Packager.DesktopEntry("Walker", "/games/Walker Game");
        await Assert.That(entry).StartsWith("[Desktop Entry]\n");
        await Assert.That(entry).Contains("Exec=\"/games/Walker Game/Walker\"");
        await Assert.That(entry).Contains("Icon=/games/Walker Game/Walker.png");
        await Assert.That(entry).Contains("StartupWMClass=Walker");
    }

    [Test]
    public async Task OnWindowsTheIconIsWrittenIntoAnExecutable()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        string copy = Path.Combine(Path.GetTempPath(), "crucible-icon-" + Guid.NewGuid().ToString("N") + ".exe");
        File.Copy(Environment.ProcessPath!, copy);
        try
        {
            byte[] png = IconFiles.Png(HalfRed(32), 32, 32);
            await Assert.That(Packager.SetExecutableIcon(copy, IconFiles.Ico([(32, png)]))).IsTrue();
            byte[] written = File.ReadAllBytes(copy);
            await Assert.That(written.AsSpan().IndexOf(png) >= 0).IsTrue();
        }
        finally
        {
            File.Delete(copy);
        }
    }
}
