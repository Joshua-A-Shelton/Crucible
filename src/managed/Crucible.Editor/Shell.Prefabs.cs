using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Scenes;
using Crucible.Serialization;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// Prefab editing from the scene (ADR 0150): making prefabs of entities,
/// unpacking instances, and applying their overrides to their prefabs.
/// What changes prefab files is undone by writing the files back and
/// loading the scene again from its saved form, so scene IDs, and the
/// references that go by them, hold.
/// </summary>
internal sealed partial class Shell
{
    private void RegisterPrefabCommands()
    {
        Commands.Add(new Command("Hierarchy.CreatePrefab", "Create Prefab…", () => AskWhereToCreatePrefabs(Selection.All),
            () => HasSelection() && Project is not null && Selection.All.Any(CanMakePrefabOf)));
        Commands.Add(new Command("Hierarchy.UnpackPrefab", "Unpack Prefab", () => UnpackPrefabs(Selection.All),
            () => HasSelection() && Selection.All.Any(IsOutermostInstance)));
        Commands.Add(new Command("Hierarchy.RestoreRemoved", "Restore Removed", () => RestoreRemoved(Selection.Selected),
            () => HasSelection() && RemovedCount(Selection.Selected) > 0));
        Commands.Add(new Command("Hierarchy.ApplyOverrides", "Apply All Overrides", () => ApplyOverrides(Selection.Selected),
            () => HasSelection() && IsOutermostInstance(Selection.Selected)));
    }

    // The entities Create Prefab is asking a place for, while its dialog is open.
    private Entity[]? _prefabbing;

    /// <summary>The folder a prefab was last made in this session (a path under Assets); null before the first.</summary>
    internal string? PrefabFolder { get; private set; }

    /// <summary>Whether it's the root of an instance that isn't inside another (the one saved as an instance).</summary>
    // The scene's alone (ADR 0151): in a prefab's tab, a nested instance is
    // changed by opening its own prefab (Open Prefab).
    internal bool IsOutermostInstance(Entity entity) =>
        IsSceneDocument && HasLive(entity) && World.Has(entity, Components.Of<PrefabInstance>()) && World.Read<PrefabInstance>(entity).Outer.IsNull;

    private bool CanMakePrefabOf(Entity entity) =>
        IsSceneDocument && HasLive(entity) && !World.Has(entity, Components.Of<PrefabInstance>()) && !SceneIds.IsInsideInstance(World, entity);

    /// <summary>
    /// Create Prefab from the menu (ADR 0150): asks where with the
    /// platform's save dialog for one entity, its folder dialog for several
    /// (each named after itself), starting where the last was made, else
    /// Assets/Prefabs if there is one, else Assets.
    /// </summary>
    internal void AskWhereToCreatePrefabs(IReadOnlyList<Entity> entities)
    {
        Entity[] roots = [.. TopmostOf(entities).Where(HasLive).Where(root => !RefusePrefabOf(root))];
        if (roots.Length == 0 || Project is not { } project)
        {
            return;
        }
        string folder = PrefabFolder is { } last && Directory.Exists(project.FileOf(last)) ? last
            : Directory.Exists(project.FileOf("Prefabs")) ? "Prefabs"
            : "";
        _prefabbing = roots;
        if (roots.Length == 1)
        {
            string file = project.FileOf(AssetPaths.Join(folder, FileNameOf(LabelOf(roots[0])) + Prefab.Extension));
            Platform.Api.ShowSaveFileDialog(Main.Window, "Crucible prefabs", Prefab.Extension.TrimStart('.'), file);
        }
        else
        {
            Platform.Api.ShowOpenFolderDialog(Main.Window, project.FileOf(folder));
        }
    }

    // The dialog's answer.
    private void PrefabPlaceChosen(string? answer)
    {
        Entity[] roots = _prefabbing ?? [];
        _prefabbing = null;
        CreatePrefabsAt(roots, answer);
    }

    /// <summary>
    /// Create Prefab's dialog answered: <paramref name="answer"/> is the file
    /// for one entity, the folder for several (full paths), or null if
    /// cancelled. Outside the project's Assets, or over a file, it's refused.
    /// </summary>
    internal void CreatePrefabsAt(IReadOnlyList<Entity> entities, string? answer)
    {
        Entity[] roots = [.. entities.Where(HasLive)];
        if (answer is null || roots.Length == 0 || Project is not { } project)
        {
            return;
        }
        if (roots.Length == 1)
        {
            if (!answer.EndsWith(Prefab.Extension, StringComparison.OrdinalIgnoreCase))
            {
                answer += Prefab.Extension;
            }
            if (project.AssetPathOf(answer) is not { } path)
            {
                Status("Prefabs go in the project's Assets");
                return;
            }
            if (File.Exists(answer))
            {
                Status($"{path} exists already: pick another name");
                return;
            }
            CreatePrefabs(roots, AssetPaths.FolderOf(path), [path]);
            return;
        }
        if (project.AssetPathOf(answer) is not { } folder)
        {
            Status("Prefabs go in the project's Assets");
            return;
        }
        CreatePrefabs(roots, folder);
    }

