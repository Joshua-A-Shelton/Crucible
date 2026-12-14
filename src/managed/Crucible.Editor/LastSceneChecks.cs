using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Loop;
using Crucible.Scenes;

namespace Crucible.Editor;

/// <summary>
/// Reopening the last scene checking itself (ADR 0152), for CTest's
/// launcher.jit.last-scene: run with the Diorama's project,
/// <c>--game-arg check-last-scene=&lt;folder&gt;</c>, and a settings file of
/// its own. On a copy of the project: opening it alone opens no scene; a
/// scene opened is remembered in the settings file, a new scene never saved
/// leaves it; opening the project again reopens it; Save As remembers the
/// new file; and one gone since is said so, opening nothing.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class LastSceneChecks : GameSystem
{
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";
    private string? _settings;

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-last-scene", out string? folder))
        {
            Enabled = false;
            return;
        }
        _folder = folder;
        _settings = context.GameArguments.GetValueOrDefault("settings");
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
            ? $"LastSceneChecks: all {_checks} checks passed"
            : $"LastSceneChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        string copy = Path.Combine(Path.GetFullPath(_folder), "last-scene-project");
        AssetChecks.OpenCopy(shell, copy, null);
        shell.RestoreLayout(null);
        yield return 3;
        Project project = shell.Project!;
        string projectFile = project.ProjectFilePath;
        string Log() => shell.LogPanel is { } log ? string.Join("\n", log.Lines) : "";

        // An earlier run's, in the settings file kept in the build tree, forgotten.
        shell.Settings.LastScenes.Remove(Path.GetFullPath(projectFile));
        Check(shell.ScenePath is null, "opening a project alone opens no scene");

        // A scene opened is remembered, in the settings file too.
        shell.OpenScene(project.FileOf("Scenes/Village.crscene"));
        yield return 2;
        Check(shell.Settings.LastSceneOf(projectFile) == "Scenes/Village.crscene", "a scene opened is remembered",
            shell.Settings.LastSceneOf(projectFile) ?? "none");
        Check(_settings is null || EditorSettings.Load(_settings).LastSceneOf(projectFile) == "Scenes/Village.crscene",
            "and written to the settings file");

        // A new scene never saved leaves it; opening the project again reopens it.
        shell.NewScene();
        yield return 2;
        Check(shell.ScenePath is null && shell.Settings.LastSceneOf(projectFile) == "Scenes/Village.crscene",
            "a new scene never saved leaves the last one");
        Check(shell.OpenProject(projectFile), "the project opens again");
        shell.ReopenLastScene();
        yield return 2;
        Check(shell.ScenePath == project.FileOf("Scenes/Village.crscene") && RootOrder.RootsOf(shell.SceneWorld).Count > 0,
            "opening the project reopens its last scene", shell.ScenePath ?? "none");
        Check(Log().Contains("Reopened Scenes/Village.crscene", StringComparison.Ordinal), "saying so in the Log");

        // Save As remembers the new file.
        string town = shell.Project!.FileOf("Scenes/Town.crscene");
        Check(shell.WriteScene(town) && shell.Settings.LastSceneOf(projectFile) == "Scenes/Town.crscene",
            "Save As remembers the new file", shell.Settings.LastSceneOf(projectFile) ?? "none");

        // One gone since opens nothing, saying so.
        shell.NewScene();
        File.Delete(town);
        yield return 2;
        shell.ReopenLastScene();
        yield return 2;
        Check(shell.ScenePath is null && Log().Contains("Scenes/Town.crscene, open last time, is gone", StringComparison.Ordinal),
            "a last scene gone since opens nothing, saying so");

        // Layouts are per project: each keeps its own, another's panels don't carry over, and the Log keeps its messages.
        bool Shows(string id) => shell.Main.DockSpace.Panels.Any(panel => panel.Id == id);
        string other = Path.Combine(Path.GetFullPath(_folder), "last-scene-other");
        foreach (string earlier in shell.Settings.Layouts.Keys.Where(key => key.StartsWith(other, StringComparison.Ordinal)).ToList())
        {
            shell.Settings.Layouts.Remove(earlier); // an earlier run's, in the settings file kept in the build tree
        }
        shell.Settings.Layout = null;
        if (!Shows("BuildSettings"))
        {
            shell.TogglePanel("BuildSettings");
        }
        yield return 2;
        AssetChecks.OpenCopy(shell, other, null);
        yield return 3;
        Check(!Shows("BuildSettings") && Shows("Inspector"), "a project without a layout of its own gets the default, not the last project's");
        Check(Log().Contains("Reopened Scenes/Village.crscene", StringComparison.Ordinal), "the Log keeps its messages across projects");
        Check(shell.OpenProject(projectFile), "the first project opens again");
        yield return 3;
        Check(Shows("BuildSettings"), "and brings back its own layout");
        Check(_settings is null || EditorSettings.Load(_settings).Layouts.Keys.Any(key => key.StartsWith(other, StringComparison.Ordinal)),
            "the layouts are in the user's settings, by project");

        // A panel nothing provides is set aside, not left as an empty tab, and comes back beside the panel it was with.
        JsonObject layout = shell.SaveLayout();
        ((JsonObject)layout["PanelStates"]!)["Check.Panel"] = new JsonObject { ["Title"] = "Check", ["Extension"] = true, ["Values"] = new JsonObject() };
        Check(GroupWith(layout["Main"], "Inspector") is not null, "the layout has the Inspector's group");
        GroupWith(layout["Main"], "Inspector")?.Add((JsonNode)"Check.Panel");
        shell.RestoreLayout(layout);
        yield return 2;
        Check(Shows("Check.Panel"), "an extension's panel waits as a placeholder while code loads");
        shell.ResolvePending();
        yield return 2;
        Check(!Shows("Check.Panel") && shell.AbsentPanels.Contains("Check.Panel"), "nothing providing it, it's set aside, not shown");
        JsonArray? absent = shell.SaveLayout()["Absent"] as JsonArray;
        Check(absent?.OfType<JsonObject>().Any(entry => entry["Id"]?.GetValue<string>() == "Check.Panel" &&
                                                       entry["Beside"]?.GetValue<string>() == "Inspector") == true,
            "the layout remembers it, beside the Inspector", absent?.ToJsonString() ?? "none");
        shell.Panels.Register("Check.Panel", "Check", () => new CheckPanel());
        shell.ResolvePending();
        yield return 2;
        EditorPanel? back = shell.Main.DockSpace.Panels.FirstOrDefault(panel => panel.Id == "Check.Panel");
        EditorPanel? inspector = shell.Main.DockSpace.Panels.FirstOrDefault(panel => panel.Id == "Inspector");
        Check(back is CheckPanel && back.Group is not null && back.Group == inspector?.Group && !shell.AbsentPanels.Any(),
            "provided again, it comes back beside the Inspector");
        shell.Panels.Unregister("Check.Panel");
        shell.RestoreLayout(null);
    }

    // The saved group holding a panel, as its Panels array.
    private static JsonArray? GroupWith(JsonNode? node, string id) => node switch
    {
        JsonObject { } group when group["Panels"] is JsonArray panels =>
            panels.Any(panel => panel?.GetValue<string>() == id) ? panels : null,
        JsonObject { } split when split["Children"] is JsonArray children =>
            children.Select(child => GroupWith(child, id)).FirstOrDefault(found => found is not null),
        _ => null,
    };

    private sealed class CheckPanel() : EditorPanel("Check.Panel", "Check");

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"LastSceneChecks: FAILED: {what} {detail}");
        }
    }
}
