using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using Crucible.Binary;
using Crucible.Scenes;
using Crucible.Serialization;

namespace Crucible.Assets;

/// <summary>
/// One asset the database knows: its identity, where it is, and how it
/// imports. A sub-asset (ADR 0078) has its parent's path and importer, and
/// is made by importing its parent.
/// </summary>
public sealed record AssetEntry(AssetId Id, string Path, string Importer)
{
    /// <summary>The asset whose import makes this one, or <see cref="AssetId.None"/>.</summary>
    public AssetId Parent { get; init; }

    /// <summary>Its name among its parent's sub-assets ("Walk"); empty for an asset of its own.</summary>
    public string SubAssetName { get; init; } = "";

    // A parent's sub-assets, by name, as its sidecar lists them.
    internal IReadOnlyDictionary<string, AssetId> SubAssets { get; init; } = new Dictionary<string, AssetId>();

    // The canonical settings JSON, and the source's content hash.
    internal byte[] Settings { get; init; } = [];
    internal string Hash { get; init; } = "";

    /// <summary>
    /// One of the game's, in a mod project (ADR 0144): from its mod kit,
    /// cooked, under <see cref="Project.GameRoot"/>; never changed or built
    /// into the mod. A mod's own asset with its ID replaces it.
    /// </summary>
    public bool IsGames => GameFile is not null;

    // A game's asset's file, extracted from the kit, its kind, and what it names.
    internal string? GameFile { get; init; }
    internal string GameKind { get; init; } = "";
    internal IReadOnlyList<AssetId> GameReferences { get; init; } = [];
}

/// <summary>Something the database noticed while scanning, for the editor to show.</summary>
public sealed record AssetWarning(string Path, string Message);

public enum ImportOutcome
{
    Imported,
    UpToDate,
    NoImporter,
    Failed,
}

public sealed record ImportResult(AssetId Id, string Path, ImportOutcome Outcome, string? OutputPath, string? Error)
{
    /// <summary>What the importer left out or worked around, for the editor to show.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

// What the database keeps in Cache/ between runs.
[Serialized]
internal partial class Stamp
{
    public long Size;
    public long Modified;
    public string Hash = "";
}

[Serialized]
internal partial class StampFile
{
    public Dictionary<string, Stamp> Files = [];
}

[Serialized]
internal partial class ImportRecord
{
    public string Key = "";
    public Dictionary<string, string> Dependencies = [];
    public string Extension = ""; // a sub-asset's (its importer's is the parent's)
    public List<string> References = []; // the asset IDs its output names (ADR 0098)
}

[Serialized]
internal partial class ImportRecordFile
{
    public Dictionary<string, ImportRecord> Assets = [];
}

/// <summary>
/// The asset database (ADR 0021, 0040). Opening it scans <c>Assets/</c>:
/// every file gets a sidecar with a GUID if it lacks one, sidecars are the
/// source of truth, and a stamp file lets unchanged files skip hashing.
/// Importing writes each asset's output to <c>Cache/Imported/</c>, named by a
/// hash of everything that went into it, so unchanged assets are never
/// reimported and deleting the cache is always safe. An import can make
/// sub-assets (ADR 0078), each an asset of its own whose ID its parent's
/// sidecar keeps by name; they aren't in <see cref="Assets"/> but are found by
/// ID. Names are placeholders (docs/naming.md).
/// </summary>
/// <remarks>Not thread-safe: the editor uses it from one thread.</remarks>
public sealed class AssetDatabase
{
    // Raising it invalidates every cached import, for changes to how keys
    // are made.
    private const int KeyFormat = 1;

    private readonly Dictionary<string, Importer> _importersByName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Importer> _importersByExtension = new(StringComparer.Ordinal);
    private readonly Dictionary<AssetId, AssetEntry> _byId = [];
    private readonly Dictionary<string, AssetEntry> _byPath = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _hashes = new(StringComparer.Ordinal);
    private readonly List<AssetWarning> _warnings = [];
    private ImportRecordFile _records = new();

    private AssetDatabase(Project project, IEnumerable<Importer> importers, IEnumerable<ImportExtension> extensions)
    {
        Project = project;
        ImportExtension[] all = [.. extensions];
        foreach (IGrouping<string, ImportExtension> named in all.GroupBy(extension => extension.Extends + " " + extension.Name).Where(group => group.Count() > 1))
        {
            throw new ArgumentException($"Two import extensions of {named.First().Extends} are named {named.First().Name}.", nameof(extensions));
        }
        foreach (Importer importer in importers)
        {
            importer.ImportExtensions = [.. all.Where(extension => extension.Extends == importer.OutputExtension)];
            if (!_importersByName.TryAdd(importer.Name, importer))
            {
                throw new ArgumentException($"Two importers are named {importer.Name}.", nameof(importers));
            }
            foreach (string extension in importer.Extensions)
            {
                if (!_importersByExtension.TryAdd(extension, importer))
                {
                    throw new ArgumentException($"Two importers take {extension} files.", nameof(importers));
                }
            }
        }
    }

    /// <summary>
    /// Opens the project's database and scans its assets, with the import
    /// extensions of its plugins (ADR 0156).
    /// </summary>
    public static AssetDatabase Open(Project project, IEnumerable<Importer> importers, IEnumerable<ImportExtension>? extensions = null)
    {
        AssetDatabase database = new(project, importers, extensions ?? []);
        database._records = ReadOrDefault<ImportRecordFile>(database.RecordsPath);
        database.Refresh();
        return database;
    }

    public Project Project { get; }

    public IReadOnlyList<AssetWarning> Warnings => _warnings;

    /// <summary>
    /// The game's and its plugins' assets, by path. Not the editor's own
    /// (ADR 0132), which only <see cref="Find(AssetId)"/> finds: they're never
    /// picked, listed, or cooked into a game.
    /// </summary>
    public IEnumerable<AssetEntry> Assets => _byPath.Values
        .Where(entry => !entry.Path.StartsWith(Project.EditorRoot, StringComparison.Ordinal))
        .OrderBy(entry => entry.Path, StringComparer.Ordinal);

    /// <summary>How many files the last scan hashed (the others' stamps were unchanged).</summary>
    public int FilesHashed { get; private set; }

    public AssetEntry? Find(AssetId id) => _byId.GetValueOrDefault(id);

