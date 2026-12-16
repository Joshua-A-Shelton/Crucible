using System.Text.Json;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Ecs;

namespace Crucible.Scenes;

/// <summary>
/// An entity's ID inside scene files (ADR 0041): random, kept across saves,
/// so references and diffs stay put. Saving gives one to entities without it.
/// </summary>
public struct SceneEntityId
{
    public ulong Value;
}

/// <summary>What loading a scene made.</summary>
/// <param name="Id">The scene's own asset ID.</param>
/// <param name="Roots">The entities it created at the top of the hierarchy, in file order.</param>
/// <param name="SkippedComponents">Component names in the file this build doesn't save, which were left out.</param>
public sealed record SceneLoad(AssetId Id, IReadOnlyList<Entity> Roots, IReadOnlyList<string> SkippedComponents);

/// <summary>
/// Rewrites a component of an older shape as a scene or prefab is read (ADR
/// 0156): changes <paramref name="component"/> in place, and puts components
/// it moved values into in <paramref name="companions"/>, by name, each added
/// unless the entity has one already. Returns whether it changed anything.
/// A component nothing registers any more, emptied, is dropped, its
/// companions replacing it (ADR 0157).
/// </summary>
public delegate bool ComponentUpgrade(JsonObject component, IDictionary<string, JsonObject> companions);

/// <summary>
/// Scenes (ADR 0021, 0041): a world's entities as authored JSON, with their
/// saved components and their hierarchy, children nested in order.
/// <code>
/// {
///   "$guid": "…",
///   "Entities": [
///     { "Id": "6c1e9a03d7b4f210", "Components": { "Game.Health": { "Value": 10 } }, "Children": [ … ] }
///   ]
/// }
/// </code>
/// Only <c>[Component, Serialized]</c> types are saved. Entity references in
/// components are written as scene IDs and mapped back on load. Prefab
/// instances are written as their prefab plus their changes (ADR 0045).
/// Names are placeholders (docs/naming.md).
/// </summary>
public static class Scene
{
    public const string Extension = ".crscene";

    /// <summary>The property holding the scene's own asset ID, written first (ADR 0021: Crucible's files keep their GUID inside).</summary>
    public const string GuidProperty = "$guid";

    /// <summary>
    /// Whether loading keeps the components nothing registers, to write them
    /// back on saving (ADR 0154). The editor turns it on; a game leaves them
    /// out, naming them in <see cref="SceneLoad.SkippedComponents"/>.
    /// </summary>
    internal static bool KeepUnregistered { get; set; }

    private static readonly Lock _upgradesLock = new();
    private static Dictionary<string, ComponentUpgrade> _upgrades = new(StringComparer.Ordinal);

    /// <summary>
    /// Upgrades component <paramref name="component"/> (its saved name) as
    /// scenes and prefabs are read, from now on (ADR 0156): a plugin whose
    /// component changed shape reads its old files. One per component; a
    /// second replaces the first. Thread-safe. A prefab instance's overrides
    /// are upgraded as they are, companions becoming overrides too: an
    /// override of some old fields alone is upgraded with the old defaults
    /// for the rest.
    /// </summary>
    public static void AddComponentUpgrade(string component, ComponentUpgrade upgrade)
    {
        ArgumentException.ThrowIfNullOrEmpty(component);
        ArgumentNullException.ThrowIfNull(upgrade);
        lock (_upgradesLock)
        {
            // Copied, so a scene being read on a loading thread sees one or the other.
            _upgrades = new(_upgrades, StringComparer.Ordinal) { [component] = upgrade };
        }
    }

    internal static IReadOnlyDictionary<string, ComponentUpgrade> Upgrades => Volatile.Read(ref _upgrades);

    // ---------------------------------------------------------------------
    // Saving
    // ---------------------------------------------------------------------

    /// <summary>
    /// Writes every entity in the world as the scene <paramref name="id"/>.
    /// Prefab instances are written as their prefab plus their changes, which
    /// needs <paramref name="prefabs"/> (ADR 0045).
    /// </summary>
    /// <remarks>
    /// Entities without a scene ID get one, so call it between frames: it is
    /// a structural change.
    /// </remarks>
    public static byte[] Save(World world, AssetId id, PrefabLibrary? prefabs = null) =>
        SceneWriter.Write(world, null, id, prefabs);

    /// <summary>
    /// Writes every entity in full, prefab instances expanded into plain
    /// entities (ADR 0046): two worlds are the same exactly when this gives
    /// the same bytes. The result is a valid scene with no instances.
    /// </summary>
    public static byte[] SaveUnpacked(World world, AssetId id) => SceneWriter.Write(world, null, id, null, unpack: true);

    // ---------------------------------------------------------------------
    // Loading
    // ---------------------------------------------------------------------

