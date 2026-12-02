using System.Buffers.Binary;
using System.Text;
using Crucible.Binary;

namespace Crucible.Assets;

/// <summary>
/// Writes a PACK archive (ADR 0098, 0099; the layout is crucible/PackFile.h's):
/// a header, each asset's bytes on a 4 KiB boundary, an index sorted by
/// asset ID, and each scene's asset list. Imported files are recompressed for shipping (zstd's high
/// setting); files read as they are (scenes, prefabs) are stored as they are.
/// The header says what the archive is to its game (ADR 0143): the game's
/// own, a patch over the build it names, or DLC needing a game version.
/// </summary>
public sealed class ArchiveWriter
{
    public static readonly uint Kind = Tag.Of("PACK");
    public const uint Version = 3; // as packFileVersion
    public const int Alignment = 4096; // as packAlignment
    private const int HeaderSize = 96;
    private const int EntrySize = 48;
    private const int ExtensionSize = 16;
    private const int SceneSize = 24;

    private readonly SortedDictionary<AssetId, (byte[] Bytes, string Extension)> _entries = new(ByBytes.Instance);
    private readonly SortedDictionary<AssetId, AssetId[]> _scenes = new(ByBytes.Instance);

    /// <summary>How many assets it holds.</summary>
    public int Count => _entries.Count;

    /// <summary>The scene the game starts with (none for an archive that isn't a game's own).</summary>
    public AssetId StartScene { get; set; }

    /// <summary>What it is to its game (ADR 0143).</summary>
    public ArchiveRole Role { get; set; } = ArchiveRole.Game;

    /// <summary>The game's version: a game's or patch's own, or the one a DLC needs at least.</summary>
    public System.Version GameVersion { get; set; } = new(1, 0, 0);

    /// <summary>This archive's build ID; a new one for each cook.</summary>
    public Guid BuildId { get; set; } = Guid.NewGuid();

    /// <summary>A patch's: the game archive it was built against.</summary>
    public Guid BaseBuildId { get; set; }

    /// <summary>Whether it holds the asset.</summary>
    public bool Contains(AssetId id) => _entries.ContainsKey(id);

    /// <summary>The bytes stored for the asset (imported files as recompressed).</summary>
    public ReadOnlySpan<byte> Stored(AssetId id) => _entries[id].Bytes;

    /// <summary>The assets it holds, sorted.</summary>
    public IEnumerable<AssetId> Ids => _entries.Keys;

    /// <summary>Takes an asset out (a patch keeps only what changed).</summary>
    public void Remove(AssetId id) => _entries.Remove(id);

    /// <summary>
    /// Adds an asset's file, as the Cache holds it, under its kind
    /// (<paramref name="extension"/>, as <see cref="AssetDatabase.KindOf"/>
    /// names it). An imported (CRBN) file is recompressed.
    /// </summary>
    public void Add(AssetId id, ReadOnlySpan<byte> file, string extension)
    {
        if (Encoding.UTF8.GetByteCount(extension) > ExtensionSize)
        {
            throw new ArgumentException($"{extension} is longer than {ExtensionSize} bytes", nameof(extension));
        }
        _entries[id] = (IsImported(file) ? Recompress(file) : file.ToArray(), extension);
    }

    /// <summary>
    /// Records what a scene needs (ADR 0099): every asset it reaches, other
    /// scenes and what only they reach left out, so it can be loaded ahead.
    /// </summary>
    public void SetSceneAssets(AssetId scene, IEnumerable<AssetId> assets) =>
        _scenes[scene] = [.. assets.Order(ByBytes.Instance)];

