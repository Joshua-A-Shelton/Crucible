using System.Text.Json;
using Crucible.Serialization;

namespace Crucible.Assets;

/// <summary>What a cook did (ADR 0098, 0143).</summary>
public sealed record CookResult(string ArchivePath, int AssetCount, long Size)
{
    /// <summary>Problems that left an asset out: missing, or failing to import.</summary>
    public IReadOnlyList<string> Errors { get; init; } = [];

    public bool Succeeded => Errors.Count == 0;

    /// <summary>An update's: how many assets its patch holds, changed or new since the release; null for a full build.</summary>
    public int? Patched { get; init; }

    /// <summary>Each DLC cooked, and how many assets it holds.</summary>
    public IReadOnlyList<(string Name, int AssetCount)> Dlc { get; init; } = [];
}

/// <summary>
/// Cooks a project (ADR 0098): from its build settings' root scenes and
/// include list, walks to everything they need, imports what isn't up to
/// date, and packs it all into one archive, <c>Game.crpak</c>. With
/// <see cref="BuildSettings.PatchFrom"/> set (ADR 0143), the release's
/// Game.crpak is copied as it shipped and <c>Patch.crpak</c> holds what
/// changed since; each DLC is cooked into <c>DLC/&lt;Name&gt;.crpak</c>.
/// </summary>
/// <remarks>
/// Scenes and prefabs are JSON: any string in them that is a known asset's
/// ID (a field of an asset kind, a prefab instance's prefab) is followed.
/// Imported files are followed through the references their importers
/// recorded (a material's shader and textures, a state machine's clips).
/// </remarks>
public sealed class Cooker(AssetDatabase database)
{
    public const string ArchiveName = "Game.crpak";

    // What a walk shares: what's been reached, what each packed asset names,
    // and the scenes among them.
    private sealed class Walk
    {
        public readonly HashSet<AssetId> Seen = [];
        public readonly Dictionary<AssetId, List<AssetId>> Links = [];
        public readonly List<AssetId> Scenes = [];
        public readonly List<string> Errors = [];
    }

