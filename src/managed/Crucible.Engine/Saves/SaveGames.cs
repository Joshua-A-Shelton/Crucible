using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Binary;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Scenes;
using Crucible.Serialization;

namespace Crucible.Saves;

/// <summary>
/// Save games (ADR 0142). A save keeps the game's state, not its whole
/// world: its <c>[Serialized]</c> services, the entities it marks
/// <see cref="Saved"/> (their components, or that a scene's is gone), and
/// which scenes are open. Loading opens those scenes as they now ship, then
/// puts the saved entities back over them. Saves are named slots in
/// <see cref="Folder"/>, captured on the main thread and compressed and
/// written on a job: to a temporary file renamed into place, the last kept
/// as a backup. Data for services or components the game no longer has is
/// kept in the save and written back. Names are placeholders
/// (docs/naming.md).
/// </summary>
/// <remarks>
/// <code>
/// SaveTask saving = SaveGames.Save("slot1", "Chapter 2, Harbor");
/// SaveTask loading = SaveGames.Load("slot1"); // done some frames later
/// </code>
/// The file is a binary file of kind SAVE: HEAD, its <see cref="SaveHeader"/>
/// as JSON, and DATA, the save as JSON, each compressed with zstd.
/// </remarks>
public static class SaveGames
{
    /// <summary>The save file's own format.</summary>
    public const int FormatVersion = 1;

    /// <summary>A save's file extension.</summary>
    public const string Extension = ".crsave";

    internal static readonly uint Kind = Tag.Of("SAVE");
    internal const uint KindVersion = 1;
    private static readonly uint HeadSection = Tag.Of("HEAD"), DataSection = Tag.Of("DATA");

    // What the game no longer has, kept to write back: services by name,
    // components by entity scene ID and name.
    private static readonly Dictionary<string, JsonNode?> _keptServices = new(StringComparer.Ordinal);
    private static readonly Dictionary<ulong, Dictionary<string, JsonNode?>> _keptComponents = [];
    private static FrameContext? _context;
    private static PendingLoad? _loading;

    /// <summary>
    /// Where saves are. Unset: a packaged game's player data folder's
    /// <c>&lt;Game&gt;/Saves</c>; a game run from its project (or the editor)
    /// the project's <c>Cache/Saves</c>, so saves made while developing never
    /// mix with a player's. Null where there's neither.
    /// </summary>
    public static string? Folder
    {
        get => _folder ?? DefaultFolder();
        set => _folder = value;
    }

    private static string? _folder;

    /// <summary>The game's own save version and whole-save migration; none: version 1, nothing to migrate.</summary>
    public static SaveMigration? Migration { get; set; }

    /// <summary>Play time in seconds: counted while the game runs, saved, and restored by a load.</summary>
    public static double PlaySeconds { get; set; }

    /// <summary>Whether a load is under way: its scenes still loading.</summary>
    public static bool IsLoading => _loading is not null;

    /// <summary>A slot's file.</summary>
    public static string? PathOf(string slot) =>
        Folder is { } folder && IsSlot(slot) ? Path.Combine(folder, slot + Extension) : null;

    /// <summary>Whether a slot has a save.</summary>
    public static bool Exists(string slot) => PathOf(slot) is { } path && File.Exists(path);

    /// <summary>Deletes a slot's save (and its backup); true if there was one.</summary>
    public static bool Delete(string slot)
    {
        if (PathOf(slot) is not { } path || !File.Exists(path))
        {
            return false;
        }
        File.Delete(path);
        File.Delete(path + ".bak");
        return true;
    }

    /// <summary>The saves there are, newest first, with their headers: for a load menu.</summary>
    public static IReadOnlyList<SaveInfo> List()
    {
        if (Folder is not { } folder || !Directory.Exists(folder))
        {
            return [];
        }
        List<SaveInfo> saves = [];
        foreach (string file in Directory.EnumerateFiles(folder, "*" + Extension))
        {
            try
            {
                saves.Add(new SaveInfo(Path.GetFileNameWithoutExtension(file), ReadHeader(File.ReadAllBytes(file))));
            }
            catch (Exception exception) when (exception is IOException or CrucibleException or JsonException
                                                  or UnauthorizedAccessException)
            {
                Diagnostics.Log.Warning($"Crucible.Saves: {Path.GetFileName(file)} can't be read: {exception.Message}");
            }
        }
        return [.. saves.OrderByDescending(save => save.Header.SavedAt, StringComparer.Ordinal)];
    }

