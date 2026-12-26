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
/// with its controls in the Viewport's corner, and Play Effects plays all. A
/// selected ribbon shows its sample, and in Play its entity's path. A 2D
/// effect is made, edited in its tab, and plays among the sprites.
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
        Check(!tab.HasWind && !tab.WindSpeed.Slider.IsEnabled && !tab.WindSpeed.Box.IsEnabled && tab.WindSpeed.Value == 3, "a tab opens without wind, its slider and number disabled");
        V.Click(ui, V.Center(tab.WindSpeed.Slider));
        yield return 1;
        Check(tab.WindSpeed.Value == 3, "which a press on them doesn't change");
        V.Click(ui, V.Center(wind));
        tab.WindSpeed.Value = 20;
        foreach (int frame in For(1500))
        {
            yield return frame;
        }
        Check(tab.HasWind && tab.WindSpeed.Slider.IsEnabled && tab.WindSpeed.Slider.Value == 20 && ReachIn(tab) > calm + 1 && !tab.HasUnsavedChanges,
            "the Wind button blows the effect along X, and nothing's unsaved", $"{calm:0.00}, then {ReachIn(tab):0.00}");
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-wind.png"));
        V.Click(ui, V.Center(wind));
        yield return 2;
        Check(!tab.HasWind && !tab.WindSpeed.Slider.IsEnabled && tab.WindSpeed.Value == 20, "and it stops, its speed kept");

        // Speed's slider and number are one value; the number can be between the slider's steps.
        tab.Speed.Slider.Value = 0.5f;
        Check(tab.Speed.Box.Value == 0.5 && tab.Speed.Value == 0.5f, "Speed's slider sets its number", $"{tab.Speed.Box.Value}");
        tab.Speed.Box.Value = 1.25;
        Check(tab.Speed.Value == 1.25f && MathF.Abs(tab.Speed.Slider.Value - 1.25f) < 0.06f, "and its number, the slider", $"{tab.Speed.Slider.Value}");
        tab.Speed.Value = 1;
        Check(tab.Speed.Box.Text == "1.0" && tab.WindSpeed.Box.Text == "20.0", "said with one decimal", $"{tab.Speed.Box.Text}, {tab.WindSpeed.Box.Text}");

        // The numbers hold still long enough to read.
        int changes = 0;
        string said = tab.CostText;
        foreach (int frame in For(1500))
        {
            yield return frame;
            changes += tab.CostText != said ? 1 : 0;
            said = tab.CostText;
        }
        Check(changes is >= 1 and <= 4, "what it costs changes at most twice a second", $"{changes} in 1.5 s");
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

        string[] blended = [];
        foreach (int frame in OpenMaterials(tab, options => blended = options))
        {
            yield return frame;
        }
        Check(blended.Contains("Particles:ParticleUnlit") && blended.Contains("Particles:ParticleToon") &&
              !blended.Any(name => name.StartsWith("SpriteEffects:", StringComparison.Ordinal) || name.StartsWith("Foliage:", StringComparison.Ordinal)), "its materials are the ones particles can use", string.Join(", ", blended));

        // The emitters on the left, the preview beside them, and the graph under both.
        Check(tab.EmitterRow(0).Bounds.X < tab.Preview.Bounds.X && tab.Preview.Bounds.Width > tab.Bounds.Width * 0.75f &&
              tab.Curves.Bounds.X < tab.Preview.Bounds.X && tab.Curves.Bounds.Width > tab.Bounds.Width * 0.95f && tab.Curves.Bounds.Y > tab.Preview.Bounds.Y,
            "the graph is as wide as the tab, under the emitters and the preview", $"{tab.Curves.Bounds.Width} of {tab.Bounds.Width}");

        // The chosen emitter's settings are the Inspector's, until something's selected.
        InspectorPanel inspector = shell.Main.DockSpace.Panels.OfType<InspectorPanel>().Single();
        Check(inspector.Heading == "Properties > Fire" && IsIn(tab.Settings, inspector), "the Inspector has the chosen emitter's settings", inspector.Heading);
        V.Click(ui, V.Center(tab.EmitterRow(1)));
        yield return 2;
        Check(tab.Selected == 1 && inspector.Heading == "Properties > Smoke" && ((NumberField)tab.Settings.Fields["Rate"]).Value == effect.Emitters[1].Rate,
            "a click on another shows its own", inspector.Heading);
        World scene = shell.World;
        shell.Selection.Selected = SceneIds.Of(scene).Entities.First(one => scene.Has(one, Components.Of<Crucible.Scenes.EntityName>()) && scene.GetManaged<Crucible.Scenes.EntityName>(one).Value == "Ground");
        ulong ground = shell.Selection.Selected.Value;
        yield return 2;
        Check(ground != 0 && inspector.Entity.Value == ground && !IsIn(tab.Settings, inspector), "an entity selected shows instead", inspector.Heading);
        V.Click(ui, V.Center(tab.EmitterRow(1)));
        yield return 2;
        Check(inspector.Heading == "Properties > Smoke" && inspector.Entity.IsNull && IsIn(tab.Settings, inspector), "and a click in the tab brings them back", inspector.Heading);
        shell.Selection.Clear();

        // Renamed in the list: F2, a double click, or its menu.
        Key(shell, Keycode.F2, KeyModifiers.None);
        yield return 1;
        Check(tab.Renaming is { IsFocused: true, Text: "Smoke" }, "F2 renames the chosen one, a click having left the keys with it");
        if (tab.Renaming is { } typed)
        {
            typed.Text = "Haze";
            yield return 1;
            Check(inspector.Heading == "Properties > Haze", "the heading follows as it's typed", inspector.Heading);
            Press(shell, 41, Keycode.Escape);
            yield return 1;
        }
        Check(tab.Renaming is null && effect.Emitters[1].Name == "Smoke" && inspector.Heading == "Properties > Smoke" && !effect.History.CanUndo, "Escape doesn't keep it", inspector.Heading);
        foreach (int frame in For(700)) // or its click would count with the next
        {
            yield return frame;
        }
        Vector2 fireRow = V.Center(tab.EmitterRow(0));
        V.Click(ui, fireRow);
        yield return 1;
        V.Click(ui, fireRow);
        yield return 1;
        Check(tab.Selected == 0 && tab.Renaming is { IsFocused: true, Text: "Fire" }, "a double click renames one not chosen before");
        if (tab.Renaming is { } box)
        {
            box.Text = "  Flames ";
            Press(shell, 40, Keycode.Return);
            yield return 2;
        }
        Check(effect.Emitters[0].Name == "Flames" && effect.History.UndoCount == 1 && inspector.Heading == "Properties > Flames", "Enter keeps it, as one step",
            $"{effect.Emitters[0].Name}; {effect.History.UndoCount} steps");
        Key(shell, Keycode.Z, KeyModifiers.Ctrl);
        yield return 2;
        Check(effect.Emitters[0].Name == "Fire" && !tab.HasUnsavedChanges, "and Ctrl+Z takes it back", effect.Emitters[0].Name);
        Vector2 smokeRow = V.Center(tab.EmitterRow(1));
        ui.ProcessInput([V.Motion(smokeRow), V.RightButton(smokeRow, true), V.RightButton(smokeRow, false)]);
        yield return 2;
        MenuItem? rename = ui.Popups.Select(popup => Find<MenuItem>(popup, item => item.Title == "Rename")).FirstOrDefault(item => item is not null);
        Check(tab.Selected == 1 && rename is not null && ui.Popups.Any(popup => Find<MenuItem>(popup, item => item.Title == "Duplicate") is not null && Find<MenuItem>(popup, item => item.Title == "Delete") is not null),
            "a right click chooses it, with Rename, Duplicate, and Delete");
        if (rename is not null)
        {
            V.Click(ui, V.Center(rename));
            yield return 2;
        }
        Check(tab.Renaming is { IsFocused: true }, "whose Rename renames it");
        if (tab.Renaming is { } empty)
        {
            empty.Text = " ";
        }
        V.Click(ui, V.Center(tab.EmitterRow(0)));
        yield return 2;
        Check(tab.Renaming is null && tab.Selected == 0 && effect.Emitters[1].Name == "Smoke", "clicking away ends it, and an empty name isn't kept", effect.Emitters[1].Name);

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

        // Dragged by its grip to another place, as one step.
        foreach (int frame in DragLastUp(shell, tab))
        {
            yield return frame;
        }
        Check(string.Join(", ", effect.Emitters.Select(one => one.Name)) == "Emitter 1, Fire, Smoke" && tab.Selected == 0, "an emitter's grip drags it to another place",
            string.Join(", ", effect.Emitters.Select(one => one.Name)));
        Key(shell, Keycode.Z, KeyModifiers.Ctrl);
        yield return 2;
        Check(string.Join(", ", effect.Emitters.Select(one => one.Name)) == "Fire, Smoke, Emitter 1", "and Ctrl+Z puts it back");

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
        controls.Speed.Box.Value = 0.5;
        Check(editing.Speed == 0.5f && MathF.Abs(controls.Speed.Slider.Value - 0.5f) < 0.01f, "whose Speed has a number too", $"{editing.Speed}");
        controls.Speed.Value = 1;
        int alive = 0;
        said = controls.AliveText;
        foreach (int frame in For(1500))
        {
            yield return frame;
            alive += controls.AliveText != said ? 1 : 0;
            said = controls.AliveText;
        }
        Check(alive <= 4 && said.EndsWith(" alive", StringComparison.Ordinal), "and whose count changes at most twice a second", $"{alive} in 1.5 s; {said}");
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

        // A ribbon: its sample while it's selected, changing with its settings.
        Entity blade = editing.Editor.Scene.Create("Blade", Entity.Null);
        shell.World.Set(blade, new Crucible.Scenes.LocalTransform { Position = new Vector3(0, 3, 0), Rotation = Quaternion.Identity, Scale = Vector3.One });
        editing.Editor.Scene.Add(blade, new Ribbon(), "Add Ribbon");
        shell.Selection.Selected = Entity.Null;
        view.Camera.Pivot = new Vector3(0, 3, 0);
        yield return 5;
        (byte[] Pixels, int Width, int Height) without = V.ReadView(view);
        shell.Selection.Selected = blade;
        yield return 5;
        int small = Changed(without, V.ReadView(view));
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-ribbon.png"));
        shell.World.Set(blade, new Ribbon { Duration = 0.6f, Width = 0.6f, Color = new Vector4(1, 0.2f, 0.05f, 1), WidthOverLife = default, OpacityOverLife = new(new(0, 1), new(1, 0.2f)) });
        yield return 3;
        int large = Changed(without, V.ReadView(view));
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-ribbon-wide.png"));
        Check(small > 100 && large > small * 2, "a selected ribbon shows a sample, which its settings change", $"{small}, then {large} pixels");
        foreach (int frame in RibbonCard(shell, editing, blade))
        {
            yield return frame;
        }
        shell.Selection.Selected = Entity.Null;
        yield return 5;
        Check(Changed(without, V.ReadView(view)) == 0, "gone when it isn't selected", $"{Changed(without, V.ReadView(view))} pixels");
        Entity holder = editing.Editor.Scene.Create("Holder", Entity.Null);
        editing.Editor.Scene.Add(holder, Crucible.Scenes.LocalTransform.Identity, "Add");
        Entity under = editing.Editor.Scene.Create("Held", holder);
        editing.Editor.Scene.Add(under, Crucible.Scenes.LocalTransform.Identity, "Add");
        editing.Editor.Scene.Add(under, new Ribbon(), "Add Ribbon");
        shell.Selection.Selected = holder;
        yield return 3;
        int above = editing.Samples;
        shell.Selection.Selected = under;
        yield return 3;
        Check(above == 0 && editing.Samples == 1, "nor when an entity above it is, only its own", $"{above}, then {editing.Samples}");
        shell.Selection.Selected = Entity.Null;
        shell.World.Destroy(holder);
        yield return 2;

        // In Play, the path it takes: around a circle, most of it still there.
        shell.Commands.Find("Play.Toggle")!.Execute();
        yield return 5;
        World playing = shell.World;
        Render.SurfaceHandle game = shell.Main.DockSpace.Panels.OfType<GamePanel>().Single().View.Surface;
        Entity swung = SceneIds.Of(playing).Entities.First(one => playing.Has(one, Components.Of<Ribbon>()));
        long since = Environment.TickCount64;
        while (Environment.TickCount64 - since < 1500)
        {
            float angle = (Environment.TickCount64 - since) * 0.008f;
            playing.Set(swung, playing.Read<Crucible.Scenes.LocalTransform>(swung) with { Position = new Vector3(MathF.Cos(angle) * 1.5f, 3 + MathF.Sin(angle) * 1.5f, 0) });
            yield return 0;
        }
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-ribbon-play.png"));
        shell.Pause(true); // so nothing else changes
        yield return 3;
        (byte[] Pixels, int Width, int Height) swinging = V.ReadView(game);
        yield return 3;
        int drift = Changed(V.ReadView(game), swinging);
        Ribbons.Clear(playing, swung);
        yield return 3;
        int swept = Changed(V.ReadView(game), swinging);
        Check(drift == 0 && swept > 300, "in Play it's left along the way it went, held by Pause, until it's cleared", $"{drift}, then {swept} pixels");
        shell.Pause(false);
        shell.Commands.Find("Play.Toggle")!.Execute();
        yield return 5;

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
        foreach (int frame in Effects2D(shell, editing))
        {
            yield return frame;
        }
    }

    // The last emitter's row, pulled by its grip over the first.
    private IEnumerable<int> DragLastUp(Shell shell, ParticleEffectWorkspace tab)
    {
        UIRoot ui = shell.Main.Root;
        Vector2 grip = V.Center(tab.GripOf(tab.Effect!.Emitters.Count - 1));
        float top = tab.GripOf(0).Bounds.Y + 1;
        ui.ProcessInput([V.Motion(grip), V.Button(grip, true)]);
        yield return 1;
        for (int i = 1; i <= 5; ++i)
        {
            ui.ProcessInput([V.Motion(new Vector2(grip.X, grip.Y + (top - grip.Y) * i / 5))]);
            yield return 1;
        }
        V.Save(shell.Main.Surface, Path.Combine(Folder, tab.Is2D ? "particle-editor-2d-drag.png" : "particle-editor-drag.png"));
        ui.ProcessInput([V.Button(new Vector2(grip.X, top), false)]);
        yield return 2;
    }

    // A 2D effect: made from an entity, edited in its tab, and in the scene.
    private IEnumerable<int> Effects2D(Shell shell, EffectsEditing editing)
    {
        UIRoot ui = shell.Main.Root;
        shell.OpenPanel("Viewport");
        yield return 3;
        Check(shell.CreateMenu(Entity.Null).Items.OfType<MenuItem>().Single(item => item.Title == "2D").Submenu!.Items.OfType<MenuItem>().Any(item => item.Title == "Particle Effect"),
            "the Create menu's 2D has Particle Effect");
        editing.CreateEntity2D(Entity.Null);
        Entity made = shell.Selection.Selected;
        Check(shell.World.Has(made, Components.Of<ParticleEffect2D>()) && shell.World.Has(made, Components.Of<Crucible.Scenes.Transform2D>()) &&
              shell.EditorsFor(made).Any(editor => editor.Title == "Edit Particle Effect 2D"), "which makes one, with an opener of its own");
        shell.OpenEntityIn(made, ParticlesExtension.WorkspaceId2D);
        yield return 5;
        AssetId id = shell.World.Read<ParticleEffect2D>(made).Effect;
        ParticleEffectWorkspace? tab = Tab(shell, id);
        foreach (int frame in For(1500))
        {
            yield return frame;
        }
        if (tab is not { Is2D: true, Effect: { } effect })
        {
            Check(false, "it opens in a 2D tab");
            yield break;
        }
        Check(tab.ProblemText.Length == 0 && !tab.HasUnsavedChanges && AliveIn(tab) > 20 && tab.Title == "New Particle Effect 2D.crparticles2d",
            "a new 2D effect plays in its tab", $"{tab.Title} {tab.ProblemText} {AliveIn(tab)}");
        Check(tab.CostText.Contains("covers", StringComparison.Ordinal) && !tab.CostText.Contains("covers 0.00", StringComparison.Ordinal), "and says what it costs", tab.CostText);
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-2d-tab.png"));
        tab.ShowsOverdraw = true;
        yield return 5;
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-2d-overdraw.png"));
        tab.ShowsOverdraw = false;

        // Its own settings, and none of 3D's.
        Check(new[] { "Shape", "Texture", "Material", "In Front", "Unlit" }.All(tab.Settings.Fields.ContainsKey) && !tab.Settings.Fields.ContainsKey("Sorted"),
            "its settings are 2D's", string.Join(", ", tab.Settings.Fields.Keys));
        string[] flat = [];
        foreach (int frame in OpenMaterials(tab, options => flat = options))
        {
            yield return frame;
        }
        Check(flat.Length > 0 && flat[0] == "None" && !flat.Contains("Particles:ParticleUnlit") && !flat.Contains("SoftSmoke"), "its materials are the ones for sprites", string.Join(", ", flat));
        Check(tab.Curves.Lines.Select(line => line.Name).SequenceEqual(["Size", "Speed", "Spin", "Opacity", "Material Data"]), "with Material Data on the graph");
        ComboBox shape = (ComboBox)tab.Settings.Fields["Shape"];
        shape.SelectedIndex = shape.Options.ToList().IndexOf("Rectangle");
        yield return 2;
        Check(effect.Emitters[0].Shape2D == EmitterShape2D.Rectangle, "Shape changes it", $"{effect.Emitters[0].Shape2D}");
        tab.EditSelected("Change Rectangle Size", "", one => one.BoxSize = new Vector3(3, 0.5f, 1));

        // Another over it, moved to the front.
        V.Click(ui, V.Center(Find<Button>(tab, button => button.Text == "+ Add")!));
        yield return 2;
        tab.EditSelected("Change Color", "", one => one.ColorA = one.ColorB = new Vector3(1, 0.4f, 0.1f));
        foreach (int frame in DragLastUp(shell, tab))
        {
            yield return frame;
        }
        Check(effect.Emitters.Count == 2 && effect.Emitters[0].Name == "Emitter 2" && effect.Emitters[1].Shape2D == EmitterShape2D.Rectangle, "its emitters are dragged too");
        foreach (int frame in For(1000))
        {
            yield return frame;
        }
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-2d-edited.png"));
        Key(shell, Keycode.S, KeyModifiers.Ctrl);
        yield return 2;
        string file = shell.Project!.FileOf(shell.Database!.Find(id)!.Path);
        List<EmitterData> saved = ParticlesImporter.Read(File.ReadAllBytes(file), is2D: true);
        Check(!tab.HasUnsavedChanges && saved.Count == 2 && saved[1].BoxSize.X == 3, "Ctrl+S saves it");

        // In the scene, selected.
        shell.OpenPanel("Viewport");
        shell.Selection.Selected = made;
        SceneView view = shell.Main.DockSpace.Panels.OfType<ViewportPanel>().Single().View;
        view.Camera.Pivot = new Vector3(0, 0.5f, 0);
        view.Camera.Distance = 7;
        foreach (int frame in For(1200))
        {
            yield return frame;
        }
        Check(editing.Alive > 20 && editing.Shown is { Visibility: Visibility.Visible }, "a selected 2D effect plays in the scene, with its controls", $"{editing.Alive}");
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-2d-scene.png"));
        shell.Selection.Selected = Entity.Null;
        yield return 5;
        shell.Commands.Find("Particles.PlayEffects")!.Execute();
        foreach (int frame in Until(() => AliveInScene(shell) > 20))
        {
            yield return frame;
        }
        Check(AliveInScene(shell) > 20, "and Play Effects plays it", $"{AliveInScene(shell)}");
        shell.Commands.Find("Particles.PlayEffects")!.Execute();
        yield return 3;
        foreach (int frame in Ribbons2D(shell, editing, view))
        {
            yield return frame;
        }
    }

    // A 2D ribbon (ADR 0189): its sample, its card, and its path in Play.
    private IEnumerable<int> Ribbons2D(Shell shell, EffectsEditing editing, SceneView view)
    {
        Entity arrow = editing.Editor.Scene.Create("Arrow", Entity.Null);
        editing.Editor.Scene.Add(arrow, Crucible.Scenes.LocalTransform.Identity with { Position = new Vector3(0, 6, 0) }, "Add");
        editing.Editor.Scene.Add(arrow, new Ribbon2D(), "Add Ribbon2D");
        view.Camera.Pivot = new Vector3(0, 6, 0);
        view.Camera.Distance = 5;
        shell.Selection.Selected = Entity.Null;
        yield return 5;
        (byte[] Pixels, int Width, int Height) without = V.ReadView(view);
        shell.Selection.Selected = arrow;
        yield return 5;
        int small = Changed(without, V.ReadView(view));
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-ribbon2d.png"));
        shell.World.Set(arrow, new Ribbon2D { Width = 12, Color = new Vector4(1, 0.4f, 0.05f, 1), WidthOverLife = default });
        yield return 3;
        int large = Changed(without, V.ReadView(view));
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-ribbon2d-wide.png"));
        Check(small > 100 && large > small * 2, "a selected 2D ribbon shows a sample, which its settings change", $"{small}, then {large} pixels");
        InspectorPanel inspector = shell.Main.DockSpace.Panels.OfType<InspectorPanel>().Single();
        ComponentSection card = inspector.Sections.Single(section => section.Component == typeof(Ribbon2D).FullName);
        CurveGraph graph = Find<CurveGraph>(card, _ => true)!;
        Check(card.HasDrawer && graph.Lines.Select(line => line.Name).SequenceEqual(["Width", "Opacity", "Material Data"]), "its card has its curves on one graph");
        ScrollTo(card, card);
        yield return 3;
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-ribbon2d-closed.png"));
        // The Inspector's column of names fits the longest here.
        string[] cut = [.. card.Editors.Select(editor => Find<Label>(editor, label => label.Classes.Contains("field-name"))!).Where(name =>
        {
            float width = name.Width;
            name.Width = float.NaN;
            name.Measure(new Vector2(1000, 100));
            float needs = name.DesiredSize.X;
            name.Width = width;
            Console.WriteLine($"name {name.Text} {needs}");
            return needs > width;
        }).Select(name => name.Text)];
        Check(cut.Length == 0, "with every field's name in full", string.Join(", ", cut));
        FieldEditor length = card.Editors.Single(editor => editor.Field.Name == nameof(Ribbon2D.TextureLength));
        bool without2 = length.Visibility != Visibility.Visible;
        shell.World.Set(arrow, shell.World.Read<Ribbon2D>(arrow) with { Material = new Ribbon().Material });
        yield return 3;
        Check(card.Folds.Select(fold => fold.SectionName).SequenceEqual(["Over life", "Look", "Sorting"]) && without2 && length.Visibility == Visibility.Visible,
            "its card has its sections, and Texture Length once there's a picture to repeat");
        shell.World.Set(arrow, shell.World.Read<Ribbon2D>(arrow) with { Material = default });
        foreach (InspectorSection fold in card.Folds)
        {
            fold.IsOpen = true;
        }
        yield return 3;
        ScrollTo(card, card);
        yield return 2;
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-ribbon2d-open.png"));
        ScrollTo(card, graph);
        yield return 3;
        Button last = Find<Button>(graph, button => button.ToolTip?.ToString() == "Edit Material Data")!;
        Check(last.Bounds.X >= graph.Bounds.X && last.Bounds.X + last.Bounds.Width <= graph.Bounds.X + graph.Bounds.Width, "with every name in reach",
            $"{last.Bounds} in {graph.Bounds}");
        V.Click(shell.Main.Root, V.Center(last));
        yield return 1;
        Check(graph.ActiveLine == 2, "which a click chooses", $"{graph.ActiveLine}");
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-ribbon2d-card.png"));

        // Its Sorting Layer field shows only while it counts.
        editing.Editor.Scene.Add(arrow, new ParticleEffect2D(), "Add ParticleEffect2D");
        yield return 5;
        bool[] shown = [LayerShown<Ribbon2D>(inspector), LayerShown<ParticleEffect2D>(inspector)];
        Entity holder = editing.Editor.Scene.Create("Archer", Entity.Null);
        editing.Editor.Scene.Add(holder, new Crucible.Render2D.Sprite(), "Add Sprite");
        shell.World.SetParent(arrow, holder);
        yield return 5;
        bool[] followed = [LayerShown<Ribbon2D>(inspector), LayerShown<ParticleEffect2D>(inspector)];
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-sprite-layer.png"));
        shell.World.Set(arrow, shell.World.Read<Ribbon2D>(arrow) with { UseSpriteLayer = false });
        shell.World.Set(arrow, new ParticleEffect2D { UseSpriteLayer = false });
        yield return 5;
        bool[] chosen = [LayerShown<Ribbon2D>(inspector), LayerShown<ParticleEffect2D>(inspector)];
        Check(shown is [true, true] && followed is [false, false] && chosen is [true, true],
            "Sorting Layer is hidden while a sprite's is used, and shown without a sprite or unticked",
            $"{string.Join(' ', shown)} | {string.Join(' ', followed)} | {string.Join(' ', chosen)}");
        shell.World.SetParent(arrow, Entity.Null);
        shell.Delete(holder);
        editing.Editor.Scene.Remove<ParticleEffect2D>(arrow, "Remove");
        shell.Selection.Selected = arrow;
        yield return 3;

        shell.Commands.Find("Play.Toggle")!.Execute();
        yield return 5;
        World playing = shell.World;
        Entity swung = SceneIds.Of(playing).Entities.First(one => playing.Has(one, Components.Of<Ribbon2D>()));
        long since = Environment.TickCount64;
        while (Environment.TickCount64 - since < 1000)
        {
            float angle = (Environment.TickCount64 - since) * 0.008f;
            playing.Set(swung, playing.Read<Crucible.Scenes.LocalTransform>(swung) with { Position = new Vector3(MathF.Cos(angle) * 1.5f, 3 + MathF.Sin(angle) * 1.5f, 0) });
            yield return 0;
        }
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-ribbon2d-play.png"));
        shell.Commands.Find("Play.Toggle")!.Execute();
        yield return 5;
    }

    // Its field, whether or not its section is open.
    private static bool LayerShown<T>(InspectorPanel inspector) =>
        inspector.Sections.Single(section => section.Component == typeof(T).FullName).Editors.Single(editor => editor.Field.Name == "SortingLayer").Visibility == Visibility.Visible;

    private static bool Visible(UIElement element)
    {
        for (UIElement? at = element; at is not null; at = at.Parent)
        {
            if (at.Visibility != Visibility.Visible)
            {
                return false;
            }
        }
        return true;
    }

    private static int Changed((byte[] Pixels, int Width, int Height) before, (byte[] Pixels, int Width, int Height) after)
    {
        int changed = 0;
        for (int i = 0; i + 3 < Math.Min(before.Pixels.Length, after.Pixels.Length); i += 4)
        {
            changed += Math.Abs(before.Pixels[i] - after.Pixels[i]) + Math.Abs(before.Pixels[i + 1] - after.Pixels[i + 1]) + Math.Abs(before.Pixels[i + 2] - after.Pixels[i + 2]) > 24 ? 1 : 0;
        }
        return changed;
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

    // The Material list's choices, opened with a click (focused first, which scrolls it into view).
    private static IEnumerable<int> OpenMaterials(ParticleEffectWorkspace tab, Action<string[]> read)
    {
        ComboBox box = (ComboBox)tab.Settings.Fields["Material"];
        box.Focus();
        yield return 1;
        V.Click(box.Root!, V.Center(box));
        yield return 1;
        read(box.IsOpen ? [.. box.Options] : []);
        box.Popup.Close();
        yield return 1;
    }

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

    // A key fields know by its scancode: Enter, Escape.
    private static void Press(Shell shell, int scancode, uint keycode) => HierarchyChecks.Send(shell.Main.Root, HierarchyChecks.KeyDown(scancode, keycode));

    private static bool IsIn(UIElement element, UIElement within)
    {
        for (UIElement? at = element; at is not null; at = at.Parent)
        {
            if (at == within)
            {
                return true;
            }
        }
        return false;
    }

    // A Ribbon's card: its curves on one graph, over its colors, and its warnings.
    private IEnumerable<int> RibbonCard(Shell shell, EffectsEditing editing, Entity blade)
    {
        UIRoot ui = shell.Main.Root;
        InspectorPanel inspector = shell.Main.DockSpace.Panels.OfType<InspectorPanel>().Single();
        Ribbon before = shell.World.Read<Ribbon>(blade);
        shell.World.Set(blade, new Ribbon());
        yield return 5;
        ComponentSection card = inspector.Sections.Single(section => section.Component == typeof(Ribbon).FullName);
        CurveGraph graph = Find<CurveGraph>(card, _ => true)!;
        ColorRampEditor colors = Find<ColorRampEditor>(card, _ => true)!;
        ScrollTo(card, card);
        yield return 3;
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-ribbon-closed.png"));
        Check(card.Folds.Select(fold => fold.SectionName).SequenceEqual(["Over life", "Look"]) && card.Folds.All(fold => !fold.IsOpen) && !Visible(graph) &&
              Visible(card.Editors.Single(editor => editor.Field.Name == nameof(Ribbon.Material))),
            "a Ribbon's card starts with its sections closed, its material over them");
        // Its row's far end, not the arrow.
        InspectorSection life = card.Folds[0];
        V.Click(ui, new Vector2(life.Row.Bounds.X + life.Row.Bounds.Width - 4, V.Center(life.Row).Y));
        yield return 3;
        Check(life.IsOpen && Visible(graph) && !card.Folds[1].IsOpen, "and a click anywhere on a section's row opens it");
        ScrollTo(card, graph);
        yield return 3;
        Check(card.HasDrawer && graph.Lines.Select(line => line.Name).SequenceEqual(["Width", "Opacity"]), "a Ribbon's card has its curves on one graph");

        // A point added and dragged on, in one step.
        graph.Select(0);
        int steps = shell.History.UndoCount;
        Vector2 at = InGraph(graph, 0.4f, 0.8f);
        V.Click(ui, at);
        ui.ProcessInput([V.Motion(at), V.Button(at, true)]);
        for (int i = 1; i <= 6; ++i)
        {
            ui.ProcessInput([V.Motion(at + new Vector2(i * 2, i))]);
            yield return 1;
        }
        ui.ProcessInput([V.Button(at + new Vector2(12, 6), false)]);
        yield return 2;
        SmallCurve width = shell.World.Read<Ribbon>(blade).WidthOverLife;
        Check(width.Points.Length == 3 && width.Points[1].Time > 0.42f && width.Points[1].Value < 0.8f && shell.History.UndoCount == steps + 1,
            "a point added and dragged there is one step", $"{width.Points.Length} points; {shell.History.UndoCount - steps} steps");
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-ribbon-card.png"));
        Key(shell, Keycode.Z, KeyModifiers.Ctrl);
        yield return 2;
        Check(shell.World.Read<Ribbon>(blade).WidthOverLife == new Ribbon().WidthOverLife && graph.Lines[0].Curve.Points.Length == 2, "and undone as one");

        // Eight points, and no more.
        for (int i = 1; i <= 7; ++i)
        {
            graph.AddPoint(i * 0.1f, 0.5f);
            yield return 1;
        }
        CurvePoint[] held = shell.World.Read<Ribbon>(blade).WidthOverLife.Points.ToArray();
        Check(held.Length == 8 && held[^1] == new CurvePoint(1, 0) && graph.Lines[0].Curve.Points.Length == 8 && graph.SelectedPoint < 0, "a ninth point isn't added", $"{held.Length}");
        for (int i = 1; i <= 7; ++i)
        {
            colors.AddStop(i * 0.1f);
        }
        yield return 1;
        Check(shell.World.Read<Ribbon>(blade).ColorOverLife.Stops.Length == 8 && colors.Ramp.Stops.Length == 8, "nor a ninth color", $"{colors.Ramp.Stops.Length}");

        // What it needs to show.
        Check(!Says(card, "A Ribbon"), "with a material, nothing's wrong with it");
        shell.World.Set(blade, new Ribbon { Material = AssetId.None, AnimationWindow = 7 });
        yield return 3;
        Check(Says(card, "A Ribbon needs a Material to show") && Says(card, "A Ribbon with an Animation Window needs an Animator on its entity or above it"), "without a material, or an Animator for its window, the card says so");
        shell.World.Set(blade, new Ribbon());

        // With several selected, a graph for each curve, changed on them all.
        Entity other = editing.Editor.Scene.Create("Other Blade", Entity.Null);
        editing.Editor.Scene.Add(other, new Ribbon { Width = 1 }, "Add Ribbon");
        shell.Selection.Set([blade, other]);
        yield return 5;
        card = inspector.Sections.Single(section => section.Component == typeof(Ribbon).FullName);
        FieldEditor field = card.Editors.Single(editor => editor.Field.Name == nameof(Ribbon.WidthOverLife));
        Check(card.Folds.Select(fold => fold.SectionName).SequenceEqual(["Over life", "Look"]) && !Visible(field), "several ribbons' card has the sections too");
        card.Folds[0].IsOpen = true;
        yield return 2;
        CurveGraph own = Find<CurveGraph>(field, _ => true)!;
        own.AddPoint(0.5f, 2);
        yield return 3;
        ScrollTo(card, own);
        yield return 3;
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-ribbons.png"));
        Check(!card.HasDrawer && shell.World.Read<Ribbon>(blade).WidthOverLife.Points.Length == 3 && shell.World.Read<Ribbon>(other).WidthOverLife.Points.Length == 3 && shell.World.Read<Ribbon>(other).Width == 1,
            "several ribbons' curve is changed together");
        own.AddPoint(0.7f, 5000);
        CurveGraph faint = Find<CurveGraph>(card.Editors.Single(editor => editor.Field.Name == nameof(Ribbon.OpacityOverLife)), _ => true)!;
        faint.AddPoint(0.5f, 3);
        yield return 2;
        Ribbon kept = shell.World.Read<Ribbon>(other);
        Check(kept.WidthOverLife.Points[2].Value == 1000 && kept.OpacityOverLife.Points[1].Value == 1, "and kept in its range", $"{kept.WidthOverLife.Points[2].Value}, {kept.OpacityOverLife.Points[1].Value}");

        // A prefab's: the curve changed is marked, and goes back from its name's menu.
        shell.World.Set(other, new Ribbon());
        shell.CreatePrefabsAt([other], shell.Project!.FileOf("Blade.crprefab"));
        yield return 5;
        other = shell.World.IsAlive(other) ? other : shell.Selection.Selected;
        shell.Selection.Selected = other;
        yield return 5;
        card = inspector.Sections.Single(section => section.Component == typeof(Ribbon).FullName);
        graph = Find<CurveGraph>(card, _ => true)!;
        life = card.Folds[0];
        bool unmarked = !life.IsMarked;
        shell.World.Set(other, new Ribbon { TextureLength = 3, Tint = new Vector4(1, 0, 0, 1) });
        yield return 3;
        Check(unmarked && !life.IsMarked && card.Folds[1].IsMarked, "a prefab's closed section is marked for a change in it");
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-ribbon-marked.png"));
        card.Folds[1].IsOpen = true;
        yield return 2;
        Check(!card.Folds[1].IsMarked, "and not once it's open, where the field is");
        shell.World.Set(other, new Ribbon());
        life.IsOpen = true;
        yield return 3;
        ScrollTo(card, graph);
        Label name = Find<Label>(graph, label => label.Text == "Width")!, second = Find<Label>(graph, label => label.Text == "Opacity")!;
        bool plain = !name.Classes.Contains("overridden");
        graph.Select(0);
        graph.AddPoint(0.5f, 0.9f);
        yield return 3;
        Check(plain && name.Classes.Contains("overridden") && !second.Classes.Contains("overridden"), "a prefab's curve is marked once it's changed");
        V.Save(shell.Main.Surface, Path.Combine(Folder, "particle-editor-ribbon-prefab.png"));
        ui.ProcessInput([V.Motion(V.Center(name)), V.RightButton(V.Center(name), true), V.RightButton(V.Center(name), false)]);
        yield return 3;
        MenuItem? revert = ui.Popups.Select(popup => Find<MenuItem>(popup, item => item.Title == "Revert")).FirstOrDefault(item => item is not null);
        Check(revert is not null, "its name's menu has Revert");
        if (revert is not null)
        {
            V.Click(revert.Root!, V.Center(revert));
        }
        yield return 3;
        Check(shell.World.Read<Ribbon>(other).WidthOverLife == new Ribbon().WidthOverLife && !name.Classes.Contains("overridden"), "which takes it back to the prefab's");
        shell.World.Destroy(other);
        shell.World.Set(blade, before);
        shell.Selection.Selected = blade;
        yield return 3;
    }

    private static bool Says(UIElement within, string text) => Find<Label>(within, label => label.Text.StartsWith(text, StringComparison.Ordinal)) is not null;

    private static void ScrollTo(UIElement from, UIElement to)
    {
        for (UIElement? at = from; at is not null; at = at.Parent)
        {
            if (at is ScrollView view)
            {
                view.ScrollIntoView(to.Bounds with { Height = to.Bounds.Height + 60 }); // and what's under it
                return;
            }
        }
    }

    private static ParticleEffectWorkspace? Tab(Shell shell, AssetId effect) =>
        shell.Workspaces.OfType<ParticleEffectWorkspace>().FirstOrDefault(tab => tab.Asset == effect);
}