    /// <summary>
    /// Makes each entity (the topmost of them) a prefab in <paramref name="folder"/>,
    /// named after it unless <paramref name="paths"/> names each, and then an
    /// instance of it, as one step.
    /// </summary>
    internal void CreatePrefabs(IReadOnlyList<Entity> entities, string folder, IReadOnlyList<string>? paths = null)
    {
        Entity[] roots = [.. (paths is null ? TopmostOf(entities) : entities).Where(HasLive)];
        if (roots.Length == 0 || Project is not { } project || !CanChange(AssetPaths.Join(folder, "_")))
        {
            return;
        }
        History.BeginGroup(roots.Length > 1 ? $"Create {roots.Length} Prefabs" : "Create Prefab");
        for (int i = 0; i < roots.Length; ++i)
        {
            if (!RefusePrefabOf(roots[i]))
            {
                CreatePrefab(roots[i], paths?[i] ?? FreePath(project, folder, FileNameOf(LabelOf(roots[i])) + Prefab.Extension));
            }
        }
        History.EndGroup();
        PrefabFolder = folder;
    }

    // An instance, or part of one, isn't made a prefab: said in the status bar.
    private bool RefusePrefabOf(Entity root)
    {
        if (RefuseInsideInstance(root, "make a prefab of"))
        {
            return true;
        }
        if (World.Has(root, Components.Of<PrefabInstance>()))
        {
            Status($"{LabelOf(root)} is a prefab instance already: unpack it first");
            return true;
        }
        return false;
    }

    private void CreatePrefab(Entity root, string path)
    {
        byte[] before = Scene.Save(World, SceneId, Prefabs);
        AssetId id = AssetId.New();
        byte[] prefab = Prefab.Save(World, root, id, Prefabs);
        if (!AssetFileEdit.Write(this, path, prefab))
        {
            return;
        }
        // The entity becomes the instance: what's under it takes the IDs an
        // instance gives its prefab's entities, and instances in it are inside it.
        ulong instance = SceneIds.IdOf(World, root);
        ComponentId mark = Components.Of<PrefabInstance>();
        foreach (Entity entity in SubtreeOf(root).Skip(1))
        {
            World.Set(entity, new SceneEntityId { Value = PrefabIds.Derive(instance, SceneIds.IdOf(World, entity)) });
            if (World.Has(entity, mark) && World.Read<PrefabInstance>(entity).Outer.IsNull)
            {
                World.Get<PrefabInstance>(entity).Outer = root;
            }
        }
        World.Set(root, new PrefabInstance { Prefab = id });
        History.Push(new PrefabEdit(this, "Create Prefab", [(path, null, prefab)], before, Scene.Save(World, SceneId, Prefabs)));
        Log($"Created {path}");
    }

    // A name for a file: the label without what file names can't hold.
    private static string FileNameOf(string label)
    {
        char[] invalid = [.. Path.GetInvalidFileNameChars(), '/', '\\', ':', '*', '?', '"', '<', '>', '|'];
        string name = string.Concat(label.Select(c => invalid.Contains(c) ? '_' : c)).Trim();
        return name.Length > 0 ? name : "Prefab";
    }

    // A path in the folder not taken: "House.crprefab", "House 2.crprefab".
    private static string FreePath(Project project, string folder, string name)
    {
        string stem = Path.GetFileNameWithoutExtension(name), extension = Path.GetExtension(name);
        string path = AssetPaths.Join(folder, name);
        for (int n = 2; File.Exists(project.FileOf(path)) || Directory.Exists(project.FileOf(path)); ++n)
        {
            path = AssetPaths.Join(folder, $"{stem} {n}{extension}");
        }
        return path;
    }

    /// <summary>Unpacks each outermost instance one level, as one step: instances inside it become outermost.</summary>
    internal void UnpackPrefabs(IReadOnlyList<Entity> entities)
    {
        Entity[] roots = [.. entities.Where(IsOutermostInstance)];
        if (roots.Length == 0)
        {
            return;
        }
        byte[] before = Scene.Save(World, SceneId, Prefabs);
        foreach (Entity root in roots)
        {
            Unpack(root);
        }
        History.Push(new PrefabEdit(this, roots.Length > 1 ? $"Unpack {roots.Length} Prefabs" : "Unpack Prefab", [], before,
            Scene.Save(World, SceneId, Prefabs)));
    }

