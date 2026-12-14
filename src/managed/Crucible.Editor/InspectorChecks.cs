using System.Numerics;
using System.Text.Json.Nodes;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Platform;
using Crucible.Scenes;
using Crucible.Serialization;
using Crucible.UI;
using H = Crucible.Editor.HierarchyChecks;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Editor;

/// <summary>
/// The inspector checking itself headless (ADR 0069), for CTest's
/// launcher.jit.inspector: run with a project and scene (the Diorama's
/// village), <c>--game-arg check-inspector=&lt;file.png&gt;</c>, and a settings
/// file of its own. A house's sections and values show; a typed number and a
/// scrubbed one each change the scene and undo as one step; a rotation shows
/// as degrees; an enum's drop-down sets it; a part of an instance is marked
/// overridden once edited, and Revert puts the prefab's value back;
/// components are added and removed. The window is captured with an edited
/// part of a house selected.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class InspectorChecks : GameSystem
{
    private const int ScancodeReturn = 40;

    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _capture = "";
    private FrameContext? _context;

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-inspector", out string? capture))
        {
            Enabled = false;
            return;
        }
        _capture = capture;
        _context = context;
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
            ? $"InspectorChecks: all {_checks} checks passed"
            : $"InspectorChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        AssetChecks.OpenCopy(shell, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_capture))!, "inspector-project"),
            Path.Combine("Assets", "Scenes", "Village.crscene"));
        shell.RestoreLayout(null);
        yield return 3;
        InspectorPanel inspector = shell.Main.DockSpace.Panels.OfType<InspectorPanel>().Single();
        UIRoot root = shell.Main.Root;
        World world = _context!.World;
        Check(inspector.Sections.Count == 0, "nothing selected, no sections");

        // A house: its transform's section, with its position in the fields.
        // A top-level house: a prefab instance's root (its model's own "House" node is inside it).
        Entity house = RootOrder.RootsOf(world).First(entity => shell.LabelOf(entity) == "House");
        shell.Selection.Selected = house;
        yield return 2;
        ComponentSection? transform = inspector.Sections.FirstOrDefault(section => section.Component == typeof(LocalTransform).FullName);
        Check(transform is not null, "the house's transform has a section",
            string.Join(",", inspector.Sections.Select(section => section.Component)));
        if (transform is null)
        {
            yield break;
        }
        Check(string.Join(",", transform.Editors.Select(editor => editor.Field.Name)) == "Position,Rotation,Scale",
            "its fields are listed in order");
        Vector3 start = world.Read<LocalTransform>(house).Position;
        NumberField[] position = [.. Numbers(transform.Editors[0])];
        Check(position.Length == 3 && Math.Abs(position[0].Value - start.X) < 1e-3, "the position shows",
            $"{position.FirstOrDefault()?.Value} vs {start.X}");
        Check(transform.Editors[0].IsOverridden, "an instance's root position differs from its prefab");
        // Icons (ADR 0131): the house (an instance, its meshes inside it) shows a
        // prefab's; a camera its own; its transform's header its own.
        Check(shell.IconOf(house) == Shell.PrefabIcon, "an instance's row shows a prefab's icon", shell.IconOf(house));
        Entity camera0 = RootOrder.RootsOf(world).First(entity => world.Has(entity, Components.Of<Crucible.Render.Camera>()));
        Check(shell.IconOf(camera0) == "video", "a camera's row shows a camera's", shell.IconOf(camera0));
        Check(H.Descendants(transform).OfType<Icon>().Any(icon => icon.Classes.Contains("entity-icon") &&
                                                                  icon.Glyph == EditorIcons.Glyph("move-3d")),
            "its transform's header shows its icon");

        // Typed: Enter sets it, one undo step puts it back.
        int steps = shell.History.UndoCount;
        position[0].Focus();
        position[0].SelectAll();
        H.Type(root, "3.5");
        H.Send(root, H.KeyDown(ScancodeReturn, Keycode.Return));
        yield return 2;
        Check(Math.Abs(world.Read<LocalTransform>(house).Position.X - 3.5f) < 1e-4f, "a typed number sets the field",
            world.Read<LocalTransform>(house).Position.ToString());
        Check(shell.History.UndoCount == steps + 1, "as one step");
        shell.Undo();
        yield return 2;
        Check(Vector3.Distance(world.Read<LocalTransform>(house).Position, start) < 1e-4f, "undo puts it back");

        // Scrubbed: a drag across the Y field moves it, and undoes in one step.
        Vector2 at = V.Center(position[1]);
        steps = shell.History.UndoCount;
        H.Send(root, V.Motion(at), V.Button(at, true), V.Motion(at + new Vector2(12, 0)), V.Motion(at + new Vector2(40, 0)),
            V.Button(at + new Vector2(40, 0), false));
        yield return 2;
        float scrubbed = world.Read<LocalTransform>(house).Position.Y - start.Y;
        Check(scrubbed > 0.01f, "a drag scrubs the number", scrubbed.ToString());
        Check(shell.History.UndoCount == steps + 1, "the drag is one step", (shell.History.UndoCount - steps).ToString());
        shell.Undo();
        yield return 2;
        Check(Vector3.Distance(world.Read<LocalTransform>(house).Position, start) < 1e-4f, "and undoes at once");

        // Rotation in degrees: 90 typed into Y turns it a quarter around Y.
        NumberField[] angles = [.. Numbers(transform.Editors[1])];
        Check(angles.Length == 3, "a rotation shows three angles");
        angles[1].Focus();
        angles[1].SelectAll();
        H.Type(root, "90");
        H.Send(root, H.KeyDown(ScancodeReturn, Keycode.Return));
        yield return 2;
        Vector3 forward = Vector3.Transform(Vector3.UnitZ, world.Read<LocalTransform>(house).Rotation);
        Check(Vector3.Distance(forward, Vector3.UnitX) < 1e-3f, "90 degrees around Y turns +Z to +X", forward.ToString());
        Check(Math.Abs(FieldEditor.EulerDegrees(world.Read<LocalTransform>(house).Rotation).Y - 90) < 1e-2f,
            "and reads back as 90");
        shell.Undo();
        yield return 2;

        // A part of the house: the same as its prefab until edited; Revert puts the prefab's value back.
        Entity part = SceneIds.ChildrenOf(world, house).FirstOrDefault();
        Check(!part.IsNull, "the house has parts");
        shell.Selection.Selected = part;
        yield return 2;
        transform = inspector.Sections.First(section => section.Component == typeof(LocalTransform).FullName);
        Check(!transform.Editors[0].IsOverridden, "an unedited part matches its prefab");
        Vector3 partStart = world.Read<LocalTransform>(part).Position;
        shell.SetComponent(part, typeof(LocalTransform).FullName!,
            JsonNode.Parse($"{{\"Position\":[{partStart.X + 1},{partStart.Y},{partStart.Z}],\"Rotation\":[0,0,0,1],\"Scale\":[1,1,1]}}"),
            "Edit Position");
        yield return 2;
        Check(transform.Editors[0].IsOverridden, "an edited part is marked overridden");
        V.Save(shell.Main.Surface, _capture);
        transform.Revert("Position");
        yield return 2;
        Check(!transform.Editors[0].IsOverridden &&
              Vector3.Distance(world.Read<LocalTransform>(part).Position, partStart) < 1e-4f, "Revert puts the prefab's back");

        // A vector's numbers are labelled by axis; Transform's rotation P, Y, R, the tooltip saying which way is positive.
        static Label[] Axes(FieldEditor editor) =>
            [.. editor.Controls.SelectMany(control => H.Descendants(control)).OfType<Label>().Where(label => label.Classes.Contains("axis-label"))];
        Label[] positionAxes = Axes(transform.Editors.First(editor => editor.Field.Name == "Position"));
        Label[] rotation = Axes(transform.Editors.First(editor => editor.Field.Name == "Rotation"));
        Check(positionAxes.Select(label => label.Text).SequenceEqual(["X", "Y", "Z"]), "a position's numbers are labelled X, Y, Z",
            string.Join(", ", positionAxes.Select(label => label.Text)));
        Check(rotation.Select(label => label.Text).SequenceEqual(["P", "Y", "R"]) &&
              rotation.All(label => label.ToolTip.StartsWith("Pitch: positive tips the nose down", StringComparison.Ordinal)),
            "Transform's rotation is labelled P, Y, R, the tooltip saying which way each turns", string.Join(", ", rotation.Select(label => label.Text)));

        // Long field names stay in their column: none reaches the controls beside it.
        Entity spot = SceneIds.Of(world).Entities.FirstOrDefault(entity => world.Has(entity, Components.Of<Crucible.Render.SpotLight>()));
        Check(!spot.IsNull, "the village has a spot light");
        shell.Selection.Selected = spot;
        yield return 3;
        foreach (FieldEditor editor in inspector.Sections.SelectMany(section => section.Editors))
        {
            UIElement name = H.Descendants(editor).OfType<Label>().First();
            float controls = editor.Controls.Select(control => control.Bounds.Left).DefaultIfEmpty(float.MaxValue).Min();
            Check(name.Bounds.Right <= controls + 0.5f, "a field's name stays left of its controls",
                $"{editor.Field.Name}: {name.Bounds.Right} > {controls}");
            UIElement[] row = [.. editor.Controls];
            for (int i = 0; i < row.Length; ++i)
            {
                for (int j = i + 1; j < row.Length; ++j)
                {
                    Check(!row[i].Bounds.IntersectsWith(row[j].Bounds), "a field's controls don't overlap",
                        $"{editor.Field.Name}: {row[i].GetType().Name} {row[i].Bounds} and {row[j].GetType().Name} {row[j].Bounds}");
                }
            }
        }
        // [Range] is a slider; [Limits] (a mass, an audio distance) keeps its bounds without one.
        Check(inspector.Sections.SelectMany(section => section.Editors).FirstOrDefault(editor => editor.Field.Name == "InnerConeAngle") is { } cone &&
              cone.Controls.SelectMany(control => H.Descendants(control).Prepend(control)).OfType<Slider>().Any(),
            "a [Range] field has a slider");
        SerializedField? Saved(string component, string field) =>
            SavedComponents.Find(component)?.Fields.FirstOrDefault(each => each.Name == field);
        Check(Saved("Crucible.Audio.AudioSource", "MinDistance") is { HasRange: true, ShowsSlider: false } &&
              Saved("Crucible.Audio.AudioSource", "MaxDistance") is { HasRange: true, ShowsSlider: false, Max: 1000 } &&
              Saved("Crucible.Render.SpotLight", "InnerConeAngle") is { ShowsSlider: true },
            "the audio distances are limited without sliders; a [Range] field keeps its slider");
        V.Save(shell.Main.Surface, Path.ChangeExtension(_capture, ".spot.png"));

        // Components added and removed, each undoable; an enum set from its drop-down.
        Entity empty = shell.CreateEmpty(Entity.Null);
        yield return 2;
        string camera = typeof(Crucible.Render.Camera).FullName!;
        shell.AddComponent(empty, camera);
        yield return 2;
        ComponentSection? cameraSection = inspector.Sections.FirstOrDefault(section => section.Component == camera);
        Check(cameraSection is not null, "Add Component adds a section");
        if (cameraSection is not null)
        {
            ComboBox? projection = cameraSection.Editors[0].Controls.OfType<ComboBox>().FirstOrDefault();
            Check(projection is not null && projection.Options.Count >= 2, "an enum is a drop-down");
            if (projection is not null)
            {
                projection.SelectedIndex = 1;
                yield return 2;
                Check(world.Read<Crucible.Render.Camera>(empty).Projection.ToString() == projection.Options[1],
                    "choosing sets it", world.Read<Crucible.Render.Camera>(empty).Projection.ToString());
            }
        }
        shell.RemoveComponent(empty, camera);
        yield return 2;
        Check(!world.Has(empty, Components.Of<Crucible.Render.Camera>()) &&
              inspector.Sections.All(section => section.Component != camera), "Remove Component removes it");
        shell.Undo();
        yield return 2;
        Check(world.Has(empty, Components.Of<Crucible.Render.Camera>()), "undoing Remove brings it back");

        // Add Component's dialog (ADR 0127): grouped, searched, picked with the keys.
        shell.Selection.Selected = empty;
        yield return 2;
        UIRoot ui = shell.Main.Root;
        V.Click(ui, V.Center(inspector.AddButton));
        yield return 2;
        ComponentPicker? picker = inspector.Picker;
        Check(picker is { IsOpen: true } && picker.Search.IsFocused, "Add Component opens its dialog, the search focused");
        if (picker is null)
        {
            yield break;
        }
        yield return 2;
        V.Save(shell.Main.Surface, Path.ChangeExtension(_capture, ".add-component.png"));
        string[] groups = [.. picker.Shown.Select((choice, i) => (choice, i)).Where(row => row.choice is null)
            .Select(row => picker.ShownGroups[row.i])];
        Check(groups.Contains("Physics") && groups.Contains("Physics/2D") && groups.Contains("2D/Lights") &&
              groups.SequenceEqual(groups.Order(StringComparer.Ordinal)),
            "its components grouped by category, groups inside groups", string.Join(", ", groups));
        Check(picker.Shown.FirstOrDefault(choice => choice?.Title == "Spot Light")?.Icon == "flashlight", "each with its icon (ADR 0131)");
        // A group folds shut, what's inside it with it, and opens again; remembered per person.
        picker.Fold("Physics");
        yield return 1;
        Check(!picker.ShownGroups.Any(group => group.StartsWith("Physics/", StringComparison.Ordinal)) &&
              picker.Shown.All(choice => choice?.Title != "Rigid Body") && shell.Settings.CollapsedCategories.Contains("Physics"),
            "a folded group hides what's inside it, remembered");
        picker.Fold("Physics");
        yield return 1;
        Check(picker.Shown.Any(choice => choice?.Title == "Rigid Body 2D") && shell.Settings.CollapsedCategories.Count == 0,
            "and opens again");
        Check(picker.Shown.All(choice => choice is null || choice.Name != camera), "without the ones it has");
        Check(picker.Shown.FirstOrDefault(choice => choice?.Title == "Rigid Body 2D")?.Description.Length > 0, "each with its description");
        picker.Search.Text = "spot";
        yield return 1;
        Check(picker.Shown.All(choice => choice is not null) &&
              picker.Shown.Select(choice => choice!.Title).SequenceEqual(["Spot Light", "Spot Light 2D"]),
            "typing filters across the groups", string.Join(", ", picker.Shown.Select(choice => choice?.Title)));
        H.Send(ui, H.KeyDown(40, Keycode.Return));
        yield return 2;
        Check(!picker.IsOpen && world.Has(empty, Components.Of<Crucible.Render.SpotLight>()), "Enter adds the first and closes it");
        V.Click(ui, V.Center(inspector.AddButton));
        yield return 2;
        H.Send(ui, H.KeyDown(41, Keycode.Escape));
        yield return 1;
        Check(inspector.Picker is { IsOpen: false }, "Escape closes it");
    }

    private static IEnumerable<NumberField> Numbers(FieldEditor editor) =>
        editor.Controls.SelectMany(control => H.Descendants(control).Prepend(control)).OfType<NumberField>();

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"InspectorChecks: FAILED: {what} {detail}");
        }
    }
}
