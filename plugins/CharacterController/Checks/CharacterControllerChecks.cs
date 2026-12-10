using Crucible.Ecs;
using Crucible.Editor;
using Crucible.Loop;
using Crucible.UI;
using H = Crucible.Editor.HierarchyChecks;

namespace Crucible.Physics.Editor;

/// <summary>
/// The CharacterController plugin checking itself (ADR 0156), for CTest's
/// launcher.jit.character-controller: run with the Walker's project and
/// <c>--game-arg check-character-controller=&lt;folder&gt;</c>. On a copy of
/// the project (in the folder): a scene saved with the old controller (its
/// own size and layers) opens with them in its CapsuleCollider and
/// Kinematic RigidBody; adding a controller adds what it requires (ADR
/// 0157), in one undo step, leaving a capsule the entity has alone; those
/// can't be removed while it's there, and the body's Kind is held at
/// Kinematic; and in play, a character whose body was made Dynamic in code is
/// warned about in the Log. Shipped beside the official
/// plugin CharacterController.
/// </summary>
internal sealed class CharacterControllerChecks : OfficialPluginChecks
{
    private const string Controller = "Crucible.Physics.CharacterController";
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";

    public override void Start(Shell shell, FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-character-controller", out string? folder))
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
            ? $"CharacterControllerChecks: all {_checks} checks passed"
            : $"CharacterControllerChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        string source = Path.GetDirectoryName(AssetChecks.SourceProjectFile(shell)) ?? "";
        string copy = Path.Combine(Path.GetFullPath(_folder), "character-controller-project");
        if (Directory.Exists(copy))
        {
            Directory.Delete(copy, recursive: true);
        }
        AssetChecks.CopyProject(source, copy, AssetChecks.IsWarm(shell));
        // A scene from before ADR 0156: the controller had its own size and layers.
        string old = Path.Combine(copy, "Assets", "Scenes", "OldCharacter.crscene");
        File.WriteAllText(old, """
            {
              "$guid": "7c0a3b52-15de-4b7e-9d61-0e4a5c2f1b93",
              "Entities": [
                {
                  "Id": "1c0c0c0c0c0c0c01",
                  "Components": {
                    "Crucible.Scenes.LocalTransform": { "Position": [0, 0, 0], "Rotation": [0, 0, 0, 1], "Scale": [1, 1, 1] },
                    "Crucible.Physics.CharacterController": {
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
        Entity character = SceneIds.Of(world).Entities.FirstOrDefault(found => world.Has(found, Components.Of<CharacterController>()));
        Check(!character.IsNull, "the old scene's character is loaded");
        if (character.IsNull)
        {
            yield break;
        }
        Check(world.Has(character, Components.Of<CapsuleCollider>()) && world.Has(character, Components.Of<RigidBody>()),
            "its old size and layers became a CapsuleCollider and a RigidBody");
        CapsuleCollider capsule = world.Get<CapsuleCollider>(character);
        Check(Near(capsule.Radius, 0.3f) && Near(capsule.Height, 1.9f) && Near(capsule.Offset.Y, 0.95f),
            "a capsule as its body was, from end to end above the step, down to its feet",
            $"{capsule.Radius} {capsule.Height} {capsule.Offset}");
        RigidBody body = world.Get<RigidBody>(character);
        Check(body.Kind == BodyKind.Kinematic && body.Layers == 2 && body.Mask == 5, "a Kinematic body on its layers",
            $"{body.Kind} {body.Layers} {body.Mask}");
        CharacterController controller = world.Get<CharacterController>(character);
        Check(Near(controller.StepHeight, 0.3f) && Near(controller.SlopeLimit, 0.785f), "the controller keeps the rest");

        // Added in the editor: what it requires, in one step (ADR 0157).
        Entity hero = shell.CreateForExtension("Hero", Entity.Null);
        int steps = shell.History.UndoCount;
        shell.AddComponent(hero, Controller);
        Check(world.Has(hero, Components.Of<CharacterController>()) && world.Has(hero, Components.Of<RigidBody>()) &&
              world.Has(hero, Components.Of<CapsuleCollider>()), "adding a controller adds what it requires");
        Check(world.Has(hero, Components.Of<RigidBody>()) && world.Get<RigidBody>(hero).Kind == BodyKind.Kinematic &&
              world.Has(hero, Components.Of<CapsuleCollider>()) && Near(world.Get<CapsuleCollider>(hero).Height, 2.1f),
            "a Kinematic RigidBody and a character's CapsuleCollider");
        Check(shell.History.UndoCount == steps + 1 && shell.History.NextUndo?.Title == "Add Component", "as one step",
            $"{shell.History.UndoCount - steps} {shell.History.NextUndo?.Title}");

        // Required by it: said so on their cards, not removable, the Kind held.
        shell.Selection.Selected = hero;
        yield return 3;
        InspectorPanel inspector = shell.Main.DockSpace.Panels.OfType<InspectorPanel>().Single();
        Check(shell.RequirersOf(hero, typeof(RigidBody)).SequenceEqual(["CharacterController"]) &&
              shell.RequirersOf(hero, typeof(CapsuleCollider)).SequenceEqual(["CharacterController"]),
            "the RigidBody and CapsuleCollider are required by the controller");
        Check(Texts(inspector).Contains("Required by CharacterController"), "their cards say so",
            string.Join(" | ", Texts(inspector)));
        FieldEditor? kind = H.Descendants(inspector).OfType<FieldEditor>().FirstOrDefault(editor => editor.Field.Name == "Kind");
        Check(kind is { IsEnabled: false } && Texts(inspector).Contains("Kinematic: held by CharacterController"),
            "the body's Kind is held at Kinematic, and says so");
        FieldEditor? mass = H.Descendants(inspector).OfType<FieldEditor>().FirstOrDefault(editor => editor.Field.Name == "Mass");
        Check(mass is { Visibility: Visibility.Collapsed }, "a Kinematic body's Mass isn't shown");

        shell.Commands.Find("Edit.Undo")!.Execute();
        Check(!world.Has(hero, Components.Of<CharacterController>()) && !world.Has(hero, Components.Of<RigidBody>()) &&
              !world.Has(hero, Components.Of<CapsuleCollider>()), "undone together");

        // One with a capsule keeps it.
        world.Set(hero, new CapsuleCollider { Radius = 0.25f, Height = 1 });
        shell.AddComponent(hero, Controller);
        Check(Near(world.Get<CapsuleCollider>(hero).Radius, 0.25f), "an entity's own CapsuleCollider is left alone");

        // In play, a Dynamic body beside a controller is warned about.
        shell.OpenScene(Path.Combine(copy, "Assets", "Scenes", "Level.crscene"));
        yield return 3;
        world = shell.World;
        Entity walker = SceneIds.Of(world).Entities.FirstOrDefault(found => world.Has(found, Components.Of<CharacterController>()));
        Check(!walker.IsNull && world.Has(walker, Components.Of<RigidBody>()), "the Level has a character with a body");
        if (walker.IsNull || !world.Has(walker, Components.Of<RigidBody>()))
        {
            yield break;
        }
        world.Get<RigidBody>(walker).Kind = BodyKind.Dynamic;
        shell.Play();
        const string warning = "CharacterController: its RigidBody is Dynamic; a character's body must be Kinematic";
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
            Console.WriteLine($"CharacterControllerChecks: FAILED: {what} {detail}");
        }
    }
}
