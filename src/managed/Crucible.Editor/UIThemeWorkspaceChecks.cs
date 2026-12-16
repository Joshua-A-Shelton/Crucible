using System.Numerics;
using System.Text.Json;
using Crucible.Assets;
using Crucible.Loop;
using Crucible.Platform;
using Crucible.UI;
using L = Crucible.Editor.UILayoutWorkspaceChecks;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Editor;

/// <summary>
/// The UI theme tab checking itself (ADR 0173), for CTest's
/// launcher.jit.ui-theme: run with the Diorama's project and
/// <c>--game-arg check-ui-theme=&lt;folder&gt;</c>. On a copy: Create makes a
/// theme and opens it, the project's theme unchanged; its preview says it
/// has no font until a style sets one; a token is added and renamed; a
/// selector that won't parse is refused; Button set to the token draws red
/// on Controls, and :hover green under the pointer; a click lists the
/// Applied Styles; a move, a transition, undo and redo, and Ctrl+S; a
/// layout of the project in the preview; a theme with comments says saving
/// drops them; the layout editor's Open Theme opens it; Assets' menu offers
/// the theme editor, Open in Default App and Show in Folder. The window is
/// saved as ui-theme.png.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class UIThemeWorkspaceChecks : GameSystem
{
    private const string FontGuid = "4c8e2a61-3f9d-4b07-a5e1-6d2c9b8f0a13";
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-ui-theme", out string? folder))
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
            ? $"UIThemeWorkspaceChecks: all {_checks} checks passed"
            : $"UIThemeWorkspaceChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        AssetChecks.OpenCopy(shell, Path.Combine(Path.GetFullPath(_folder), "ui-theme-project"),
            Path.Combine("Assets", "Scenes", "Village.crscene"));
        shell.RestoreLayout(null);
        yield return 3;
        Project project = shell.Project!;
        AssetDatabase database = shell.Database!;
        UIRoot root = shell.Main.Root;
        WindowHandle main = shell.Main.Window;
        string fonts = Path.Combine(project.AssetsFolder, "Fonts");
        Directory.CreateDirectory(fonts);
        File.Copy(Path.Combine(Shell.FontsFolder(), Shell.StarterFont), Path.Combine(fonts, Shell.StarterFont), overwrite: true);
        File.WriteAllText(Path.Combine(fonts, Shell.StarterFont + ".crmeta"), $$"""{ "Guid": "{{FontGuid}}", "Importer": "Font" }""");
        shell.RefreshAssets();
        yield return 2;

        // Create > UI Theme: one "*" style, opened in its tab, not chosen as the project's.
        AssetId before = project.UITheme;
        string? path = shell.CreateUITheme("");
        yield return 3;
        AssetEntry? entry = path is null ? null : database.Find(path);
        Check(path == "New UI Theme.crstyle" && entry is { Importer: "Style" }, "Create > UI Theme makes New UI Theme.crstyle", path ?? "none");
        if (entry is null)
        {
            yield break;
        }
        AssetId id = entry.Id;
        UIThemeWorkspace? tab = Tab(shell, id);
        Check(tab?.Theme is { IsDirty: false } && tab.Theme.File.Styles is [{ Selector: "*" }] && project.UITheme == before,
            "it opens in its tab with one * style, nothing unsaved, and isn't made the project's theme");
        if (tab?.Theme is not { } document)
        {
            yield break;
        }
        tab.SizeIndex = 0; // 1280 × 720
        yield return 4;
        Check(tab.Showing == "Controls" && tab.Preview.Content is not null, "the preview shows Controls");
        Check(tab.Problem.StartsWith("No font", StringComparison.Ordinal), "with no font set, the toolbar says so", tab.Problem);
        tab.SetValue(0, "Font", PropertyFields.Json(writer => writer.WriteStringValue(FontGuid)));
        yield return 4;
        Check(tab.Problem.Length == 0, "a * style setting Font: nothing to say", tab.Problem);

        // A token, added and renamed: red.
        string? token = tab.AddToken();
        Check(token == "token" && tab.RenameToken("token", "accent") && document.File.Tokens.Single().Key == "accent",
            "Add Token makes token, renamed accent");
        Check(!tab.RenameToken("accent", "not a name"), "a name with a space isn't a token name");
        tab.SetToken("accent", PropertyFields.Json(writer => writer.WriteStringValue("#e01010ff")));

        // A style: a selector that won't parse is refused, then Button set to the token.
        tab.AddStyle();
        Check(tab.Selected == 1 && document.File.Styles[1].Selector == "*", "Add Style adds one after the selected, selected");
        Check(!tab.SetSelector(1, ".panel >") && tab.SelectorProblem.Length > 0 && document.File.Styles[1].Selector == "*",
            "a selector that won't parse is refused and said, the file unchanged", tab.SelectorProblem);
        Check(tab.SetSelector(1, "Button") && tab.SelectorProblem.Length == 0, "a good one is taken");
        tab.SetValue(1, "Background", PropertyFields.Json(writer => writer.WriteStringValue("@accent")));
        yield return 4;
        Button? button = Descendants(tab.Preview.Content).OfType<Button>().FirstOrDefault(each => each.Text == "Button" && each.IsEnabled);
        Check(button is not null, "Controls has an enabled button");
        if (button is null)
        {
            yield break;
        }
        Vector2 inside = new(button.Bounds.X + 6, button.Bounds.Y + button.ActualSize.Y / 2); // clear of its text
        // The default theme fades Button's Background over 0.12 s, on the clock: waited out.
        Vector4 pixel = default;
        for (long started = Environment.TickCount64; Environment.TickCount64 - started < 3000; )
        {
            pixel = L.PixelAt(tab.Preview.Surface, inside);
            if (pixel.X > 0.7f && pixel.Y < 0.2f)
            {
                break;
            }
            yield return 1;
        }
        Check(pixel.X > 0.7f && pixel.Y < 0.2f, "a button set to @accent draws red", pixel.ToString());

        // :hover, green, shown with the pointer over it.
        tab.AddStyle();
        tab.SetSelector(2, "Button:hover");
        tab.SetValue(2, "Background", PropertyFields.Json(writer => writer.WriteStringValue("#10e010ff")));
        yield return 2;
        H(root, V.Motion(tab.Preview.ToView(inside)));
        for (long started = Environment.TickCount64; Environment.TickCount64 - started < 3000; )
        {
            yield return 1;
            pixel = L.PixelAt(tab.Preview.Surface, inside);
            if (pixel.Y > 0.7f && pixel.X < 0.2f)
            {
                break;
            }
        }
        Check((button.State & UIState.Hover) != 0 && pixel.Y > 0.7f && pixel.X < 0.2f, "pointed at, it's hovered and draws green", pixel.ToString());

        // A click: Applied Styles, the hover style's value winning over the token's.
        V.Click(root, tab.Preview.ToView(inside));
        yield return 2;
        IReadOnlyList<string> applied = tab.AppliedLines;
        Check(tab.Preview.Picked == button && applied.Count > 0 && applied[0].StartsWith("Button", StringComparison.Ordinal) &&
              applied.Contains("Background: \"#10e010ff\"") && applied.Contains("Background: \"@accent\" (overridden)"),
            "a click lists the styles applying to it, the token's value overridden", string.Join(" | ", applied));

        // Moved before Button: the file's order, the same look (more specific wins); undone.
        tab.MoveStyle(2, 1, TreeDropPosition.Before);
        yield return 1;
        Check(document.File.Styles[1].Selector == "Button:hover" && tab.Selected == 1, "a style moves before another, selected");
        document.Undo();
        yield return 1;
        Check(document.File.Styles[1].Selector == "Button", "undone, it's back");

        // A transition; Ctrl+Z, Ctrl+Y in the tab.
        tab.SetTransition(1, "Background", PropertyFields.Json(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("Duration", 0.2);
            writer.WriteString("Easing", "EaseOut");
            writer.WriteEndObject();
        }));
        Check(document.File.Write().Contains("\"Transitions\": { \"Background\": { \"Duration\": 0.2, \"Easing\": \"EaseOut\" } }", StringComparison.Ordinal),
            "a transition is written in the style", document.File.Write());
        tab.Tree.Focus();
        L.Key(root, main, Keycode.Z, KeyModifiers.Ctrl);
        yield return 1;
        Check(document.File.Styles[1].Transitions.Count == 0, "Ctrl+Z undoes it");
        L.Key(root, main, Keycode.Y, KeyModifiers.Ctrl);
        yield return 1;
        Check(document.File.Styles[1].Transitions.Count == 1 && document.IsDirty && tab.HasUnsavedChanges, "Ctrl+Y redoes it; the tab is marked");
        V.Save(shell.Main.Surface, Path.Combine(_folder, "ui-theme.png"));

        // Ctrl+S: the file, which reads as a theme and imports.
        L.Key(root, main, Keycode.S, KeyModifiers.Ctrl);
        yield return 3;
        string file = project.FileOf(path!);
        string saved = File.ReadAllText(file);
        Theme? read = null;
        try
        {
            read = Theme.Parse(saved);
        }
        catch (InvalidDataException exception)
        {
            Check(false, "the saved file reads", exception.Message);
        }
        Check(!document.IsDirty && !tab.HasUnsavedChanges && read?.Styles.Count == 3 && read.Tokens.ContainsKey("accent"),
            "Ctrl+S saves it, a theme of three styles and a token, and clears the tab's mark");
        ImportResult? imported = database.ImportAll().FirstOrDefault(result => result.Id == id);
        Check(imported is null || imported.Outcome != ImportOutcome.Failed, "it imports", imported?.Error ?? "");

        // A layout of the project in the preview.
        File.WriteAllText(Path.Combine(project.AssetsFolder, "Menu.crui"), """
            { "Type": "AnchorPanel", "Children": [ { "Type": "Button", "Text": "Go", "Anchors": "Center", "Width": 300, "Height": 100 } ] }
            """);
        shell.RefreshAssets();
        yield return 2;
        tab.Showing = "Menu.crui";
        for (long started = Environment.TickCount64; Environment.TickCount64 - started < 3000; )
        {
            yield return 1;
            pixel = L.PixelAt(tab.Preview.Surface, new Vector2(500, 330)); // inside the button, clear of its text and the pointer
            if (pixel.X > 0.7f && pixel.Y < 0.2f)
            {
                break;
            }
        }
        Check(tab.Showing == "Menu.crui" && tab.Preview.Content is AnchorPanel && pixel.X > 0.7f && pixel.Y < 0.2f,
            "a layout of the project shows with the theme", pixel.ToString());

        // A theme with comments, chosen as the project's with no font: the layout editor's Open Theme opens it, which says
        // saving drops the comments.
        File.WriteAllText(Path.Combine(project.AssetsFolder, "Plain.crstyle"), """
            {
              // A theme with no font.
              "$guid": "5b7e9c21-0d4f-4a83-b6e2-9f1c3a8d7e40",
              "Styles": [ { "Selector": "Label", "Set": { "FontSize": 20 } } ]
            }
            """);
        shell.RefreshAssets();
        AssetEntry? plain = database.Find("Plain.crstyle");
        if (plain is not null)
        {
            project.SetUITheme(plain.Id);
        }
        string? layoutPath = shell.CreateUILayout("");
        yield return 3;
        UILayoutWorkspace? layoutTab = shell.Workspaces.OfType<UILayoutWorkspace>().FirstOrDefault(each => each.Layout?.Path == layoutPath);
        layoutTab?.AddElement("Label");
        yield return 4;
        Check(layoutTab?.FontFix == "Open Theme", "the layout editor offers Open Theme", layoutTab?.FontFix ?? "no tab");
        layoutTab?.FixFont();
        yield return 3;
        UIThemeWorkspace? plainTab = plain is null ? null : Tab(shell, plain.Id);
        Check(plainTab is not null, "Open Theme opens the theme in its tab");
        yield return 2;
        Check(plainTab?.Problem.StartsWith("Saving here drops the file's comments. No font", StringComparison.Ordinal) == true,
            "a theme with comments and no font says both", plainTab?.Problem ?? "");

        // Assets' menu: the theme editor, and the file outside the editor (not run: they'd open the system's apps).
        AssetsPanel assets = shell.Main.DockSpace.Panels.OfType<AssetsPanel>().Single();
        assets.ShowFolder("");
        yield return 2;
        AssetTile? tile = assets.Tiles.FirstOrDefault(each => each.Path == "New UI Theme.crstyle");
        ContextMenu? menu = tile is null ? null : assets.ShowMenu(tile, default);
        string[] titles = menu is null ? [] : [.. menu.Items.OfType<MenuItem>().Select(item => item.Title)];
        Check(titles.Contains("Open in Edit UI Theme") && titles.Contains("Open in Default App") && titles.Contains("Show in Folder"),
            "a theme's menu opens it in the theme editor, in the default app, or in its folder", string.Join(", ", titles));
        menu?.Close();
        AssetTile? folder = assets.Tiles.FirstOrDefault(each => each.IsFolder);
        ContextMenu? folderMenu = folder is null ? null : assets.ShowMenu(folder, default);
        Check(folderMenu is not null && folderMenu.Items.OfType<MenuItem>().All(item => item.Title is not ("Open in Default App" or "Show in Folder")),
            "a folder's menu doesn't have them");
        folderMenu?.Close();
    }

    private static UIThemeWorkspace? Tab(Shell shell, AssetId id) =>
        shell.Workspaces.OfType<UIThemeWorkspace>().FirstOrDefault(workspace => workspace.Asset == id);

    private static void H(UIRoot root, params InputEvent[] events) => HierarchyChecks.Send(root, events);

    private static IEnumerable<UIElement> Descendants(UIElement? element)
    {
        if (element is null)
        {
            yield break;
        }
        foreach (UIElement child in element.Children)
        {
            yield return child;
            foreach (UIElement inner in Descendants(child))
            {
                yield return inner;
            }
        }
    }

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"UIThemeWorkspaceChecks: FAILED: {what} {detail}");
        }
    }
}