    /// <summary>Writes the archive to <paramref name="path"/>, atomically.</summary>
    public void Write(string path)
    {
        using MemoryStream stream = new();
        stream.Write(new byte[HeaderSize]);
        List<(AssetId Id, long Offset, long Size, string Extension)> placed = [];
        foreach ((AssetId id, (byte[] bytes, string extension)) in _entries)
        {
            Pad(stream);
            placed.Add((id, stream.Position, bytes.Length, extension));
            stream.Write(bytes);
        }
        Pad(stream);
        long indexOffset = stream.Position;
        byte[] entry = new byte[EntrySize];
        foreach ((AssetId id, long offset, long size, string extension) in placed)
        {
            Array.Clear(entry);
            id.Value.TryWriteBytes(entry.AsSpan(0, 16));
            BinaryPrimitives.WriteUInt64LittleEndian(entry.AsSpan(16), (ulong)offset);
            BinaryPrimitives.WriteUInt64LittleEndian(entry.AsSpan(24), (ulong)size);
            Encoding.UTF8.GetBytes(extension, entry.AsSpan(32, ExtensionSize));
            stream.Write(entry);
        }
        // Each scene's asset list: PackScene records, then the IDs they index.
        byte[] scene = new byte[SceneSize];
        uint first = 0;
        foreach ((AssetId id, AssetId[] assets) in _scenes)
        {
            Array.Clear(scene);
            id.Value.TryWriteBytes(scene.AsSpan(0, 16));
            BinaryPrimitives.WriteUInt32LittleEndian(scene.AsSpan(16), first);
            BinaryPrimitives.WriteUInt32LittleEndian(scene.AsSpan(20), (uint)assets.Length);
            stream.Write(scene);
            first += (uint)assets.Length;
        }
        byte[] bytes16 = new byte[16];
        foreach (AssetId[] assets in _scenes.Values)
        {
            foreach (AssetId asset in assets)
            {
                asset.Value.TryWriteBytes(bytes16);
                stream.Write(bytes16);
            }
        }
        byte[] file = stream.ToArray();
        Span<byte> header = file.AsSpan(0, HeaderSize);
        BinaryPrimitives.WriteUInt32LittleEndian(header, Kind);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], Version);
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..], (uint)placed.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(header[12..], (uint)_scenes.Count);
        BinaryPrimitives.WriteUInt64LittleEndian(header[16..], (ulong)indexOffset);
        BinaryPrimitives.WriteUInt64LittleEndian(header[24..], (ulong)file.Length);
        StartScene.Value.TryWriteBytes(header[32..]);
        BinaryPrimitives.WriteUInt32LittleEndian(header[48..], (uint)Role);
        BinaryPrimitives.WriteUInt32LittleEndian(header[52..], (uint)GameVersion.Major);
        BinaryPrimitives.WriteUInt32LittleEndian(header[56..], (uint)GameVersion.Minor);
        BinaryPrimitives.WriteUInt32LittleEndian(header[60..], (uint)Math.Max(GameVersion.Build, 0));
        BuildId.TryWriteBytes(header[64..]);
        BaseBuildId.TryWriteBytes(header[80..]);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        Files.WriteAtomically(path, file);
    }

    /// <summary>An archive's start scene: for tests and tools.</summary>
    public static AssetId ReadStartScene(ReadOnlySpan<byte> archive)
    {
        ReadIndex(archive);
        return new AssetId(new Guid(archive.Slice(32, 16)));
    }

    /// <summary>What an archive's header says of it (ADR 0143): for tests and tools.</summary>
    public static (ArchiveRole Role, System.Version GameVersion, Guid BuildId, Guid BaseBuildId) ReadHeader(ReadOnlySpan<byte> archive)
    {
        if (archive.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(archive) != Kind ||
            BinaryPrimitives.ReadUInt32LittleEndian(archive[4..]) != Version)
        {
            throw new InvalidDataException("not a PACK archive of this version");
        }
        return ((ArchiveRole)BinaryPrimitives.ReadUInt32LittleEndian(archive[48..]),
            new System.Version((int)BinaryPrimitives.ReadUInt32LittleEndian(archive[52..]),
                (int)BinaryPrimitives.ReadUInt32LittleEndian(archive[56..]),
                (int)BinaryPrimitives.ReadUInt32LittleEndian(archive[60..])),
            new Guid(archive.Slice(64, 16)), new Guid(archive.Slice(80, 16)));
    }

    /// <summary>An archive's scenes and their asset lists: for tests and tools.</summary>
    public static IReadOnlyDictionary<AssetId, AssetId[]> ReadSceneAssets(ReadOnlySpan<byte> archive)
    {
        int count = ReadIndex(archive).Count;
        int scenes = (int)BinaryPrimitives.ReadUInt32LittleEndian(archive[12..]);
        int at = (int)BinaryPrimitives.ReadUInt64LittleEndian(archive[16..]) + count * EntrySize;
        int ids = at + scenes * SceneSize;
        Dictionary<AssetId, AssetId[]> lists = [];
        for (int i = 0; i < scenes; ++i)
        {
            ReadOnlySpan<byte> scene = archive.Slice(at + i * SceneSize, SceneSize);
            int first = (int)BinaryPrimitives.ReadUInt32LittleEndian(scene[16..]);
            int length = (int)BinaryPrimitives.ReadUInt32LittleEndian(scene[20..]);
            AssetId[] assets = new AssetId[length];
            for (int j = 0; j < length; ++j)
            {
                assets[j] = new AssetId(new Guid(archive.Slice(ids + (first + j) * 16, 16)));
            }
            lists[new AssetId(new Guid(scene[..16]))] = assets;
        }
        return lists;
    }

    /// <summary>An archive's entries, in the index's order: for tests and tools.</summary>
    public static IReadOnlyList<(AssetId Id, long Offset, long Size, string Extension)> ReadIndex(ReadOnlySpan<byte> archive)
    {
        if (archive.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(archive) != Kind ||
            BinaryPrimitives.ReadUInt32LittleEndian(archive[4..]) != Version)
        {
            throw new InvalidDataException("not a PACK archive of this version");
        }
        int count = (int)BinaryPrimitives.ReadUInt32LittleEndian(archive[8..]);
        long indexOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian(archive[16..]);
        List<(AssetId, long, long, string)> entries = [];
        for (int i = 0; i < count; ++i)
        {
            ReadOnlySpan<byte> entry = archive.Slice((int)indexOffset + i * EntrySize, EntrySize);
            ReadOnlySpan<byte> name = entry.Slice(32, ExtensionSize);
            int length = name.IndexOf((byte)0);
            entries.Add((new AssetId(new Guid(entry[..16])),
                (long)BinaryPrimitives.ReadUInt64LittleEndian(entry[16..]),
                (long)BinaryPrimitives.ReadUInt64LittleEndian(entry[24..]),
                Encoding.UTF8.GetString(length < 0 ? name : name[..length])));
        }
        return entries;
    }

    private static void Pad(MemoryStream stream)
    {
        long padding = (Alignment - stream.Position % Alignment) % Alignment;
        stream.Write(new byte[padding]);
    }

    private static bool IsImported(ReadOnlySpan<byte> file) =>
        file.Length >= 32 && BinaryPrimitives.ReadUInt32LittleEndian(file) == Tag.Of("CRBN");

    // The same sections, compressed for shipping.
    private static byte[] Recompress(ReadOnlySpan<byte> file)
    {
        uint kind = BinaryPrimitives.ReadUInt32LittleEndian(file[8..]);
        uint kindVersion = BinaryPrimitives.ReadUInt32LittleEndian(file[12..]);
        string temporary = Path.Combine(Path.GetTempPath(), $"crucible-cook-{Environment.ProcessId}-{Guid.NewGuid():N}");
        try
        {
            using (ImportedFile source = ImportedFile.Parse(file, kind, kindVersion))
            using (ImportedFileWriter writer = new(kind, kindVersion))
            {
                for (int i = 0; i < source.SectionCount; ++i)
                {
                    SectionInfo info = source.Section(i);
                    writer.Add(info.Tag, info.Version, source.Read(i), info.Alignment);
                }
                writer.Write(temporary, Compression.Small);
            }
            return File.ReadAllBytes(temporary);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    // Asset IDs by their 16 bytes, as a reader's binary search compares them.
    internal sealed class ByBytes : IComparer<AssetId>
    {
        public static readonly ByBytes Instance = new();

        public int Compare(AssetId x, AssetId y)
        {
            Span<byte> a = stackalloc byte[16], b = stackalloc byte[16];
            x.Value.TryWriteBytes(a);
            y.Value.TryWriteBytes(b);
            return a.SequenceCompareTo(b);
        }
    }
}