    /// <summary>
    /// Saves the game into a slot (letters, digits, '-', '_', ' '): captured
    /// now, written on a job. <paramref name="summary"/> is what a load menu
    /// shows. Main thread.
    /// </summary>
    public static SaveTask Save(string slot, string summary = "")
    {
        SaveTask task = new(slot);
        if (PathOf(slot) is not { } path)
        {
            task.Finish(IsSlot(slot) ? "there's nowhere to save (no save folder)" : $"\"{slot}\" isn't a slot name");
            return task;
        }
        if (_context is not { HasWorld: true } context)
        {
            task.Finish("there's no game running to save");
            return task;
        }
        JsonObject data;
        try
        {
            data = Capture(context.World, context.Services);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or CrucibleException)
        {
            task.Finish($"the game can't be captured: {exception.Message}");
            return task;
        }
        SaveHeader header = new()
        {
            SaveVersion = Migration?.Version ?? 1,
            SavedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
            PlaySeconds = PlaySeconds,
            Summary = summary ?? "",
        };
        _ = Task.Run(() =>
        {
            try
            {
                Write(path, Encode(header, data));
                task.Finish(null);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CrucibleException)
            {
                task.Finish($"it can't be written: {exception.Message}");
            }
        });
        return task;
    }

    /// <summary>
    /// Loads a slot's save: read and migrated on a job, then (some frames
    /// later) the world's scene entities replaced by the save's scenes, and
    /// the saved state put back over them. Main thread.
    /// </summary>
    public static SaveTask Load(string slot)
    {
        SaveTask task = new(slot);
        if (PathOf(slot) is not { } path || !File.Exists(path))
        {
            task.Finish($"there's no save \"{slot}\"");
            return task;
        }
        if (_loading is not null)
        {
            task.Finish("another load is under way");
            return task;
        }
        SaveMigration? migration = Migration;
        _loading = new PendingLoad(task, Task.Run(() =>
        {
            (SaveHeader header, JsonObject data) = Decode(File.ReadAllBytes(path));
            Migrate(header, data, migration);
            return (header, data);
        }));
        return task;
    }

    /// <summary>A save file as readable JSON: its header and its data (Tools > Unpack Save…).</summary>
    public static string Unpack(byte[] file)
    {
        (SaveHeader header, JsonObject data) = Decode(file);
        JsonObject whole = new()
        {
            ["Header"] = JsonNode.Parse(Json.Serialize(header)),
            ["Data"] = data,
        };
        return whole.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";
    }

    // -----------------------------------------------------------------------
    // The file
    // -----------------------------------------------------------------------

    internal static byte[] Encode(SaveHeader header, JsonObject data)
    {
        string temp = Path.Combine(Path.GetTempPath(), $"crucible-save-{Guid.NewGuid():N}");
        try
        {
            using (ImportedFileWriter writer = new(Kind, KindVersion))
            {
                writer.Add(HeadSection, 1, Json.Serialize(header));
                writer.Add(DataSection, 1, Encoding.UTF8.GetBytes(data.ToJsonString()));
                writer.Write(temp, Compression.Fast);
            }
            return File.ReadAllBytes(temp);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    internal static SaveHeader ReadHeader(byte[] file)
    {
        using ImportedFile parsed = ImportedFile.Parse(file, Kind, KindVersion);
        return Json.Deserialize<SaveHeader>(parsed.Read(parsed.Find(HeadSection)));
    }

    internal static (SaveHeader Header, JsonObject Data) Decode(byte[] file)
    {
        using ImportedFile parsed = ImportedFile.Parse(file, Kind, KindVersion);
        SaveHeader header = Json.Deserialize<SaveHeader>(parsed.Read(parsed.Find(HeadSection)));
        if (header.FormatVersion > FormatVersion || header.Encoding != SaveEncoding.JsonZstd)
        {
            throw new CrucibleException(Status.Unsupported, "Crucible.Saves: the save was written by a newer Crucible");
        }
        JsonObject data = JsonNode.Parse(parsed.Read(parsed.Find(DataSection))) as JsonObject
                          ?? throw new JsonException("a save's data is an object");
        return (header, data);
    }

    // Written beside it, then swapped in, the last kept as .bak: a crash
    // while writing never leaves a half save.
    private static void Write(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        File.WriteAllBytes(temp, bytes);
        if (File.Exists(path))
        {
            File.Replace(temp, path, path + ".bak");
        }
        else
        {
            File.Move(temp, path);
        }
    }

    // The game's whole-save migration, from the save's version up to the game's.
    internal static void Migrate(SaveHeader header, JsonObject data, SaveMigration? migration)
    {
        int now = migration?.Version ?? 1;
        if (header.SaveVersion > now)
        {
            throw new CrucibleException(Status.Unsupported, $"Crucible.Saves: the save is version {header.SaveVersion}, newer than the game's {now}");
        }
        if (migration is not null && header.SaveVersion < now)
        {
            migration.Migrate(data, header.SaveVersion);
        }
    }

    private static bool IsSlot(string slot) =>
        slot.Length is > 0 and <= 64 && slot.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or ' ') &&
        slot.Trim().Length == slot.Length;

    private static string? DefaultFolder()
    {
        if (Hosting.ProjectStartup.OpenedArchive is not null && Environment.ProcessPath is { } process)
        {
            string? data = OperatingSystem.IsWindows()
                ? Environment.GetEnvironmentVariable("LOCALAPPDATA")
                : Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } xdg && xdg.StartsWith('/')
                    ? xdg
                    : Environment.GetEnvironmentVariable("HOME") is { Length: > 0 } home
                        ? Path.Combine(home, ".local", "share")
                        : null;
            return data is null ? null : Path.Combine(data, Path.GetFileNameWithoutExtension(process), "Saves");
        }
        return Hosting.ProjectStartup.ProjectFile is { } project
            ? Path.Combine(Path.GetDirectoryName(project)!, "Cache", "Saves")
            : null;
    }