    // A mod project's game's assets (ADR 0144) its own don't replace.
    internal IEnumerable<AssetId> GameAssetIds => _byId.Values.Where(entry => entry.IsGames).Select(entry => entry.Id);

    /// <summary>An asset's sub-assets, by name.</summary>
    public IEnumerable<AssetEntry> SubAssetsOf(AssetId id) =>
        Find(id) is { } entry
            ? entry.SubAssets.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => _byId[pair.Value])
            : [];

    public AssetEntry? Find(string assetPath) => _byPath.GetValueOrDefault(assetPath);

    // ---------------------------------------------------------------------
    // What an asset is (ADR 0089)
    // ---------------------------------------------------------------------

    // A model's imported file, read for what it holds, by the file's path
    // (a new import is a new path).
    private readonly Dictionary<string, ModelContents> _models = new(StringComparer.Ordinal);

    private sealed record ModelContents(bool Skinned, string[] Meshes, string[] Bones);

    private static readonly ModelContents _noModel = new(false, [], []);

    /// <summary>
    /// An asset's kind, as its imported file's extension (".crmesh",
    /// ".crclip"); a file read as it is (a scene, a prefab) by its own.
    /// Empty for a sub-asset not imported yet.
    /// </summary>
    public string KindOf(AssetId id)
    {
        if (Find(id) is not { } entry)
        {
            return "";
        }
        if (entry.IsGames)
        {
            return entry.GameKind;
        }
        if (!entry.Parent.IsNone)
        {
            return _records.Assets.TryGetValue(id.ToString(), out ImportRecord? record) ? record.Extension : "";
        }
        return _importersByName.TryGetValue(entry.Importer, out Importer? importer)
            ? importer.OutputExtension
            : System.IO.Path.GetExtension(entry.Path).ToLowerInvariant();
    }

    /// <summary>The importer (its name) a file at a path would have by its extension; empty for none.</summary>
    internal string ImporterNameFor(string path) =>
        _importersByExtension.GetValueOrDefault(System.IO.Path.GetExtension(path).ToLowerInvariant())?.Name ?? "";

    /// <summary>Whether a model's import has a skeleton (false if it isn't imported).</summary>
    public bool HasSkeleton(AssetId id) => ModelOf(id).Skinned;

    /// <summary>A model's meshes' names, in order (empty if it isn't imported).</summary>
    public IReadOnlyList<string> MeshNamesOf(AssetId id) => ModelOf(id).Meshes;

    /// <summary>A model's skeleton's bones' names, parents first (empty without one), for picking an attachment's bone (ADR 0096).</summary>
    public IReadOnlyList<string> BoneNamesOf(AssetId id) => ModelOf(id).Bones;

    // What an imported file says of its asset (ADR 0182), by the file's path.
    private readonly Dictionary<string, ImportedFacts> _facts = new(StringComparer.Ordinal);

    /// <summary>
    /// How long an animation clip, sprite clip, or sound plays, in seconds at
    /// its own speed (ADR 0182); null for another kind of asset, or one that
    /// isn't imported.
    /// </summary>
    public float? LengthOf(AssetId id) => FactsOf(id).Length;

    /// <summary>
    /// The smallest and largest corners of a model, all its meshes where it
    /// places them, in its own space, in meters (ADR 0182): a skinned one in
    /// its bind pose. Null for another kind of asset, a model without meshes,
    /// or one that isn't imported.
    /// </summary>
    public (System.Numerics.Vector3 Min, System.Numerics.Vector3 Max)? BoundsOf(AssetId id) => FactsOf(id).Bounds;

    /// <summary>
    /// A texture's width and height in pixels, as imported (ADR 0182); null
    /// for another kind of asset, or one that isn't imported.
    /// </summary>
    public (int Width, int Height)? PixelSizeOf(AssetId id) => FactsOf(id).PixelSize;

    private ImportedFacts FactsOf(AssetId id)
    {
        string kind = KindOf(id);
        if (!ImportedFacts.Has(kind) || ImportedFile(id) is not { } path)
        {
            return ImportedFacts.None;
        }
        if (!_facts.TryGetValue(path, out ImportedFacts? known))
        {
            _facts[path] = known = ImportedFacts.Read(path, kind);
        }
        return known;
    }

    /// <summary>
    /// The windows named on the project's clips, models' (ADR 0081) and sprite sheets' (ADR 0189), each once,
    /// in order of name: what a hitbox's Animation Window picks from (ADR 0096).
    /// </summary>
    public IReadOnlyList<string> AnimationWindowNames()
    {
        SortedSet<string> names = new(StringComparer.Ordinal);
        foreach (AssetEntry entry in _byId.Values.Where(entry =>
                     _importersByName.TryGetValue(entry.Importer, out Importer? importer) &&
                     importer is Importers.MeshImporter or Importers.TextureImporter))
        {
            // A model's by name, a sheet's in a list.
            IEnumerable<JsonNode?> clips = SettingsOf(entry.Id)?["Clips"] switch
            {
                JsonObject named => named.Select(clip => clip.Value),
                JsonArray listed => listed,
                _ => [],
            };
            foreach (JsonNode? clip in clips)
            {
                if ((clip?["AnimationWindows"] ?? clip?["Windows"]) is not JsonArray windows)
                {
                    continue;
                }
                foreach (JsonNode? window in windows)
                {
                    if (window?["Name"] is JsonValue name && name.TryGetValue(out string? text) && text.Trim().Length > 0)
                    {
                        names.Add(entry.Importer == "Texture" ? text.Trim() : text);
                    }
                }
            }
        }
        return [.. names];
    }

    // A shader's imported file's material types (ADR 0170), by the file's path.
    private readonly Dictionary<string, IReadOnlyList<Importers.MaterialTypes.Type>> _materialTypes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MaterialInfo> _materials = new(StringComparer.Ordinal); // by imported file

