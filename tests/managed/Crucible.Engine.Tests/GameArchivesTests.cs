using System.Buffers.Binary;
using System.Text;
using Crucible.Assets;

namespace Crucible.Tests;

// A packaged game's archives (ADR 0143), under JIT and NativeAOT: its patch
// mounted over it only if built against it, and DLC mounted by the game,
// refused if it needs a newer game.
[NotInParallel("asset-source")]
public class GameArchivesTests
{
    internal static AssetId Id(int n) => AssetId.Parse($"7a000000-0000-4000-8000-{n:000000000000}");

    private static readonly Guid _release = Guid.Parse("11111111-0000-4000-8000-000000000001");
    private static readonly Guid _otherRelease = Guid.Parse("11111111-0000-4000-8000-000000000002");

    // A PACK file (crucible/PackFile.h) of text assets, without page alignment.
    internal static void Write(string path, ArchiveRole role, Version version, Guid build, Guid baseBuild,
        params (int Id, string Text)[] assets)
    {
        List<byte> file = [.. new byte[96]];
        List<(AssetId Id, long Offset, int Size)> placed = [];
        foreach ((int id, string text) in assets.OrderBy(asset => asset.Id))
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            placed.Add((Id(id), file.Count, bytes.Length));
            file.AddRange(bytes);
        }
        // Sorted by the IDs' bytes, as the reader searches them.
        placed.Sort((a, b) => a.Id.Value.ToByteArray().AsSpan().SequenceCompareTo(b.Id.Value.ToByteArray()));
        long index = file.Count;
        foreach ((AssetId id, long offset, int size) in placed)
        {
            byte[] entry = new byte[48];
            id.Value.TryWriteBytes(entry);
            BinaryPrimitives.WriteUInt64LittleEndian(entry.AsSpan(16), (ulong)offset);
            BinaryPrimitives.WriteUInt64LittleEndian(entry.AsSpan(24), (ulong)size);
            Encoding.UTF8.GetBytes(".txt", entry.AsSpan(32));
            file.AddRange(entry);
        }
        byte[] all = [.. file];
        Span<byte> header = all.AsSpan(0, 96);
        BinaryPrimitives.WriteUInt32LittleEndian(header, BinaryPrimitives.ReadUInt32LittleEndian("PACK"u8));
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], 3);
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..], (uint)placed.Count);
        BinaryPrimitives.WriteUInt64LittleEndian(header[16..], (ulong)index);
        BinaryPrimitives.WriteUInt64LittleEndian(header[24..], (ulong)all.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(header[48..], (uint)role);
        BinaryPrimitives.WriteUInt32LittleEndian(header[52..], (uint)version.Major);
        BinaryPrimitives.WriteUInt32LittleEndian(header[56..], (uint)version.Minor);
        BinaryPrimitives.WriteUInt32LittleEndian(header[60..], (uint)version.Build);
        build.TryWriteBytes(header[64..]);
        baseBuild.TryWriteBytes(header[80..]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, all);
    }

    internal static string? Read(int id) => AssetSource.Read(Id(id)) is { } bytes ? Encoding.UTF8.GetString(bytes) : null;

    [Test]
    public async Task APatchLayersOverItsReleaseAndDlcMountsWhenTheGameIsNewEnough()
    {
        string data = Path.Combine(Path.GetTempPath(), "crucible-game-archives-" + Guid.NewGuid().ToString("N"));
        string game = Path.Combine(data, "Game.crpak");
        Write(game, ArchiveRole.Game, new Version(1, 0, 0), _release, Guid.Empty, (1, "rock v1"), (2, "tree"));
        Write(Path.Combine(data, GameArchives.PatchFile), ArchiveRole.Patch, new Version(1, 0, 1), Guid.NewGuid(), _release,
            (1, "rock v2"), (4, "bridge"));
        Write(Path.Combine(data, GameArchives.DlcFolder, "Boats.crpak"), ArchiveRole.Dlc, new Version(1, 0, 1), Guid.NewGuid(),
            Guid.Empty, (3, "boat"), (1, "rock v3"));
        Write(Path.Combine(data, GameArchives.DlcFolder, "Future.crpak"), ArchiveRole.Dlc, new Version(2, 0, 0), Guid.NewGuid(),
            Guid.Empty, (5, "rocket"));
        try
        {
            GameArchives.MountGame(Archive.Open(game), game);
            await Assert.That(GameArchives.Mounted.Count).IsEqualTo(2);
            await Assert.That(GameArchives.GameVersion).IsEqualTo(new Version(1, 0, 1));
            await Assert.That(Read(1)).IsEqualTo("rock v2");
            await Assert.That(Read(2)).IsEqualTo("tree");
            await Assert.That(Read(4)).IsEqualTo("bridge");
            await Assert.That(string.Join(",", GameArchives.AvailableDlc)).IsEqualTo("Boats,Future");

            MountResult future = GameArchives.MountDlc("Future");
            await Assert.That(future.Succeeded).IsFalse();
            await Assert.That(future.Error).IsEqualTo("the DLC Future needs version 2.0.0 of the game; this is 1.0.1");
            await Assert.That(Read(5)).IsNull();
            await Assert.That(GameArchives.MountDlc("Nowhere").Error).StartsWith("there's no DLC Nowhere");
            await Assert.That(GameArchives.MountDlc("Boats").Succeeded).IsTrue();
            await Assert.That(GameArchives.MountDlc("Boats").Succeeded).IsTrue(); // once
            await Assert.That(GameArchives.IsMounted("Boats")).IsTrue();
            await Assert.That(Read(3)).IsEqualTo("boat");
            await Assert.That(Read(1)).IsEqualTo("rock v3"); // the newest layer wins
            GameArchives.UnmountDlc("Boats");
            await Assert.That(Read(3)).IsNull();
            await Assert.That(Read(1)).IsEqualTo("rock v2");
            GameArchives.Close();

            // A patch built for another release is refused: the game runs as released.
            Write(Path.Combine(data, GameArchives.PatchFile), ArchiveRole.Patch, new Version(1, 0, 1), Guid.NewGuid(),
                _otherRelease, (1, "rock v2"));
            GameArchives.MountGame(Archive.Open(game), game);
            await Assert.That(GameArchives.Mounted.Count).IsEqualTo(1);
            await Assert.That(GameArchives.GameVersion).IsEqualTo(new Version(1, 0, 0));
            await Assert.That(Read(1)).IsEqualTo("rock v1");
            // A DLC for 1.0.1 needs the update.
            await Assert.That(GameArchives.MountDlc("Boats").Error).IsEqualTo("the DLC Boats needs version 1.0.1 of the game; this is 1.0.0");
        }
        finally
        {
            GameArchives.Close();
            AssetSource.Install(null);
            Directory.Delete(data, recursive: true);
        }
    }

    [Test]
    public async Task RunFromAProjectEveryDlcIsThereAlready()
    {
        GameArchives.Close();
        await Assert.That(GameArchives.MountDlc("Anything").Succeeded).IsTrue();
        await Assert.That(GameArchives.AvailableDlc.Count).IsEqualTo(0);
        await Assert.That(GameArchives.GameVersion).IsNull();
    }
}