    // -----------------------------------------------------------------------
    // Capturing
    // -----------------------------------------------------------------------

    /// <summary>
    /// The game's state now: <c>{ "Scenes": [...], "Services": {...},
    /// "Entities": [ { "Id", "Parent", "Components": {...} } ],
    /// "Destroyed": [...] }</c>. Main thread.
    /// </summary>
    internal static JsonObject Capture(World world, Services services, Func<AssetId, byte[]?>? readScene = null)
    {
        readScene ??= AssetSource.Read;
        EngineComponents.Register();
        ComponentId sceneId = Components.Of<SceneEntityId>(), saved = Components.Of<Saved>(), origin = Components.Of<SceneOrigin>();
        List<(Entity Entity, ComponentId[] Components)> contents = world.Contents();
        // Marked entities made at run time get a scene ID now, so loads find them.
        foreach ((Entity entity, ComponentId[] components) in contents)
        {
            if (components.Contains(saved) && !components.Contains(sceneId))
            {
                world.Set(entity, new SceneEntityId { Value = PrefabIds.NewId() });
            }
        }
        contents = world.Contents();
        Map map = new();
        foreach ((Entity entity, ComponentId[] components) in contents)
        {
            if (components.Contains(sceneId))
            {
                map.Add(world.Read<SceneEntityId>(entity).Value, entity);
            }
        }

        // The open scenes: those the top-level entities came from.
        List<AssetId> scenes = [];
        foreach ((Entity entity, ComponentId[] components) in contents)
        {
            if (components.Contains(origin) && world.Read<SceneOrigin>(entity).Scene is { IsNone: false } scene &&
                !scenes.Contains(scene))
            {
                scenes.Add(scene);
            }
        }

        SavedComponent[] sparse = [.. SavedComponents.All().Where(component => (component.Id.Value & 0x8000_0000u) != 0)];
        JsonArray entities = [];
        using (EntityReferences.Use(map))
        {
            foreach ((Entity entity, ComponentId[] components) in contents.Where(item => item.Components.Contains(saved)))
            {
                ulong id = world.Read<SceneEntityId>(entity).Value;
                JsonObject values = [];
                foreach (SavedComponent component in components.Select(SavedComponents.Find).OfType<SavedComponent>()
                             .Concat(sparse.Where(component => world.Has(entity, component.Id)))
                             .OrderBy(component => component.Name, StringComparer.Ordinal))
                {
                    values[component.Name] = ComponentDiff.ToNode(component, world, entity);
                }
                if (_keptComponents.TryGetValue(id, out Dictionary<string, JsonNode?>? kept))
                {
                    foreach ((string name, JsonNode? value) in kept.Where(pair => !values.ContainsKey(pair.Key)))
                    {
                        values[name] = value?.DeepClone();
                    }
                }
                Entity parent = world.ParentOf(entity);
                entities.Add((JsonNode)new JsonObject
                {
                    ["Id"] = Hex(id),
                    ["Parent"] = !parent.IsNull && map.TryToScene(parent, out ulong parentId) ? Hex(parentId) : null,
                    ["Components"] = values,
                });
            }
        }

        // Marked entities of the open scenes that are gone.
        JsonArray destroyed = [];
        foreach (AssetId scene in scenes)
        {
            if (readScene(scene) is not { } file)
            {
                continue;
            }
            foreach (ulong id in MarkedIn(JsonNode.Parse(file)).Where(id => !map.Contains(id)))
            {
                destroyed.Add((JsonNode)Hex(id));
            }
        }

        JsonObject state = JsonNode.Parse(services.Save()) as JsonObject ?? [];
        foreach ((string name, JsonNode? value) in _keptServices.Where(pair => !state.ContainsKey(pair.Key)))
        {
            state[name] = value?.DeepClone();
        }
        return new JsonObject
        {
            ["Scenes"] = new JsonArray([.. scenes.Select(scene => (JsonNode)scene.ToString())]),
            ["Services"] = state,
            ["Entities"] = entities,
            ["Destroyed"] = destroyed,
        };
    }

