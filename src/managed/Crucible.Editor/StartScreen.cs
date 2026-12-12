using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// What the main window shows instead of its panels when the editor starts
/// without a project (ADR 0166): the recent projects, newest first, each
/// opened by a click; one whose file is gone marked Missing, with Remove;
/// and New Project… and Open Project…. The window is small while it
/// shows (<see cref="EditorWindow.Instead"/>).
/// </summary>
internal sealed class StartScreen
{
    private readonly Shell _shell;
    private readonly StackPanel _recent = new() { Spacing = 4 };

    /// <summary>What the main window shows: the buttons above, the recent projects filling the rest.</summary>
    public DockPanel Page { get; } = new() { Margin = new Thickness(24, 16, 24, 16) };

    public StartScreen(Shell shell)
    {
        _shell = shell;
        Page.Classes.Add("start-screen");
        StackPanel top = new() { Spacing = 12 };
        Label title = new(EngineInfo.Name);
        title.Classes.Add("start-title");
        top.Add(title);

        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
        Button create = new("New Project…");
        create.Classes.Add("primary");
        create.Clicked += _ => shell.Commands.Find("File.NewProject")!.Execute();
        Button open = new("Open Project…");
        open.Clicked += _ => shell.Commands.Find("File.OpenProject")!.Execute();
        buttons.Add(create);
        buttons.Add(open);
        top.Add(buttons);

        Label heading = new("Recent Projects") { Margin = new Thickness(0, 12, 0, 4) };
        heading.Classes.Add("field-header");
        top.Add(heading);
        DockPanel.SetDock(top, Dock.Top);
        Page.Add(top);
        Page.Add(new ScrollView { Content = _recent });
        Refresh();
    }

    /// <summary>The recent projects' rows, as the settings have them.</summary>
    internal IReadOnlyList<UIElement> Rows => [.. _recent.Children];

    /// <summary>The menu a row's ⋯ or a right-click opened last, for the checks.</summary>
    internal ContextMenu? LastMenu { get; private set; }

    /// <summary>The Delete Project… question while it's asked, for the checks.</summary>
    internal Dialog? DeleteQuestion { get; private set; }

    // Each project's icon, loaded once while the screen shows (ADR 0140's
    // icon, or none for Crucible's).
    private readonly Dictionary<string, Crucible.Render.TextureHandle> _icons = [];
    private Crucible.Render.TextureHandle _crucibleIcon;

    /// <summary>Lists the recent projects again (after one is removed).</summary>
    public void Refresh()
    {
        _recent.Clear();
        List<string> projects = _shell.Settings.RecentProjects;
        if (projects.Count == 0)
        {
            Label none = new("No recent projects");
            none.Classes.Add("hint");
            _recent.Add(none);
            return;
        }
        foreach (string project in projects)
        {
            _recent.Add(Row(project));
        }
    }

    /// <summary>Frees the icons, once the screen has given way to the panels.</summary>
    public void Dispose()
    {
        foreach (Crucible.Render.TextureHandle icon in _icons.Values)
        {
            if (icon.Generation != 0)
            {
                Crucible.Render.Api.UnloadTexture(icon);
            }
        }
        _icons.Clear();
        if (_crucibleIcon.Generation != 0)
        {
            Crucible.Render.Api.UnloadTexture(_crucibleIcon);
            _crucibleIcon = default;
        }
    }

    private Image IconOf(string project)
    {
        if (!_icons.TryGetValue(project, out Crucible.Render.TextureHandle icon))
        {
            icon = File.Exists(project) ? IconFiles.ProjectTexture(project) : default;
            _icons[project] = icon;
        }
        if (icon.Generation == 0)
        {
            if (_crucibleIcon.Generation == 0)
            {
                _crucibleIcon = IconFiles.TitleBarTexture();
            }
            icon = _crucibleIcon;
        }
        Image image = new()
        {
            Texture = icon, Stretch = Stretch.Uniform, Width = 32, Height = 32,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
        };
        image.Classes.Add("start-icon");
        return image;
    }

    private UIElement Row(string project)
    {
        string name = Path.GetFileNameWithoutExtension(project);
        string folder = Path.GetDirectoryName(project) ?? "";
        StackPanel text = new() { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Add(new Label(name));
        Label where = new(folder) { Margin = new Thickness(0) };
        where.Classes.Add("row-detail");
        text.Add(where);
        DockPanel content = new();
        Image icon = IconOf(project);
        DockPanel.SetDock(icon, Dock.Left);
        content.Add(icon);
        if (File.Exists(project))
        {
            // ⋯ beside the button, not in it, so its click isn't the row's.
            content.Add(text);
            Button open = new() { Content = content, ToolTip = project };
            open.Classes.Add("start-project");
            open.Clicked += _ => _shell.OpenProjectAndScene(project);
            IconButton more = new("ellipsis-vertical", "More") { VerticalAlignment = VerticalAlignment.Center };
            more.Clicked += _ => ShowMenu(project, more, new System.Numerics.Vector2(more.Bounds.X, more.Bounds.Bottom));
            DockPanel row = new();
            row.Classes.Add("start-row");
            DockPanel.SetDock(more, Dock.Right);
            row.Add(more);
            row.Add(open);
            row.PointerDown += (_, e) =>
            {
                if (e.Button == PointerButton.Right && !e.Handled)
                {
                    e.Handled = true;
                    ShowMenu(project, row, e.Position);
                }
            };
            return row;
        }
        // Gone since (moved, deleted, a drive not mounted): say so, and let
        // it be taken off the list.
        DockPanel missing = new();
        Button remove = new("Remove") { VerticalAlignment = VerticalAlignment.Center };
        remove.Clicked += _ => Remove(project);
        DockPanel.SetDock(remove, Dock.Right);
        content.Add(remove);
        Label gone = new("Missing") { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        gone.Classes.Add("hint");
        DockPanel.SetDock(gone, Dock.Right);
        content.Add(gone);
        content.Add(text);
        missing.Add(content);
        missing.Classes.Add("start-missing");
        return missing;
    }

    private void ShowMenu(string project, UIElement at, System.Numerics.Vector2 position)
    {
        ContextMenu menu = new();
        string folder = Path.GetDirectoryName(project) ?? "";
        menu.Add("Show in Folder", () => ProjectTrash.ShowInFolder(folder));
        menu.Add("Remove from List", () => Remove(project));
        menu.AddSeparator();
        menu.Add("Delete Project…", () => AskToDelete(project));
        LastMenu = menu;
        menu.Open(at, position);
    }

    private void Remove(string project)
    {
        _shell.RemoveRecentProject(project);
        Refresh();
    }

    // Asked first; the folder goes to the Trash, where it can be restored.
    private void AskToDelete(string project)
    {
        string name = Path.GetFileNameWithoutExtension(project);
        string folder = Path.GetDirectoryName(project) ?? "";
        Dialog question = new($"Delete {name}? Its folder {folder} goes to the {ProjectTrash.TrashName}.",
            $"Move to {ProjectTrash.TrashName}", "Cancel");
        question.Chosen += (_, choice) =>
        {
            DeleteQuestion = null;
            if (choice != 0)
            {
                return;
            }
            if (ProjectTrash.MoveToTrash(folder) is { } why)
            {
                _shell.Log($"Can't delete {name}: {why}");
                return;
            }
            _shell.Log($"Moved {name} to the {ProjectTrash.TrashName} ({folder})");
            Remove(project);
        };
        DeleteQuestion = question;
        question.Open(_shell.Main.Root);
    }
}