    private void Unpack(Entity root)
    {
        ComponentId mark = Components.Of<PrefabInstance>();
        Entity[] nested = [.. SubtreeOf(root).Skip(1)
            .Where(entity => World.Has(entity, mark) && World.Read<PrefabInstance>(entity).Outer.Equals(root))];
        if (nested.Length > 0 && Prefabs is { } library)
        {
            // Each instance it holds takes the IDs it has as an outermost one:
            // its prefab's entities' derived from its own ID, not the holder's.
            ulong instance = SceneIds.IdOf(World, root);
            SceneFile file = library.Get(World.Read<PrefabInstance>(root).Prefab);
            ulong innerRoot = file.Roots[0].Id;
            ulong ToScene(ulong id) => id == innerRoot ? instance : PrefabIds.Derive(instance, id);
            using World scratch = new();
            Frame frame = new SceneLoader(scratch, library).Load(file, Entity.Null);
            SceneIds ids = SceneIds.Of(World);
            foreach (Frame.Entry entry in frame.Entries)
            {
                if (entry.Instance == 0 || entry.Inner == 0 || entry.Instance == innerRoot)
                {
                    continue;
                }
                ulong holder = ToScene(entry.Instance);
                Entity live = ids.ToWorld(ToScene(entry.Id));
                if (!live.IsNull && nested.Contains(ids.ToWorld(holder)))
                {
                    World.Set(live, new SceneEntityId { Value = PrefabIds.Derive(holder, entry.Inner) });
                }
            }
            foreach (Entity inner in nested)
            {
                World.Get<PrefabInstance>(inner).Outer = Entity.Null;
            }
        }
        World.Remove(root, mark);
    }

    /// <summary>
    /// The prefab file of a level that can take what's applied to it, by
    /// its path under Assets; null for a model (its prefab is its import),
    /// or a plugin's that can't change.
    /// </summary>
    internal string? WritablePrefab(AssetId prefab) =>
        Database?.Find(prefab) is { } asset && asset.Path.EndsWith(Prefab.Extension, StringComparison.OrdinalIgnoreCase) &&
        Project is { } project && !project.IsReadOnly(asset.Path)
            ? asset.Path
            : null;

    /// <summary>The name a level shows: "House" for House.crprefab.</summary>
    internal string PrefabName(AssetId prefab) =>
        Database?.Find(prefab) is { } asset ? Path.GetFileNameWithoutExtension(asset.Path) : "Prefab";

    /// <summary>
    /// Applies a component of an instance's entity, or one field of it, to
    /// the prefab at <paramref name="level"/> (0 the outermost instance's),
    /// and the same to the prefabs holding that one, so none overrides it
    /// (ADR 0150): one step. A component the entity hasn't is removed.
    /// </summary>
    internal void ApplyToPrefab(Entity entity, string component, string? field, int level)
    {
        if (!HasLive(entity) || SavedComponents.Find(component) is not { } saved || Project is not { } project ||
            PrefabValues.Of(World, entity, Prefabs) is not { } values || level >= values.Levels.Count)
        {
            return;
        }
        PrefabLevel[] levels = [.. values.Levels.Take(level + 1).Reverse()]; // the innermost first
        string?[] paths = [.. levels.Select(at => WritablePrefab(at.Prefab))];
        if (Array.IndexOf(paths, null) is var locked and >= 0)
        {
            Status($"Can't apply to {PrefabName(levels[locked].Prefab)}: it can't be changed here");
            return;
        }
        JsonNode? live = SceneIds.Read(World, entity, component);
        byte[] before = Scene.Save(World, SceneId, Prefabs);
        List<(string Path, byte[]? Before, byte[]? After)> files = [];
        for (int i = 0; i < levels.Length; ++i)
        {
            byte[] old = File.ReadAllBytes(project.FileOf(paths[i]!));
            byte[] now = WriteLevel(levels[i], (scratch, target) =>
            {
                JsonNode? value = live?.DeepClone();
                if (field is not null && scratch.Has(target, saved.Id) && ComponentDiff.ToNode(saved, scratch, target) is JsonObject current)
                {
                    current[field] = (live as JsonObject)?[field]?.DeepClone();
                    value = current;
                }
                if (value is null)
                {
                    scratch.Remove(target, saved.Id);
                    return;
                }
                Utf8JsonReader reader = new(ComponentDiff.ToBytes(value));
                reader.Read();
                saved.Read(ref reader, scratch, target);
            });
            AssetFileEdit.Write(this, paths[i]!, now);
            files.Add((paths[i]!, old, now));
        }
        ReplaceScene(World, before); // instances take what their prefabs have now
        History.Push(new PrefabEdit(this, field is null ? "Apply All" : "Apply to Prefab", [.. files], before,
            Scene.Save(World, SceneId, Prefabs)));
        Log($"Applied {(field ?? InspectorPanel.Pretty(component.Split('.')[^1]))} to {PrefabName(levels[^1].Prefab)}");
    }