    /// <summary>
    /// The material types a shader declares, with their parameters, defaults,
    /// and hints (ADR 0052, 0170), as last imported; empty if it isn't a
    /// material shader or isn't imported.
    /// </summary>
    internal IReadOnlyList<Importers.MaterialTypes.Type> MaterialTypesOf(AssetId shader)
    {
        if (KindOf(shader) != Importers.ShaderImporter.FileExtension || ImportedFile(shader) is not { } path)
        {
            return [];
        }
        if (_materialTypes.TryGetValue(path, out IReadOnlyList<Importers.MaterialTypes.Type>? known))
        {
            return known;
        }
        IReadOnlyList<Importers.MaterialTypes.Type> read = [];
        try
        {
            using ImportedFile file = Binary.ImportedFile.Open(path, Importers.ShaderImporter.Kind, Importers.ShaderImporter.KindVersion);
            int section = file.Find(Importers.MaterialTypes.Tag);
            read = section < 0 ? [] : Importers.MaterialTypes.Read(file.Read(section));
        }
        catch (Exception exception) when (exception is CrucibleException or InvalidDataException)
        {
            // Unreadable: nothing known.
        }
        _materialTypes[path] = read;
        return read;
    }

    /// <summary>
    /// Whether a material, a model's own included, works for a use, as last
    /// imported; false for another kind of asset, or one that isn't
    /// imported (its shader has an error, say).
    /// </summary>
    internal bool IsMaterialFor(AssetId material, MaterialUse use)
    {
        if (KindOf(material) != ".crmat" || ImportedFile(material) is not { } path)
        {
            return false;
        }
        if (!_materials.TryGetValue(path, out MaterialInfo info))
        {
            try
            {
                using ImportedFile file = Binary.ImportedFile.Open(path, Importers.MaterialImporter.Kind, Importers.MaterialImporter.KindVersion);
                info = MemoryMarshal.Read<MaterialInfo>(file.Read(file.Find(Importers.MaterialImporter.RecordSection)));
            }
            catch (Exception exception) when (exception is CrucibleException or InvalidDataException or ArgumentException)
            {
                return false;
            }
            _materials[path] = info;
        }
        AssetId shader = new(new Guid(info.Shader));
        if (shader.IsNone)
        {
            return use == MaterialUse.Mesh; // the engine's own types
        }
        IReadOnlyList<Importers.MaterialTypes.Type> types = MaterialTypesOf(shader);
        return info.Type < types.Count && types[(int)info.Type] is var type && use switch
        {
            MaterialUse.Mesh => type.Kind == MaterialKind.Mesh,
            MaterialUse.Sprite => type.Kind == MaterialKind.Sprite,
            MaterialUse.Particle => type.TakesParticles && info.AlphaMode == AlphaMode.Blend,
            _ => false,
        };
    }

    private ModelContents ModelOf(AssetId id)
    {
        if (KindOf(id) != Importers.MeshImporter.FileExtension || ImportedFile(id) is not { } path)
        {
            return _noModel;
        }
        if (_models.TryGetValue(path, out ModelContents? known))
        {
            return known;
        }
        ModelContents read = _noModel;
        try
        {
            using ImportedFile file = Binary.ImportedFile.Open(path, Importers.MeshImporter.Kind, Importers.MeshImporter.KindVersion);
            int meshes = file.Find(Tag.Of("MSHS")), bones = file.Find(Tag.Of("BONE")), names = file.Find(Tag.Of("NAME"));
            byte[] text = names >= 0 ? file.Read(names) : [];
            string Name(uint offset, uint length) =>
                (long)offset + length <= text.Length ? Encoding.UTF8.GetString(text, (int)offset, (int)length) : "";
            string[] meshNames = meshes < 0
                ? []
                :
                [
                    .. System.Runtime.InteropServices.MemoryMarshal.Cast<byte, MeshEntry>(file.Read(meshes)).ToArray()
                        .Select(mesh => Name(mesh.NameOffset, mesh.NameLength)),
                ];
            string[] boneNames = bones < 0
                ? []
                :
                [
                    .. System.Runtime.InteropServices.MemoryMarshal.Cast<byte, BoneEntry>(file.Read(bones)).ToArray()
                        .Select(bone => Name(bone.NameOffset, bone.NameLength)),
                ];
            read = new ModelContents(file.Find(Tag.Of("SKIN")) >= 0, meshNames, boneNames);
        }
        catch (CrucibleException)
        {
            // Unreadable: nothing known.
        }
        _models[path] = read;
        return read;
    }

    // ---------------------------------------------------------------------
    // Import settings (ADR 0087)
    // ---------------------------------------------------------------------

    /// <summary>
    /// An asset's import settings, every field, as its sidecar holds them; null
    /// for an asset without them (a sub-asset, a file of Crucible's own, one
    /// whose importer isn't installed).
    /// </summary>
    public JsonObject? SettingsOf(AssetId id)
    {
        if (SettingsImporter(id) is not { } importer || JsonNode.Parse(_byId[id].Settings) is not JsonObject settings)
        {
            return null;
        }
        // Each installed extension's too (ADR 0156), its defaults where the
        // sidecar has none, so every field shows a value.
        if (importer.ImportExtensions.Count > 0)
        {
            JsonObject extensions = settings["Extensions"] as JsonObject ?? [];
            foreach (ImportExtension extension in importer.ImportExtensions.Where(extension => !extensions.ContainsKey(extension.Name)))
            {
                extensions[extension.Name] = JsonNode.Parse(extension.Defaults());
            }
            settings["Extensions"] = extensions;
        }
        return settings;
    }

    /// <summary>The fields of an asset's import settings (empty when it has none), for the inspector.</summary>
    public IReadOnlyList<SerializedField> SettingsFieldsOf(AssetId id) => SettingsImporter(id)?.SettingsFields ?? [];

    /// <summary>
    /// The installed import extensions (ADR 0156) of an asset's importer,
    /// whose settings are under <c>Extensions</c> by name in <see cref="SettingsOf"/>.
    /// </summary>
    public IReadOnlyList<ImportExtension> ImportExtensionsOf(AssetId id) => SettingsImporter(id)?.ImportExtensions ?? [];

    /// <summary>
    /// Replaces an asset's import settings and writes its sidecar. The next
    /// <see cref="ImportAll"/> (or <see cref="Import"/>) imports it with them.
    /// Throws if it has no settings or the importer can't read these.
    /// </summary>
    public void SetSettings(AssetId id, JsonObject settings)
    {
        Importer importer = SettingsImporter(id) ?? throw new ArgumentException($"{id} has no import settings.", nameof(id));
        AssetEntry entry = _byId[id];
        byte[] canonical = importer.CanonicalSettings(Encoding.UTF8.GetBytes(settings.ToJsonString()));
        AssetEntry updated = entry with { Settings = canonical };
        _byId[id] = updated;
        _byPath[entry.Path] = updated;
        string sidecarPath = Project.FileOf(entry.Path) + Sidecar.Extension;
        Files.WriteAtomically(sidecarPath,
            new Sidecar(entry.Id, entry.Importer, canonical) { SubAssets = entry.SubAssets, EditorJson = EditorJsonAt(sidecarPath) }.Write(importer));
    }

