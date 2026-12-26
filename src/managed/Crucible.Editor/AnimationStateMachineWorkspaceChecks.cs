using System.Numerics;
using System.Text.Json.Nodes;
using Crucible.Animation;
using Crucible.Assets;
using Crucible.Assets.Importers;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Platform;
using Crucible.Scenes;
using Crucible.UI;
using H = Crucible.Editor.HierarchyChecks;
using V = Crucible.Editor.ViewportChecks;
using Machine = Crucible.Assets.AnimationStateMachineDefinition;

namespace Crucible.Editor;

/// <summary>
/// The animation state machine tab checking itself (ADR 0165), for CTest's
/// launcher.jit.animation-state-machine: run with the Walker's project and
/// <c>--game-arg check-animation-state-machine=&lt;folder&gt;</c>. On a copy:
/// the Walker's state machine opens in its tab with every state placed;
/// a state is added from the graph's menu, renamed, given a clip, linked
/// to another by dragging from its edge, undone and redone with the tab's
/// keys; Ctrl+S writes the file (no GUID in it, still importing, its ID
/// kept) and the layout in its sidecar, read back as it was when the tab
/// opens again. Create makes a new one and opens it. The window is saved as
/// animation-state-machine.png, and with a transition selected as
/// animation-state-machine-transition.png. Then the live view: the Walker
/// selected and previewed from the tab, its blend to Wave and its parameters
/// seen, Speed set from Live on the character only, paused, and ended by
/// selecting nothing; saved mid-blend as animation-state-machine-live.png.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class AnimationStateMachineWorkspaceChecks : GameSystem
{
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-animation-state-machine", out string? folder))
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
            ? $"AnimationStateMachineWorkspaceChecks: all {_checks} checks passed"
            : $"AnimationStateMachineWorkspaceChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        AssetChecks.OpenCopy(shell, Path.Combine(Path.GetFullPath(_folder), "animation-state-machine"),
            Path.Combine("Assets", "Scenes", "Walk.crscene"));
        shell.RestoreLayout(null);
        yield return 3;
        AssetDatabase database = shell.Database!;
        const string path = "Models/Walker.cranimstates";
        AssetEntry? entry = database.Find(path);
        Check(entry is not null, "the Walker's state machine is in the project, its ID in its sidecar");
        if (entry is null)
        {
            yield break;
        }
        AssetId id = entry.Id;
        string file = shell.Project!.FileOf(path);

        // Opened as a double-click opens it: its own tab, every state placed.
        Check(shell.OpenAsset(entry), "a state machine opens");
        yield return 3;
        AnimationStateMachineWorkspace? tab = Tab(shell, id);
        Check(tab?.StateMachine is not null, "it opens in the state machine tab");
        if (tab?.StateMachine is not { } document)
        {
            yield break;
        }
        AnimationStateMachineWorkspace.GraphView graph = tab.Graph;
        Check(document.Machine.States.Count > 1 && document.Machine.States.All(state => document.Layout.ContainsKey(state.Name)) &&
              document.Layout.ContainsKey(AnimationStateMachineDocument.AnyStateKey),
            "every state, and Any State, has a place on the graph", string.Join(", ", document.Layout.Keys));
        Check(tab.Problem.Length == 0 && !document.IsDirty, "it would import, and nothing's unsaved yet", tab.Problem);
        int sceneUndos = shell.History.UndoCount;
        int states = document.Machine.States.Count, transitions = document.Machine.Transitions.Count;
        string first = document.Machine.States[0].Name, second = document.Machine.States[1].Name;

        // A state added from the graph's menu, on empty space.
        Vector2 empty = EmptySpot(graph);
        ContextMenu? menu = graph.OpenMenu(empty, empty + new Vector2(graph.Bounds.X, graph.Bounds.Y));
        yield return 2;
        MenuItem? add = menu?.Items.OfType<MenuItem>().FirstOrDefault(item => item.Title == "Add State");
        Check(add is not null, "the graph's menu has Add State");
        if (add is not null)
        {
            V.Click(add.Root!, V.Center(add));
        }
        yield return 2;
        Check(document.Machine.States.Count == states + 1 && tab.SelectedState == "New State" && document.IsDirty && tab.HasUnsavedChanges,
            "Add State adds New State where it was asked for, selected, and marks the tab", $"{tab.SelectedState}, {document.Machine.States.Count}");
        Check(tab.Problem.Contains("New State", StringComparison.Ordinal), "the toolbar says what the import would find wrong", tab.Problem);

        // Renamed, its clip chosen: it imports again.
        Check(tab.RenameState("New State", "Wave") && tab.SelectedState == "Wave", "the state is renamed, and stays selected", tab.SelectedState ?? "none");
        AssetId clip = database.SubAssetsOf(database.Find("Models/Walker.gltf")!.Id).First(sub => database.KindOf(sub.Id) == MeshImporter.ClipExtension).Id;
        document.Edit("Change Clip", "", (machine, _) => machine.FindState("Wave")!.Clip = clip);
        yield return 1;
        Check(tab.Problem.Length == 0 && document.Layout.ContainsKey("Wave") && !document.Layout.ContainsKey("New State"),
            "with a clip it would import, and its place went with its name", tab.Problem);

        // A transition, dragged from the first state's edge to Wave.
        tab.Select(null);
        graph.FrameAll();
        yield return 2;
        Vector2 from = Screen(graph, document.Layout[first] + new Vector2(2, AnimationStateMachineWorkspace.GraphView.NodeSize.Y * 0.5f));
        Vector2 to = Screen(graph, document.Layout["Wave"] + AnimationStateMachineWorkspace.GraphView.NodeSize * 0.5f);
        UIRoot root = graph.Root!;
        H.Send(root, V.Motion(from), V.Button(from, true), V.Motion((from + to) * 0.5f), V.Motion(to), V.Button(to, false));
        yield return 2;
        Machine.Transition? link = document.Machine.Transitions.LastOrDefault();
        Check(document.Machine.Transitions.Count == transitions + 1 && link?.From == first && link.To == "Wave" &&
              tab.SelectedTransition == transitions,
            "dragging from a state's edge to another adds a transition between them, selected",
            link is null ? "none" : $"{link.From} to {link.To}");
        // A click on its arrow selects it; a click on a box selects the state.
        tab.Select(null);
        V.Click(root, Screen(graph, document.Layout[second] + AnimationStateMachineWorkspace.GraphView.NodeSize * 0.5f));
        yield return 1;
        Check(tab.SelectedState == second, "a click on a state selects it", tab.SelectedState ?? "none");

        // The tab's keys: Ctrl+Z takes the transition back, Ctrl+Y puts it back.
        graph.Focus();
        WindowHandle main = shell.Main.Window;
        Key(root, main, Keycode.Z, KeyModifiers.Ctrl);
        yield return 1;
        Check(document.Machine.Transitions.Count == transitions, "Ctrl+Z in the tab undoes its last edit");
        Key(root, main, Keycode.Y, KeyModifiers.Ctrl);
        yield return 1;
        Check(document.Machine.Transitions.Count == transitions + 1, "Ctrl+Y redoes it");
        Check(shell.History.UndoCount == sceneUndos, "the tab's edits aren't in the editor's undo history");

        // Ctrl+S: the file, without a GUID, imports; the layout's in the sidecar; the ID is kept.
        Vector2 waveAt = document.Layout["Wave"];
        Key(root, main, Keycode.S, KeyModifiers.Ctrl);
        yield return 3;
        string saved = File.ReadAllText(file);
        Check(!document.IsDirty && !tab.HasUnsavedChanges, "Ctrl+S saves it and clears the tab's mark");
        Check(!saved.Contains("$guid", StringComparison.Ordinal) && saved.Contains("\"Wave\"", StringComparison.Ordinal),
            "the file has the new state and no GUID");
        Check(database.Find(path)?.Id == id, "it keeps its ID");
        ImportResult? imported = database.ImportAll().FirstOrDefault(result => result.Id == id);
        Check(imported is null || imported.Outcome != ImportOutcome.Failed, "it still imports", imported?.Error ?? "");
        Check(database.EditorData(id)?["Layout"]?["Wave"] is JsonArray placed && placed.Count == 2,
            "where its states sit is in its sidecar", database.EditorData(id)?.ToJsonString() ?? "no sidecar");
        V.Save(shell.Main.Surface, Path.Combine(_folder, "animation-state-machine.png"));
        // A condition added from Details: the first parameter, a Float, tested greater than.
        int tested = document.Machine.Transitions.Count - 1;
        tab.Select(null, tested);
        yield return 2;
        Button? addCondition = H.Descendants(tab).OfType<Button>().FirstOrDefault(button => button.Text == "Add Condition");
        if (addCondition is not null)
        {
            V.Click(root, V.Center(addCondition));
        }
        yield return 3;
        Machine.Condition? condition = document.Machine.Transitions[tested].Conditions.FirstOrDefault();
        Check(condition is { Parameter: "Speed", Op: ">" }, "Add Condition in a transition's Details tests the first parameter",
            condition is null ? "none" : $"{condition.Parameter} {condition.Op}");
        V.Save(shell.Main.Surface, Path.Combine(_folder, "animation-state-machine-transition.png"));
        graph.Focus();
        Key(root, main, Keycode.S, KeyModifiers.Ctrl);
        yield return 2;
        Check(!document.IsDirty && File.ReadAllText(file).Contains("\"Op\": \">\"", StringComparison.Ordinal), "saved again with its condition");

        // Closed and opened again: read back as it was.
        shell.CloseWorkspace(tab);
        yield return 2;
        Check(Tab(shell, id) is null, "its tab closes without asking, nothing unsaved");
        shell.OpenAsset(database.Find(path)!);
        yield return 3;
        AnimationStateMachineWorkspace? again = Tab(shell, id);
        Check(again?.StateMachine?.Layout.GetValueOrDefault("Wave") == waveAt && again.StateMachine.Machine.FindState("Wave") is not null,
            "opened again, its states are where they were left",
            again?.StateMachine is { } reopened ? AnimationStateMachineDocument.Format(reopened.Layout.GetValueOrDefault("Wave")) : "not open");

        // Create makes a new one beside it, and opens it.
        string? made = shell.CreateAnimationStateMachine(shell.FreeAssetPath("Models", "New Animation State Machine.cranimstates"));
        yield return 3;
        Check(made == "Models/New Animation State Machine.cranimstates" && File.Exists(shell.Project!.FileOf(made)) &&
              File.Exists(shell.Project!.FileOf(made) + Sidecar.Extension),
            "Create > Animation State Machine makes New Animation State Machine.cranimstates, with a sidecar", made ?? "none");
        Check(made is not null && database.Find(made) is { } created && Tab(shell, created.Id) is not null, "and opens it in its tab");

        // The live view (step 2): the Walker selected, previewed from the tab.
        shell.OpenAsset(database.Find(path)!);
        yield return 3;
        AnimationStateMachineWorkspace? live = Tab(shell, id);
        World world = shell.World;
        Entity walker = SceneIds.Of(world).Entities.FirstOrDefault(entity =>
            shell.LabelOf(entity) == "Walker" && world.Has(entity, Components.Of<StateMachineAnimationSource>()));
        Check(live is not null && !walker.IsNull, "the tab is open again, and the scene has the Walker");
        if (live is null || walker.IsNull)
        {
            yield break;
        }
        yield return 2;
        Check(live.Watched.IsNull && live.Live is null, "with nothing selected it watches nothing");
        shell.Selection.Set([walker]);
        yield return 2;
        // The Inspector's strip starts its preview paused once shown, so the tab is live already, standing still.
        Check(live.Watched.Value == walker.Value && !shell.ScenePreviewClock.IsRunning && live.Live is not null,
            "selecting the Walker watches it, standing still", live.Live?.ToString() ?? "nothing live");
        // Its saved machine: Idle to Wave on Speed above 0 comes first, a quarter-second blend.
        live.PreviewOrPause();
        bool sawBlend = false;
        long started = Environment.TickCount64;
        while (Environment.TickCount64 - started < 15000 && !(sawBlend && live.Live?.State == "Wave"))
        {
            if (live.Live is { Transition: >= 0 } blending && blending.Progress is > 0 and < 1 &&
                document.Machine.Transitions[blending.Transition] is { From: "Idle", To: "Wave" })
            {
                if (!sawBlend)
                {
                    V.Save(shell.Main.Surface, Path.Combine(_folder, "animation-state-machine-live.png"));
                }
                sawBlend = true;
            }
            yield return 1;
        }
        Check(live.IsLive && sawBlend && live.Live?.State == "Wave",
            "Preview animates it: the graph sees Idle blend to Wave, then Wave playing", live.Live?.ToString() ?? "nothing live");
        Check(live.LiveParameters.TryGetValue("Speed", out float speed) && MathF.Abs(speed - 1.7f) < 1e-4f,
            "the Live section reads its parameters as they are", string.Join(", ", live.LiveParameters));
        // Set from Live: the character's value, not the file's.
        NumberField? liveSpeed = H.Descendants(live).OfType<NumberField>().LastOrDefault();
        if (liveSpeed is not null)
        {
            liveSpeed.Value = 0.5;
        }
        yield return 3;
        Check(MathF.Abs(Animator.Parameter(world, walker, "Speed") - 0.5f) < 1e-4f && document.Machine.FindParameter("Speed")!.Default == 1.7f &&
              !document.IsDirty, "setting it in Live sets the character's, not the file's");
        live.PreviewOrPause();
        yield return 2;
        Check(!shell.ScenePreviewClock.IsRunning && live.IsLive, "the button pauses the preview, still shown");
        shell.Selection.Set([]);
        yield return 3;
        Check(live.Watched.IsNull && !live.IsLive && live.Live is null, "selecting nothing ends it");
    }

    private static AnimationStateMachineWorkspace? Tab(Shell shell, AssetId id) =>
        shell.Workspaces.OfType<AnimationStateMachineWorkspace>().FirstOrDefault(workspace => workspace.Asset == id);

    // A local point of the graph with no state or arrow under it.
    private static Vector2 EmptySpot(AnimationStateMachineWorkspace.GraphView graph)
    {
        for (float y = 20; y < graph.ActualSize.Y; y += 20)
        {
            for (float x = 20; x < graph.ActualSize.X; x += 20)
            {
                Vector2 at = new(x, y);
                if (graph.NodeAt(at) is null && graph.TransitionAt(at) < 0)
                {
                    return at;
                }
            }
        }
        return new Vector2(4);
    }

    private static Vector2 Screen(AnimationStateMachineWorkspace.GraphView graph, Vector2 point) =>
        graph.ToLocal(point) + new Vector2(graph.Bounds.X, graph.Bounds.Y);

    private static void Key(UIRoot root, WindowHandle window, uint keycode, KeyModifiers modifiers) => H.Send(root,
        new InputEvent { Type = InputEventType.KeyDown, Keycode = keycode, Modifiers = (uint)modifiers, Window = window },
        new InputEvent { Type = InputEventType.KeyUp, Keycode = keycode, Modifiers = (uint)modifiers, Window = window });

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"AnimationStateMachineWorkspaceChecks: FAILED: {what} {detail}");
        }
    }
}
