using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Scenes;
using Crucible.Serialization;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// Project Settings' changes (ADR 0186): each saved into the project file at
/// once, in force at once, and a step of the history in front that saves the
/// file again. Moving and deleting sorting layers changes every scene and
/// prefab with it, or nothing.
/// </summary>
internal sealed partial class Shell
{
    // One change, by what does it and what takes it back; each false if it
    // couldn't be done, having said why.
    private sealed class ProjectSettingsStep(string title, string? key, Func<bool> undo, Func<bool> redo) : UndoStep(title)
    {
        private Func<bool> _redo = redo;

        public override bool ChangesScene => false;

        public override void Undo(World world) => undo();

        public override void Redo(World world) => _redo();

        internal override bool TryUndo(World world) => undo();

        internal override bool TryRedo(World world) => _redo();

        // A slider's drag.
        internal override bool TryMerge(UndoStep later)
        {
            if (key is null || later is not ProjectSettingsStep step || step.Key != key)
            {
                return false;
            }
            _redo = step._redo;
            return true;
        }

        private string? Key => key;
    }

    /// <summary>Something in Project Settings changed, by hand, undo, or redo.</summary>
    internal event Action? SettingsChanged;

    internal ProjectSettingsPanel? ShowProjectSettingsPanel()
    {
        ShowProjectSettings();
        return _open.GetValueOrDefault("ProjectSettings") as ProjectSettingsPanel;
    }

    private void ShowProjectSettings() => ShowTab("ProjectSettings");

    private void ShowEditorSettings() => ShowTab("EditorSettings");

    private void ShowTab(string id)
    {
        if (!_open.TryGetValue(id, out EditorPanel? panel))
        {
            TogglePanel(id);
        }
        else
        {
            panel.Group?.Activate(panel); // open already, perhaps behind another tab
        }
    }

    // Saves a change into the project file and puts it in force.
    private bool ChangeProject(Action<ProjectFile> change)
    {
        if (Project is not { } project)
        {
            return false;
        }
        try
        {
            project.Change(change);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            LogError($"Can't save {project.ProjectFilePath}: {exception.Message}");
            return false;
        }
        RuntimeSettings.Install(project.RuntimeSettings);
        SettingsChanged?.Invoke();
        InspectSelection(); // layers' names in it
        return true;
    }

    // Makes a change and records it. A step belongs to the project it was made in.
    private bool DoProjectChange(string title, Func<bool> undo, Func<bool> redo, string? key = null)
    {
        if (IsPlaying || Project is not { IsMod: false } project)
        {
            return false;
        }
        bool Mine(Func<bool> change)
        {
            if (IsPlaying)
            {
                // Stopping puts the scene and the history back as they were at Play.
                Status("Stop playing to change the project's settings");
                return false;
            }
            return ReferenceEquals(Project, project) && change();
        }
        if (!redo())
        {
            return false;
        }
        History.Push(new ProjectSettingsStep(title, key, () => Mine(undo), () => Mine(redo)));
        return true;
    }

    internal void SetInputActions(AssetId input)
    {
        if (Project is { } project && project.Input != input)
        {
            AssetId was = project.Input;
            DoProjectChange("Change Input Actions", () => ChangeProject(file => file.Input = was), () => ChangeProject(file => file.Input = input));
        }
    }

    internal void SetUITheme(AssetId theme)
    {
        if (Project is { } project && project.UITheme != theme)
        {
            AssetId was = project.UITheme;
            DoProjectChange("Change UI Theme", () => ChangeProject(file => file.UITheme = was), () => ChangeProject(file => file.UITheme = theme));
        }
    }

    internal void RenamePhysicsLayer(int layer, string name)
    {
        if (Project is not { } project)
        {
            return;
        }
        string was = layer < project.PhysicsLayers.Count ? project.PhysicsLayers[layer] : "";
        if (was != name)
        {
            DoProjectChange("Rename Physics Layer", () => Name(was), () => Name(name));
        }

        bool Name(string to) => ChangeProject(file =>
        {
            while (file.PhysicsLayers.Count <= layer)
            {
                file.PhysicsLayers.Add("");
            }
            file.PhysicsLayers[layer] = to;
            while (file.PhysicsLayers.Count > 0 && file.PhysicsLayers[^1].Length == 0)
            {
                file.PhysicsLayers.RemoveAt(file.PhysicsLayers.Count - 1);
            }
        });
    }