    // A level's prefab file, its entity changed: loaded with its own IDs,
    // changed with references in scene IDs, and written as it was saved.
    private byte[] WriteLevel(PrefabLevel at, Action<World, Entity> change)
    {
        PrefabLibrary library = Prefabs!;
        SceneFile file = library.Get(at.Prefab);
        using World scratch = new();
        Frame frame = new SceneLoader(scratch, library).Load(file, Entity.Null);
        foreach (Frame.Entry entry in frame.Entries)
        {
            scratch.Set(entry.Entity, new SceneEntityId { Value = entry.Id });
        }
        using (EntityReferences.Use(at.Chain.Map(frame)))
        {
            change(scratch, frame.ToWorld(at.FileId));
        }
        return Prefab.Save(scratch, frame.ToWorld(file.Roots[0].Id), at.Prefab, library);
    }

    /// <summary>
    /// Makes an outermost instance's prefab what the instance is, its
    /// overrides, removals, and added entities all (ADR 0150): one step.
    /// Its added entities become the prefab's, with the IDs that gives them.
    /// </summary>
    internal void ApplyOverrides(Entity root)
    {
        if (!IsOutermostInstance(root) || Prefabs is not { } library || Project is not { } project)
        {
            return;
        }
        AssetId prefab = World.Read<PrefabInstance>(root).Prefab;
        if (WritablePrefab(prefab) is not { } path)
        {
            Status($"Can't apply to {PrefabName(prefab)}: it can't be changed here");
            return;
        }
        byte[] before = Scene.Save(World, SceneId, library);
        ulong instance = SceneIds.IdOf(World, root);
        SceneFile file = library.Get(prefab);
        PrefabChain chain = new(instance);
        chain.Enter(file.Roots[0].Id);
        Dictionary<ulong, ulong> fileIds = []; // the prefab's entities' IDs in its file, by scene ID
        using (World scratch = new())
        {
            foreach (Frame.Entry entry in new SceneLoader(scratch, library).Load(file, Entity.Null).Entries)
            {
                fileIds[chain.ToScene(entry.Id)] = entry.Id;
            }
        }

        // Written from the world as the prefab, with its file's IDs: the
        // instance and those it holds outermost for the while.
        List<Entity> subtree = SubtreeOf(root);
        ulong[] sceneIds = [.. subtree.Select(entity => SceneIds.IdOf(World, entity))];
        ComponentId mark = Components.Of<PrefabInstance>();
        Entity[] held = [.. subtree.Skip(1).Where(entity => World.Has(entity, mark) && World.Read<PrefabInstance>(entity).Outer.Equals(root))];
        byte[] bytes;
        try
        {
            for (int i = 0; i < subtree.Count; ++i)
            {
                if (fileIds.TryGetValue(sceneIds[i], out ulong id))
                {
                    World.Set(subtree[i], new SceneEntityId { Value = id });
                }
            }
            foreach (Entity entity in held)
            {
                World.Get<PrefabInstance>(entity).Outer = Entity.Null;
            }
            World.Remove(root, mark);
            bytes = Prefab.Save(World, root, prefab, library);
        }
        finally
        {
            for (int i = 0; i < subtree.Count; ++i)
            {
                World.Set(subtree[i], new SceneEntityId { Value = sceneIds[i] });
            }
            foreach (Entity entity in held)
            {
                World.Get<PrefabInstance>(entity).Outer = root;
            }
            World.Set(root, new PrefabInstance { Prefab = prefab });
        }

        // The scene as it was, the instance now plain the prefab, and what
        // pointed at its added entities pointing at the IDs they take in it.
        JsonNode scene = JsonNode.Parse(before)!;
        if (FindNode(scene["Entities"], instance) is { } node)
        {
            node.Remove("Overrides");
            node.Remove("Removed");
            node.Remove("AddedChildren");
        }
        StringBuilder text = new(scene.ToJsonString());
        foreach (ulong id in sceneIds.Where(id => !fileIds.ContainsKey(id)))
        {
            text.Replace($"\"{Hex(id)}\"", $"\"{Hex(PrefabIds.Derive(instance, id))}\"");
        }
        byte[] old = File.ReadAllBytes(project.FileOf(path));
        if (!AssetFileEdit.Write(this, path, bytes))
        {
            return;
        }
        ReplaceScene(World, Encoding.UTF8.GetBytes(text.ToString()));
        History.Push(new PrefabEdit(this, "Apply All Overrides", [(path, old, bytes)], before, Scene.Save(World, SceneId, Prefabs)));
        Log($"Applied {LabelOf(root)}'s overrides to {path}");
    }