    // The scene IDs of a scene file's entities marked Saved, children too.
    private static IEnumerable<ulong> MarkedIn(JsonNode? scene)
    {
        Stack<JsonNode?> pending = new([scene?["Entities"]]);
        string name = Components.NameOf(typeof(Saved));
        while (pending.TryPop(out JsonNode? list))
        {
            if (list is not JsonArray array)
            {
                continue;
            }
            foreach (JsonNode? entity in array)
            {
                if (entity?["Components"] is JsonObject components && components.ContainsKey(name) &&
                    entity["Id"]?.GetValue<string>() is { } text && TryHex(text, out ulong id))
                {
                    yield return id;
                }
                pending.Push(entity?["Children"]);
            }
        }
    }

    // -----------------------------------------------------------------------
    // Applying
    // -----------------------------------------------------------------------

    /// <summary>The scenes a save opens, in order.</summary>
    internal static IReadOnlyList<AssetId> ScenesOf(JsonObject data) =>
        [.. (data["Scenes"] as JsonArray ?? []).Select(node => AssetId.TryParse(node?.GetValue<string>(), out AssetId id) ? id : AssetId.None)
            .Where(id => !id.IsNone)];

    /// <summary>
    /// The save's state put back, once its scenes are in the world: its
    /// services, its entities over the scenes' (made where the scenes have
    /// none), and its destroyed ones destroyed. Main thread.
    /// </summary>
    internal static void Apply(World world, Services services, JsonObject data)
    {
        EngineComponents.Register();
        _keptServices.Clear();
        _keptComponents.Clear();
        if (data["Services"] is JsonObject state)
        {
            foreach (string unknown in services.Load(Encoding.UTF8.GetBytes(state.ToJsonString())))
            {
                _keptServices[unknown] = state[unknown]?.DeepClone();
            }
        }

        ComponentId sceneId = Components.Of<SceneEntityId>();
        Map map = new();
        foreach ((Entity entity, ComponentId[] components) in world.Contents())
        {
            if (components.Contains(sceneId))
            {
                map.Add(world.Read<SceneEntityId>(entity).Value, entity);
            }
        }
        List<(ulong Id, ulong? Parent, JsonObject Components)> saved = [];
        foreach (JsonNode? node in data["Entities"] as JsonArray ?? [])
        {
            if (node?["Id"]?.GetValue<string>() is not { } text || !TryHex(text, out ulong id))
            {
                continue;
            }
            ulong? parent = node["Parent"]?.GetValue<string>() is { } parentText && TryHex(parentText, out ulong parentId) ? parentId : null;
            saved.Add((id, parent, node["Components"] as JsonObject ?? []));
            if (!map.Contains(id))
            {
                Entity made = world.CreateEntity();
                world.Set(made, new SceneEntityId { Value = id });
                map.Add(id, made);
            }
        }
        foreach ((ulong id, ulong? parent, JsonObject _) in saved)
        {
            Entity entity = map.ToWorld(id);
            Entity wanted = parent is { } parentId ? map.ToWorld(parentId) : Entity.Null;
            if (world.ParentOf(entity).Value != wanted.Value)
            {
                world.SetParent(entity, wanted);
            }
        }
        using (EntityReferences.Use(map))
        {
            foreach ((ulong id, ulong? _, JsonObject components) in saved)
            {
                Entity entity = map.ToWorld(id);
                // Exactly the saved components: the scene's others go.
                foreach (SavedComponent component in SavedComponents.All())
                {
                    if (world.Has(entity, component.Id) && !components.ContainsKey(component.Name))
                    {
                        world.Remove(entity, component.Id);
                    }
                }
                foreach ((string name, JsonNode? value) in components)
                {
                    if (SavedComponents.Find(name) is not { } component)
                    {
                        if (!_keptComponents.TryGetValue(id, out Dictionary<string, JsonNode?>? kept))
                        {
                            _keptComponents[id] = kept = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
                        }
                        kept[name] = value?.DeepClone();
                        continue;
                    }
                    Utf8JsonReader reader = new(ComponentDiff.ToBytes(value));
                    reader.Read();
                    component.Read(ref reader, world, entity);
                }
            }
        }
        foreach (JsonNode? node in data["Destroyed"] as JsonArray ?? [])
        {
            if (node?.GetValue<string>() is { } text && TryHex(text, out ulong id) && map.ToWorld(id) is { IsNull: false } gone &&
                world.IsAlive(gone))
            {
                DestroyTree(world, gone);
            }
        }
    }