    /// <summary>
    /// The editor's own data about an asset, kept in its sidecar's
    /// <c>Editor</c> (ADR 0165: a state machine's layout, say); no import
    /// reads it, so changing it imports nothing again. Empty when there's
    /// none; null for an asset without a sidecar (a sub-asset, a file of
    /// Crucible's own).
    /// </summary>
    public JsonObject? EditorData(AssetId id)
    {
        if (!_byId.TryGetValue(id, out AssetEntry? entry) || !entry.Parent.IsNone ||
            !File.Exists(Project.FileOf(entry.Path) + Sidecar.Extension))
        {
            return null;
        }
        byte[] json = EditorJsonAt(Project.FileOf(entry.Path) + Sidecar.Extension);
        return json.Length == 0 ? [] : JsonNode.Parse(json) as JsonObject ?? [];
    }

    /// <summary>
    /// Replaces the editor's data about an asset (<see cref="EditorData"/>)
    /// and writes its sidecar, leaving the rest as it is. Throws for an
    /// asset without a sidecar.
    /// </summary>
    public void SetEditorData(AssetId id, JsonObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!_byId.TryGetValue(id, out AssetEntry? entry) || !entry.Parent.IsNone ||
            !File.Exists(Project.FileOf(entry.Path) + Sidecar.Extension))
        {
            throw new ArgumentException($"{id} has no sidecar to keep the editor's data in.", nameof(id));
        }
        string sidecarPath = Project.FileOf(entry.Path) + Sidecar.Extension;
        Sidecar sidecar = Sidecar.Read(File.ReadAllBytes(sidecarPath));
        byte[] editor = data.Count == 0 ? [] : Encoding.UTF8.GetBytes(data.ToJsonString());
        Files.WriteAtomically(sidecarPath, (sidecar with { EditorJson = editor }).Write(_importersByName.GetValueOrDefault(sidecar.Importer)));
    }

    // A sidecar's editor data as it is on disk; empty without one.
    private static byte[] EditorJsonAt(string sidecarPath)
    {
        try
        {
            return File.Exists(sidecarPath) ? Sidecar.Read(File.ReadAllBytes(sidecarPath)).EditorJson : [];
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or FormatException or IOException)
        {
            return [];
        }
    }

    // Own files have no settings (empty), and sub-assets are their parent's.
    private Importer? SettingsImporter(AssetId id) =>
        _byId.TryGetValue(id, out AssetEntry? entry) && entry.Parent.IsNone && entry.Settings.Length > 0
            ? _importersByName.GetValueOrDefault(entry.Importer)
            : null;

    private string StampsPath => Path.Combine(Project.CacheFolder, "stamps.json");
    private string RecordsPath => Path.Combine(Project.CacheFolder, "imports.json");
    private string ImportedFolder => Path.Combine(Project.CacheFolder, "Imported");

    // ---------------------------------------------------------------------
    // Scanning
    // ---------------------------------------------------------------------

    /// <summary>
    /// Scans <c>Assets/</c> again: new files get sidecars, changed files are
    /// rehashed, and the warnings are replaced.
    /// </summary>
    public void Refresh()
    {
        _byId.Clear();
        _byPath.Clear();
        _hashes.Clear();
        _warnings.Clear();
        FilesHashed = 0;

        List<string> files = [];
        HashSet<string> sidecars = new(StringComparer.Ordinal);
        // The game's Assets, then each plugin's, its paths under its root (ADR 0118).
        foreach ((string folder, string prefix) in Project.AssetRoots())
        {
            if (!Directory.Exists(folder))
            {
                continue;
            }
            foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                string within = AssetPath(folder, file);
                if (within.Split('/').Any(part => part.StartsWith('.')) || within.Contains(".tmp-", StringComparison.Ordinal))
                {
                    continue; // hidden files and folders, and writes in progress
                }
                if (within.Contains(AssetPaths.PluginSeparator))
                {
                    // Only possible off Windows; a plugin's paths are told apart by it.
                    _warnings.Add(new AssetWarning(prefix + within,
                        "has a colon in its path, which plugins' assets' paths use, so it is skipped: rename it"));
                    continue;
                }
                string path = prefix + within;
                if (path.EndsWith(Sidecar.Extension, StringComparison.Ordinal))
                {
                    sidecars.Add(path);
                }
                else
                {
                    files.Add(path);
                }
            }
        }
        // Ordinal order makes every scan the same, and decides which copy of
        // a duplicated GUID keeps it.
        files.Sort(StringComparer.Ordinal);

        StampFile stamps = ReadOrDefault<StampFile>(StampsPath);
        StampFile newStamps = new();
        foreach (string path in files)
        {
            string fullPath = Project.FileOf(path);
            sidecars.Remove(path + Sidecar.Extension);
            _hashes[path] = HashWithStamp(fullPath, path, stamps, newStamps);
            AddAsset(path, fullPath);
        }
        foreach (string orphan in sidecars.Order(StringComparer.Ordinal))
        {
            _warnings.Add(new AssetWarning(orphan,
                "this sidecar's file is missing: if it was moved, move the sidecar with it to keep its GUID"));
        }
        Files.WriteAtomically(StampsPath, Json.Serialize(newStamps));
        AddGameAssets();
    }

    // A mod project's game's assets (ADR 0144), from its kit, extracted into
    // the Cache if they aren't there yet; after the mod's own, whose assets
    // with a game asset's ID replace it.
    private void AddGameAssets()
    {
        if (Project.ModKit is not { } kit)
        {
            return;
        }
        ModCatalog catalog;
        try
        {
            catalog = kit.ReadCatalog();
            kit.Extract(catalog, Project.GameAssetsFolder);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException
                                              or System.Text.Json.JsonException)
        {
            _warnings.Add(new AssetWarning(Project.GameRoot, $"the mod kit's assets can't be read: {exception.Message}"));
            return;
        }
        Dictionary<AssetId, string> paths = [];
        Dictionary<AssetId, Dictionary<string, AssetId>> subAssets = [];
        foreach (ModCatalogEntry item in catalog.Assets)
        {
            if (item.Parent.IsNone)
            {
                paths[item.Id] = Project.GameRoot + item.Path;
            }
            else
            {
                (subAssets.TryGetValue(item.Parent, out Dictionary<string, AssetId>? named)
                    ? named
                    : subAssets[item.Parent] = new Dictionary<string, AssetId>(StringComparer.Ordinal))[item.Name] = item.Id;
            }
        }
        foreach (ModCatalogEntry item in catalog.Assets)
        {
            string? path = item.Parent.IsNone ? paths[item.Id] : paths.GetValueOrDefault(item.Parent);
            if (path is null || ModKit.ExtractedPath(Project.GameAssetsFolder, item) is not { } file)
            {
                continue;
            }
            AssetEntry entry = new(item.Id, path, "")
            {
                Parent = item.Parent,
                SubAssetName = item.Name,
                SubAssets = subAssets.GetValueOrDefault(item.Id) ?? new Dictionary<string, AssetId>(),
                GameFile = file,
                GameKind = item.Kind,
                GameReferences = item.References,
            };
            _byId.TryAdd(item.Id, entry);
            if (item.Parent.IsNone)
            {
                _byPath.TryAdd(path, entry);
            }
        }
    }

    private string HashWithStamp(string fullPath, string path, StampFile old, StampFile updated)
    {
        FileInfo info = new(fullPath);
        long modified = info.LastWriteTimeUtc.Ticks;
        if (!old.Files.TryGetValue(path, out Stamp? stamp) || stamp.Size != info.Length || stamp.Modified != modified)
        {
            stamp = new Stamp { Size = info.Length, Modified = modified, Hash = ContentHash.OfFile(fullPath) };
            FilesHashed++;
        }
        updated.Files[path] = stamp;
        return stamp.Hash;
    }

    private void AddAsset(string path, string fullPath)
    {
        if (path.EndsWith(Scene.Extension, StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(Prefab.Extension, StringComparison.OrdinalIgnoreCase) ||
            _importersByExtension.GetValueOrDefault(Path.GetExtension(path).ToLowerInvariant()) is { IsText: true } ||
            !_importersByExtension.ContainsKey(Path.GetExtension(path).ToLowerInvariant()) && HoldsOwnId(fullPath))
        {
            AddOwnFile(path, fullPath);
            return;
        }
        string sidecarPath = fullPath + Sidecar.Extension;
        Importer? byExtension = _importersByExtension.GetValueOrDefault(Path.GetExtension(path).ToLowerInvariant());
        Sidecar sidecar;
        bool rewrite = false;
        if (File.Exists(sidecarPath))
        {
            try
            {
                sidecar = Sidecar.Read(File.ReadAllBytes(sidecarPath));
            }
            catch (Exception exception) when (exception is System.Text.Json.JsonException or FormatException)
            {
                // Never overwrite a sidecar someone may be fixing by hand.
                _warnings.Add(new AssetWarning(path + Sidecar.Extension, $"can't be read, so the asset is skipped: {exception.Message}"));
                return;
            }
            if (sidecar.Importer.Length == 0 && byExtension is not null)
            {
                sidecar = sidecar with { Importer = byExtension.Name }; // an importer for it arrived
                rewrite = true;
            }
        }
        else
        {
            // A file that held its own ID before its kind moved it to a sidecar
            // (a state machine, ADR 0165) keeps it, so references hold.
            AssetId own = HoldsOwnId(fullPath) ? Scene.ReadId(File.ReadAllBytes(fullPath)) : AssetId.None;
            sidecar = new Sidecar(own.IsNone ? AssetId.New() : own, byExtension?.Name ?? "", byExtension?.DefaultSettings(path) ?? []);
            rewrite = true;
        }

        if (_byId.TryGetValue(sidecar.Id, out AssetEntry? original))
        {
            // Copied with its sidecar: the copy gets an identity of its own.
            _warnings.Add(new AssetWarning(path,
                $"had the same GUID as {original.Path} (copied with its sidecar?), so it was given a new one"));
            sidecar = sidecar with { Id = AssetId.New() };
            rewrite = true;
        }
        if (sidecar.SubAssets.Values.Any(_byId.ContainsKey) ||
            sidecar.SubAssets.Values.Distinct().Count() != sidecar.SubAssets.Count)
        {
            // Copied too: new ones, kept by name.
            sidecar = sidecar with
            {
                SubAssets = sidecar.SubAssets.ToDictionary(pair => pair.Key, _ => AssetId.New(), StringComparer.Ordinal),
            };
            rewrite = true;
        }

        Importer? importer = null;
        if (sidecar.Importer.Length > 0 && !_importersByName.TryGetValue(sidecar.Importer, out importer))
        {
            _warnings.Add(new AssetWarning(path, $"its importer, {sidecar.Importer}, isn't installed"));
        }
        byte[] settings = [];
        if (importer is not null)
        {
            try
            {
                settings = importer.CanonicalSettings(sidecar.SettingsJson);
            }
            catch (System.Text.Json.JsonException exception)
            {
                _warnings.Add(new AssetWarning(path + Sidecar.Extension, $"has settings {importer.Name} can't read: {exception.Message}"));
                importer = null;
            }
        }
        if (rewrite)
        {
            Files.WriteAtomically(sidecarPath, sidecar.Write(importer));
        }

        AssetEntry entry = new(sidecar.Id, path, sidecar.Importer)
        {
            Settings = settings,
            Hash = _hashes[path],
            SubAssets = sidecar.SubAssets,
        };
        _byId[entry.Id] = entry;
        _byPath[path] = entry;
        AddSubAssets(entry);
    }

    private void AddSubAssets(AssetEntry parent)
    {
        foreach ((string name, AssetId id) in parent.SubAssets)
        {
            _byId[id] = new AssetEntry(id, parent.Path, parent.Importer) { Parent = parent.Id, SubAssetName = name };
        }
    }

    // Crucible's own files keep their GUID inside (ADR 0021), as their first
    // property, and have no sidecar.
    // A text file of an importer that isn't installed (a plugin's the project
    // left out, ADR 0138) still holds its own ID: it's kept as it is, given
    // no sidecar, for when the importer is back.
    private static bool HoldsOwnId(string fullPath)
    {
        try
        {
            using FileStream stream = File.OpenRead(fullPath);
            Span<byte> start = stackalloc byte[64];
            int read = stream.Read(start);
            string text = Encoding.UTF8.GetString(start[..read]).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            return text.StartsWith('{') && text.Contains(Scene.GuidProperty, StringComparison.Ordinal) &&
                   !Scene.ReadId(File.ReadAllBytes(fullPath)).IsNone;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void AddOwnFile(string path, string fullPath)
    {
        byte[] bytes = File.ReadAllBytes(fullPath);
        AssetId id = Scene.ReadId(bytes);
        if (id.IsNone)
        {
            _warnings.Add(new AssetWarning(path, $"has no {Scene.GuidProperty} as its first property, so it is skipped"));
            return;
        }
        if (_byId.TryGetValue(id, out AssetEntry? original))
        {
            // A copy: a new GUID, replaced as text so nothing else in the file moves.
            AssetId fresh = AssetId.New();
            string text = Encoding.UTF8.GetString(bytes);
            int at = text.IndexOf(id.ToString(), StringComparison.OrdinalIgnoreCase);
            Files.WriteAtomically(fullPath, Encoding.UTF8.GetBytes(text.Remove(at, 36).Insert(at, fresh.ToString())));
            _warnings.Add(new AssetWarning(path, $"had the same GUID as {original.Path} (a copy?), so it was given a new one"));
            _hashes[path] = ContentHash.OfFile(fullPath);
            id = fresh;
        }
        // An importer that takes the extension imports it, without settings
        // (materials, ADR 0052); scenes and prefabs are read as they are.
        Importer? importer = _importersByExtension.GetValueOrDefault(Path.GetExtension(path).ToLowerInvariant());
        AssetEntry entry = new(id, path, importer?.Name ?? "") { Hash = _hashes[path] };
        _byId[id] = entry;
        _byPath[path] = entry;
    }

    /// <summary>
    /// The extensions of the files that import as <paramref name="kind"/>
    /// (".crtexture": "png", "jpg"…), without dots: what can replace a game's
    /// asset of that kind (ADR 0144).
    /// </summary>
    public IReadOnlyList<string> SourceExtensionsOf(string kind) =>
        [.. _importersByName.Values.Where(importer => importer.OutputExtension == kind)
            .SelectMany(importer => importer.Extensions).Select(extension => extension.TrimStart('.')).Order(StringComparer.Ordinal)];

    /// <summary>
    /// Gives a mod project its own copy of one of the game's assets (ADR
    /// 0144), which replaces it in the game when the mod is built: a scene or
    /// prefab as the kit has it, keeping its ID; another kind, cooked in the
    /// kit without its source, from <paramref name="source"/>, a file that
    /// imports as that kind, copied in with the game's asset's ID (and its
    /// sub-assets', by name) in its sidecar. Into Assets/ at the game's
    /// asset's folder. Returns the new asset's path, which the next
    /// <see cref="Refresh"/> finds; throws <see cref="ArgumentException"/>
    /// saying why it can't.
    /// </summary>
    public string ReplaceGameAsset(AssetId id, string? source = null)
    {
        if (Find(id) is not { } found || !_byPath.Values.Any(entry => entry.Id == id && entry.IsGames))
        {
            throw new ArgumentException($"{id} isn't one of the game's assets", nameof(id));
        }
        if (!found.IsGames)
        {
            throw new ArgumentException($"{found.Path} replaces it already", nameof(id));
        }
        string within = AssetPaths.WithinRoot(found.Path);
        string target;
        if (found.GameKind is Scene.Extension or Prefab.Extension)
        {
            // Text holding its own ID, as it is.
            target = FullPath(Project.AssetsFolder, within);
            if (File.Exists(target))
            {
                throw new ArgumentException($"{within} is in Assets/ already", nameof(id));
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(found.GameFile!, target);
            return within;
        }
        if (source is null)
        {
            throw new ArgumentException($"{found.Path} is cooked in the mod kit: choose a file to replace it with", nameof(source));
        }
        string extension = Path.GetExtension(source).ToLowerInvariant();
        if (!_importersByExtension.TryGetValue(extension, out Importer? importer) || importer.OutputExtension != found.GameKind)
        {
            throw new ArgumentException(
                $"{Path.GetFileName(source)} doesn't import as {found.GameKind}: use a {string.Join(", ", SourceExtensionsOf(found.GameKind))} file",
                nameof(source));
        }
        string folder = AssetPaths.FolderOf(within);
        string path = folder.Length == 0 ? Path.GetFileName(source) : folder + "/" + Path.GetFileName(source);
        target = FullPath(Project.AssetsFolder, path);
        if (File.Exists(target))
        {
            throw new ArgumentException($"{path} is in Assets/ already", nameof(source));
        }
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (importer.IsText)
        {
            // Its ID is inside: the game's asset's instead.
            string text = File.ReadAllText(source);
            AssetId own = Scene.ReadId(Encoding.UTF8.GetBytes(text));
            int at = own.IsNone ? -1 : text.IndexOf(own.ToString(), StringComparison.OrdinalIgnoreCase);
            if (at < 0)
            {
                throw new ArgumentException($"{Path.GetFileName(source)} has no {Scene.GuidProperty} as its first property", nameof(source));
            }
            File.WriteAllText(target, text.Remove(at, 36).Insert(at, id.ToString()));
            return path;
        }
        File.Copy(source, target);
        Sidecar sidecar = new(id, importer.Name, importer.DefaultSettings(path)) { SubAssets = found.SubAssets };
        Files.WriteAtomically(target + Sidecar.Extension, sidecar.Write(importer));
        return path;
    }

    // ---------------------------------------------------------------------
    // Importing
    // ---------------------------------------------------------------------

    /// <summary>Imports every asset that needs it.</summary>
    public IReadOnlyList<ImportResult> ImportAll()
    {
        List<ImportResult> results = [.. Assets.Select(entry => Import(entry))];
        Files.WriteAtomically(RecordsPath, Json.Serialize(_records));
        return results;
    }

    /// <summary>
    /// Imports what needs it, telling how it goes, for a thread of its own
    /// (ADR 0194): the editor does this in a database of the project it opens
    /// only for that, and then <see cref="ReadRecords"/> and
    /// <see cref="ImportAll"/> in its own find everything up to date. Told
    /// before each: how many are done, of how many, and the next one's path.
    /// Canceled, it stops after the one it's at. <paramref name="forced"/> is
    /// imported even if it's up to date.
    /// </summary>
    internal IReadOnlyList<ImportResult> ImportStale(Action<int, int, string> progress, CancellationToken cancel, AssetId forced = default)
    {
        AssetEntry[] stale = [.. Assets.Where(entry => entry.Parent.IsNone && entry.GameFile is null &&
            _importersByName.ContainsKey(entry.Importer) && (entry.Id == forced || ImportedFile(entry.Id) is null))];
        List<ImportResult> results = [];
        for (int i = 0; i < stale.Length && !cancel.IsCancellationRequested; ++i)
        {
            progress(i, stale.Length, stale[i].Path);
            results.Add(Import(stale[i], force: stale[i].Id == forced));
        }
        if (results.Count > 0)
        {
            Files.WriteAtomically(RecordsPath, Json.Serialize(_records));
        }
        return results;
    }

    /// <summary>Reads again what's imported, after another database of the project imported some.</summary>
    internal void ReadRecords() => _records = ReadOrDefault<ImportRecordFile>(RecordsPath);

    /// <summary>Imports one asset if it needs it, or with <paramref name="force"/> anyway (the editor's Reimport, ADR 0071).</summary>
    public ImportResult Import(AssetId id, bool force = false)
    {
        AssetEntry entry = Find(id) ?? throw new ArgumentException($"There is no asset {id}.", nameof(id));
        ImportResult result = Import(entry, force);
        Files.WriteAtomically(RecordsPath, Json.Serialize(_records));
        return result;
    }

    /// <summary>
    /// Prefabs for instancing (ADR 0045): <c>.crprefab</c> files as they are on
    /// disk, and models as imported, importing them first if needed.
    /// </summary>
    public PrefabLibrary Prefabs() => new(ReadPrefab);

    private byte[]? ReadPrefab(AssetId id)
    {
        if (Find(id) is not { } entry)
        {
            return null;
        }
        if (entry.Path.EndsWith(Prefab.Extension, StringComparison.OrdinalIgnoreCase))
        {
            return File.ReadAllBytes(Project.FileOf(entry.Path));
        }
        string? output = ImportedFile(id) ?? Import(id).OutputPath;
        return output is null ? null : File.ReadAllBytes(output);
    }

    /// <summary>
    /// The assets an asset's imported file names by ID (ADR 0098), as its
    /// importer reported them; empty if it isn't imported or names none.
    /// </summary>
    public IReadOnlyList<AssetId> ReferencesOf(AssetId id) =>
        Find(id) is { IsGames: true } games ? games.GameReferences
        : _records.Assets.TryGetValue(id.ToString(), out ImportRecord? record)
            ? [.. record.References.Select(AssetId.Parse)]
            : [];

    /// <summary>The asset's imported file, if its import is up to date; null otherwise.</summary>
    public string? ImportedFile(AssetId id)
    {
        AssetEntry? entry = Find(id);
        if (entry is { GameFile: { } extracted })
        {
            return File.Exists(extracted) ? extracted : null;
        }
        if (entry is { Parent.IsNone: false })
        {
            // Up to date with its parent: its key is made from the parent's.
            if (ImportedFile(entry.Parent) is null ||
                !_records.Assets.TryGetValue(entry.Parent.ToString(), out ImportRecord? parent) ||
                !_records.Assets.TryGetValue(id.ToString(), out ImportRecord? sub) ||
                sub.Key != SubKey(parent.Key, entry.SubAssetName))
            {
                return null;
            }
            string subOutput = OutputPath(sub.Key, sub.Extension);
            return File.Exists(subOutput) ? subOutput : null;
        }
        if (entry is null || !_records.Assets.TryGetValue(id.ToString(), out ImportRecord? record) ||
            !_importersByName.TryGetValue(entry.Importer, out Importer? importer))
        {
            return null;
        }
        string? key = KeyOf(entry, importer, record.Dependencies.Keys);
        string output = OutputPath(record.Key, importer.OutputExtension);
        return key == record.Key && File.Exists(output) ? output : null;
    }

    // A file may have changed since the scan (one just saved, then imported):
    // imported under its old contents' key, going back to those would find
    // this output.
    private AssetEntry Rescanned(AssetEntry entry)
    {
        string file = Project.FileOf(entry.Path);
        if (!File.Exists(file) || ContentHash.OfFile(file) is var hash && hash == entry.Hash)
        {
            return entry;
        }
        _hashes[entry.Path] = hash;
        AssetEntry now = entry with { Hash = hash };
        _byId[entry.Id] = now;
        if (_byPath.GetValueOrDefault(entry.Path)?.Id == entry.Id)
        {
            _byPath[entry.Path] = now;
        }
        return now;
    }

    private ImportResult Import(AssetEntry entry, bool force = false)
    {
        if (entry.GameFile is { } extracted)
        {
            // Cooked already, in the kit.
            return File.Exists(extracted)
                ? new ImportResult(entry.Id, entry.Path, ImportOutcome.UpToDate, extracted, null)
                : new ImportResult(entry.Id, entry.Path, ImportOutcome.Failed, null, "it's missing from the mod kit's extracted assets");
        }
        if (!entry.Parent.IsNone)
        {
            // Made by its parent's import.
            ImportResult parent = Import(_byId[entry.Parent], force);
            string? output = parent.Outcome is ImportOutcome.Imported or ImportOutcome.UpToDate
                ? ImportedFile(entry.Id)
                : null;
            ImportOutcome outcome = output is not null ? parent.Outcome : ImportOutcome.Failed;
            string? error = output is not null ? null : parent.Error ?? $"its import no longer makes {entry.SubAssetName}";
            return new ImportResult(entry.Id, entry.Path, outcome, output, error) { Warnings = parent.Warnings };
        }
        if (!_importersByName.TryGetValue(entry.Importer, out Importer? importer))
        {
            return new ImportResult(entry.Id, entry.Path, ImportOutcome.NoImporter, null, null);
        }
        if (force)
        {
            entry = Rescanned(entry);
        }
        string? cached = force ? null : ImportedFile(entry.Id);
        if (cached is not null)
        {
            return new ImportResult(entry.Id, entry.Path, ImportOutcome.UpToDate, cached, null);
        }

        using ImportContext context = new(entry.Id, entry.Path, Project,
            path => Find(path)?.Id ?? AssetId.None, ImportedFor);
        try
        {
            importer.Run(context, entry.Settings);
            if (context.Output is null)
            {
                throw new InvalidOperationException($"{importer.Name} wrote no output.");
            }
            // The key uses the dependencies as they were read during the
            // import, so a file changed meanwhile is caught next time.
            string key = Key(entry, importer, context.Dependencies);
            string output = OutputPath(key, importer.OutputExtension);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            context.Output.Write(output, Compression.Fast);
            _records.Assets[entry.Id.ToString()] = new ImportRecord
            {
                Key = key,
                Dependencies = new Dictionary<string, string>(context.Dependencies, StringComparer.Ordinal),
                References = [.. context.References],
            };
            WriteSubAssets(entry, importer, key, context.SubAssets);
            return new ImportResult(entry.Id, entry.Path, ImportOutcome.Imported, output, null)
            {
                Warnings = [.. context.Warnings],
            };
        }
        catch (Exception exception)
        {
            _records.Assets.Remove(entry.Id.ToString());
            foreach (AssetId sub in entry.SubAssets.Values)
            {
                _records.Assets.Remove(sub.ToString());
            }
            return new ImportResult(entry.Id, entry.Path, ImportOutcome.Failed, null, exception.Message)
            {
                Warnings = [.. context.Warnings],
            };
        }
    }

    // Writes an import's sub-assets, each keyed by its parent's key and its
    // name, and keeps their IDs in the parent's sidecar: the same name keeps
    // its ID, a new one gets one, and one no longer made is forgotten.
    private void WriteSubAssets(AssetEntry entry, Importer importer, string key,
        IReadOnlyList<(string Name, string Extension, ImportedFileWriter Output)> made)
    {
        Dictionary<string, AssetId> ids = new(StringComparer.Ordinal);
        foreach ((string name, string extension, ImportedFileWriter writer) in made)
        {
            AssetId id = entry.SubAssets.TryGetValue(name, out AssetId kept) ? kept : AssetId.New();
            ids[name] = id;
            string subKey = SubKey(key, name);
            string output = OutputPath(subKey, extension);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            writer.Write(output, Compression.Fast);
            _records.Assets[id.ToString()] = new ImportRecord { Key = subKey, Extension = extension };
        }
        bool changed = ids.Count != entry.SubAssets.Count || ids.Any(pair =>
            !entry.SubAssets.TryGetValue(pair.Key, out AssetId old) || old != pair.Value);
        if (!changed)
        {
            return;
        }
        foreach ((string name, AssetId stale) in entry.SubAssets)
        {
            if (!ids.ContainsKey(name))
            {
                _records.Assets.Remove(stale.ToString());
                _byId.Remove(stale);
            }
        }
        AssetEntry updated = entry with { SubAssets = ids };
        _byId[entry.Id] = updated;
        _byPath[entry.Path] = updated;
        AddSubAssets(updated);
        string sidecarPath = Project.FileOf(entry.Path) + Sidecar.Extension;
        Sidecar sidecar = new(entry.Id, entry.Importer, entry.Settings) { SubAssets = ids, EditorJson = EditorJsonAt(sidecarPath) };
        Files.WriteAtomically(sidecarPath, sidecar.Write(importer));
    }

    private static string SubKey(string parentKey, string name) =>
        ContentHash.Of(Encoding.UTF8.GetBytes(parentKey + "\n" + name));

    // Another asset's imported file and what it depends on, importing it
    // first if it needs it (a material's shader), or null.
    private (string Path, string Imported, IReadOnlyCollection<string> Dependencies)? ImportedFor(AssetId id)
    {
        AssetEntry? entry = Find(id);
        if (entry is null)
        {
            return null;
        }
        string? output = ImportedFile(id) ?? Import(entry).OutputPath;
        if (output is null)
        {
            return null;
        }
        IReadOnlyCollection<string> dependencies =
            _records.Assets.TryGetValue(id.ToString(), out ImportRecord? record) ? record.Dependencies.Keys : [];
        return (entry.Path, output, dependencies);
    }

    // The key with the dependencies' hashes now, or null if one is gone.
    private string? KeyOf(AssetEntry entry, Importer importer, IEnumerable<string> dependencies)
    {
        SortedDictionary<string, string> hashes = new(StringComparer.Ordinal);
        foreach (string dependency in dependencies)
        {
            string fullPath = Project.FileOf(dependency);
            if (_hashes.TryGetValue(dependency, out string? hash))
            {
                hashes[dependency] = hash;
            }
            else if (File.Exists(fullPath))
            {
                hashes[dependency] = ContentHash.OfFile(fullPath); // outside the scan (a sidecar, say)
            }
            else
            {
                return null;
            }
        }
        return Key(entry, importer, hashes);
    }

    // XXH128 of everything an import depends on: change any of it and the
    // key changes, so the cached output is no longer found.
    private static string Key(AssetEntry entry, Importer importer, IReadOnlyDictionary<string, string> dependencies)
    {
        StringBuilder text = new();
        text.Append("crucible-import ").Append(KeyFormat).Append('\n')
            .Append(importer.Name).Append(' ').Append(importer.Version).Append('\n')
            .Append(entry.Hash).Append('\n')
            .Append(importer.ExtensionKey(entry.Settings));
        foreach ((string path, string hash) in dependencies.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            text.Append(path).Append('=').Append(hash).Append('\n');
        }
        byte[] header = Encoding.UTF8.GetBytes(text.ToString());
        return ContentHash.Of([.. header, .. entry.Settings]);
    }

    private string OutputPath(string key, string extension) =>
        Path.Combine(ImportedFolder, key[..2], key + extension);

    // ---------------------------------------------------------------------

    internal static string AssetPath(string root, string fullPath) =>
        Path.GetRelativePath(root, fullPath).Replace('\\', '/');

    internal static string FullPath(string root, string assetPath) =>
        Path.Combine(root, assetPath.Replace('/', Path.DirectorySeparatorChar));

    // The database's own files are a cache too: unreadable means start over.
    private static T ReadOrDefault<T>(string path) where T : class, IJsonSerialized<T>, new()
    {
        try
        {
            return File.Exists(path) ? Json.Deserialize<T>(File.ReadAllBytes(path)) : new T();
        }
        catch (System.Text.Json.JsonException)
        {
            return new T();
        }
    }
}
