using System.Numerics;
using Crucible.Loop;
using Crucible.Platform;
using Crucible.UI;
using H = Crucible.Editor.HierarchyChecks;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Editor;

/// <summary>
/// The start screen checking itself (ADR 0166), for CTest's
/// launcher.jit.start-screen, and for install.editor on the installed
/// editor: run without a project, with
/// <c>--game-arg check-start-screen=&lt;folder&gt;</c>, a settings file of its
/// own, and the Diorama's warm project to copy. Started without a project,
/// the main window is a small one showing the start screen instead of its
/// panels, menus, and bars; the recent
/// projects are listed newest first, one gone since marked Missing (saved as
/// start-screen.png), each with its icon; New Project… fits the small
/// window; a project's ⋯ menu; Delete Project… moves it to a Trash of the
/// check's own (asked first); Remove takes a missing one off the list and
/// the settings file; a
/// click on a project opens it, and the window grows back into the editor.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class StartScreenChecks : GameSystem
{
    private const int ScancodeEscape = 41;
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";
    private string? _settings;

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-start-screen", out string? folder))
        {
            Enabled = false;
            return;
        }
        _folder = Path.GetFullPath(folder);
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
            ? $"StartScreenChecks: all {_checks} checks passed"
            : $"StartScreenChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        Directory.CreateDirectory(_folder);
        Check(shell.Project is null && shell.StartScreen is { } shown && shell.Main.Instead == shown.Page &&
              shell.Main.DockSpace.Parent is null,
            "started without a project, the window shows the start screen instead of its panels");
        Check(shell.Main.TitleBar.Leading is null && shell.Main.TitleBar.Center is null &&
              shell.Main.StatusBar.Visibility == Visibility.Collapsed &&
              shell.Main.TitleBar.MaximizeButton.Visibility == Visibility.Collapsed,
            "a small window: no menus, Play bar, status bar, or maximizing");
        // Headless runs (the tests) have no system window, so no size.
        bool sized = Platform.Api.WindowSize(shell.Main.Window) != Vector2.Zero;
        Check(!sized || Platform.Api.WindowSize(shell.Main.Window) == EditorWindow.InsteadSize, "at the start screen's size",
            Platform.Api.WindowSize(shell.Main.Window).ToString());

        // Two recent projects: a copy of the Diorama, and one gone since.
        string copy = Path.Combine(_folder, "start-screen-project");
        if (Directory.Exists(copy))
        {
            Directory.Delete(copy, recursive: true);
        }
        string source = AssetChecks.SourceProjectFile(shell);
        AssetChecks.CopyProject(Path.GetDirectoryName(source)!, copy, AssetChecks.IsWarm(shell));
        string project = Path.Combine(copy, Path.GetFileName(source));
        string gone = Path.Combine(_folder, "Gone", "Gone.crproject");
        shell.Settings.RecentProjects.Clear();
        shell.Settings.AddRecentProject(gone);
        shell.Settings.AddRecentProject(project);
        StartScreen screen = shell.StartScreen!;
        screen.Refresh();
        yield return 3;
        IReadOnlyList<UIElement> rows = screen.Rows;
        Check(rows.Count == 2 && H.Descendants(rows[0]).OfType<Button>().FirstOrDefault() is { ToolTip: var tip } &&
              tip == Path.GetFullPath(project),
            "the recent projects are listed, newest first, each a button opening it", $"{rows.Count} rows");
        Check(rows.Count == 2 && rows[1].Classes.Contains("start-missing") &&
              H.Descendants(rows[1]).OfType<Label>().Any(label => label.Text == "Missing") &&
              H.Descendants(rows[1]).OfType<Button>().Any(button => button.Text == "Remove"),
            "one gone since is marked Missing, with Remove");
        Check(H.Descendants(screen.Page).OfType<Button>().Count(button => button.Text is "New Project…" or "Open Project…") == 2,
            "with New Project… and Open Project…");
        Check(rows.All(row => H.Descendants(row).OfType<Image>().Any(icon => icon.Texture.Generation != 0)),
            "each project shows its icon, or Crucible's");
        V.Save(shell.Main.Surface, Path.Combine(_folder, "start-screen.png"));

        // New Project… fits the small window: its plugins scroll.
        NewProjectDialog dialog = shell.ShowNewProject();
        yield return 3;
        float room = EditorWindow.InsteadSize.Y - shell.Main.TitleBar.Bounds.Height;
        Check(dialog.IsOpen && dialog.Bounds.Height <= room, "New Project… fits the start screen's window",
            $"{dialog.Bounds.Height} of {room}");
        dialog.Close();
        yield return 2;

        // The ⋯ menu: Show in Folder, Remove from List, Delete Project….
        if (H.Descendants(rows[0]).OfType<IconButton>().FirstOrDefault() is { } more)
        {
            V.Click(shell.Main.Root, V.Center(more));
        }
        yield return 2;
        Check(shell.Project is null, "without opening the project");
        string[] items = screen.LastMenu is { IsOpen: true } menu
            ? [.. menu.Items.OfType<MenuItem>().Select(item => item.Title)]
            : [];
        Check(items.SequenceEqual(["Show in Folder", "Remove from List", "Delete Project…"]),
            "a project's ⋯ opens Show in Folder, Remove from List, and Delete Project…", string.Join(", ", items));
        H.Send(shell.Main.Root, H.KeyDown(ScancodeEscape, Keycode.Escape));
        yield return 2;
        Check(screen.LastMenu is { IsOpen: false }, "and Escape closes it");

        // Remove takes the missing one off the list, and out of the settings file.
        if (H.Descendants(rows[1]).OfType<Button>().FirstOrDefault(button => button.Text == "Remove") is { } remove)
        {
            V.Click(shell.Main.Root, V.Center(remove));
        }
        yield return 3;
        Check(screen.Rows.Count == 1 && !shell.Settings.RecentProjects.Contains(Path.GetFullPath(gone)),
            "Remove takes a missing project off the list", $"{screen.Rows.Count} rows");
        Check(_settings is null || !EditorSettings.Load(_settings).RecentProjects.Contains(Path.GetFullPath(gone)),
            "and out of the settings file");

        // Delete Project… asks, then moves the folder to the Trash (a trash
        // of the check's own on Linux; on Windows only the question and
        // Cancel are tried, keeping the Recycle Bin out of it).
        string doomed = Path.Combine(_folder, "Doomed");
        if (Directory.Exists(doomed))
        {
            Directory.Delete(doomed, recursive: true);
        }
        Directory.CreateDirectory(doomed);
        string doomedProject = Path.Combine(doomed, "Doomed.crproject");
        // With an icon of its own: an image in its Assets, named in its Build settings.
        const string iconId = "5b0c3a3e-8c51-4a8e-9a43-1d2f6f0e7c11";
        Directory.CreateDirectory(Path.Combine(doomed, "Assets"));
        File.Copy(Path.Combine(Path.GetDirectoryName(Environment.ProcessPath ?? "") ?? "", "Crucible.png"), Path.Combine(doomed, "Assets", "Icon.png"));
        File.WriteAllText(Path.Combine(doomed, "Assets", "Icon.png.crmeta"), $"{{ \"Guid\": \"{iconId}\", \"Importer\": \"Texture\" }}");
        File.WriteAllText(doomedProject, $"{{ \"Name\": \"Doomed\", \"Build\": {{ \"Icon\": \"{iconId}\" }} }}");
        string trash = Path.Combine(_folder, "trash-home");
        if (Directory.Exists(trash))
        {
            Directory.Delete(trash, recursive: true);
        }
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", trash);
        shell.Settings.AddRecentProject(doomedProject);
        screen.Refresh();
        yield return 3;
        Crucible.Render.TextureHandle Icon(UIElement row) =>
            H.Descendants(row).OfType<Image>().FirstOrDefault()?.Texture ?? default;
        Check(Icon(screen.Rows[0]).Generation != 0 && !Icon(screen.Rows[0]).Equals(Icon(screen.Rows[1])),
            "a project with an icon of its own shows it");
        if (H.Descendants(screen.Rows[0]).OfType<IconButton>().FirstOrDefault() is { } doomedMore)
        {
            V.Click(shell.Main.Root, V.Center(doomedMore));
        }
        yield return 2;
        if (screen.LastMenu?.Items.OfType<MenuItem>().FirstOrDefault(item => item.Title == "Delete Project…") is { } delete)
        {
            V.Click(shell.Main.Root, V.Center(delete));
        }
        yield return 3;
        Check(screen.DeleteQuestion is { IsOpen: true } asked &&
              asked.Message.Contains("Delete Doomed?", StringComparison.Ordinal),
            "Delete Project… asks first", screen.DeleteQuestion?.Message ?? "no question");
        // Only Linux's Trash can be moved for the check (XDG_DATA_HOME); the
        // Recycle Bin and macOS's Trash are the user's own, so there it's Cancel.
        string answer = !OperatingSystem.IsLinux() ? "Cancel" : $"Move to {ProjectTrash.TrashName}";
        if (screen.DeleteQuestion is { } question &&
            H.Descendants(question).OfType<Button>().FirstOrDefault(button => button.Text == answer) is { } choice)
        {
            V.Click(shell.Main.Root, V.Center(choice));
        }
        yield return 3;
        if (!OperatingSystem.IsLinux())
        {
            Check(Directory.Exists(doomed) && screen.Rows.Count == 2, "Cancel keeps the project");
            shell.RemoveRecentProject(Path.GetFullPath(doomedProject));
            screen.Refresh();
        }
        else
        {
            Check(!Directory.Exists(doomed) && Directory.Exists(Path.Combine(trash, "Trash", "files", "Doomed")) &&
                  File.ReadAllText(Path.Combine(trash, "Trash", "info", "Doomed.trashinfo"))
                      .Contains($"Path={doomed}", StringComparison.Ordinal),
                "Move to Trash moves the folder to the Trash, saying where it came from");
            Check(screen.Rows.Count == 1, "and takes it off the list", $"{screen.Rows.Count} rows");
        }
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", null);
        yield return 2;

        // A click on a project opens it, and the panels come back.
        V.Click(shell.Main.Root, V.Center(screen.Rows[0]));
        yield return 5;
        Check(shell.Project?.ProjectFilePath == Path.GetFullPath(project), "a click on a project opens it",
            shell.Project?.ProjectFilePath ?? "none");
        Check(shell.StartScreen is null && shell.Main.Instead is null && shell.Main.DockSpace.Parent is not null,
            "and the panels take the start screen's place");
        Check(shell.Main.TitleBar.Leading == shell.Main.MenuBar && shell.Main.TitleBar.Center == shell.Toolbar &&
              shell.Main.StatusBar.Visibility == Visibility.Visible &&
              (!sized || Platform.Api.WindowSize(shell.Main.Window) != EditorWindow.InsteadSize),
            "the window grows back into the editor, its menus and bars back",
            Platform.Api.WindowSize(shell.Main.Window).ToString());
    }

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"StartScreenChecks: FAILED: {what} {detail}");
        }
    }
}