    /// <summary>
    /// Cooks into <paramref name="folder"/> (the project's
    /// <see cref="Project.PackageDataFolder"/> by default). With errors, nothing
    /// is written.
    /// </summary>
    public CookResult Cook(string? folder = null)
    {
        folder ??= database.Project.PackageDataFolder;
        BuildSettings build = database.Project.Build;
        Walk walk = new();
        List<string> errors = walk.Errors;
        ArchiveWriter archive = PackGame(walk);
        Version? version = ReleaseRecord.ParseVersion(build.Version);

        // Each DLC: what its roots reach that the game's don't.
        List<(DlcBuild Dlc, ArchiveWriter Archive, List<AssetId> Scenes)> dlcs = [];
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (DlcBuild dlc in build.Dlc)
        {
            if (dlc.Name.Length == 0 || !dlc.Name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            {
                errors.Add($"a DLC is named \"{dlc.Name}\": use letters, digits, '-', and '_'");
                continue;
            }
            if (!names.Add(dlc.Name))
            {
                errors.Add($"two DLC are named {dlc.Name}");
                continue;
            }
            if (dlc.Scenes.Count == 0 && dlc.Include.Count == 0)
            {
                errors.Add($"the DLC {dlc.Name} names no scenes and includes nothing");
                continue;
            }
            ArchiveWriter writer = new() { Role = ArchiveRole.Dlc, GameVersion = archive.GameVersion };
            int before = walk.Scenes.Count;
            Pack(writer, walk, [.. dlc.Scenes.Select(scene => (scene, $"the DLC {dlc.Name}'s scenes"))], dlc.Include,
                $"the DLC {dlc.Name}'s include list", forget: true);
            dlcs.Add((dlc, writer, walk.Scenes[before..]));
            walk.Scenes.RemoveRange(before, walk.Scenes.Count - before);
        }

        // An update: the release it patches.
        ReleaseRecord? release = null;
        string releaseFolder = Path.Combine(database.Project.ReleasesFolder, build.PatchFrom.Trim());
        if (build.PatchFrom.Trim().Length > 0)
        {
            string recordPath = Path.Combine(releaseFolder, ReleaseRecord.FileName);
            if (!File.Exists(recordPath) || !File.Exists(Path.Combine(releaseFolder, ArchiveName)))
            {
                errors.Add($"Patch From names release {build.PatchFrom}, which isn't kept in {database.Project.ReleasesFolder}: mark a build as a release first");
            }
            else
            {
                try
                {
                    release = ReleaseRecord.Read(recordPath);
                }
                catch (Exception exception) when (exception is InvalidDataException or FormatException or System.Text.Json.JsonException)
                {
                    errors.Add($"release {build.PatchFrom}'s record can't be read: {exception.Message}");
                }
                if (release is not null && version is not null && version <= release.Version)
                {
                    errors.Add($"an update's version ({version.ToString(3)}) must be newer than the release it patches ({release.Version.ToString(3)})");
                }
            }
        }

        string path = Path.Combine(folder, ArchiveName);
        if (errors.Count > 0)
        {
            return new CookResult(path, 0, 0) { Errors = errors };
        }
        List<AssetId> allScenes = [.. walk.Scenes, .. dlcs.SelectMany(dlc => dlc.Scenes)];
        foreach (AssetId scene in walk.Scenes)
        {
            archive.SetSceneAssets(scene, Reached(scene, walk.Links, allScenes));
        }
        // The settings a running game needs (ADR 0104), as one more entry,
        // which isn't counted among the assets.
        archive.Add(RuntimeSettings.Id, Json.Serialize(database.Project.RuntimeSettings), ".json");
        int assets = archive.Count - 1;

        int? patched = null;
        if (release is not null)
        {
            // The release's archive as it shipped, and a patch of what changed.
            archive.Role = ArchiveRole.Patch;
            archive.BaseBuildId = release.BuildId;
            foreach (AssetId id in archive.Ids.ToList())
            {
                if (release.Hashes.TryGetValue(id, out string? hash) && hash == ReleaseRecord.Hash(archive.Stored(id)))
                {
                    archive.Remove(id);
                }
            }
            patched = archive.Count;
            archive.Write(Path.Combine(folder, GameArchives.PatchFile));
            Files.WriteAtomically(path, File.ReadAllBytes(Path.Combine(releaseFolder, ArchiveName)));
        }
        else
        {
            archive.Write(path);
        }
        List<(string, int)> cookedDlc = [];
        foreach ((DlcBuild dlc, ArchiveWriter writer, List<AssetId> scenes) in dlcs)
        {
            foreach (AssetId scene in scenes)
            {
                writer.SetSceneAssets(scene, Reached(scene, walk.Links, allScenes));
            }
            writer.Write(Path.Combine(folder, GameArchives.DlcFolder, dlc.Name + ".crpak"));
            cookedDlc.Add((dlc.Name, writer.Count));
        }
        return new CookResult(path, assets, new FileInfo(path).Length) { Patched = patched, Dlc = cookedDlc };
    }

    // The game's own archive: what its scenes, its input actions, and its
    // include list reach.
    private ArchiveWriter PackGame(Walk walk)
    {
        BuildSettings build = database.Project.Build;
        if (database.Project.IsMod)
        {
            walk.Errors.Add("a mod project builds a mod: Build > Build Mod");
        }
        if (build.Scenes.Count == 0)
        {
            walk.Errors.Add("the build settings name no scenes");
        }
        Version? version = ReleaseRecord.ParseVersion(build.Version);
        if (version is null)
        {
            walk.Errors.Add($"the build settings' version, \"{build.Version}\", isn't major.minor.patch (1.0.0)");
        }
        ArchiveWriter archive = new()
        {
            StartScene = build.Scenes.FirstOrDefault(),
            GameVersion = version ?? new Version(1, 0, 0),
        };
        List<(AssetId, string)> roots = [.. build.Scenes.Select(scene => (scene, "the build settings' scenes"))];
        // The input actions the game loads as it starts (ADR 0141).
        if (!database.Project.Input.IsNone)
        {
            roots.Add((database.Project.Input, "the project's input actions"));
        }
        // The game's UI theme, loaded as its UI starts (ADR 0167).
        if (!database.Project.UITheme.IsNone)
        {
            roots.Add((database.Project.UITheme, "the project's UI theme"));
        }
        Pack(archive, walk, roots, build.Include, "the build settings' include list");
        return archive;
    }

    /// <summary>
    /// Cooks a mod kit's assets (ADR 0144) into <paramref name="folder"/>:
    /// <c>Game.crpak</c> as a full build packs the game (no patch, no DLC),
    /// and <c>Catalog.json</c> saying what each asset is: its path (a
    /// plugin's under Plugins/&lt;Name&gt;/), kind, and what it names. With
    /// errors, nothing is written.
    /// </summary>
    public CookResult CookModKit(string folder)
    {
        Walk walk = new();
        ArchiveWriter archive = PackGame(walk);
        string path = Path.Combine(folder, ArchiveName);
        if (walk.Errors.Count > 0)
        {
            return new CookResult(path, 0, 0) { Errors = walk.Errors };
        }
        ModCatalog catalog = new();
        HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
        foreach (AssetId id in archive.Ids)
        {
            AssetEntry entry = database.Find(id)!;
            string catalogPath = entry.Parent.IsNone ? ModKit.CatalogPathOf(entry.Path) : "";
            catalog.Assets.Add(new ModCatalogEntry
            {
                Id = id,
                // Two paths one apart only in case (a plugin's and the game's
                // Plugins folder's) would be one file: the second is kept by ID alone.
                Path = catalogPath.Length == 0 || paths.Add(catalogPath) ? catalogPath : "",
                Kind = database.KindOf(id),
                Parent = entry.Parent,
                Name = entry.SubAssetName,
                References = [.. walk.Links.GetValueOrDefault(id) ?? []],
            });
        }
        archive.Write(path);
        Files.WriteAtomically(Path.Combine(folder, ModKit.CatalogFileName), Json.Serialize(catalog));
        return new CookResult(path, archive.Count, new FileInfo(path).Length);
    }

    /// <summary>
    /// Cooks a mod project's mod (ADR 0144) into
    /// <c>&lt;folder&gt;/&lt;name&gt;.crpak</c>, an archive of role
    /// <see cref="ArchiveRole.Mod"/>: every asset of its own (in Assets/), and
    /// what they reach that the game hasn't; a game's asset it replaces (its
    /// own with that ID) too. Nothing is written when it has no assets (a
    /// mod of code alone), nor with errors.
    /// </summary>
    public CookResult CookMod(string folder, string name)
    {
        Walk walk = new();
        if (database.Project.ModKit is not { } kit)
        {
            return new CookResult("", 0, 0) { Errors = ["the project isn't a mod project"] };
        }
        // The game has them: what isn't replaced is left out.
        foreach (AssetId id in database.GameAssetIds)
        {
            walk.Seen.Add(id);
        }
        List<(AssetId, string)> roots = [];
        foreach (AssetEntry entry in database.Assets.Where(entry => AssetPaths.PluginOf(entry.Path) is null &&
                                                                     (entry.Importer.Length > 0 || IsReadAsItIs(entry.Path))))
        {
            roots.Add((entry.Id, "the mod's assets"));
            roots.AddRange(database.SubAssetsOf(entry.Id).Select(sub => (sub.Id, "the mod's assets")));
        }
        ArchiveWriter archive = new()
        {
            Role = ArchiveRole.Mod,
            GameVersion = ReleaseRecord.ParseVersion(kit.File.GameVersion) ?? new Version(1, 0, 0),
        };
        Pack(archive, walk, roots, [], "");
        string path = Path.Combine(folder, name + ".crpak");
        if (walk.Errors.Count > 0)
        {
            return new CookResult(path, 0, 0) { Errors = walk.Errors };
        }
        if (archive.Count == 0)
        {
            return new CookResult(path, 0, 0);
        }
        foreach (AssetId scene in walk.Scenes)
        {
            archive.SetSceneAssets(scene, Reached(scene, walk.Links, walk.Scenes));
        }
        archive.Write(path);
        return new CookResult(path, archive.Count, new FileInfo(path).Length);
    }

    // Walks from the roots and the include list to everything they need, the
    // walk's Seen left out, packing it into the archive. With forget, what's
    // packed isn't added to Seen (each DLC leaves out only the game's).
    private void Pack(ArchiveWriter archive, Walk walk, IEnumerable<(AssetId Id, string From)> roots,
        IEnumerable<string> include, string includeName, bool forget = false)
    {
        List<string> errors = walk.Errors;
        HashSet<AssetId> seen = forget ? [.. walk.Seen] : walk.Seen;
        Queue<(AssetId Id, string From)> queue = new(roots);
        foreach (string included in include)
        {
            string prefix = included.Trim('/') + "/";
            List<AssetEntry> found = [.. database.Assets.Where(entry =>
                entry.Path == included.Trim('/') || entry.Path.StartsWith(prefix, StringComparison.Ordinal))];
            if (found.Count == 0)
            {
                errors.Add($"{includeName} includes {included}, which isn't an asset or a folder of them");
            }
            foreach (AssetEntry entry in found)
            {
                queue.Enqueue((entry.Id, $"{includeName} ({included})"));
                foreach (AssetEntry sub in database.SubAssetsOf(entry.Id))
                {
                    queue.Enqueue((sub.Id, $"{includeName} ({included})"));
                }
            }
        }

        while (queue.TryDequeue(out (AssetId Id, string From) next))
        {
            if (!seen.Add(next.Id))
            {
                continue;
            }
            if (database.Find(next.Id) is not { } entry)
            {
                errors.Add($"{next.From} names {next.Id}, which isn't an asset");
                continue;
            }
            string from = entry.SubAssetName.Length > 0 ? $"{entry.Path} ({entry.SubAssetName})" : entry.Path;
            if (entry.Importer.Length == 0 && entry.Parent.IsNone)
            {
                if (!IsReadAsItIs(entry.Path))
                {
                    errors.Add($"{from}, which {next.From} needs, has no importer installed");
                    continue;
                }
                byte[] text = File.ReadAllBytes(database.Project.FileOf(entry.Path));
                archive.Add(entry.Id, text, database.KindOf(entry.Id));
                if (entry.Path.EndsWith(Crucible.Scenes.Scene.Extension, StringComparison.OrdinalIgnoreCase))
                {
                    walk.Scenes.Add(entry.Id);
                }
                List<AssetId> named = [.. IdsIn(text).Where(id => id != entry.Id && database.Find(id) is not null)];
                walk.Links[entry.Id] = named;
                foreach (AssetId id in named)
                {
                    queue.Enqueue((id, from));
                }
                continue;
            }
            ImportResult imported = database.Import(entry.Id);
            if (imported.OutputPath is null)
            {
                errors.Add($"{from}, which {next.From} needs, didn't import: {imported.Error ?? imported.Outcome.ToString()}");
                continue;
            }
            archive.Add(entry.Id, File.ReadAllBytes(imported.OutputPath), database.KindOf(entry.Id));
            walk.Links[entry.Id] = [.. database.ReferencesOf(entry.Id)];
            foreach (AssetId referenced in database.ReferencesOf(entry.Id))
            {
                queue.Enqueue((referenced, from));
            }
        }
    }

    // Everything a scene reaches through the links, but not other scenes (a
    // scene naming another doesn't load it) nor what only they reach.
    private static HashSet<AssetId> Reached(AssetId scene, Dictionary<AssetId, List<AssetId>> links, List<AssetId> scenes)
    {
        HashSet<AssetId> reached = [];
        Stack<AssetId> pending = new([scene]);
        while (pending.TryPop(out AssetId next))
        {
            foreach (AssetId linked in links.GetValueOrDefault(next) ?? [])
            {
                if (linked != scene && !scenes.Contains(linked) && reached.Add(linked))
                {
                    pending.Push(linked);
                }
            }
        }
        return reached;
    }

    private static bool IsReadAsItIs(string path) =>
        path.EndsWith(Crucible.Scenes.Scene.Extension, StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(Crucible.Scenes.Prefab.Extension, StringComparison.OrdinalIgnoreCase);

    // Every string in the JSON that is an asset ID.
    private static IEnumerable<AssetId> IdsIn(byte[] json)
    {
        List<AssetId> ids = [];
        Utf8JsonReader reader = new(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip });
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.String && reader.ValueSpan.Length == 36 &&
                AssetId.TryParse(reader.GetString(), out AssetId id) && !id.IsNone)
            {
                ids.Add(id);
            }
        }
        return ids;
    }
}
