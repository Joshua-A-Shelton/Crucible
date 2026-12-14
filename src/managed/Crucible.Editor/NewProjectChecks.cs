using Crucible.Assets;
using Crucible.Loop;
using Crucible.Scenes;
using Crucible.UI;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Editor;

/// <summary>
/// New Project and the Plugins window checking themselves (ADR 0153), for
/// CTest's launcher.jit.new-project: run with the Diorama's project and
/// <c>--game-arg check-new-project=&lt;folder&gt;</c>. New Project starts with
/// every official plugin ticked and refuses a bad name; Create makes the
/// project with the ones left ticked, written by name, and opens it on a
/// new scene. The Plugins window shows them, and the project's own as
/// none; a plugin ticked is used once OK reopens the project; one unticked
/// whose components a scene and a prefab use asks first: Cancel leaves
/// everything, Turn Off and Remove takes them out of both files.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class NewProjectChecks : GameSystem
{
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-new-project", out string? folder))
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
            ? $"NewProjectChecks: all {_checks} checks passed"
            : $"NewProjectChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        string folder = Path.GetFullPath(_folder);
        AssetChecks.OpenCopy(shell, Path.Combine(folder, "new-project-source"), Path.Combine("Assets", "Scenes", "Village.crscene"));
        shell.RestoreLayout(null);
        string made = Path.Combine(folder, "made");
        if (Directory.Exists(made))
        {
            Directory.Delete(made, recursive: true);
        }
        yield return 3;
        UIRoot root = shell.Main.Root;
        string Log() => shell.LogPanel is { } log ? string.Join("\n", log.Lines) : "";
        bool Disabled(Button button) => (button.State & UIState.Disabled) != 0;
        string[] all = [.. shell.AvailableOfficialPlugins().Select(plugin => plugin.Name)];
        Check(all.Contains("Tilemaps") && all.Contains("Steam"), "the official plugins are there", string.Join(", ", all));

        // New Project: every plugin ticked; a bad name refused.
        shell.Commands.Find("File.NewProject")!.Execute();
        yield return 2;
        NewProjectDialog? dialog = shell.NewProjectDialog;
        Check(dialog is not null && dialog.NameField.Text == "MyGame" && dialog.Toggles.Count == all.Length &&
              dialog.Toggles.Values.All(toggle => toggle.IsOn), "New Project starts as MyGame, every official plugin ticked");
        if (dialog is null)
        {
            yield break;
        }
        dialog.Folder = made;
        dialog.NameField.Text = "2Fast";
        yield return 1;
        Check(Disabled(dialog.Create), "a name that can't name code can't be created");
        dialog.NameField.Text = "Fresh";
        // Each scrolled to first, as a user would: the plugins scroll (ADR 0166).
        foreach (string plugin in (string[])["Tilemaps", "Steam"])
        {
            Toggle toggle = dialog.Toggles[plugin];
            for (UIElement? up = toggle.Parent; up is not null; up = up.Parent)
            {
                if (up is ScrollView scroll)
                {
                    scroll.ScrollIntoView(toggle.Bounds);
                    break;
                }
            }
            yield return 1;
            V.Click(root, V.Center(toggle));
        }
        yield return 1;
        Check(!Disabled(dialog.Create) && !dialog.Toggles["Tilemaps"].IsOn && !dialog.Toggles["Steam"].IsOn,
            "a good name can be; clicking boxes unticks them");
        V.Click(root, V.Center(dialog.Create));
        yield return 4;
        string[] chosen = [.. all.Where(name => name is not ("Tilemaps" or "Steam"))];
        Project? fresh = shell.Project;
        Check(fresh is not null && fresh.Name == "Fresh" && fresh.Root == Path.Combine(made, "Fresh") && shell.NewProjectDialog is null,
            "Create makes the project in its folder and opens it", fresh?.Root ?? "none");
        if (fresh is null)
        {
            yield break;
        }
        // Loaded each after those it uses (CharacterController after Physics), not by name.
        Check(fresh.Official.SequenceEqual(chosen) && fresh.OfficialPlugins.Select(plugin => plugin.Name).Order().SequenceEqual(chosen.Order()),
            "with the plugins left ticked, by name", string.Join(", ", fresh.Official));
        // Its UI starts with a font (ADR 0168): Noto Sans and its licence, and a theme giving every element it, chosen.
        AssetEntry? starterFont = shell.Database?.Find("Fonts/" + Shell.StarterFont);
        AssetEntry? starterTheme = shell.Database?.Find("UI/Theme.crstyle");
        Check(starterFont is { Importer: "Font" } && File.Exists(fresh.FileOf("Fonts/OFL.txt")) &&
              starterTheme is { Importer: "Style" } && fresh.UITheme == starterTheme.Id,
            "it starts with Noto Sans, its licence, and Theme.crstyle as its UI theme", fresh.UITheme.ToString());
        Check(starterFont is not null && starterTheme is not null && shell.Database!.ReferencesOf(starterTheme.Id).SequenceEqual([starterFont.Id]),
            "the theme names the font, so cooking packs it");
        Check(shell.ScenePath is null && RootOrder.RootsOf(shell.SceneWorld).Count == 0 &&
              Log().Contains($"Made the project Fresh in {fresh.Root}", StringComparison.Ordinal),
            "on a new scene, saying so");
        shell.Commands.Find("File.NewProject")!.Execute();
        yield return 1;
        if (shell.NewProjectDialog is { } again)
        {
            again.Folder = made;
            again.NameField.Text = "Fresh";
            yield return 1;
            Check(Disabled(again.Create), "a folder there already can't be created");
            again.Answer(false);
        }

        // The Plugins window: the same, and Tilemaps ticked is used once OK reopens the project.
        PluginsDialog? plugins = shell.ShowPlugins();
        yield return 2;
        Check(plugins is not null && plugins.Toggles.Where(pair => pair.Value.IsOn).Select(pair => pair.Key).Order().SequenceEqual(chosen.Order()),
            "the Plugins window ticks what the project uses");
        if (plugins is null)
        {
            yield break;
        }
        V.Click(root, V.Center(plugins.Toggles["Tilemaps"]));
        V.Click(root, V.Center(plugins.Ok));
        yield return 4;
        Check(shell.Project?.OfficialPlugins.Any(plugin => plugin.Name == "Tilemaps") == true && shell.StripQuestion is null,
            "a plugin ticked is used after OK, nothing asked");

        // A scene and a prefab using Tilemaps' components.
        fresh = shell.Project!;
        string scene = fresh.FileOf("Scenes/Map.crscene"), prefab = fresh.FileOf("Prefabs/Map.crprefab");
        Directory.CreateDirectory(Path.GetDirectoryName(scene)!);
        Directory.CreateDirectory(Path.GetDirectoryName(prefab)!);
        File.WriteAllText(scene, $$"""
            { "$guid": "{{Guid.NewGuid()}}", "Entities": [ { "Id": "00000000000000a1", "Components": {
              "Crucible.Scenes.EntityName": { "Value": "Map" }, "Crucible.Tilemaps.TilemapLayers": {} } } ] }
            """);
        File.WriteAllText(prefab, $$"""
            { "$guid": "{{Guid.NewGuid()}}", "Entities": [ { "Id": "00000000000000b1", "Prefab": "{{Guid.NewGuid()}}",
              "Overrides": { "00000000000000b1": { "Components": { "Crucible.Tilemaps.TilemapLayers": {} },
                "Removed": [ "Crucible.Tilemaps.Tilemap", "Crucible.Scenes.EntityName" ] } } } ] }
            """);
        string[] components = [.. shell.ComponentsOf("Tilemaps")];
        Check(components.Contains("Crucible.Tilemaps.Tilemap") && components.Contains("Crucible.Tilemaps.TilemapLayers"),
            "Tilemaps' components are known by name", string.Join(", ", components));

        // Unticked: asked first; Cancel leaves everything.
        for (int attempt = 0; attempt < 2; ++attempt)
        {
            plugins = shell.ShowPlugins();
            yield return 2;
            if (plugins is null)
            {
                Check(false, "the Plugins window opens again");
                yield break;
            }
            V.Click(root, V.Center(plugins.Toggles["Tilemaps"]));
            V.Click(root, V.Center(plugins.Ok));
            yield return 2;
            Dialog? asked = shell.StripQuestion;
            Check(asked is not null && asked.Message.StartsWith("Turn off Tilemaps? Its components are removed from 2 files: ", StringComparison.Ordinal) &&
                  asked.Message.Contains("Prefabs/Map.crprefab, Scenes/Map.crscene", StringComparison.Ordinal),
                "unticking a plugin in use asks first, naming the files", asked?.Message ?? "nothing asked");
            if (asked is null)
            {
                yield break;
            }
            V.Click(root, V.Center(HierarchyChecks.DialogButton(asked, attempt == 0 ? "Cancel" : "Turn Off and Remove")));
            yield return 4;
            if (attempt == 0)
            {
                Check(File.ReadAllText(scene).Contains("Crucible.Tilemaps", StringComparison.Ordinal) &&
                      shell.Project?.OfficialPlugins.Any(plugin => plugin.Name == "Tilemaps") == true,
                    "Cancel leaves the files and the plugin");
            }
        }
        string sceneText = File.ReadAllText(scene), prefabText = File.ReadAllText(prefab);
        Check(!sceneText.Contains("Crucible.Tilemaps", StringComparison.Ordinal) && !prefabText.Contains("Crucible.Tilemaps", StringComparison.Ordinal),
            "Turn Off and Remove takes its components out of both files", sceneText + prefabText);
        Check(sceneText.Contains("\"Value\": \"Map\"", StringComparison.Ordinal) && prefabText.Contains("Crucible.Scenes.EntityName", StringComparison.Ordinal),
            "and leaves the rest");
        Check(shell.Project is { } after && !after.OfficialPlugins.Any(plugin => plugin.Name == "Tilemaps") && !after.Official.Contains("Tilemaps"),
            "the project no longer uses it");
        Check(Log().Contains("Turned off Tilemaps: removed its components from 2 files", StringComparison.Ordinal), "saying so in the Log");
    }

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"NewProjectChecks: FAILED: {what} {detail}");
        }
    }
}
