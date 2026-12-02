using System.Numerics;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Platform;
using Crucible.Scenes;
using Crucible.UI;
using H = Crucible.Editor.HierarchyChecks;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Editor;

/// <summary>
/// Multi-select checking itself (ADR 0149), for CTest's
/// launcher.jit.multi-select: run with the Diorama's project and
/// <c>--game-arg check-multi-select=&lt;folder&gt;</c>. On a copy of the
/// village: Ctrl and Shift clicks in the Hierarchy, its rows marked; Select
/// All; Delete, Duplicate, Copy and Paste on several, each one undo step;
/// the handles moving and turning several about their middle, and the
/// active one with the Active pivot; the Inspector's shared components, a
/// "—" where values differ, an edit to all of them, Add Component to all;
/// a box dragged in the viewport; several rows dragged onto another.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class MultiSelectChecks : GameSystem
{
    private const int ScancodeReturn = 40;

    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";
    private FrameContext? _context;

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-multi-select", out string? folder))
        {
            Enabled = false;
            return;
        }
        _folder = folder;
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
            ? $"MultiSelectChecks: all {_checks} checks passed"
            : $"MultiSelectChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        AssetChecks.OpenCopy(shell, Path.Combine(Path.GetFullPath(_folder), "multi-select-project"),
            Path.Combine("Assets", "Scenes", "Village.crscene"));
        shell.RestoreLayout(null);
        shell.Pivot = PivotMode.Center;
        yield return 3;
        HierarchyPanel hierarchy = shell.Main.DockSpace.Panels.OfType<HierarchyPanel>().Single();
        InspectorPanel inspector = shell.Main.DockSpace.Panels.OfType<InspectorPanel>().Single();
        ViewportPanel viewport = shell.Main.DockSpace.Panels.OfType<ViewportPanel>().Single();
        TreeView tree = hierarchy.Tree;
        UIRoot root = shell.Main.Root;
        World world = _context!.World;
        Selection selection = shell.Selection;
        ulong[] tops = [.. Enumerable.Range(0, tree.RowCount).Select(tree.RowNode)];
        Entity[] houses = [.. tops.Select(EntityOf).Where(entity => shell.LabelOf(entity) == "House")];
        Check(tops.Length >= 6 && houses.Length >= 2, "the village has houses", $"{tops.Length} rows, {houses.Length} houses");
        if (houses.Length < 2)
        {
            yield break;
        }
        Entity first = houses[0], second = houses[1];

        // The Hierarchy: a click, Ctrl+click adding and taking out, Shift+click a range.
        ClickRow(root, tree, tops[0]);
        yield return 2;
        ClickRow(root, tree, tops[2], KeyModifiers.Ctrl);
        yield return 2;
        Check(Values(selection) == $"{tops[0]},{tops[2]}" && selection.Selected.Value == tops[2],
            "Ctrl+click adds a row, the active last", Values(selection));
        Check(Marked(tree) == $"{tops[0]},{tops[2]}", "both rows are marked", Marked(tree));
        ClickRow(root, tree, tops[2], KeyModifiers.Ctrl);
        yield return 2;
        Check(Values(selection) == $"{tops[0]}", "Ctrl+click again takes it out", Values(selection));
        ClickRow(root, tree, tops[0]); // the range starts at the last row clicked
        yield return 2;
        ClickRow(root, tree, tops[3], KeyModifiers.Shift);
        yield return 2;
        Check(Values(selection) == string.Join(",", tops.Take(4)), "Shift+click selects the rows between", Values(selection));
        ClickRow(root, tree, tops[1]);
        yield return 2;
        Check(Values(selection) == $"{tops[1]}", "a click on one of several selects just it", Values(selection));

        // Select All: the top-level entities.
        shell.Commands.Find("Edit.SelectAll")!.Execute();
        yield return 2;
        Check(selection.Count == RootOrder.RootsOf(world).Count && selection.Count == tops.Length, "Select All selects every top-level entity",
            selection.Count.ToString());
        Check(Marked(tree) == string.Join(",", tops), "every row is marked");

        // Delete on several: one step to undo.
        ulong firstId = SceneIds.IdOf(world, first), secondId = SceneIds.IdOf(world, second);
        selection.Set([first, second]);
        int undos = shell.History.UndoCount;
        shell.Commands.Find("Edit.Delete")!.Execute();
        yield return 2;
        Check(!world.IsAlive(first) && !world.IsAlive(second) && selection.Count == 0, "Delete deletes them all");
        Check(shell.History.UndoCount == undos + 1, "as one step", shell.History.UndoCount.ToString());
        shell.Undo();
        yield return 2;
        first = SceneIds.Find(world, firstId);
        second = SceneIds.Find(world, secondId);
        Check(!first.IsNull && !second.IsNull, "one undo brings both back");

        // Duplicate and Copy, Paste: a copy of each, selected, one step.
        int count = HouseCount(shell, tree);
        selection.Set([first, second]);
        shell.Commands.Find("Edit.Duplicate")!.Execute();
        yield return 2;
        Check(HouseCount(shell, tree) == count + 2 && selection.Count == 2 && !selection.Contains(first) && !selection.Contains(second),
            "Duplicate copies each, the copies selected", HouseCount(shell, tree).ToString());
        shell.Undo();
        yield return 2;
        Check(HouseCount(shell, tree) == count, "one undo takes both copies away");
        selection.Set([first, second]);
        shell.Commands.Find("Edit.Copy")!.Execute();
        shell.Commands.Find("Edit.Paste")!.Execute();
        yield return 2;
        Check(HouseCount(shell, tree) == count + 2 && selection.Count == 2, "Paste makes a copy of each, selected",
            HouseCount(shell, tree).ToString());
        shell.Undo();
        yield return 2;
        Check(HouseCount(shell, tree) == count, "one undo takes both away");

        // The handles: their middle with Center; moved, all move; turned, each turns about it.
        selection.Set([first, second]);
        Vector3 a = Position(world, first), b = Position(world, second), middle = (a + b) / 2;
        Matrix4x4? pivot = shell.SelectedTransform();
        Check(pivot is { } p && Vector3.Distance(p.Translation, middle) < 1e-3f, "Center puts the handles in their middle",
            pivot?.Translation.ToString() ?? "none");
        Matrix4x4 start = pivot ?? Matrix4x4.Identity;
        undos = shell.History.UndoCount;
        shell.BeginHandleDrag();
        shell.History.BeginGroup("Move");
        for (int i = 1; i <= 3; ++i)
        {
            shell.SetSelectedTransform(start * Matrix4x4.CreateTranslation(i, 0, 0));
        }
        shell.History.EndGroup();
        shell.EndHandleDrag();
        Check(Vector3.Distance(Position(world, first), a + Vector3.UnitX * 3) < 1e-3f &&
              Vector3.Distance(Position(world, second), b + Vector3.UnitX * 3) < 1e-3f, "a move moves them all by as much");
        shell.Undo();
        yield return 2;
        Check(Vector3.Distance(Position(world, first), a) < 1e-3f && Vector3.Distance(Position(world, second), b) < 1e-3f &&
              shell.History.UndoCount == undos, "and undoes in one step");
        shell.BeginHandleDrag();
        shell.History.BeginGroup("Rotate");
        shell.SetSelectedTransform(Matrix4x4.CreateRotationY(MathF.PI) * start);
        shell.History.EndGroup();
        shell.EndHandleDrag();
        Vector3 turned = Position(world, first), across = new(2 * middle.X - a.X, a.Y, 2 * middle.Z - a.Z);
        Check(Vector3.Distance(turned, across) < 1e-2f, "a turn turns each about their middle", $"{turned} for {across}");
        shell.Undo();
        yield return 2;
        shell.Pivot = PivotMode.Active;
        Check(shell.SelectedTransform() is { } active && Vector3.Distance(active.Translation, b) < 1e-3f,
            "Active puts the handles on the last picked");
        Check(shell.Settings.Pivot == PivotMode.Active, "the pivot is kept in the settings");
        shell.Pivot = PivotMode.Center;

        // The Inspector: shared components; a "—" where values differ; an edit to all, each keeping the rest.
        Entity camera = shell.Create(Entity.Null, "Camera", twoD: false, new Crucible.Render.Camera());
        selection.Set([camera, first]);
        yield return 2;
        string[] shown = [.. inspector.Sections.Select(section => section.Component)];
        Check(inspector.Entities.Count == 2 && shown.Any(name => name.EndsWith(".LocalTransform", StringComparison.Ordinal)) &&
              !shown.Any(name => name.EndsWith(".Camera", StringComparison.Ordinal)),
            "only the components both have are shown", string.Join(", ", shown));
        shell.Undo(); // the camera
        selection.Set([first, second]);
        yield return 2;
        FieldEditor? position = inspector.Sections.FirstOrDefault(section => section.Component.EndsWith(".LocalTransform", StringComparison.Ordinal))
            ?.Editors.FirstOrDefault(editor => editor.Field.Name == "Position");
        Check(position is { IsMixed: true }, "a field whose values differ is mixed");
        NumberField[] numbers = position is null ? [] : [.. H.Descendants(position).OfType<NumberField>()];
        Check(numbers.Length == 3 && (a.X == b.X || numbers[0].Text == "—"), "a number that differs shows —",
            string.Join(" ", numbers.Select(number => number.Text)));
        if (numbers.Length == 3)
        {
            V.Click(root, V.Center(numbers[1]));
            yield return 1;
            H.Type(root, "2.5");
            H.Send(root, H.KeyDown(ScancodeReturn, Keycode.Return));
            yield return 2;
            Vector3 one = Position(world, first), two = Position(world, second);
            Check(MathF.Abs(one.Y - 2.5f) < 1e-4f && MathF.Abs(two.Y - 2.5f) < 1e-4f && one.X == a.X && two.X == b.X,
                "typing a number sets it in each, the others kept", $"{one} {two}");
            shell.Undo();
            yield return 2;
            Check(Vector3.Distance(Position(world, first), a) < 1e-4f && Vector3.Distance(Position(world, second), b) < 1e-4f,
                "one undo puts them all back");
            // A "—" number typed as the active one's value: they all take it.
            V.Click(root, V.Center(numbers[0]));
            yield return 1;
            H.Type(root, b.X.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            H.Send(root, H.KeyDown(ScancodeReturn, Keycode.Return));
            yield return 2;
            Check(MathF.Abs(Position(world, first).X - b.X) < 1e-4f, "a mixed number set to the active one's value sets them all",
                Position(world, first).ToString());
            shell.Undo();
            yield return 2;
        }

        // Add Component: to each that hasn't it, one step.
        undos = shell.History.UndoCount;
        inspector.ShowAddMenu();
        yield return 2;
        ComponentPicker? picker = inspector.Picker;
        ComponentPicker.Choice? light = picker?.Shown.FirstOrDefault(choice => choice?.Title == "Point Light");
        Check(picker is { IsOpen: true } && light is not null, "Add Component offers a point light");
        if (picker is not null && light is not null)
        {
            picker.Pick(light);
            yield return 2;
            ComponentId pointLight = Components.Of<Crucible.Render.PointLight>();
            Check(world.Has(first, pointLight) && world.Has(second, pointLight) && shell.History.UndoCount == undos + 1,
                "it's added to them all, as one step");
            shell.Undo();
            yield return 2;
            Check(!world.Has(first, pointLight) && !world.Has(second, pointLight), "and one undo takes it off them all");
        }

        // A box dragged in the viewport: the top-level entities whose places are inside it.
        selection.Clear();
        yield return 2;
        SceneView view = viewport.View;
        Vector2 corner = new(view.Bounds.X, view.Bounds.Y), size = view.ActualSize;
        Vector2 from = corner + size * 0.1f, to = corner + size * 0.9f;
        int inside = RootOrder.RootsOf(world).Count(entity => world.Has(entity, Components.Of<LocalTransform>()) &&
            view.Camera.Project(world.ComputeWorldTransform(entity).Translation, size) is { } at &&
            at.X >= size.X * 0.1f && at.Y >= size.Y * 0.1f && at.X <= size.X * 0.9f && at.Y <= size.Y * 0.9f);
        H.Send(root, V.Motion(from), V.Button(from, true), V.Motion(from + new Vector2(10, 10)), V.Motion(to));
        yield return 1;
        H.Send(root, V.Button(to, false));
        yield return 2;
        Check(inside > 0 && selection.Count == inside, "a box selects what's in it", $"{selection.Count} of {inside}");
        int boxed = selection.Count;
        Vector2 small = corner + size * 0.02f;
        H.Send(root, Held(V.Motion(small), KeyModifiers.Ctrl), Held(V.Button(small, true), KeyModifiers.Ctrl),
            Held(V.Motion(small + new Vector2(6, 6)), KeyModifiers.Ctrl), Held(V.Button(small + new Vector2(6, 6), false), KeyModifiers.Ctrl));
        yield return 2;
        Check(selection.Count == boxed, "Ctrl+box adds to it (here, nothing)", selection.Count.ToString());
        H.Send(root, V.Motion(small), V.Button(small, true), V.Motion(small + new Vector2(6, 6)), V.Button(small + new Vector2(6, 6), false));
        yield return 2;
        Check(selection.Count == 0, "a box around nothing selects nothing", selection.Count.ToString());

        // Several rows dragged onto another: all under it, one step.
        Entity target = EntityOf(tops[^1]);
        selection.Set([first, second]);
        yield return 2;
        undos = shell.History.UndoCount;
        Vector2 grab = V.Center(H.RowItem(tree, first.Value));
        Vector2 drop = V.Center(H.RowItem(tree, target.Value));
        H.Send(root, V.Motion(grab), V.Button(grab, true), V.Motion(grab + new Vector2(0, 8)), V.Motion(drop));
        yield return 1;
        drop = V.Center(H.RowItem(tree, target.Value));
        H.Send(root, V.Motion(drop), V.Button(drop, false));
        yield return 2;
        Check(world.ParentOf(first).Value == target.Value && world.ParentOf(second).Value == target.Value,
            "dragging one of several rows moves them all");
        Check(shell.History.UndoCount == undos + 1 && selection.Count == 2, "as one step, still selected");
        shell.Undo();
        yield return 2;
        Check(world.ParentOf(first).IsNull && world.ParentOf(second).IsNull, "one undo puts them back");
    }

    private static Entity EntityOf(ulong node) => new() { Value = node };

    private static Vector3 Position(World world, Entity entity) => world.Read<LocalTransform>(entity).Position;

    private static string Values(Selection selection) => string.Join(",", selection.All.Select(entity => entity.Value));

    private static int HouseCount(Shell shell, TreeView tree) =>
        Enumerable.Range(0, tree.RowCount).Count(i => tree.RowDepth(i) == 0 && shell.LabelOf(EntityOf(tree.RowNode(i))) == "House");

    // Rows marked selected, in order.
    private static string Marked(TreeView tree) =>
        string.Join(",", Enumerable.Range(0, tree.RowCount).Select(tree.RowNode)
            .Where(node => tree.RowOf(node)?.Parent is { } item && item.Classes.Contains("selected")));

    private static InputEvent Held(InputEvent input, KeyModifiers held)
    {
        input.Modifiers = (uint)held;
        return input;
    }

    private static void ClickRow(UIRoot root, TreeView tree, ulong node, KeyModifiers held = KeyModifiers.None)
    {
        Vector2 at = V.Center(H.RowItem(tree, node));
        H.Send(root, Held(V.Motion(at), held), Held(V.Button(at, true), held), Held(V.Button(at, false), held));
    }

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"MultiSelectChecks: FAILED: {what} {detail}");
        }
    }
}
