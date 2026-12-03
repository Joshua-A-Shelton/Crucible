using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Scenes;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Editor;

/// <summary>
/// Keeping the components nothing registers checking itself (ADR 0154), for
/// CTest's launcher.jit.unregistered: run with the Diorama's project and
/// <c>--game-arg check-unregistered=&lt;folder&gt;</c>. On a copy using no
/// official plugins, a scene with a component nothing registers opens
/// saying it was kept; the Inspector shows it as a card, read-only; saving
/// writes it back whole; Remove takes it out as an undo step; a duplicate
/// keeps it; and a component an official plugin the project doesn't use
/// defines names that plugin, which Turn On turns on.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class UnregisteredChecks : GameSystem
{
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-unregistered", out string? folder))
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
            ? $"UnregisteredChecks: all {_checks} checks passed"
            : $"UnregisteredChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        string folder = Path.GetFullPath(_folder);
        AssetChecks.OpenCopy(shell, Path.Combine(folder, "unregistered-project"), null, withoutEditorCode: true);
        shell.RestoreLayout(null);
        yield return 3;
        Crucible.Assets.Project project = shell.Project!;
        string Log() => shell.LogPanel is { } log ? string.Join("\n", log.Lines) : "";
        string scene = project.FileOf("Scenes/Kept.crscene");
        Directory.CreateDirectory(Path.GetDirectoryName(scene)!);
        File.WriteAllText(scene, $$"""
            { "$guid": "{{Guid.NewGuid()}}", "Entities": [ { "Id": "0000000000000154", "Components": {
              "Crucible.Scenes.EntityName": { "Value": "Box" },
              "Game.Gone": { "X": 1, "Nested": { "List": [1, 2, 3] } } } } ] }
            """);

        // Opened: kept, and said so.
        shell.OpenScene(scene);
        yield return 2;
        World world = shell.World;
        Entity box = RootOrder.RootsOf(world).FirstOrDefault();
        Check(!box.IsNull && UnregisteredComponents.Of(world, box)?.ContainsKey("Game.Gone") == true,
            "a component nothing registers is kept on its entity");
        Check(Log().Contains("Opened Kept.crscene: 1 entities at the top; kept unregistered Game.Gone", StringComparison.Ordinal),
            "the Log says it was kept");

        // The Inspector: a read-only card, no plugin to turn on.
        shell.Selection.Set([box]);
        yield return 2;
        InspectorPanel inspector = shell.Main.DockSpace.Panels.OfType<InspectorPanel>().Single();
        UnregisteredSection? card = inspector.Unregistered.SingleOrDefault();
        Check(card is not null && card.Component == "Game.Gone" && card.TurnOn is null,
            "the Inspector shows it as a card, with Remove only");
        V.Save(shell.Main.Surface, Path.Combine(folder, "unregistered.png"));

        // Saved: written back whole.
        Check(shell.WriteScene(scene) && File.ReadAllText(scene) is { } written &&
              written.Contains("\"Game.Gone\"", StringComparison.Ordinal) && written.Contains("\"List\": [", StringComparison.Ordinal),
            "saving writes it back whole");

        // Duplicated: the copy keeps it.
        shell.Commands.Find("Edit.Duplicate")!.Execute();
        yield return 2;
        Entity copy = RootOrder.RootsOf(world).LastOrDefault();
        Check(!copy.Equals(box) && UnregisteredComponents.Of(world, copy)?.ContainsKey("Game.Gone") == true, "a duplicate keeps it");
        shell.Commands.Find("Edit.Undo")!.Execute();
        yield return 2;

        // Remove: gone, as an undo step.
        shell.Selection.Set([box]);
        yield return 2;
        if (inspector.Unregistered.SingleOrDefault() is { } removing)
        {
            V.Click(shell.Main.Root, V.Center(removing.Remove));
        }
        yield return 2;
        Check(UnregisteredComponents.Of(world, box) is null && inspector.Unregistered.Count == 0, "Remove takes it out");
        Check(shell.WriteScene(scene) && !File.ReadAllText(scene).Contains("Game.Gone", StringComparison.Ordinal),
            "and it isn't written");
        shell.Commands.Find("Edit.Undo")!.Execute();
        yield return 2;
        Check(UnregisteredComponents.Of(world, box)?["Game.Gone"]?.ToJsonString() == """{"X":1,"Nested":{"List":[1,2,3]}}""" &&
              inspector.Unregistered.Count == 1,
            "undo brings it back as it was");
        Check(shell.WriteScene(scene), "saved again");

        // A component of an official plugin the project doesn't use names it; Turn On uses it.
        Check(shell.OfficialPluginDefining("Crucible.Tilemaps.TilemapLayers") == "Tilemaps" &&
              shell.OfficialPluginDefining("Game.Gone") is null,
            "a component an official plugin defines names that plugin");
        shell.TurnOnOfficialPlugin("Tilemaps");
        yield return 4;
        Check(shell.Project?.OfficialPlugins.Any(plugin => plugin.Name == "Tilemaps") == true, "Turn On turns the plugin on");
        Check(shell.ScenePath == scene && RootOrder.RootsOf(shell.World).FirstOrDefault() is var again && !again.IsNull &&
              UnregisteredComponents.Of(shell.World, again)?.ContainsKey("Game.Gone") == true,
            "reopening the project keeps it still", shell.ScenePath ?? "no scene");
    }

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"UnregisteredChecks: FAILED: {what} {detail}");
        }
    }
}