    /// <summary>
    /// Creates the scene's entities in <paramref name="world"/>, beside any it
    /// has. With <paramref name="newIds"/>, they get new scene IDs (loading
    /// one file twice into a world). Instances of prefabs are read through
    /// <paramref name="prefabs"/>.
    /// </summary>
    public static SceneLoad Load(World world, ReadOnlySpan<byte> json, bool newIds = false, PrefabLibrary? prefabs = null)
    {
        EngineComponents.Register();
        SceneFile file = SceneFile.Parse(json);
        SceneLoader loader = new(world, prefabs);
        List<Entity> roots = [];
        Frame frame = loader.Load(file, Entity.Null, roots);

        // Scene IDs: the file's, or with newIds a fresh one per ID in the
        // file, with instances' entities derived from their instance's.
        Dictionary<ulong, ulong> renamed = [];
        ulong Rename(ulong id)
        {
            if (!newIds)
            {
                return id;
            }
            if (!renamed.TryGetValue(id, out ulong fresh))
            {
                renamed[id] = fresh = PrefabIds.NewId();
            }
            return fresh;
        }
        foreach (Frame.Entry entry in frame.Entries)
        {
            ulong id = entry.Instance == 0 ? Rename(entry.Id)
                : entry.Inner == 0 ? Rename(entry.Instance)
                : PrefabIds.Derive(Rename(entry.Instance), entry.Inner);
            world.Set(entry.Entity, new SceneEntityId { Value = id });
        }
        // Its roots after the world's, in file order (ADR 0130), each with
        // the scene it came from, for save games (ADR 0142).
        long next = RootOrder.Next(world, roots);
        foreach (Entity root in roots)
        {
            if (world.ParentOf(root).IsNull)
            {
                world.Set(root, new RootOrder { Value = next++ });
                if (!file.Id.IsNone)
                {
                    world.Set(root, new Crucible.Saves.SceneOrigin { Scene = file.Id });
                }
            }
        }
        SceneLoad loaded = new(file.Id, roots, [.. loader.Skipped.Distinct()]);
        Loaded?.Invoke(world, loaded);
        return loaded;
    }

    /// <summary>
    /// Raised after each scene is loaded into a world (by <see cref="Load"/>,
    /// and so by <see cref="LoadAsync"/> once its entities are added, and
    /// as a game starts), before its first frame: for mods and games to
    /// change a scene as it loads (ADR 0144). On the main thread. The editor
    /// raises it too, opening scenes; an unloaded game's handlers are
    /// removed with it.
    /// </summary>
    public static event Action<World, SceneLoad>? Loaded;

    // Handlers from a game's or plugins' load context, dropped as it unloads
    // so they don't keep it alive.
    internal static void Forget(System.Runtime.Loader.AssemblyLoadContext context)
    {
        foreach (Delegate handler in Loaded?.GetInvocationList() ?? [])
        {
            if (System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(handler.Method.Module.Assembly) == context)
            {
                Loaded -= (Action<World, SceneLoad>)handler;
            }
        }
    }

    /// <summary>
    /// Loads the scene <paramref name="sceneId"/> into <paramref name="world"/>
    /// while frames go on (ADR 0099): its entities are added all in one frame,
    /// once what they need is loaded. The scene file is read through the asset
    /// source now; prefabs through <paramref name="prefabs"/>, or the source.
    /// Needs <see cref="SceneLoadSystem"/> in the schedule (the default
    /// frame has it).
    /// </summary>
    /// <exception cref="CrucibleException">NotFound: the source has no such scene.</exception>
    public static SceneLoadRequest LoadAsync(World world, AssetId sceneId, PrefabLibrary? prefabs = null)
    {
        byte[] bytes = AssetSource.Read(sceneId) ??
                       throw new CrucibleException(Status.NotFound, "Crucible.Scenes.Scene.LoadAsync");
        SceneLoadRequest request = new(world, bytes, prefabs ?? PrefabLibrary.FromAssetSource());
        SceneLoadSystem.Add(request);
        return request;
    }

    /// <summary>
    /// A file's own asset ID, from its first property (comments before it
    /// skipped, as themes and layouts allow them); None if it has none or
    /// isn't JSON there (half written, say).
    /// </summary>
    public static AssetId ReadId(ReadOnlySpan<byte> json)
    {
        Utf8JsonReader reader = new(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip });
        try
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject || !reader.Read() ||
                reader.TokenType != JsonTokenType.PropertyName || !reader.ValueTextEquals(GuidProperty) || !reader.Read())
            {
                return AssetId.None;
            }
        }
        catch (JsonException)
        {
            return AssetId.None;
        }
        return reader.TokenType == JsonTokenType.String && AssetId.TryParse(reader.GetString(), out AssetId id)
            ? id
            : AssetId.None;
    }
}
