using System.Numerics;
using Crucible.Assets;
using Crucible.Loop;
using Crucible.Platform;
using Crucible.Render;
using Crucible.UI;
using H = Crucible.Editor.HierarchyChecks;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Editor;

/// <summary>
/// The UI layout tab checking itself (ADR 0167), for CTest's
/// launcher.jit.ui-layout: run with the Diorama's project and
/// <c>--game-arg check-ui-layout=&lt;folder&gt;</c>. On a copy given a UI
/// theme: Create makes a layout and opens it; a button is added, named,
/// classed, and placed, and the preview draws it with the theme's colour;
/// clicks in the preview select; dragging it moves its anchors' offsets as
/// one undo step; the tab's keys undo, redo, delete, and save; a move in
/// the tree, a duplicate, and a property that won't build; the saved file
/// imports and builds at runtime; opened again it reads back. The window is
/// saved as ui-layout.png.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class UILayoutWorkspaceChecks : GameSystem
{
    private const string Red = "#e01010";
    private const string FontGuid = "4c8e2a61-3f9d-4b07-a5e1-6d2c9b8f0a13";
    private const string TextureGuid = "7a3f5c19-2e8b-4d60-91c4-b5e7d2a8f036";
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-ui-layout", out string? folder))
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
            ? $"UILayoutWorkspaceChecks: all {_checks} checks passed"
            : $"UILayoutWorkspaceChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        AssetChecks.OpenCopy(shell, Path.Combine(Path.GetFullPath(_folder), "ui-layout-project"),
            Path.Combine("Assets", "Scenes", "Village.crscene"));
        shell.RestoreLayout(null);
        yield return 3;

        // The project's UI theme: buttons of class "game" red.
        Project project = shell.Project!;
        File.WriteAllText(Path.Combine(project.AssetsFolder, "GameTheme.crstyle"),
            $$"""{ "$guid": "9d2e41b7-5c3a-4e6f-8b10-7a4c2e9f1d35", "Styles": [ { "Selector": "Button.game", "Set": { "Background": "{{Red}}" } } ] }""");
        shell.RefreshAssets();
        AssetDatabase database = shell.Database!;
        if (database.Find("GameTheme.crstyle") is { } style)
        {
            project.SetUITheme(style.Id);
        }
        Check(!project.UITheme.IsNone, "the project has a UI theme");

        // Create > UI Layout: a file with an anchor panel, opened in its tab.
        int sceneUndos = shell.History.UndoCount;
        string? path = shell.CreateUILayout("New UI Layout.crui");
        yield return 3;
        AssetEntry? entry = path is null ? null : database.Find(path);
        Check(path == "New UI Layout.crui" && entry is not null, "Create > UI Layout makes New UI Layout.crui", path ?? "none");
        if (entry is null)
        {
            yield break;
        }
        AssetId id = entry.Id;
        Check(entry.Importer == "UILayout" && AssetTile.IconOf("UILayout") == "layout-template", "a layout imports as a UI layout, with its icon",
            entry.Importer);
        UILayoutWorkspace? tab = Tab(shell, id);
        Check(tab?.Layout is { IsDirty: false } && tab.Layout.Root.Type == "AnchorPanel", "it opens in its tab, an anchor panel, nothing unsaved");
        if (tab?.Layout is not { } document)
        {
            yield break;
        }
        UIRoot root = tab.Root!;
        WindowHandle main = shell.Main.Window;
        tab.SizeIndex = 0; // 1280 × 720

        // A button, named, classed, placed in the middle.
        tab.Select([]);
        Check(tab.AddElement("Button") && tab.Selected is [0], "Add Element puts a button in the selected panel, selected");
        Check(tab.Rename([0], "Play") && document.Root.Children[0].Name == "Play", "it's named");
        Check(!tab.Rename([0], "Play"), "naming it the same again is no change");
        document.Edit("Change Classes", "", top => top.Children[0].Classes = ["game"]);
        tab.SetProperty([0], "Anchors", UILayoutWorkspace.Json(writer => writer.WriteStringValue("Center")));
        tab.SetProperty([0], "Width", UILayoutWorkspace.Json(writer => writer.WriteNumberValue(300)));
        tab.SetProperty([0], "Height", UILayoutWorkspace.Json(writer => writer.WriteNumberValue(100)));
        yield return 4;
        Check(tab.Problem.StartsWith("No font", StringComparison.Ordinal) && document.IsDirty && tab.HasUnsavedChanges,
            "it builds, and the tab is marked; the theme gives its text no font, as the game would have none, and the toolbar says so",
            tab.Problem);
        Check(tab.FontFix == "Open Theme", "with a theme set, the toolbar offers to open it (ADR 0173)", tab.FontFix);

        // The theme given a font for every element (as a new project's is, ADR 0168): nothing more to say.
        string fonts = Path.Combine(project.AssetsFolder, "Fonts");
        Directory.CreateDirectory(fonts);
        File.Copy(Path.Combine(Shell.FontsFolder(), Shell.StarterFont), Path.Combine(fonts, Shell.StarterFont), overwrite: true);
        File.WriteAllText(Path.Combine(fonts, Shell.StarterFont + ".crmeta"), $$"""{ "Guid": "{{FontGuid}}", "Importer": "Font" }""");
        File.WriteAllText(Path.Combine(project.AssetsFolder, "GameTheme.crstyle"),
            $$"""{ "$guid": "9d2e41b7-5c3a-4e6f-8b10-7a4c2e9f1d35", "Styles": [ { "Selector": "*", "Set": { "Font": "{{FontGuid}}" } }, { "Selector": "Button.game", "Set": { "Background": "{{Red}}" } } ] }""");
        shell.RefreshAssets();
        yield return 4;
        Check(tab.Problem.Length == 0 && tab.FontFix.Length == 0, "given a font by the theme, the toolbar says nothing", tab.Problem);

        // No theme set (ADR 0173): Add Font and Theme, keeping the font already in Assets/Fonts.
        AssetId gameTheme = project.UITheme;
        project.SetUITheme(AssetId.None);
        yield return 4;
        Check(tab.Problem.StartsWith("No font", StringComparison.Ordinal) && tab.FontFix == "Add Font and Theme",
            "with no theme set, the toolbar offers Add Font and Theme", $"{tab.Problem} / {tab.FontFix}");
        tab.FixFont();
        yield return 4;
        string starter = Path.Combine(project.AssetsFolder, "UI", "Theme.crstyle");
        AssetEntry? added = database.Find("UI/Theme.crstyle");
        Check(added is not null && project.UITheme == added.Id && File.ReadAllText(starter).Contains(FontGuid, StringComparison.Ordinal),
            "it writes Assets/UI/Theme.crstyle with the font already there, and chooses it", project.UITheme.ToString());
        Check(tab.Problem.Length == 0 && tab.FontFix.Length == 0, "then the toolbar says nothing", $"{tab.Problem} / {tab.FontFix}");
        project.SetUITheme(gameTheme);
        yield return 4;
        Check(shell.History.UndoCount == sceneUndos + 1, "the tab's edits aren't in the editor's undo history (only Create is)",
            shell.History.UndoCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Check(tab.Preview.ElementOf(document.Root.Children[0]) is Button { Text: "Button" } built && built.Classes.Contains("game"),
            "the preview builds it");
        // The theme changed just now, and the default theme fades Button's Background over 0.12 s, on the clock: waited out.
        Vector4 pixel = default;
        for (long started = Environment.TickCount64; Environment.TickCount64 - started < 3000;)
        {
            pixel = PixelAt(tab.Preview.Surface, new Vector2(520, 330)); // inside it, clear of its text
            if (pixel.X > 0.7f && pixel.Y < 0.2f && pixel.Z < 0.2f)
            {
                break;
            }
            yield return 1;
        }
        Check(pixel.X > 0.7f && pixel.Y < 0.2f && pixel.Z < 0.2f, "the preview draws it with the project's UI theme", pixel.ToString());

        // Clicks in the preview select: the button, then the panel around it.
        tab.Select((int[]?)null);
        V.Click(root, tab.Preview.ToView(new Vector2(640, 360)));
        yield return 1;
        Check(tab.Selected is [0], "a click on the button in the preview selects it",
            tab.Selected is null ? "none" : string.Join('.', tab.Selected));
        V.Click(root, tab.Preview.ToView(new Vector2(60, 60)));
        yield return 1;
        Check(tab.Selected is [], "a click beside it selects the panel");

        // Dragged in the preview: its anchors' offsets move, one undo step.
        V.Click(root, tab.Preview.ToView(new Vector2(640, 360)));
        yield return 1;
        int undos = document.History.UndoCount;
        Vector2 from = tab.Preview.ToView(new Vector2(640, 360)), to = tab.Preview.ToView(new Vector2(740, 310));
        H.Send(root, V.Motion(from), V.Button(from, true), V.Motion((from + to) * 0.5f), V.Motion(to), V.Button(to, false));
        yield return 2;
        Anchors moved = LayoutProperties.ReadAnchors(document.Root.Children[0].Get("Anchors")!.Value);
        Check(Vector2.Distance(moved.OffsetMin, new Vector2(100, -50)) < 2 && moved.Min == new Vector2(0.5f) && document.History.UndoCount == undos + 1,
            "dragging it in the preview moves its anchors' offsets, one undo step", $"{moved}, {document.History.UndoCount - undos} steps");

        // The tab's keys, with focus in its tree.
        tab.Tree.Focus();
        Key(root, main, Keycode.Z, KeyModifiers.Ctrl);
        yield return 1;
        Check(document.Root.Children[0].Get("Anchors")?.GetString() == "Center", "Ctrl+Z undoes the drag");
        Key(root, main, Keycode.Y, KeyModifiers.Ctrl);
        yield return 1;
        Check(document.Root.Children[0].Get("Anchors")?.ValueKind == System.Text.Json.JsonValueKind.Object, "Ctrl+Y redoes it");

        // Moved in the tree into a stack panel, and back with an undo.
        tab.Select([]);
        tab.AddElement("StackPanel");
        yield return 1;
        UILayoutNode play = document.Root.Children[0], stack = document.Root.Children[1];
        tab.Move(new TreeDrop(tab.IdOf(play), tab.IdOf(stack), TreeDropPosition.Inside));
        yield return 1;
        Check(document.Root.Children.Count == 1 && document.Root.Children[0].Children.FirstOrDefault()?.Name == "Play" && tab.Selected is [0, 0],
            "dragged onto the stack panel in the tree, the button moves into it, selected");
        document.Undo();
        yield return 1;
        Check(document.Root.Children.Count == 2 && document.Root.Children[0].Name == "Play", "undone, it's back");

        // Duplicated: a new name. Deleted with the Delete key.
        tab.Select([0]);
        tab.DuplicateSelected();
        yield return 1;
        Check(document.Root.Children.Count == 3 && document.Root.Children[1].Name == "Play2" && tab.Selected is [1],
            "Duplicate copies it after it, named Play2", string.Join(",", document.Root.Children.Select(child => child.Name)));
        tab.Tree.Focus();
        Key(root, main, Keycode.Delete, KeyModifiers.None);
        yield return 1;
        Check(document.Root.Children.Count == 2 && document.Root.Children.All(child => child.Name != "Play2"), "Delete removes it");

        // A property that won't build: said in the toolbar, the last build kept.
        tab.SetProperty([0], "Spacing", UILayoutWorkspace.Json(writer => writer.WriteNumberValue(4)));
        yield return 1;
        Check(tab.Problem.Contains("has no property Spacing", StringComparison.Ordinal), "a property it doesn't have is said in the toolbar", tab.Problem);
        tab.SetProperty([0], "Spacing", null);
        yield return 1;
        Check(tab.Problem.Length == 0, "removed, it builds again");
        // The properties panel offers what's unset, its place in an anchor panel first.
        ComboBox? adder = H.Descendants(tab).OfType<ComboBox>().FirstOrDefault(box => box.Options.Count > 0 && box.Options[0] == "Add Property…");
        Check(adder is not null && adder.Options.Contains("Text") == false && adder.Options.Contains("ToolTip") && !adder.Options.Contains("Anchors"),
            "Add Property lists what's unset", adder is null ? "none" : string.Join(",", adder.Options));
        V.Save(shell.Main.Surface, Path.Combine(_folder, "ui-layout.png"));

        // Ctrl+S: the file, which imports and builds at runtime.
        tab.Tree.Focus();
        Key(root, main, Keycode.S, KeyModifiers.Ctrl);
        yield return 3;
        string file = project.FileOf(path!);
        Check(!document.IsDirty && !tab.HasUnsavedChanges && File.ReadAllText(file).Contains("\"Play\"", StringComparison.Ordinal),
            "Ctrl+S saves it and clears the tab's mark");
        ImportResult? imported = database.ImportAll().FirstOrDefault(result => result.Id == id);
        Check(imported is null || imported.Outcome != ImportOutcome.Failed, "it imports", imported?.Error ?? "");
        Check(database.Find(path!)?.Id == id, "it keeps its ID");
        UILayout? loaded = null;
        try
        {
            loaded = UILayout.Load(id);
        }
        catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException)
        {
            Check(false, "it loads at runtime", exception.Message);
        }
        Check(loaded?.Find<Button>("Play").Classes.Contains("game") == true, "built at runtime, Play is there");

        // Closed and opened again: read back.
        shell.CloseWorkspace(tab);
        yield return 2;
        Check(Tab(shell, id) is null, "its tab closes without asking, nothing unsaved");
        shell.OpenAsset(database.Find(path!)!);
        yield return 3;
        UILayoutWorkspace? again = Tab(shell, id);
        Check(again?.Layout?.Root.Children.FirstOrDefault()?.Name == "Play" && again.Problem.Length == 0, "opened again, it reads back");

        // A layout's image holds its texture only while it's shown (ADR 0168), and a
        // changed file that drops it lets go: a texture nothing else uses, so its
        // handle goes stale once released.
        string textures = Path.Combine(project.AssetsFolder, "Textures");
        File.Copy(Path.Combine(textures, "Grass.png"), Path.Combine(textures, "UIGrass.png"), overwrite: true);
        File.WriteAllText(Path.Combine(textures, "UIGrass.png.crmeta"), $$"""{ "Guid": "{{TextureGuid}}", "Importer": "Texture" }""");
        shell.RefreshAssets();
        yield return 2;
        UILayout pictured = UILayout.Parse($$"""
            { "Type": "StackPanel", "Children": [ { "Type": "Image", "Name": "Picture", "Texture": "{{TextureGuid}}", "Stretch": "Fill" } ] }
            """);
        Image picture = pictured.Find<Image>("Picture");
        Check(picture.Texture.Generation == 0, "built but not shown, the image holds no texture");
        UIRoot shown = new() { Content = pictured.Root };
        TextureHandle held = picture.Texture;
        for (int wait = 0; wait < 120 && !held.IsReady; ++wait)
        {
            yield return 1;
        }
        Check(held.IsReady, "shown, it acquires its texture");
        pictured.Reload("""{ "Type": "StackPanel", "Children": [ { "Type": "Image", "Name": "Picture" } ] }""");
        yield return 4;
        Check(pictured.Find<Image>("Picture") == picture && picture.TextureAsset.IsNone && picture.Stretch == Stretch.Uniform && !held.IsReady,
            "a changed file without the texture releases it, and Stretch goes back to its default");
        pictured.Reload($$"""{ "Type": "StackPanel", "Children": [ { "Type": "Image", "Name": "Picture", "Texture": "{{TextureGuid}}" } ] }""");
        held = picture.Texture;
        for (int wait = 0; wait < 120 && !held.IsReady; ++wait)
        {
            yield return 1;
        }
        shown.Content = null;
        yield return 4;
        Check(held.Generation != 0 && !held.IsReady && picture.Texture.Generation == 0, "taken off the screen, it releases it");
    }

    private static UILayoutWorkspace? Tab(Shell shell, AssetId id) =>
        shell.Workspaces.OfType<UILayoutWorkspace>().FirstOrDefault(workspace => workspace.Asset == id);

    internal static void Key(UIRoot root, WindowHandle window, uint keycode, KeyModifiers modifiers) => H.Send(root,
        new InputEvent { Type = InputEventType.KeyDown, Keycode = keycode, Modifiers = (uint)modifiers, Window = window },
        new InputEvent { Type = InputEventType.KeyUp, Keycode = keycode, Modifiers = (uint)modifiers, Window = window });

    // The preview's image at a pixel, as 0..1 RGBA.
    internal static Vector4 PixelAt(SurfaceHandle surface, Vector2 at)
    {
        Render.Api.SurfaceTexture(surface, out TextureHandle texture);
        TextureSize size = Render.Api.TextureSize(texture);
        byte[] bgra = new byte[size.Width * size.Height * 4];
        Render.Api.ReadSurfacePixels(surface, bgra);
        int x = Math.Clamp((int)at.X, 0, (int)size.Width - 1), y = Math.Clamp((int)at.Y, 0, (int)size.Height - 1);
        int i = (y * (int)size.Width + x) * 4;
        return new Vector4(bgra[i + 2], bgra[i + 1], bgra[i], bgra[i + 3]) / 255f;
    }

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"UILayoutWorkspaceChecks: FAILED: {what} {detail}");
        }
    }
}
