using System.Numerics;
using Crucible.Animation;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Editor;
using Crucible.Platform;
using Crucible.UI;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Particles.Editor;

/// <summary>
/// Editing effects (ADR 0185), for CTest's launcher.jit.particle-editor: run
/// with the EffectsBench sample's project and
/// <c>--game-arg check-particle-editor=&lt;folder&gt;</c>. On a copy of it:
/// an effect made from the Assets menu opens in its tab and plays there; its
/// emitters, settings, curves, and colors are changed with the pointer, each
/// change shown at once and one undo step; Ctrl+S saves it, and closing it
/// unsaved asks. In the scene the selected effect plays, found by its icon,
/// with its controls in the Viewport's corner, and Play Effects plays all.
/// The windows are saved as particle-editor-*.png.
/// </summary>
internal sealed class ParticleEditorChecks() : ScriptedChecks("check-particle-editor", "ParticleEditorChecks")
{
    protected override IEnumerable<int> Script(Shell shell)
    {
        string copy = OpenCopy(shell, "particle-editor-project");
        yield return 5;
        UIRoot ui = shell.Main.Root;
        EffectsEditing editing = ParticlesExtension.Current!;

        // The campfire's tab, as a double-click opens it.
        AssetEntry fire = shell.Database!.Find("Effects/Campfire.crparticles")!;
        string file = shell.Project!.FileOf(fire.Path);
        string text = File.ReadAllText(file);
        Check(shell.EditorsFor(fire).Single().Title == "Edit Particle Effect" && shell.OpenAsset(fire), "a double-click opens an effect");
        foreach (int frame in For(1500))
        {
            yield return frame;
        }
        ParticleEffectWorkspace? tab = Tab(shell, fire.Id);
        if (tab?.Effect is not { } effect)
        {
            Check(false, "it opens in its tab");
            yield break;
        }
        Check(tab.Title == "Campfire.crparticles" && tab.ProblemText.Length == 0 && !tab.HasUnsavedChanges, "named after its file, nothing unsaved", $"{tab.Title} {tab.ProblemText}");
        Check(!tab.CostText.StartsWith("0 ", StringComparison.Ordinal) && tab.CostText.Contains("covers", StringComparison.Ordinal), "it plays, and says what it costs", tab.CostText);
        Check(Alive == 0, "the game's count isn't touched", $"{Alive}");
        Check(ParticlesImporter.Format((System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(text)!, effect.Emitters) == effect.Text(), "its file is written the same way each time");
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-tab.png"));

        tab.ShowsOverdraw = true;
        yield return 5;
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-overdraw.png"));
        tab.ShowsOverdraw = false;

        // The preview's wind: off, then on with its slider, blowing the smoke along X, and off again.
        float calm = ReachIn(tab);
        Button wind = Find<Button>(tab, button => button.ToolTip?.ToString()?.StartsWith("Wind", StringComparison.Ordinal) == true)!;
        Check(!tab.HasWind && tab.WindSpeed.Visibility == Visibility.Collapsed && tab.WindSpeed.Value == 3, "a tab opens without wind");
        V.Click(ui, V.Center(wind));
        tab.WindSpeed.Value = 20;
        foreach (int frame in For(1500))
        {
            yield return frame;
        }
        Check(tab.HasWind && tab.WindSpeed.Visibility == Visibility.Visible && ReachIn(tab) > calm + 1 && !tab.HasUnsavedChanges,
            "the Wind button blows the effect along X, and nothing's unsaved", $"{calm:0.00}, then {ReachIn(tab):0.00}");
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-wind.png"));
        V.Click(ui, V.Center(wind));
        yield return 2;
        Check(!tab.HasWind && tab.WindSpeed.Visibility == Visibility.Collapsed, "and its slider goes with it");
        tab.Restart();
        foreach (int frame in For(1500))
        {
            yield return frame;
        }

        // An emitter hidden with its checkbox: gone from the preview, not from the file.
        uint both = AliveIn(tab);
        Toggle eye = Find<Toggle>(tab, toggle => toggle.ToolTip == "Shown in this preview")!;
        V.Click(ui, V.Center(eye));
        foreach (int frame in For(300))
        {
            yield return frame;
        }
        Check(AliveIn(tab) < both / 2 && effect.Emitters[0].Hidden && !tab.HasUnsavedChanges, "a hidden emitter is gone from the preview, and nothing's unsaved", $"{both}, then {AliveIn(tab)}");
        V.Click(ui, V.Center(Find<Toggle>(tab, toggle => toggle.ToolTip == "Shown in this preview")!));
        yield return 2;
        Check(!effect.Emitters[0].Hidden, "and back");

        // A number scrubbed for longer than a second: one step, seen as it goes.
        NumberField rate = (NumberField)tab.Settings.Fields["Rate"];
        Vector2 at = V.Center(rate);
        float rated = effect.Emitters[0].Rate;
        ui.ProcessInput([V.Motion(at), V.Button(at, true)]);
        yield return 1;
        for (int i = 1; i <= 12; ++i)
        {
            ui.ProcessInput([V.Motion(at + new Vector2(i * 5, 0))]);
            foreach (int frame in For(100))
            {
                yield return frame;
            }
        }
        ui.ProcessInput([V.Button(at + new Vector2(60, 0), false)]);
        yield return 2;
        Check(effect.Emitters[0].Rate > rated && effect.History.UndoCount == 1 && tab.HasUnsavedChanges, "a number scrubbed is one step, and marks the tab",
            $"{rated}, then {effect.Emitters[0].Rate}; {effect.History.UndoCount} steps");
        Key(shell, Keycode.Z, KeyModifiers.Ctrl);
        yield return 2;
        Check(effect.Emitters[0].Rate == rated && !tab.HasUnsavedChanges && rate.Value == rated, "Ctrl+Z takes it back", $"{effect.Emitters[0].Rate}");
        Key(shell, Keycode.Y, KeyModifiers.Ctrl);
        yield return 2;
        Check(effect.Emitters[0].Rate > rated, "Ctrl+Y does it again");

        // A range: its second number raised, then lowered under the first.
        NumberField from = (NumberField)tab.Settings.Fields["Speed"], to = (NumberField)tab.Settings.Fields["Speed To"];
        to.Value = 3;
        Check(effect.Emitters[0].Speed == new ValueRange(0.9f, 3), "the second number makes a range", $"{effect.Emitters[0].Speed}");
        to.Value = 0.5;
        Check(effect.Emitters[0].Speed == new ValueRange(0.5f, 0.5f) && from.Value == 0.5, "never under the first", $"{effect.Emitters[0].Speed}");
        from.Value = 2;
        Check(effect.Emitters[0].Speed == new ValueRange(2, 2) && to.Value == 2, "and one value moves as one", $"{effect.Emitters[0].Speed}");

        // The graph: a double click adds a point to the active line, dragged as one step.
        CurveGraph graph = tab.Curves;
        graph.Select(1);
        yield return 2;
        int steps = effect.History.UndoCount;
        Vector2 middle = InGraph(graph, 0.5f, 1);
        V.Click(ui, middle);
        V.Click(ui, middle);
        yield return 2;
        Check(effect.Emitters[0].SpeedOverLife.Points.Length == 3 && graph.SelectedPoint == 1, "a double click on the graph adds a point", $"{effect.Emitters[0].SpeedOverLife.Points.Length}");
        ui.ProcessInput([V.Motion(middle), V.Button(middle, true)]);
        for (int i = 1; i <= 12; ++i)
        {
            ui.ProcessInput([V.Motion(middle + new Vector2(i * 6, i * 2))]);
            foreach (int frame in For(100))
            {
                yield return frame;
            }
        }
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-graph.png"));
        ui.ProcessInput([V.Button(middle + new Vector2(72, 24), false)]);
        yield return 2;
        CurvePoint moved = effect.Emitters[0].SpeedOverLife.Points[1];
        Check(moved.Time > 0.52f && moved.Value < 0.9f && effect.History.UndoCount == steps + 2, "a point is dragged as one step",
            $"{moved}; {effect.History.UndoCount - steps} steps");
        Key(shell, Keycode.Delete, KeyModifiers.None);
        yield return 2;
        Check(effect.Emitters[0].SpeedOverLife.Points.Length == 2, "and Delete removes it");

        // The ramp.
        tab.Colors.Select(1);
        tab.Colors.SetColor(new Vector3(0, 0.5f, 1));
        Check(effect.Emitters[0].ColorOverLife.Stops[1].Color == new Vector3(0, 0.5f, 1), "a color over life is changed");
        yield return 2;

        // Emitters added, copied, and deleted; none has a problem.
        V.Click(ui, V.Center(Find<Button>(tab, button => button.Text == "+ Add")!));
        yield return 2;
        Check(effect.Emitters.Count == 3 && tab.Selected == 2 && effect.Emitters[2].Name == "Emitter 1" && tab.ProblemText.Length == 0,
            "+ Add makes an emitter that plays as it is", $"{effect.Emitters.Count} {tab.ProblemText}");
        tab.DuplicateEmitter();
        Check(effect.Emitters.Count == 4 && effect.Emitters[3].Name == "Emitter 2" && tab.Selected == 3, "Duplicate copies it, named anew");
        tab.DeleteEmitter();
        yield return 2;
        Check(effect.Emitters.Count == 3 && tab.Selected == 2, "Delete deletes it", $"{tab.Selected}");
        tab.EditSelected("Change Material", "", one => one.Material = AssetId.None);
        Check(tab.ProblemText.StartsWith("Won't import:", StringComparison.Ordinal) && tab.ProblemText.Contains("Material", StringComparison.Ordinal), "what an import would find wrong is said", tab.ProblemText);
        effect.History.Undo(tab.Preview.World);
        Check(tab.ProblemText.Length == 0, "until it's right again");

        // Saved with Ctrl+S.
        Key(shell, Keycode.S, KeyModifiers.Ctrl);
        yield return 2;
        List<EmitterData> saved = ParticlesImporter.Read(File.ReadAllBytes(file));
        Check(!tab.HasUnsavedChanges && saved.Count == 3 && saved[0].Rate == effect.Emitters[0].Rate && File.ReadAllText(file).Contains(fire.Id.ToString(), StringComparison.Ordinal),
            "Ctrl+S saves it, its ID kept", $"{saved.Count} emitters");

        // Changed on disk with nothing unsaved: read again.
        File.WriteAllText(file, text);
        foreach (int frame in Until(() => effect.Emitters.Count == 2))
        {
            yield return frame;
        }
        Check(effect.Emitters.Count == 2 && effect.Emitters[0].Rate == rated && !effect.History.CanUndo, "changed on disk, it's read again", $"{effect.Emitters.Count}");

        // In the scene: an entity with the effect, found by its icon.
        shell.OpenPanel("Viewport");
        yield return 3;
        Menu create = shell.CreateMenu(Entity.Null);
        Check(create.Items.OfType<MenuItem>().Single(item => item.Title == "3D").Submenu!.Items.OfType<MenuItem>().Any(item => item.Title == "Particle Effect"),
            "the Create menu's 3D has Particle Effect");
        editing.CreateEntity(Entity.Null);
        Entity torch = shell.Selection.Selected;
        shell.World.Set(torch, shell.World.Read<Crucible.Scenes.LocalTransform>(torch) with { Position = new Vector3(0, 1, 0) });
        shell.World.Set(torch, new ParticleEffect { Effect = fire.Id });
        Check(shell.EditorsFor(torch).Any(editor => editor.Title == "Edit Particle Effect"), "its component opens the tab");
        SceneView view = shell.Main.DockSpace.Panels.OfType<ViewportPanel>().Single().View;
        view.Camera.Pivot = new Vector3(0, 1.5f, 0);
        view.Camera.Distance = 7;
        foreach (int frame in For(1200))
        {
            yield return frame;
        }
        Check(editing.Alive > 20 && Alive == 0, "the selected effect plays in the scene", $"{editing.Alive}");
        EffectControls? controls = editing.Shown;
        Check(controls is { Visibility: Visibility.Visible }, "with its controls in the Viewport's corner");
        if (controls is null)
        {
            yield break;
        }
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-scene.png"));
        V.Click(ui, V.Center(controls.Pause));
        yield return 2;
        uint held = editing.Alive;
        foreach (int frame in For(300))
        {
            yield return frame;
        }
        Check(editing.IsPaused && editing.Alive == held && held > 20 && shell.Selection.Selected.Value == torch.Value, "Pause holds it, still selected", $"{held}, then {editing.Alive}");
        V.Click(ui, V.Center(controls.Restart));
        yield return 2;
        Check(!editing.IsPaused && editing.Alive < held / 2, "Restart starts it over", $"{editing.Alive}");

        // What the open tab changes shows there too, saved or not.
        foreach (int frame in For(1200))
        {
            yield return frame;
        }
        uint burning = editing.Alive;
        for (int i = 0; i < effect.Emitters.Count; ++i)
        {
            tab.Select(i);
            tab.EditSelected("Change Rate", "", one => one.Rate = 0);
        }
        foreach (int frame in Until(() => editing.Alive == 0))
        {
            yield return frame;
        }
        Check(burning > 20 && editing.Alive == 0, "an unsaved change shows in the scene, without starting over", $"{burning}, then {editing.Alive}");

        // Closing the tab unsaved asks; without saving, the scene has the file's again.
        shell.CloseWorkspace(tab);
        yield return 3;
        Button? discard = shell.CloseDialog is { } asking ? HierarchyChecks.DialogButton(asking, "Don't Save") : null;
        Check(discard is not null, "closing it unsaved asks");
        if (discard is not null)
        {
            V.Click(discard.Root!, V.Center(discard));
        }
        foreach (int frame in Until(() => editing.Alive > 20))
        {
            yield return frame;
        }
        Check(Tab(shell, fire.Id) is null && editing.Alive > 20 && File.ReadAllText(file) == text, "and what wasn't saved is gone from the scene", $"{editing.Alive}");

        // Nothing selected: nothing plays, but its icon is there to click.
        shell.Selection.Selected = Entity.Null;
        yield return 5;
        Check(AliveInScene(shell) == 0 && editing.Shown is null, "nothing selected, nothing plays", $"{AliveInScene(shell)}");
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-icon.png"));
        Vector2 icon = view.Camera.Project(new Vector3(0, 1, 0), view.ActualSize)!.Value + new Vector2(view.Bounds.X, view.Bounds.Y);
        V.Click(ui, icon);
        yield return 5;
        Check(shell.Selection.Selected.Value == torch.Value, "a click on its icon selects it");
        shell.Selection.Selected = Entity.Null;
        shell.Commands.Find("Particles.PlayEffects")!.Execute();
        foreach (int frame in Until(() => AliveInScene(shell) > 20))
        {
            yield return frame;
        }
        Check(AliveInScene(shell) > 20, "Play Effects plays them all", $"{AliveInScene(shell)}");
        shell.Commands.Find("Particles.PlayEffects")!.Execute();
        yield return 3;
        Check(AliveInScene(shell) == 0, "until it's off", $"{AliveInScene(shell)}");

        // A new effect, from an entity without one: a fountain, in its tab.
        editing.CreateEntity(Entity.Null);
        Entity made = shell.Selection.Selected;
        shell.OpenEntityIn(made, ParticlesExtension.WorkspaceId);
        yield return 5;
        AssetId fountain = shell.World.Read<ParticleEffect>(made).Effect;
        ParticleEffectWorkspace? opened = Tab(shell, fountain);
        foreach (int frame in For(1500))
        {
            yield return frame;
        }
        Check(opened is { ProblemText: "", HasUnsavedChanges: false } && AliveIn(opened) > 20 && opened.Title == "New Particle Effect.crparticles",
            "an entity's Edit Particle Effect makes it one, and opens it", $"{opened?.Title} {opened?.ProblemText}");
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-new.png"));
    }

    // Whatever plays in the scene.
    private static uint AliveInScene(Shell shell) =>
        Api.EffectCost(shell.World.Handle, Entity.Null, Vector3.Zero, Quaternion.Identity, Vector2.One).Particles;

    // How far along X its particles are.
    private static float ReachIn(ParticleEffectWorkspace tab) =>
        Api.EffectCost(tab.Preview.World.Handle, Entity.Null, Vector3.Zero, Quaternion.Identity, Vector2.One).BoundsMax.X;

    private static uint AliveIn(ParticleEffectWorkspace tab) =>
        Api.EffectCost(tab.Preview.World.Handle, Entity.Null, Vector3.Zero, Quaternion.Identity, Vector2.One).Particles;

    private static Vector2 InGraph(CurveGraph graph, float time, float value) => graph.PositionOf(time, value) + new Vector2(graph.Bounds.X, graph.Bounds.Y);

    private static T? Find<T>(UIElement under, Func<T, bool> which) where T : UIElement
    {
        foreach (UIElement child in under.Children)
        {
            if (child is T found && which(found) || Find(child, which) is { } deeper && (found = deeper) is not null)
            {
                return found;
            }
        }
        return null;
    }

    private static void Key(Shell shell, uint keycode, KeyModifiers modifiers) => shell.Main.Root.ProcessInput(
    [
        new InputEvent { Type = InputEventType.KeyDown, Keycode = keycode, Modifiers = (uint)modifiers, Window = shell.Main.Window },
        new InputEvent { Type = InputEventType.KeyUp, Keycode = keycode, Modifiers = (uint)modifiers, Window = shell.Main.Window },
    ]);

    private static ParticleEffectWorkspace? Tab(Shell shell, AssetId effect) =>
        shell.Workspaces.OfType<ParticleEffectWorkspace>().FirstOrDefault(tab => tab.Asset == effect);
}