    /// <summary>How many of its prefab's entities an outermost instance has removed (the topmost of them); 0 for anything else.</summary>
    internal int RemovedCount(Entity root)
    {
        if (!IsOutermostInstance(root))
        {
            return 0;
        }
        try
        {
            return JsonNode.Parse(Prefab.Save(World, root, AssetId.None, Prefabs))?["Entities"]?[0]?["Removed"] is JsonArray removed
                ? removed.Count
                : 0;
        }
        catch (Exception exception) when (exception is InvalidOperationException or JsonException)
        {
            return 0;
        }
    }

    /// <summary>Brings back the prefab's entities an outermost instance removed (ADR 0150): one step.</summary>
    internal void RestoreRemoved(Entity root)
    {
        if (RemovedCount(root) == 0)
        {
            return;
        }
        byte[] before = Scene.Save(World, SceneId, Prefabs);
        JsonNode scene = JsonNode.Parse(before)!;
        FindNode(scene["Entities"], SceneIds.IdOf(World, root))?.Remove("Removed");
        ReplaceScene(World, Encoding.UTF8.GetBytes(scene.ToJsonString()));
        History.Push(new PrefabEdit(this, "Restore Removed", [], before, Scene.Save(World, SceneId, Prefabs)));
    }

    private static string Hex(ulong id) => id.ToString("x16", CultureInfo.InvariantCulture);

    // An entity's object in a scene file's entity lists, by its ID.
    private static JsonObject? FindNode(JsonNode? list, ulong id)
    {
        foreach (JsonObject node in (list as JsonArray ?? []).OfType<JsonObject>())
        {
            if (node["Id"]?.GetValue<string>() == Hex(id))
            {
                return node;
            }
            if (FindNode(node["Children"], id) is { } child)
            {
                return child;
            }
            foreach ((string _, JsonNode? children) in node["AddedChildren"] as JsonObject ?? [])
            {
                if (FindNode(children, id) is { } added)
                {
                    return added;
                }
            }
        }
        return null;
    }

    /// <summary>
    /// Puts the scene in <paramref name="world"/> back as <paramref name="scene"/>
    /// has it, keeping what's selected (by scene ID).
    /// </summary>
    private void ReplaceScene(World world, byte[] scene)
    {
        // The scene's selection, whichever document is in front (ADR 0151).
        Selection selection = SceneDocument.Selection;
        ulong[] selected = [.. selection.All.Select(entity => SceneIds.IdOf(world, entity))];
        ClearScene(world);
        Scene.Load(world, scene, prefabs: Prefabs);
        selection.Set(selected.Select(id => SceneIds.Find(world, id)).Where(entity => !entity.IsNull));
    }

    // Prefab files and the scene changed together: the files are written,
    // then the scene loaded as it was saved, before or after.
    private sealed class PrefabEdit(Shell shell, string title, (string Path, byte[]? Before, byte[]? After)[] files,
        byte[] before, byte[] after) : UndoStep(title)
    {
        private byte[] _before = before;
        private byte[] _after = after;

        internal override void ChangeSortingLayers(SortingLayerRewrite rewrite)
        {
            _before = rewrite.InKept((this, "before"), _before)!;
            _after = rewrite.InKept((this, "after"), _after)!;
            for (int i = 0; i < files.Length; ++i)
            {
                files[i].Before = rewrite.InKept((this, i, "before"), files[i].Before);
                files[i].After = rewrite.InKept((this, i, "after"), files[i].After);
            }
        }

        public override void Undo(World world) => Apply(world, redo: false);

        public override void Redo(World world) => Apply(world, redo: true);

        private void Apply(World world, bool redo)
        {
            foreach ((string path, byte[]? old, byte[]? now) in files)
            {
                AssetFileEdit.Write(shell, path, redo ? now : old);
            }
            shell.ReplaceScene(world, redo ? _after : _before);
        }
    }
}