    private static void DestroyTree(World world, Entity entity)
    {
        Entity[] children = new Entity[64];
        int count = world.ChildrenOf(entity, children);
        if (count > children.Length)
        {
            children = new Entity[count];
            count = world.ChildrenOf(entity, children);
        }
        foreach (Entity child in children[..count])
        {
            DestroyTree(world, child);
        }
        world.Destroy(entity);
    }

    // Every entity scenes made (they carry scene IDs) gone, before a load opens its own.
    private static void ClearScenes(World world)
    {
        EngineComponents.Register();
        ComponentId sceneId = Components.Of<SceneEntityId>();
        foreach ((Entity entity, ComponentId[] _) in world.Contents().Where(item => item.Components.Contains(sceneId)))
        {
            if (world.IsAlive(entity))
            {
                world.Destroy(entity);
            }
        }
    }

    private static string Hex(ulong id) => id.ToString("x16", CultureInfo.InvariantCulture);

    private static bool TryHex(string text, out ulong id) =>
        ulong.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out id);

    // -----------------------------------------------------------------------
    // The loop
    // -----------------------------------------------------------------------

    // Each frame, from SaveGamesSystem: the context saves capture from, play
    // time, and a load moving on.
    internal static void Tick(FrameContext context)
    {
        _context = context;
        PlaySeconds += context.DeltaSeconds;
        if (_loading is { Read.IsCompleted: true } load && context.HasWorld)
        {
            // Apart, so an idle frame allocates nothing (its closure would be made on entry).
            Continue(context, load);
        }
    }

    private static void Continue(FrameContext context, PendingLoad load)
    {
        if (load.Read.IsFaulted || load.Read.IsCanceled)
        {
            _loading = null;
            load.Task.Finish($"it can't be read: {load.Read.Exception?.GetBaseException().Message}");
            return;
        }
        (SaveHeader header, JsonObject data) = load.Read.Result;
        World world = context.World;
        if (load.Scenes is null)
        {
            ClearScenes(world);
            List<SceneLoadRequest> requests = [];
            try
            {
                requests.AddRange(ScenesOf(data).Select(scene => Scene.LoadAsync(world, scene)));
            }
            catch (CrucibleException exception)
            {
                _loading = null;
                load.Task.Finish($"one of its scenes can't be opened: {exception.Message}");
                return;
            }
            load.Scenes = requests;
            return;
        }
        if (!load.Scenes.All(request => request.IsDone))
        {
            return;
        }
        _loading = null;
        try
        {
            Apply(world, context.Services, data);
            PlaySeconds = header.PlaySeconds;
            load.Task.Finish(null);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or CrucibleException
                                              or FormatException)
        {
            load.Task.Finish($"its state can't be put back: {exception.Message}");
        }
    }

    private sealed class PendingLoad(SaveTask task, Task<(SaveHeader, JsonObject)> read)
    {
        public SaveTask Task { get; } = task;

        public Task<(SaveHeader, JsonObject)> Read { get; } = read;

        public List<SceneLoadRequest>? Scenes { get; set; }
    }

    // Entities and their scene IDs, both ways, for references in components.
    private sealed class Map : IEntityMap
    {
        private readonly Dictionary<ulong, Entity> _toWorld = [];
        private readonly Dictionary<Entity, ulong> _toScene = [];

        public void Add(ulong id, Entity entity)
        {
            _toWorld[id] = entity;
            _toScene[entity] = id;
        }

        public bool Contains(ulong id) => _toWorld.ContainsKey(id);

        public bool TryToScene(Entity entity, out ulong sceneId) => _toScene.TryGetValue(entity, out sceneId);

        public Entity ToWorld(ulong sceneId) => _toWorld.GetValueOrDefault(sceneId);
    }
}

/// <summary>
/// Save games in the loop (ADR 0142), in BeginFrame after scenes load: the
/// frame they save from, play time, and loads moving on.
/// </summary>
public sealed class SaveGamesSystem : GameSystem
{
    public override void Run(FrameContext context) => SaveGames.Tick(context);
}
