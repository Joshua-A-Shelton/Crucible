using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Scenes;
using Crucible.Serialization;

namespace Crucible.Editor;

/// <summary>
/// What the prefabs an instance's entity comes from say it holds (ADR 0069,
/// 0150): a level for each, the outermost instance's prefab first, then the
/// prefab of each instance inside it that holds the entity. Each is loaded
/// into a scratch world as saving does, the entity found by the scene ID
/// its instances derive, and its saved components read as JSON in scene IDs.
/// </summary>
internal sealed class PrefabValues
{
    private PrefabValues(List<PrefabLevel> levels) => Levels = levels;

    /// <summary>The outermost instance's prefab's values: what Revert goes back to.</summary>
    public IReadOnlyDictionary<string, JsonNode?> Components => Levels[0].Components;

    /// <summary>The levels, outermost first; never empty.</summary>
    public IReadOnlyList<PrefabLevel> Levels { get; }

    /// <summary>Null when the entity isn't part of an instance (or its prefab can't be read).</summary>
    public static PrefabValues? Of(World world, Entity entity, PrefabLibrary? library)
    {
        if (library is null || OutermostOf(world, entity) is not { IsNull: false } root)
        {
            return null;
        }
        ulong wanted = SceneIds.IdOf(world, entity);
        PrefabChain chain = new(SceneIds.IdOf(world, root));
        AssetId prefab = world.Read<PrefabInstance>(root).Prefab;
        List<PrefabLevel> levels = [];
        try
        {
            while (true)
            {
                SceneFile file = library.Get(prefab);
                chain.Enter(file.Roots[0].Id);
                int level = levels.Count;
                using World scratch = new();
                Frame frame = new SceneLoader(scratch, library).Load(file, Entity.Null);
                if (frame.Entries.FirstOrDefault(entry => chain.ToScene(entry.Id) == wanted) is not { Entity.Value: not 0 } found)
                {
                    break; // added at this level, not one of its prefab's
                }
                Dictionary<string, JsonNode?> components = [];
                using (EntityReferences.Use(chain.Map(frame)))
                {
                    foreach (SavedComponent saved in SavedComponents.All().Where(saved => scratch.Has(found.Entity, saved.Id)))
                    {
                        components[saved.Name] = ComponentDiff.ToNode(saved, scratch, found.Entity);
                    }
                }
                levels.Add(new PrefabLevel(prefab, found.Id, chain.Snapshot(), components));
                if (found.Instance == 0)
                {
                    break; // the prefab's own entity
                }
                prefab = scratch.Read<PrefabInstance>(frame.ToWorld(found.Instance)).Prefab;
                chain.Hold(found.Instance);
            }
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or InvalidDataException)
        {
            return null;
        }
        return levels.Count > 0 ? new PrefabValues(levels) : null;
    }

    /// <summary>The root of the outermost instance holding the entity (itself, if it's one); null if none does.</summary>
    public static Entity OutermostOf(World world, Entity entity)
    {
        ComponentId mark = Crucible.Ecs.Components.Of<PrefabInstance>();
        Entity root = entity;
        while (!root.IsNull && !(world.Has(root, mark) && world.Read<PrefabInstance>(root).Outer.IsNull))
        {
            root = world.ParentOf(root);
        }
        return root;
    }
}

/// <summary>
/// One prefab an instance's entity comes from: the prefab, the entity's ID
/// in its file, how its file's IDs become scene IDs, and the entity's
/// components as that file has them (in scene IDs).
/// </summary>
internal sealed record PrefabLevel(AssetId Prefab, ulong FileId, PrefabChain Chain,
    IReadOnlyDictionary<string, JsonNode?> Components);

/// <summary>
/// How IDs in a prefab's file become scene IDs (ADR 0045): an entity of a
/// file inside instances takes, at each instance from the innermost out,
/// the instance's ID if it's the file's root, else one derived from it.
/// </summary>
internal sealed class PrefabChain
{
    private readonly List<(ulong Holder, ulong Root)> _levels = [];
    private ulong _next;

    /// <summary>A chain starting at the outermost instance, whose scene ID is <paramref name="instance"/>.</summary>
    public PrefabChain(ulong instance) => _next = instance;

    private PrefabChain(List<(ulong, ulong)> levels) => _levels = levels;

    /// <summary>The next file in, whose root entity has ID <paramref name="root"/>.</summary>
    public void Enter(ulong root) => _levels.Add((_next, root));

    /// <summary>The instance, in the file entered last, that holds the next file in.</summary>
    public void Hold(ulong instance) => _next = instance;

    /// <summary>A copy as it is now: the files entered so far.</summary>
    public PrefabChain Snapshot() => new([.. _levels]);

    /// <summary>The scene ID of the entity <paramref name="id"/> of the file entered last.</summary>
    public ulong ToScene(ulong id)
    {
        for (int level = _levels.Count - 1; level >= 0; --level)
        {
            (ulong holder, ulong root) = _levels[level];
            id = id == root ? holder : PrefabIds.Derive(holder, id);
        }
        return id;
    }

    /// <summary>The entities of a scratch world holding the file entered last, by the scene IDs they'd have.</summary>
    public IEntityMap Map(Frame frame)
    {
        ExpectedIds map = new();
        foreach (Frame.Entry entry in frame.Entries)
        {
            map.Add(entry.Entity, ToScene(entry.Id));
        }
        return map;
    }

    private sealed class ExpectedIds : IEntityMap
    {
        private readonly Dictionary<Entity, ulong> _toScene = [];
        private readonly Dictionary<ulong, Entity> _toWorld = [];

        public void Add(Entity entity, ulong id)
        {
            _toScene.TryAdd(entity, id);
            _toWorld.TryAdd(id, entity);
        }

        public bool TryToScene(Entity entity, out ulong sceneId) => _toScene.TryGetValue(entity, out sceneId);

        public Entity ToWorld(ulong sceneId) => _toWorld.GetValueOrDefault(sceneId);
    }
}
