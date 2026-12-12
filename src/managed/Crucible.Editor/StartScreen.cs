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

    private UIElement Row(string project)
    {
        string name = Path.GetFileNameWithoutExtension(project);
        string folder = Path.GetDirectoryName(project) ?? "";
        StackPanel text = new() { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Start };
        text.Add(new Label(name));
        Label where = new(folder) { Margin = new Thickness(0) };
        where.Classes.Add("row-detail");
        text.Add(where);
        if (File.Exists(project))
        {
            Button row = new() { Content = text, ToolTip = project };
            row.Classes.Add("start-project");
            row.Clicked += _ => _shell.OpenProjectAndScene(project);
            return row;
        }
        // Gone since (moved, deleted, a drive not mounted): say so, and let
        // it be taken off the list.
        DockPanel missing = new();
        Button remove = new("Remove") { VerticalAlignment = VerticalAlignment.Center };
        remove.Clicked += _ =>
        {
            _shell.RemoveRecentProject(project);
            Refresh();
        };
        DockPanel.SetDock(remove, Dock.Right);
        missing.Add(remove);
        Label gone = new("Missing") { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        gone.Classes.Add("hint");
        DockPanel.SetDock(gone, Dock.Right);
        missing.Add(gone);
        missing.Add(text);
        missing.Classes.Add("start-missing");
        return missing;
    }
}
