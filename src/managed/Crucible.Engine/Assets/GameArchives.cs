namespace Crucible.Assets;

/// <summary>What mounting an archive came to (ADR 0143).</summary>
public sealed record MountResult(bool Succeeded, string Error)
{
    internal static readonly MountResult Ok = new(true, "");

    internal static MountResult Failed(string error) => new(false, error);
}

/// <summary>
/// A packaged game's archives (ADR 0143): its own (Data/Game.crpak) and its
/// patch (Data/Patch.crpak), which open themselves as it starts, and its
/// DLC (Data/DLC/&lt;Name&gt;.crpak), which the game mounts when the player
/// has it (owning DLC is the store's to say). Later layers win: a patch's
/// assets over the release's, a DLC's over both.
/// </summary>
/// <remarks>
/// A patch names the game archive it was built against and is refused over
/// any other: the game runs as released, with an error in the log. A DLC
/// names the game version it needs and is refused by an older game. Run
/// from a project (the editor's Play, or a game run from its project),
/// nothing is mounted and every asset is there already, so mounting a DLC
/// succeeds and changes nothing.
/// </remarks>
public static class GameArchives
{
    /// <summary>The patch's file name, beside Game.crpak.</summary>
    public const string PatchFile = "Patch.crpak";

    /// <summary>The DLC folder's name, beside Game.crpak.</summary>
    public const string DlcFolder = "DLC";

    private static readonly List<Archive> _mounted = [];
    private static readonly Dictionary<string, Archive> _dlc = new(StringComparer.Ordinal);
    private static string? _folder;

    /// <summary>The archives mounted, oldest first.</summary>
    public static IReadOnlyList<Archive> Mounted => _mounted;

    /// <summary>The game's version: its patch's, or its own if unpatched; null run from a project.</summary>
    public static Version? GameVersion =>
        _mounted.LastOrDefault(archive => archive.Role is ArchiveRole.Game or ArchiveRole.Patch)?.GameVersion;

    /// <summary>The DLC beside the game, by name (Data/DLC/&lt;Name&gt;.crpak), whether mounted or not.</summary>
    public static IReadOnlyList<string> AvailableDlc
    {
        get
        {
            if (_folder is null || !Directory.Exists(Path.Combine(_folder, DlcFolder)))
            {
                return [];
            }
            return [.. Directory.EnumerateFiles(Path.Combine(_folder, DlcFolder), "*.crpak")
                .Select(Path.GetFileNameWithoutExtension).OfType<string>().Order(StringComparer.Ordinal)];
        }
    }

    /// <summary>Whether the DLC is mounted.</summary>
    public static bool IsMounted(string name) => _dlc.ContainsKey(name);

    /// <summary>
    /// Mounts a DLC (Data/DLC/&lt;name&gt;.crpak) over the game: refused if
    /// it's missing, damaged, not a DLC, or needs a newer game. Mounting one
    /// already mounted succeeds. On the main thread.
    /// </summary>
    public static MountResult MountDlc(string name)
    {
        if (_folder is null)
        {
            return MountResult.Ok; // run from a project: its assets are all there
        }
        if (_dlc.ContainsKey(name))
        {
            return MountResult.Ok;
        }
        string path = Path.Combine(_folder, DlcFolder, name + ".crpak");
        Archive dlc;
        try
        {
            dlc = Archive.Open(path);
        }
        catch (CrucibleException exception)
        {
            return MountResult.Failed(exception.Status == Status.NotFound
                ? $"there's no DLC {name} ({path})"
                : $"the DLC {name} can't be opened: {exception.Status}");
        }
        if (dlc.Role != ArchiveRole.Dlc)
        {
            dlc.Dispose();
            return MountResult.Failed($"{name}.crpak isn't a DLC's archive");
        }
        if (GameVersion is { } game && dlc.GameVersion > game)
        {
            Version needs = dlc.GameVersion;
            dlc.Dispose();
            return MountResult.Failed($"the DLC {name} needs version {needs} of the game; this is {game}");
        }
        try
        {
            dlc.Mount();
        }
        catch (CrucibleException exception)
        {
            dlc.Dispose();
            return MountResult.Failed($"the DLC {name} can't be mounted: {exception.Status}");
        }
        _mounted.Add(dlc);
        _dlc[name] = dlc;
        Diagnostics.Log.Info($"Crucible.Assets: mounted the DLC {name}: {dlc.Count} assets");
        return MountResult.Ok;
    }

    /// <summary>Unmounts a DLC; only while nothing loads from it (between levels, say).</summary>
    public static void UnmountDlc(string name)
    {
        if (_dlc.Remove(name, out Archive? dlc))
        {
            dlc.Unmount();
            _mounted.Remove(dlc);
            dlc.Dispose();
        }
    }

    /// <summary>What a scene needs, from the newest layer that has it; empty if none has.</summary>
    public static AssetId[] SceneAssets(AssetId scene)
    {
        for (int i = _mounted.Count - 1; i >= 0; --i)
        {
            if (_mounted[i].SceneAssets(scene) is { Length: > 0 } assets)
            {
                return assets;
            }
        }
        return [];
    }

    /// <summary>Unmounts and closes every archive: for tests.</summary>
    internal static void Close()
    {
        for (int i = _mounted.Count - 1; i >= 0; --i)
        {
            _mounted[i].Unmount();
            _mounted[i].Dispose();
        }
        _mounted.Clear();
        _dlc.Clear();
        _folder = null;
    }

    /// <summary>
    /// Mounts the game's archive and, beside it, its patch if there is one
    /// and it was built against this archive (ProjectStartup, as a packaged
    /// game starts). The game's archive is mounted whatever the patch is.
    /// </summary>
    internal static void MountGame(Archive game, string path)
    {
        game.Mount();
        _mounted.Add(game);
        _folder = Path.GetDirectoryName(Path.GetFullPath(path));
        string patchPath = Path.Combine(_folder!, PatchFile);
        if (!File.Exists(patchPath))
        {
            return;
        }
        Archive patch;
        try
        {
            patch = Archive.Open(patchPath);
        }
        catch (CrucibleException exception)
        {
            Diagnostics.Log.Error($"Crucible.Assets: the patch {patchPath} can't be opened ({exception.Status}): running as released");
            return;
        }
        string? refused = patch.Role != ArchiveRole.Patch ? $"{PatchFile} isn't a patch"
            : patch.BaseBuildId != game.BuildId ? $"the patch was built for another build of the game ({patch.BaseBuildId}, not {game.BuildId})"
            : null;
        if (refused is not null)
        {
            patch.Dispose();
            Diagnostics.Log.Error($"Crucible.Assets: {refused}: running as released");
            return;
        }
        patch.Mount();
        _mounted.Add(patch);
        Diagnostics.Log.Info($"Crucible.Assets: patched to {patch.GameVersion}: {patch.Count} assets from {PatchFile}");
    }
}
