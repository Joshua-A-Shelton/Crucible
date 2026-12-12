using Crucible.Ecs;
using Crucible.Editor;
using Crucible.Loop;
using Crucible.Scenes;
using Crucible.UI;
using H = Crucible.Editor.HierarchyChecks;

namespace Crucible.Physics2D.Editor;

/// <summary>
/// The Physics2D plugin checking itself (ADR 0159), for CTest's
/// launcher.jit.physics2d: run with the Walker's project and
/// <c>--game-arg check-physics2d=&lt;folder&gt;</c>. On a copy of the project
/// (in the folder), in an empty scene: a RigidBody2D without a 2D collider, and an
/// entity with two, are warned about on their cards; a Static body's Mass
/// isn't shown; and in play, the Physics2D scene's bodies fall. Shipped
/// beside the official plugin Physics2D.
/// </summary>
internal sealed class Physics2DChecks : OfficialPluginChecks
{
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";

    public override void Start(Shell shell, FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-physics2d", out string? folder))
        {
            return;
        }
        _folder = folder;
        _script = Script().GetEnumerator();
        _wait = 3;
    }

    public override void Run(Shell shell, FrameContext context)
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
            ? $"Physics2DChecks: all {_checks} checks passed"
            : $"Physics2DChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        string source = Path.GetDirectoryName(AssetChecks.SourceProjectFile(shell)) ?? "";
        string copy = Path.Combine(Path.GetFullPath(_folder), "physics2d-project");
        if (Directory.Exists(copy))
        {
            Directory.Delete(copy, recursive: true);
        }
        AssetChecks.CopyProject(source, copy, AssetChecks.IsWarm(shell));
        // An empty scene to add to.
        string empty = Path.Combine(copy, "Assets", "Scenes", "Empty.crscene");
        File.WriteAllText(empty, """{ "$guid": "0c4e1a52-0164-4b7e-9d61-0e4a5c2f1b95", "Entities": [] }""");
        shell.OpenProject(Path.Combine(copy, Path.GetFileName(AssetChecks.SourceProjectFile(shell))));
        yield return 3;
        shell.OpenScene(empty);
        yield return 3;
        World world = shell.World;

        // A body needs a collider; an entity has one (ADR 0157's, in 2D).
        Entity body = shell.CreateForExtension("Body", Entity.Null);
        shell.AddComponent(body, typeof(RigidBody2D).FullName!);
        Check(shell.WarningsOf(body, typeof(RigidBody2D)).SequenceEqual(["A RigidBody2D needs a 2D collider on its entity"]),
            "a RigidBody2D without a collider is warned about", string.Join(" | ", shell.WarningsOf(body, typeof(RigidBody2D))));
        shell.AddComponent(body, typeof(BoxCollider2D).FullName!);
        Check(shell.WarningsOf(body, typeof(RigidBody2D)).Count == 0 && shell.WarningsOf(body, typeof(BoxCollider2D)).Count == 0,
            "with a collider, nothing is");
        shell.AddComponent(body, typeof(CircleCollider2D).FullName!);
        const string twice = "This entity has more than one 2D collider; physics uses the BoxCollider2D";
        Check(shell.WarningsOf(body, typeof(BoxCollider2D)).SequenceEqual([twice]) &&
              shell.WarningsOf(body, typeof(CircleCollider2D)).SequenceEqual([twice]),
            "with two, each says which physics uses", string.Join(" | ", shell.WarningsOf(body, typeof(CircleCollider2D))));
        shell.Selection.Selected = body;
        yield return 3;
        InspectorPanel inspector = shell.Main.DockSpace.Panels.OfType<InspectorPanel>().Single();
        Check(Texts(inspector).Contains(twice), "on their cards", string.Join(" | ", Texts(inspector)));
        FieldEditor? mass = H.Descendants(inspector).OfType<FieldEditor>().FirstOrDefault(editor => editor.Field.Name == "Mass");
        Check(mass is { Visibility: Visibility.Visible }, "a Dynamic body's Mass is shown");
        world.Get<RigidBody2D>(body).Kind = Crucible.Physics.BodyKind.Static;
        yield return 2;
        mass = H.Descendants(inspector).OfType<FieldEditor>().FirstOrDefault(editor => editor.Field.Name == "Mass");
        Check(mass is { Visibility: Visibility.Collapsed }, "a Static body's isn't");

        // In play, the Physics2D scene's bodies fall onto its ground.
        shell.OpenScene(Path.Combine(copy, "Assets", "Scenes", "Physics2D.crscene"));
        yield return 3;
        world = shell.World;
        World scene = world;
        Entity faller = SceneIds.Of(world).Entities
            .Where(found => scene.Has(found, Components.Of<RigidBody2D>()) &&
                            scene.Get<RigidBody2D>(found).Kind == Crucible.Physics.BodyKind.Dynamic)
            .OrderByDescending(found => scene.Read<Transform2D>(found).Position.Y)
            .FirstOrDefault();
        Check(!faller.IsNull, "the Physics2D scene has a dynamic body (the highest is watched)");
        if (faller.IsNull)
        {
            yield break;
        }
        float before = world.Read<Transform2D>(faller).Position.Y;
        shell.Play();
        float after = before;
        long started = Environment.TickCount64;
        while (after > before - 1 && world.IsAlive(faller) && Environment.TickCount64 - started < 20000)
        {
            yield return 1;
            after = world.Read<Transform2D>(faller).Position.Y;
        }
        Check(after <= before - 1, "it falls in play", $"{before} {after}");
        shell.Stop();
        yield return 2;
    }

    private static string[] Texts(UIElement root) =>
        [.. H.Descendants(root).OfType<Label>().Where(label => label.Visibility == Visibility.Visible).Select(label => label.Text)];

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"Physics2DChecks: FAILED: {what} {detail}");
        }
    }
}
