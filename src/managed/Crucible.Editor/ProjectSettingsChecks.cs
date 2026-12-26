using System.Numerics;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Scenes;
using Crucible.UI;
using H = Crucible.Editor.HierarchyChecks;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Editor;

/// <summary>
/// Project Settings checking itself (ADR 0186), for CTest's
/// launcher.jit.project-settings: run with
/// <c>--game-arg check-project-settings=&lt;folder&gt;</c>. On a new project in
/// the folder, using Foliage, with two scenes and a prefab on sorting
/// layers: the sections listed; Foliage's values changed, undone, and
/// reverted; layers added, renamed, ticked, dragged, and deleted, with every
/// file, the open scene, an open prefab, and both histories following; a
/// file that can't be written stopping it all. The window is saved as
/// project-settings-*.png.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class ProjectSettingsChecks : GameSystem
{
    private const int ScancodeReturn = 40;
    private const string SpriteName = "Crucible.Render2D.Sprite";

    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-project-settings", out string? folder))
        {
            Enabled = false;
            return;
        }
        _folder = folder;
        _script = Script().GetEnumerator();
        _wait = 3;
    }

    public override void Run(FrameContext context)
    {
        if (_script is null || _wait-- > 0)
        {
            return;
        }
        try
        {
            if (_script.MoveNext())
            {
                _wait = _script.Current;
                return;
            }
        }
        catch (Exception exception)
        {
            Check(false, "the script ran", exception.ToString());
        }
        _script = null;
        Console.WriteLine(_failures == 0
            ? $"ProjectSettingsChecks: all {_checks} checks passed"
            : $"ProjectSettingsChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        string Log() => shell.LogPanel is { } log ? string.Join("\n", log.Lines) : "";
        UIRoot root = shell.Main.Root;
        string folder = Path.Combine(Path.GetFullPath(_folder), "Layers");
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
        Project made = Project.Create(folder, "Layers", ["Foliage"]);
        made.Change(file => file.SortingLayers = [new() { Name = "Default" }, new() { Name = "Characters", YSort = true }, new() { Name = "Sky" }]);
        string level = Path.Combine(made.AssetsFolder, "Scenes", "Level.crscene"), other = Path.Combine(made.AssetsFolder, "Scenes", "Other.crscene"),
            prefab = Path.Combine(made.AssetsFolder, "Prefabs", "Box.crprefab");
        Directory.CreateDirectory(Path.GetDirectoryName(level)!);
        Directory.CreateDirectory(Path.GetDirectoryName(prefab)!);
        const string PrefabId = "6c0f5a1e-2b3d-4c5e-8f70-9a1b2c3d4e77";
        File.WriteAllText(prefab, $$"""
            {
              "$guid": "{{PrefabId}}",
              "Entities": [
                { "Id": "00000000000000b1", "Components": {
                  "Crucible.Scenes.EntityName": { "Value": "Box" },
                  "{{SpriteName}}": { "SortingLayer": 1, "OrderInLayer": 1 } } }
              ]
            }
            """);
        File.WriteAllText(level, $$"""
            {
              "$guid": "{{Guid.NewGuid()}}",
              "Entities": [
                { "Id": "00000000000000a1", "Components": {
                  "Crucible.Scenes.EntityName": { "Value": "Hero" },
                  "{{SpriteName}}": { "SortingLayer": 1, "OrderInLayer": 1 } },
                  "Children": [ { "Id": "00000000000000a2", "Components": {
                    "Crucible.Scenes.EntityName": { "Value": "Cloud" },
                    "{{SpriteName}}": { "SortingLayer": 2 } } } ] },
                { "Id": "00000000000000a3", "Prefab": "{{PrefabId}}", "Overrides": {
                  "00000000000000a3": { "Components": { "{{SpriteName}}": { "SortingLayer": 2 } } } } }
              ]
            }
            """);
        // One this editor has no code for, and one with no layer said: the first.
        File.WriteAllText(other, $$"""
            {
              "$guid": "{{Guid.NewGuid()}}",
              "Entities": [
                { "Id": "00000000000000c1", "Components": {
                  "Dialogue.Speaker": { "SortingLayer": 1, "Lines": 2 } } },
                { "Id": "00000000000000c2", "Components": {
                  "{{SpriteName}}": { "OrderInLayer": 5 } } }
              ]
            }
            """);
        string levelText = File.ReadAllText(level), otherText = File.ReadAllText(other), prefabText = File.ReadAllText(prefab);
        shell.OpenProject(made.ProjectFilePath);
        shell.OpenScene(level);
        shell.RestoreLayout(null);
        yield return 3;

        shell.Commands.Find("File.ProjectSettings")!.Execute();
        yield return 3;
        ProjectSettingsPanel panel = shell.Main.DockSpace.Panels.OfType<ProjectSettingsPanel>().Single();
        Check(string.Join(",", panel.Listed) == "Input,UI,Sorting Layers,Physics Layers,PLUGINS,Foliage" && panel.Chosen == "Input",
            "the sections, no heading for a game that declares none", string.Join(",", panel.Listed));
        Check(panel.Choice?.Options.FirstOrDefault() == "None", "Input Actions offers None first");
        V.Save(shell.Main.Surface, Path.Combine(_folder, "project-settings-input.png"));

        // Foliage's values.
        V.Click(root, V.Center(panel.EntryOf("Foliage")!));
        yield return 2;
        Check(panel.Fields.Select(field => field.Field.Name).SequenceEqual(["TrampleDistance", "TramplePatches"]), "Foliage's settings are shown");
        V.Save(shell.Main.Surface, Path.Combine(_folder, "project-settings-foliage.png"));
        int told = 0;
        shell.SettingsChanged += () => ++told;
        int steps = shell.History.UndoCount;
        IFieldOwner owner = panel.Fields[0].Owner;
        owner.BeginGroup("Edit Trample Distance");
        owner.Edit(["TrampleDistance"], 40, "");
        owner.Edit(["TrampleDistance"], 48, "");
        owner.EndGroup();
        yield return 2;
        Check(Json(made)["Settings"]?.ToJsonString() == """{"Foliage":{"TrampleDistance":48}}""" && told > 0, "only what differs is saved, and extensions told",
            Json(made)["Settings"]?.ToJsonString() ?? "none");
        Check(shell.History.UndoCount == steps + 1 && shell.History.NextUndo?.Title == "Change Trample Distance", "a drag is one undo step", shell.History.NextUndo?.Title ?? "none");
        Check(!shell.IsDirty, "the scene has nothing to save for it");
        shell.Undo();
        yield return 2;
        Check(Json(made)["Settings"] is JsonObject { Count: 0 }, "undone, the section goes from the file", Json(made)["Settings"]?.ToJsonString() ?? "none");
        shell.Redo();
        owner.Revert("TrampleDistance");
        yield return 2;
        Check(Json(made)["Settings"] is JsonObject { Count: 0 } && shell.History.NextUndo?.Title == "Change Trample Distance", "Revert goes back to the starting value",
            Json(made)["Settings"]?.ToJsonString() ?? "none");
        shell.Undo();
        yield return 1;
        Check(Json(made)["Settings"]?["Foliage"]?["TrampleDistance"]?.GetValue<int>() == 48, "and can be undone");

        // Sorting layers: added, renamed, ticked.
        V.Click(root, V.Center(panel.EntryOf("Sorting Layers")!));
        yield return 2;
        Check(Layers(shell) == "Default,Characters+Y,Sky" && panel.Layers!.Rows.Count == 3, "the layers", Layers(shell));
        V.Click(root, V.Center(panel.AddLayer!));
        yield return 2;
        Check(Layers(shell) == "Default,Characters+Y,Sky,Layer 2", "+ Add adds one last", Layers(shell));
        V.Save(shell.Main.Surface, Path.Combine(_folder, "project-settings-layers.png"));
        Rename(root, panel, 3, "Sky");
        yield return 2;
        Check(Layers(shell) == "Default,Characters+Y,Sky,Layer 2" && shell.Main.StatusBar.Text == "There's a layer named Sky already", "a taken name is refused",
            shell.Main.StatusBar.Text);
        Rename(root, panel, 3, "Front");
        yield return 2;
        Check(Layers(shell) == "Default,Characters+Y,Sky,Front" && shell.History.NextUndo?.Title == "Rename Sorting Layer", "a new one taken", Layers(shell));
        V.Click(root, V.Center(panel.Layers!.Rows[3].Unlit));
        yield return 2;
        Check(shell.Project!.SortingLayers[3].Unlit && shell.History.NextUndo?.Title == "Change Unlit", "Unlit ticked");
        shell.Undo();
        shell.Undo();
        shell.Undo();
        yield return 2;
        Check(Layers(shell) == "Default,Characters+Y,Sky", "all undone", Layers(shell));

        // An unsaved change, a step in the prefab's own tab, then Sky dragged to the top.
        World world = shell.SceneWorld;
        PrefabWorkspace tab = shell.OpenPrefabOf(SceneIds.Find(world, 0xa3))!;
        yield return 3;
        PrefabDocument inTab = (PrefabDocument)tab.Document!;
        World box = inTab.World;
        Put(inTab.History, box, 0xb1, 2);
        shell.ActivateDocument(shell.SceneDocument);
        yield return 2;
        Put(shell.History, world, 0xa1, 2);
        panel.Group?.Activate(panel);
        yield return 2;
        IReadOnlyList<ProjectSettingsPanel.LayerRow> rows = panel.Layers!.Rows;
        Vector2 grip = V.Center(rows[2].Grip), top = new(grip.X, rows[0].Bounds.Y + 1);
        H.Send(root, V.Motion(grip), V.Button(grip, true), V.Motion(grip - new Vector2(0, 8)), V.Motion(top));
        yield return 1;
        Check(rows[0].Classes.Contains("drop-before"), "a line shows where the dragged row goes");
        V.Save(shell.Main.Surface, Path.Combine(_folder, "project-settings-drag.png"));
        H.Send(root, V.Button(top, false));
        yield return 3;
        // Default 0 -> 1, Characters 1 -> 2, Sky 2 -> 0.
        Check(Layers(shell) == "Sky,Default,Characters+Y" && shell.History.NextUndo?.Title == "Move Sorting Layer", "dropped, it's moved", Layers(shell));
        Check(File.ReadAllText(level) == levelText.Replace("\"SortingLayer\": 1", "\"SortingLayer\": X", StringComparison.Ordinal)
                .Replace("\"SortingLayer\": 2", "\"SortingLayer\": 0", StringComparison.Ordinal)
                .Replace("\"SortingLayer\": X", "\"SortingLayer\": 2", StringComparison.Ordinal),
            "the scene's file has only its numbers changed", File.ReadAllText(level));
        Check(File.ReadAllText(prefab) == prefabText.Replace("\"SortingLayer\": 1", "\"SortingLayer\": 2", StringComparison.Ordinal), "and the prefab's",
            File.ReadAllText(prefab));
        JsonNode changed = JsonNode.Parse(File.ReadAllText(other))!;
        Check(changed["Entities"]![0]!["Components"]!["Dialogue.Speaker"]!["SortingLayer"]!.GetValue<int>() == 2 &&
              changed["Entities"]![1]!["Components"]![SpriteName]!["SortingLayer"]!.GetValue<int>() == 1 &&
              changed["Entities"]![1]!["Components"]![SpriteName]!["OrderInLayer"]!.GetValue<int>() == 5,
            "one without code follows by name, and one saying none is on the first still", File.ReadAllText(other));
        Check(Layer(world, 0xa1) == 0 && Layer(world, 0xa2) == 0 && Layer(world, 0xa3) == 0, "the open scene follows, unsaved changes too",
            $"{Layer(world, 0xa1)} {Layer(world, 0xa2)} {Layer(world, 0xa3)}");
        Check(Layer(box, 0xb1) == 0, "and the open prefab", $"{Layer(box, 0xb1)}");
        inTab.History.Undo(box);
        Check(Layer(box, 0xb1) == 2, "whose own undo goes back to the layer it was on", $"{Layer(box, 0xb1)}");
        inTab.History.Redo(box);
        shell.Undo();
        yield return 3;
        Check(Layers(shell) == "Default,Characters+Y,Sky" && File.ReadAllText(level) == levelText && File.ReadAllText(prefab) == prefabText &&
              Layer(world, 0xa1) == 2 && Layer(box, 0xb1) == 2, "undone, everything's as it was", Layers(shell));
        shell.Undo();
        Check(Layer(world, 0xa1) == 1, "and the scene's own change before it");

        // A file that can't be written: nothing changes, and the step stays.
        shell.Redo();
        shell.Redo();
        yield return 2;
        string moved = File.ReadAllText(level);
        File.SetAttributes(prefab, FileAttributes.ReadOnly);
        shell.Undo();
        yield return 2;
        Check(Layers(shell) == "Sky,Default,Characters+Y" && File.ReadAllText(level) == moved && shell.History.NextUndo?.Title == "Move Sorting Layer" &&
              Log().Contains("The sorting layers weren't changed: Prefabs/Box.crprefab can't be written: ", StringComparison.Ordinal),
            "a prefab that can't be written stops it all, and says so", Layers(shell));
        File.SetAttributes(prefab, FileAttributes.Normal);
        shell.Undo();
        shell.Undo();
        yield return 3;
        Check(File.ReadAllText(level) == levelText && Layer(world, 0xa1) == 1, "it can be undone once it can");
        inTab.History.Undo(box);

        // Characters deleted: asked first, what's on it to Default, and back.
        panel.Group?.Activate(panel);
        yield return 2;
        V.Click(root, V.Center(panel.Layers!.Rows[1].Bin));
        yield return 2;
        Check(panel.DeletePrompt?.Message == "Delete the sorting layer \"Characters\"? 3 entities in 3 scenes and prefabs are on it. They move to \"Default\".",
            "deleting one in use asks", panel.DeletePrompt?.Message ?? "nothing asked");
        V.Save(shell.Main.Surface, Path.Combine(_folder, "project-settings-delete.png"));
        if (panel.DeletePrompt is not { } cancelled)
        {
            yield break;
        }
        V.Click(root, V.Center(H.DialogButton(cancelled, "Cancel")));
        yield return 2;
        Check(Layers(shell) == "Default,Characters+Y,Sky", "Cancel leaves it");
        V.Click(root, V.Center(panel.Layers!.Rows[1].Bin));
        yield return 2;
        V.Click(root, V.Center(H.DialogButton(panel.DeletePrompt!, "Delete")));
        yield return 3;
        Check(Layers(shell) == "Default,Sky" && Layer(world, 0xa1) == 0 && Layer(world, 0xa2) == 1 && Layer(box, 0xb1) == 0 &&
              File.ReadAllText(prefab).Contains("\"SortingLayer\": 0", StringComparison.Ordinal), "Delete moves them", Layers(shell));
        shell.Undo();
        yield return 3;
        Check(Layers(shell) == "Default,Characters+Y,Sky" && File.ReadAllText(level) == levelText && File.ReadAllText(prefab) == prefabText &&
              Layer(world, 0xa1) == 1 && Layer(box, 0xb1) == 1 && File.ReadAllText(other).Contains("\"SortingLayer\": 1, \"Lines\"", StringComparison.Ordinal),
            "undone, each is back on it", Layers(shell) + File.ReadAllText(other));

        // Physics layers.
        V.Click(root, V.Center(panel.EntryOf("Physics Layers")!));
        yield return 2;
        panel.PhysicsNames[3].Focus();
        H.Type(root, "Water");
        H.Send(root, H.KeyDown(ScancodeReturn, 13));
        yield return 2;
        Check(shell.Project!.PhysicsLayers.SequenceEqual(["", "", "", "Water"]) && shell.History.NextUndo?.Title == "Rename Physics Layer", "a physics layer named",
            string.Join(",", shell.Project.PhysicsLayers));
        V.Save(shell.Main.Surface, Path.Combine(_folder, "project-settings-physics.png"));
        shell.Undo();
        yield return 2;
        Check(shell.Project.PhysicsLayers.Count == 0 && panel.PhysicsNames[3].Text.Length == 0, "and undone");

        // Greyed out while the game plays.
        shell.Commands.Find("Play.Toggle")!.Execute();
        yield return 3;
        Check(shell.IsPlaying && panel.IsGreyed, "it's greyed out while the game plays");
        string before = Layers(shell);
        shell.Redo();
        Check(Layers(shell) == before && shell.Project.PhysicsLayers.Count == 0 &&
              shell.Main.StatusBar.Text == "Stop playing to change the project's settings", "and redo leaves it alone, saying why", shell.Main.StatusBar.Text);
        shell.Commands.Find("Play.Toggle")!.Execute();
        yield return 3;
        Check(!panel.IsGreyed, "and not after");

        // Opened again, it's on the section it was closed on.
        PanelState state = new();
        panel.SaveState(state);
        Check(state.GetString("section") == "PhysicsLayers", "it remembers its section", state.GetString("section"));
    }

    // A sprite put on another layer, as the Inspector does it.
    private static void Put(UndoHistory history, World world, ulong id, int layer)
    {
        JsonNode before = SceneIds.Read(world, SceneIds.Find(world, id), SpriteName)!, after = before.DeepClone();
        after["SortingLayer"] = layer;
        ComponentEdit edit = new("Edit Sorting Layer", id, SpriteName, before, after);
        edit.Redo(world);
        history.Push(edit);
    }

    private static JsonObject Json(Project project) => JsonNode.Parse(File.ReadAllText(project.ProjectFilePath))!.AsObject();

    private static string Layers(Shell shell) =>
        string.Join(",", shell.Project!.SortingLayers.Select(layer => layer.Name + (layer.YSort ? "+Y" : "")));

    private static int Layer(World world, ulong id) =>
        SceneIds.Read(world, SceneIds.Find(world, id), SpriteName)?["SortingLayer"]?.GetValue<int>() ?? -1;

    private static void Rename(UIRoot root, ProjectSettingsPanel panel, int row, string name)
    {
        ProjectSettingsPanel.LayerRow at = panel.Layers!.Rows[row];
        Vector2 on = V.Center(at.NameLabel);
        V.Click(root, V.Center(at.Grip)); // so the next isn't a third click there
        V.Click(root, on);
        V.Click(root, on);
        at.Renaming!.Text = name;
        H.Send(root, H.KeyDown(ScancodeReturn, 13));
    }

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"ProjectSettingsChecks: FAILED: {what}: {detail}");
        }
    }
}
