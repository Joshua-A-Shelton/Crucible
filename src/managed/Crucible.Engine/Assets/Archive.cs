namespace Crucible.Assets;

/// <summary>What an archive is to its game (ADR 0143); as the core's PackRole.</summary>
public enum ArchiveRole
{
    /// <summary>The game's own, as released.</summary>
    Game,

    /// <summary>What changed since the release it names, layered over it.</summary>
    Patch,

    /// <summary>Content a game opens when the player has it.</summary>
    Dlc,

    /// <summary>A player's mod, layered over the game in their order (ADR 0144).</summary>
    Mod,
}

/// <summary>
/// A game's cooked assets (ADR 0099): an archive the editor's cooker wrote
/// (Game.crpak), read by the core's ArchiveReader. Installed, it is the
/// asset source (ADR 0076) every loader reads through; it must stay open
/// while it is. Archives can be layered (ADR 0143): mounted over one
/// another, the newest one's asset wins.
/// </summary>
public sealed class Archive : IDisposable
{
    private ulong _reader;

    private Archive(ulong reader) => _reader = reader;

    /// <summary>
    /// Opens an archive. Throws <see cref="CrucibleException"/>: NotFound or
    /// IoError for the file, InvalidData if it's damaged, Unsupported if it's
    /// another version (cook it again).
    /// </summary>
    public static Archive Open(string path) => new(Api.OpenArchive(Path.GetFullPath(path)));

    /// <summary>The scene the game starts with (none if the archive names none).</summary>
    public AssetId StartScene => Api.ArchiveStartScene(Reader);

    /// <summary>How many assets it holds.</summary>
    public int Count => (int)Api.ArchiveAssetCount(Reader);

    /// <summary>The assets it holds, in ID order.</summary>
    public AssetId[] AssetIds
    {
        get
        {
            AssetId[] ids = new AssetId[Count];
            for (int i = 0; i < ids.Length; ++i)
            {
                ids[i] = Api.ArchiveAssetAt(Reader, (uint)i);
            }
            return ids;
        }
    }

    /// <summary>What a scene needs, to load it ahead; empty if the archive hasn't the scene.</summary>
    public AssetId[] SceneAssets(AssetId scene)
    {
        uint count = Api.ArchiveSceneAssets(Reader, scene, []);
        AssetId[] assets = new AssetId[count];
        Api.ArchiveSceneAssets(Reader, scene, assets);
        return assets;
    }

    /// <summary>What it is to its game.</summary>
    public ArchiveRole Role => (ArchiveRole)Api.ArchiveRole(Reader);

    /// <summary>This archive's build ID, new each cook.</summary>
    public Guid BuildId => Api.ArchiveBuildId(Reader).Value;

    /// <summary>A patch's: the game archive it was built against; empty otherwise.</summary>
    public Guid BaseBuildId => Api.ArchiveBaseBuildId(Reader).Value;

    /// <summary>The game's version: a game's or patch's own, or the one a DLC needs at least.</summary>
    public Version GameVersion => new((int)Api.ArchiveGameVersion(Reader, 0), (int)Api.ArchiveGameVersion(Reader, 1),
        (int)Api.ArchiveGameVersion(Reader, 2));

    /// <summary>Makes it the asset source, the only layer, replacing whatever was installed.</summary>
    public void Install() => Api.InstallArchive(Reader);

    /// <summary>
    /// Mounts it over the archives mounted, so its assets win (ADR 0143), and
    /// makes the layers the asset source. On the main thread. Throws
    /// <see cref="CrucibleException"/> (Unsupported) past 32 layers.
    /// </summary>
    public void Mount() => Api.MountOpenedArchive(Reader);

    /// <summary>Takes it off the layers; only while nothing loads from it (between levels, say).</summary>
    public void Unmount() => Api.UnmountOpenedArchive(Reader);

    public void Dispose()
    {
        Api.CloseArchive(_reader);
        _reader = 0;
    }

    private ulong Reader => _reader != 0 ? _reader : throw new ObjectDisposedException(nameof(Archive));
}
