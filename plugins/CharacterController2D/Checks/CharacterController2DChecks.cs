using Crucible.Ecs;
using Crucible.Physics;
using Crucible.Editor;
using Crucible.Loop;
using Crucible.UI;
using H = Crucible.Editor.HierarchyChecks;

namespace Crucible.Physics2D.Editor;

/// <summary>
/// The CharacterController2D plugin checking itself (ADR 0159), for CTest's
/// launcher.jit.character-controller-2d: run with the Walker's project and
/// <c>--game-arg check-character-controller-2d=&lt;folder&gt;</c>. On a copy
/// of the project (in the folder): a scene saved with the old controller (its
/// own size and layers) opens with them in its CapsuleCollider2D and
/// Kinematic RigidBody2D; adding a controller adds what it requires, in one
/// undo step, leaving a capsule the entity has alone; those can't be removed
/// while it's there, and the body's Kind is held at Kinematic; and in play,
/// a character whose body was made Dynamic in code is warned about in the
/// Log. Shipped beside the official plugin CharacterController2D.
/// </summary>
internal sealed class CharacterController2DChecks : OfficialPluginChecks
{
    private const string Controller = "Crucible.Physics2D.CharacterController2D";
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";

    public override void Start(Shell shell, FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-character-controller-2d", out string? folder))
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
            ? $"CharacterController2DChecks: all {_checks} checks passed"
            : $"CharacterController2DChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        string source = Path.GetDirectoryName(AssetChecks.SourceProjectFile(shell)) ?? "";
        string copy = Path.Combine(Path.GetFullPath(_folder), "character-controller-2d-project");
        if (Directory.Exists(copy))
        {
            Directory.Delete(copy, recursive: true);
        }
        AssetChecks.CopyProject(source, copy, AssetChecks.IsWarm(shell));
        // A scene from before ADR 0159: the controller had its own size and layers.
        string old = Path.Combine(copy, "Assets", "Scenes", "OldCharacter2D.crscene");
        File.WriteAllText(old, """
            {
              "$guid": "7c0a3b52-0159-4b7e-9d61-0e4a5c2f1b94",
              "Entities": [
                {
                  "Id": "1c0c0c0c0c0c0c01",
                  "Components": {
                    "Crucible.Scenes.Transform2D": { "Position": [0, 0], "Angle": 0, "Scale": [1, 1], "Depth": 0 },
                    "Crucible.Physics2D.CharacterController2D": {
                      "Radius": 0.3, "Height": 1.0, "StepHeight": 0.3, "SlopeLimit": 0.785,
                      "Layers": 2, "Mask": 5, "GravityScale": 1, "StepSmoothing": 0.1
                    }
                  }
                }
              ]
            }
            """);
        shell.OpenProject(Path.Combine(copy, Path.GetFileName(AssetChecks.SourceProjectFile(shell))));
        yield return 3;
        shell.OpenScene(old);
        yield return 3;

        World world = shell.World;
        Entity character = SceneIds.Of(world).Entities.FirstOrDefault(found => world.Has(found, Components.Of<CharacterController2D>()));
        Check(!character.IsNull, "the old scene's character is loaded");
        if (character.IsNull)
        {
            yield break;
        }
        Check(world.Has(character, Components.Of<CapsuleCollider2D>()) && world.Has(character, Components.Of<RigidBody2D>()),
            "its old size and layers became a CapsuleCollider2D and a RigidBody2D");
        CapsuleCollider2D capsule = world.Get<CapsuleCollider2D>(character);
        Check(Near(capsule.Radius, 0.3f) && Near(capsule.Height, 1.9f) && Near(capsule.Offset.Y, 0.95f),
            "a capsule as its body was, from end to end above the step, down to its feet",
            $"{capsule.Radius} {capsule.Height} {capsule.Offset}");
        RigidBody2D body = world.Get<RigidBody2D>(character);
        Check(body.Kind == BodyKind.Kinematic && body.Layers == 2 && body.Mask == 5, "a Kinematic body on its layers",
            $"{body.Kind} {body.Layers} {body.Mask}");
        CharacterController2D controller = world.Get<CharacterController2D>(character);
        Check(Near(controller.StepHeight, 0.3f) && Near(controller.SlopeLimit, 0.785f), "the controller keeps the rest");

        // Added in the editor: what it requires, in one step (ADR 0157).
        Entity hero = shell.CreateForExtension("Hero", Entity.Null);
        int steps = shell.History.UndoCount;
        shell.AddComponent(hero, Controller);
        Check(world.Has(hero, Components.Of<CharacterController2D>()) && world.Has(hero, Components.Of<RigidBody2D>()) &&
              world.Has(hero, Components.Of<CapsuleCollider2D>()), "adding a controller adds what it requires");
        Check(world.Has(hero, Components.Of<RigidBody2D>()) && world.Get<RigidBody2D>(hero).Kind == BodyKind.Kinematic &&
              world.Has(hero, Components.Of<CapsuleCollider2D>()) && Near(world.Get<CapsuleCollider2D>(hero).Height, 1.4f) && Near(world.Get<CapsuleCollider2D>(hero).Radius, 0.3f),
            "a Kinematic RigidBody2D and a character's CapsuleCollider2D, 0.3 by 1.4");
        Check(shell.History.UndoCount == steps + 1 && shell.History.NextUndo?.Title == "Add Component", "as one step",
            $"{shell.History.UndoCount - steps} {shell.History.NextUndo?.Title}");

        // Required by it: said so on their cards, not removable, the Kind held.
        shell.Selection.Selected = hero;
        yield return 3;
        InspectorPanel inspector = shell.Main.DockSpace.Panels.OfType<InspectorPanel>().Single();
        Check(shell.RequirersOf(hero, typeof(RigidBody2D)).SequenceEqual(["CharacterController2D"]) &&
              shell.RequirersOf(hero, typeof(CapsuleCollider2D)).SequenceEqual(["CharacterController2D"]),
            "the RigidBody2D and CapsuleCollider2D are required by the controller");
        Check(Texts(inspector).Contains("Required by CharacterController2D"), "their cards say so",
            string.Join(" | ", Texts(inspector)));
        FieldEditor? kind = H.Descendants(inspector).OfType<FieldEditor>().FirstOrDefault(editor => editor.Field.Name == "Kind");
        Check(kind is { IsEnabled: false } && Texts(inspector).Contains("Kinematic: held by CharacterController2D"),
            "the body's Kind is held at Kinematic, and says so");
        FieldEditor? mass = H.Descendants(inspector).OfType<FieldEditor>().FirstOrDefault(editor => editor.Field.Name == "Mass");
        Check(mass is { Visibility: Visibility.Collapsed }, "a Kinematic body's Mass isn't shown");

        shell.Commands.Find("Edit.Undo")!.Execute();
        Check(!world.Has(hero, Components.Of<CharacterController2D>()) && !world.Has(hero, Components.Of<RigidBody2D>()) &&
              !world.Has(hero, Components.Of<CapsuleCollider2D>()), "undone together");

        // One with a capsule keeps it.
        world.Set(hero, new CapsuleCollider2D { Radius = 0.25f, Height = 1 });
        shell.AddComponent(hero, Controller);
        Check(Near(world.Get<CapsuleCollider2D>(hero).Radius, 0.25f), "an entity's own CapsuleCollider2D is left alone");

        // In play, a Dynamic body beside a controller is warned about.
        shell.OpenScene(Path.Combine(copy, "Assets", "Scenes", "Characters2D.crscene"));
        yield return 3;
        world = shell.World;
        Entity walker = SceneIds.Of(world).Entities.FirstOrDefault(found => world.Has(found, Components.Of<CharacterController2D>()));
        Check(!walker.IsNull && world.Has(walker, Components.Of<RigidBody2D>()), "Characters2D has a character with a body");
        if (walker.IsNull || !world.Has(walker, Components.Of<RigidBody2D>()))
        {
            yield break;
        }
        world.Get<RigidBody2D>(walker).Kind = BodyKind.Dynamic;
        shell.Play();
        const string warning = "CharacterController2D: its RigidBody2D is Dynamic; a character's body must be Kinematic";
        long started = Environment.TickCount64;
        while (!Log(shell).Contains(warning, StringComparison.Ordinal) && Environment.TickCount64 - started < 20000)
        {
            yield return 1;
        }
        Check(Log(shell).Contains(warning, StringComparison.Ordinal), "a Dynamic body is warned about in the Log",
            Tail(Log(shell)));
        shell.Stop();
        yield return 2;
    }

    private static bool Near(float a, float b) => MathF.Abs(a - b) < 1e-4f;

    private static string[] Texts(UIElement root) =>
        [.. H.Descendants(root).OfType<Label>().Where(label => label.Visibility == Visibility.Visible).Select(label => label.Text)];

    private static string Log(Shell shell) =>
        shell.LogPanel is { } log
            ? string.Join("\n", log.Lines)
            : "";

    private static string Tail(string log) => string.Join(" | ", log.Split('\n').TakeLast(8));

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"CharacterController2DChecks: FAILED: {what} {detail}");
        }
    }
}
