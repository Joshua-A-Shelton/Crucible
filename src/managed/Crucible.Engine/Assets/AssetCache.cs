using Crucible.Scenes;
using Crucible.Serialization;

namespace Crucible.Assets;

/// <summary>
/// A project's imported assets as a game reads them (ADR 0073): what the
/// editor's asset database left in the project's Cache folder, read-only,
/// with no importers. <c>Cache/imports.json</c> names each asset's import by
/// its key, and the file is <c>Cache/Imported/&lt;first two&gt;/&lt;key&gt;.*</c>.
/// Prefab files (.crprefab) and scenes (.crscene, for
/// <see cref="Scene.LoadAsync"/>, ADR 0099) aren't imported: they're found in
/// Assets/ by the ID inside them. Imports are trusted as they are: the
/// editor imports what changed before it runs a project.
/// </summary>
public sealed class AssetCache
{
    private readonly Dictionary<AssetId, string> _files = [];

    private AssetCache(string root) => Root = root;

    /// <summary>The project's folder.</summary>
    public string Root { get; }

    public string CacheFolder => Path.Combine(Root, "Cache");

    /// <summary>How many assets it can read.</summary>
    public int Count => _files.Count;

    /// <summary>Opens the cache of the project whose .crproject file this is.</summary>
    public static AssetCache Open(string projectFile)
    {
        AssetCache cache = new(Path.GetDirectoryName(Path.GetFullPath(projectFile))!);
        cache.ReadImports();
        cache.FindOwnFiles(Prefab.Extension);
        cache.FindOwnFiles(Scene.Extension);
        return cache;
    }

    /// <summary>The asset's file: its imported output, or a prefab or scene file; null if it has none.</summary>
    public string? FileOf(AssetId id) => _files.GetValueOrDefault(id);

    /// <summary>The asset's bytes, or null if it has none (the renderer's asset reader).</summary>
    public byte[]? Read(AssetId id) => FileOf(id) is { } path && File.Exists(path) ? File.ReadAllBytes(path) : null;

    /// <summary>Prefabs for a scene's instances: imported models and prefab files.</summary>
    public PrefabLibrary Prefabs() => new(Read);

    private void ReadImports()
    {
        string records = Path.Combine(CacheFolder, "imports.json");
        if (!File.Exists(records))
        {
            return;
        }
        CachedImports imports = Json.Deserialize<CachedImports>(File.ReadAllBytes(records));
        foreach ((string id, CachedImport import) in imports.Assets)
        {
            if (!AssetId.TryParse(id, out AssetId parsed) || import.Key.Length < 2)
            {
                continue;
            }
            string folder = Path.Combine(CacheFolder, "Imported", import.Key[..2]);
            // The importer's extension isn't recorded: the key names one file.
            string? file = Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder, import.Key + ".*").FirstOrDefault()
                : null;
            if (file is not null)
            {
                _files[parsed] = file;
            }
        }
    }

    // Files read as they are, which hold their own ID (ADR 0021).
    private void FindOwnFiles(string extension)
    {
        string assets = Path.Combine(Root, "Assets");
        if (!Directory.Exists(assets))
        {
            return;
        }
        foreach (string file in Directory.EnumerateFiles(assets, "*" + extension, SearchOption.AllDirectories))
        {
            if (Scene.ReadId(File.ReadAllBytes(file)) is var id && id != AssetId.None)
            {
                _files[id] = file;
            }
        }
    }
}

// What AssetCache reads of the asset database's files (Crucible.Assets'
// ImportRecordFile); the rest is skipped.
[Serialized]
internal sealed partial class CachedImports
{
    public Dictionary<string, CachedImport> Assets = [];
}

[Serialized]
internal sealed partial class CachedImport
{
    public string Key = "";
}