    /// <summary>A plugin's or the game's value set (null: its starting one), as the project file keeps it.</summary>
    internal bool SetSetting(string section, string field, string label, JsonNode? value, JsonNode? version)
    {
        JsonNode? was = Project?.Settings.Of(section)?[field]?.DeepClone();
        return !JsonNode.DeepEquals(was, value) &&
               DoProjectChange($"Change {label}", () => Set(was), () => Set(value), $"{section}/{field}");

        bool Set(JsonNode? to) => ChangeProject(file =>
        {
            JsonObject values = (JsonObject?)file.Settings.Of(section)?.DeepClone() ?? [];
            values.Remove(field);
            values.Remove(JsonValues.VersionProperty);
            if (to is not null)
            {
                values[field] = to.DeepClone();
            }
            if (values.Count > 0 && version is not null)
            {
                values.Insert(0, JsonValues.VersionProperty, version.DeepClone());
            }
            file.Settings = file.Settings.With(section, values);
        });
    }

    /// <summary>
    /// What the plugins the project uses declare, then the game: of two with
    /// one name, the first (<paramref name="sayTwins"/>: saying so).
    /// </summary>
    [UnconditionalSuppressMessage("Trimming", "IL2060", Justification = JitOnly)]
    [UnconditionalSuppressMessage("Trimming", "IL2076", Justification = JitOnly)]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = JitOnly)]
    internal List<DeclaredSettings> DeclaredSettings(bool sayTwins = false)
    {
        HashSet<string> used = [.. Project?.OfficialPlugins.Select(plugin => plugin.Name) ?? []];
        // The game's own list has the official ones it uses too.
        Assembly[] plugins = [.. ((Assembly[])[.. (_officialPlugins?.Assemblies ?? []).Where(assembly => used.Contains(assembly.GetName().Name ?? "")),
            .. _compiledPlugins?.Assemblies ?? [], .. _game?.Plugins ?? []]).Distinct()];
        Dictionary<string, Type> taken = new(StringComparer.Ordinal);
        List<DeclaredSettings> found = [];
        foreach (Assembly assembly in (Assembly[])[.. plugins, .. _game?.Assembly is { } game ? [game] : Array.Empty<Assembly>()])
        {
            foreach (Type type in TypesOf(assembly).Where(type => type.IsValueType && type.IsDefined(typeof(ProjectSettingsAttribute), false)))
            {
                string name = ProjectSettings.SectionOf(type);
                if (taken.TryAdd(name, type))
                {
                    found.Add((DeclaredSettings)typeof(Shell).GetMethod(nameof(Declared), BindingFlags.NonPublic | BindingFlags.Static)!
                        .MakeGenericMethod(type).Invoke(null, [name, !plugins.Contains(assembly)])!);
                }
                else if (sayTwins)
                {
                    LogError($"Two settings are named {name}: {taken[name].FullName} and {type.FullName}. Only the first is shown.");
                }
            }
        }
        return found;
    }

    private static DeclaredSettings Declared<T>(string name, bool isGames) where T : struct, IJsonSerialized<T> =>
        new(name, isGames, T.SerializedFields, SettingsValues.Full<T>);

    // -----------------------------------------------------------------------
    // Sorting layers
    // -----------------------------------------------------------------------

    /// <summary>The most a project has.</summary>
    internal const int MostSortingLayers = 32;

    // The file's list, "Default" alone where it has none, as the project shows it.
    private static List<SortingLayer> LayersIn(ProjectFile file)
    {
        if (file.SortingLayers.Count == 0)
        {
            file.SortingLayers.Add(new SortingLayer { Name = "Default" });
        }
        return file.SortingLayers;
    }

    // Where a layer is: where it was, unless another document's step moved it.
    private int LayerAt(int at, string name)
    {
        IReadOnlyList<SortingLayer> layers = Project?.SortingLayers ?? [];
        return at < layers.Count && layers[at].Name == name ? at : layers.ToList().FindIndex(layer => layer.Name == name);
    }

    private bool ChangeLayer(int at, string name, Action<SortingLayer> change)
    {
        int now = LayerAt(at, name);
        return now >= 0 && ChangeProject(file => change(LayersIn(file)[now]));
    }

    internal void SetSortingLayerFlag(int at, string label, Action<SortingLayer, bool> set, bool to)
    {
        string name = Project!.SortingLayers[at].Name;
        DoProjectChange($"Change {label}", () => ChangeLayer(at, name, layer => set(layer, !to)), () => ChangeLayer(at, name, layer => set(layer, to)));
    }

    /// <summary>Renames a sorting layer; false for a name another has (saying so) or none, which leave it as it is.</summary>
    internal bool RenameSortingLayer(int at, string name)
    {
        IReadOnlyList<SortingLayer> layers = Project!.SortingLayers;
        string was = layers[at].Name;
        name = name.Trim();
        if (name.Length == 0 || name == was)
        {
            return false;
        }
        if (layers.Any(layer => layer.Name == name))
        {
            Status($"There's a layer named {name} already");
            return false;
        }
        return DoProjectChange("Rename Sorting Layer", () => ChangeLayer(at, name, layer => layer.Name = was),
            () => ChangeLayer(at, was, layer => layer.Name = name));
    }

    internal bool AddSortingLayer()
    {
        IReadOnlyList<SortingLayer> layers = Project!.SortingLayers;
        if (layers.Count >= MostSortingLayers)
        {
            return false;
        }
        int n = 2;
        while (layers.Any(layer => layer.Name == $"Layer {n}"))
        {
            ++n;
        }
        string name = $"Layer {n}";
        SortingLayerRewrite? gone = null;
        return DoProjectChange("Add Sorting Layer", () => DropLayer(layers.Count, name, ref gone, out _),
            () => gone is null
                ? ChangeProject(file => LayersIn(file).Add(new SortingLayer { Name = name }))
                : PutLayer(new SortingLayer { Name = name }, layers.Count, gone));
    }

    /// <summary>Moves a sorting layer to a place in the list, and everything on every layer with it.</summary>
    internal bool MoveSortingLayer(int from, int to)
    {
        IReadOnlyList<SortingLayer> layers = Project!.SortingLayers;
        if (from == to || to < 0 || to >= layers.Count)
        {
            return false;
        }
        string name = layers[from].Name;
        return DoProjectChange("Move Sorting Layer", () => Move(to, from), () => Move(from, to));

        bool Move(int at, int place)
        {
            int now = LayerAt(at, name), count = Project!.SortingLayers.Count;
            place = Math.Min(place, count - 1);
            return now >= 0 && ChangeLayers(SortingLayerRewrite.Move(count, now, place), file =>
            {
                List<SortingLayer> list = LayersIn(file);
                SortingLayer moved = list[now];
                list.RemoveAt(now);
                list.Insert(place, moved);
            });
        }
    }

    /// <summary>
    /// Deletes a sorting layer: what's on it goes to Default, or the first
    /// without one. Asks first if anything is. The last can't be.
    /// </summary>
    internal Dialog? DeleteSortingLayer(int at)
    {
        IReadOnlyList<SortingLayer> layers = Project!.SortingLayers;
        if (layers.Count < 2 || IsPlaying)
        {
            return null;
        }
        SortingLayer layer = layers[at];
        int count = layers.Count, heir = HeirOf(layers, at);
        SortingLayerRewrite asked = SortingLayerRewrite.Delete(count, at, heir);
        if (PlanLayers(asked) is not { } plan)
        {
            return null; // said why
        }
        if (plan.Entities == 0)
        {
            Delete();
            return null;
        }
        string files = plan.Scenes + plan.Prefabs == 1 ? plan.Scenes == 1 ? "1 scene" : "1 prefab"
            : plan.Prefabs == 0 ? $"{plan.Scenes} scenes"
            : plan.Scenes == 0 ? $"{plan.Prefabs} prefabs"
            : $"{plan.Scenes + plan.Prefabs} scenes and prefabs";
        string on = plan.Entities == 1 ? $"1 entity in {files} is on it. It moves" : $"{plan.Entities} entities in {files} are on it. They move";
        string into = layers.Where(other => other != layer).ElementAt(heir).Name;
        Dialog dialog = new($"Delete the sorting layer \"{layer.Name}\"? {on} to \"{into}\".", "Cancel", "Delete");
        dialog.Chosen += (_, choice) =>
        {
            if (choice == 1)
            {
                Delete();
            }
        };
        dialog.Open(Main.Root);
        return dialog;

        void Delete()
        {
            SortingLayerRewrite? gone = null;
            SortingLayer kept = layer;
            DoProjectChange("Delete Sorting Layer", () => PutLayer(kept, at, gone!), () => DropLayer(at, layer.Name, ref gone, out kept));
        }
    }

    private static int HeirOf(IReadOnlyList<SortingLayer> layers, int without) =>
        Math.Max(layers.Where((_, at) => at != without).ToList().FindIndex(layer => layer.Name == "Default"), 0);

    private bool DropLayer(int at, string name, ref SortingLayerRewrite? gone, out SortingLayer dropped)
    {
        IReadOnlyList<SortingLayer> layers = Project!.SortingLayers;
        int now = LayerAt(at, name);
        dropped = now >= 0 ? layers[now] : new SortingLayer { Name = name };
        if (now < 0 || layers.Count < 2)
        {
            return false;
        }
        SortingLayerRewrite rewrite = SortingLayerRewrite.Delete(layers.Count, now, HeirOf(layers, now));
        rewrite.HeirName = layers.Where((_, each) => each != now).ElementAt(HeirOf(layers, now)).Name;
        if (!ChangeLayers(rewrite, file => LayersIn(file).RemoveAt(now)))
        {
            return false;
        }
        gone = rewrite;
        return true;
    }

    private bool PutLayer(SortingLayer layer, int at, SortingLayerRewrite gone)
    {
        int count = Project!.SortingLayers.Count, place = Math.Min(at, count);
        // Where what was on it went; another document's step may have moved it since.
        int heir = Project.SortingLayers.ToList().FindIndex(each => each.Name == gone.HeirName);
        return count < MostSortingLayers && ChangeLayers(gone.Back(count, place, heir), file => LayersIn(file).Insert(place, layer));
    }

    // -----------------------------------------------------------------------
    // Everything on a sorting layer
    // -----------------------------------------------------------------------

    // What a change to the layers' places writes, and how much is on the one deleted.
    private sealed record LayerPlan(List<(string Path, string File, byte[] Before, byte[] After)> Files, int Entities, int Scenes, int Prefabs);

    // Null, saying why, if a scene or prefab is in the way: then nothing changes.
    private LayerPlan? PlanLayers(SortingLayerRewrite rewrite)
    {
        Project project = Project!;
        List<(string, string, byte[], byte[])> files = [];
        int entities = 0, scenes = 0, prefabs = 0;
        void Count(HashSet<string> on, bool isScene)
        {
            entities += on.Count;
            scenes += on.Count > 0 && isScene ? 1 : 0;
            prefabs += on.Count > 0 && !isScene ? 1 : 0;
        }
        LayerPlan? Stuck(string why)
        {
            LogError($"The sorting layers weren't changed: {why}");
            return null;
        }

        try
        {
            // What's open counts as it is now, saved or not.
            HashSet<string> open = [];
            foreach (EditorDocument document in LayeredDocuments())
            {
                bool isScene = document.IsScene;
                if ((isScene ? ScenePath : project.FileOf(((PrefabDocument)document).Path)) is { } path)
                {
                    open.Add(Path.GetFullPath(path));
                }
                HashSet<string> on = [];
                rewrite.InFile("counting", Scene.Save(document.World, AssetId.None, Prefabs), on);
                Count(on, isScene);
            }
            foreach (string path in (Database?.Assets ?? []).Where(asset => asset.SubAssetName.Length == 0 && HoldsSortingLayers(asset.Path))
                         .Select(asset => asset.Path).Distinct().Order(StringComparer.Ordinal))
            {
                string file = Path.GetFullPath(project.FileOf(path));
                byte[] before, after;
                HashSet<string> on = [];
                try
                {
                    before = File.ReadAllBytes(file);
                    after = rewrite.InFile(path, before, on);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException
                                                      or InvalidOperationException or FormatException)
                {
                    return Stuck($"{path} can't be read: {exception.Message}");
                }
                if (!open.Contains(file))
                {
                    Count(on, path.EndsWith(Scene.Extension, StringComparison.OrdinalIgnoreCase));
                }
                if (after == before)
                {
                    continue;
                }
                if (project.IsReadOnly(path))
                {
                    return Stuck($"{path} is in a compiled plugin");
                }
                try
                {
                    // Written by a move over it, which a read-only file wouldn't stop.
                    File.Open(file, FileMode.Open, FileAccess.ReadWrite).Dispose();
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    return Stuck($"{path} can't be written: {exception.Message}");
                }
                files.Add((path, file, before, after));
            }
        }
        finally
        {
            rewrite.Done();
        }
        return new LayerPlan(files, entities, scenes, prefabs);
    }

    // The open scene, and prefabs in their tabs.
    private IEnumerable<EditorDocument> LayeredDocuments() =>
        (EditorDocument[])[SceneDocument, .. Workspaces.Select(workspace => workspace.Document).OfType<PrefabDocument>()];

    // Changes the layers' places in the project and in everything on them, or nothing at all.
    private bool ChangeLayers(SortingLayerRewrite rewrite, Action<ProjectFile> change)
    {
        if (PlanLayers(rewrite) is not { } plan)
        {
            return false;
        }
        List<(string File, byte[] Before)> written = [];
        void PutBack()
        {
            foreach ((string file, byte[] before) in written)
            {
                Files.WriteAtomically(file, before);
            }
        }
        foreach ((string path, string file, byte[] before, byte[] after) in plan.Files)
        {
            try
            {
                Files.WriteAtomically(file, after);
                written.Add((file, before));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                LogError($"The sorting layers weren't changed: {path} can't be written: {exception.Message}");
                PutBack();
                return false;
            }
        }
        // What's unsaved, other tabs' undo steps, and what's copied keep their layers too.
        List<DeclaredSettings> declared = DeclaredSettings();
        if (!ChangeProject(file =>
            {
                change(file);
                ChangeSettingsLayers(file, rewrite, declared);
            }))
        {
            PutBack();
            return false;
        }
        foreach (EditorDocument document in LayeredDocuments())
        {
            rewrite.InWorld(document, document.World);
        }
        foreach (EditorDocument document in _attached.Where(document => document.History != History))
        {
            document.History.ChangeSortingLayers(rewrite);
        }
        if (_copied is { } copied && Clipboard.Text == copied)
        {
            CopySubtrees(SubtreesIn(copied).Select((subtree, at) => rewrite.InKept(("copied", at), subtree)!));
        }
        rewrite.Done();
        RefreshAssets();
        if (SceneDocument.IsDirty)
        {
            WriteRecovery(Scene.Save(SceneWorld, SceneId, Prefabs));
        }
        SceneChanged?.Invoke();
        return true;
    }

    // Plugins' and the game's settings may hold a sorting layer too, a
    // starting one included, which the file leaves out.
    private static void ChangeSettingsLayers(ProjectFile file, SortingLayerRewrite rewrite, List<DeclaredSettings> declared)
    {
        foreach (string name in file.Settings.Sections.Union(declared.Select(section => section.Name)).ToArray())
        {
            JsonObject? set = file.Settings.Of(name);
            DeclaredSettings? section = declared.Find(each => each.Name == name);
            JsonObject values;
            try
            {
                values = section?.Full(set) ?? set!;
            }
            catch (JsonException)
            {
                continue; // it runs on its starting values, and says so
            }
            JsonObject changed = (JsonObject)rewrite.InSettings(name, values, section?.Fields)!;
            if (changed != values)
            {
                file.Settings = file.Settings.With(name, section is null ? changed : SettingsValues.Differing(section.Full(null), changed));
            }
        }
    }
}

/// <summary>A section some code declares with <see cref="ProjectSettingsAttribute"/>: its fields, and its every value given those set.</summary>
internal sealed record DeclaredSettings(string Name, bool IsGames, IReadOnlyList<SerializedField> Fields, Func<JsonObject?, JsonObject> Full);
