using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// The Editor Settings window (ADR 0191): the person's own, kept with the
/// editor and in no project. Its sections are listed on the left, as Project
/// Settings' are; so far there's one, the C++ tools. A change is saved at
/// once, and isn't undone: that's for the project's.
/// </summary>
internal sealed class EditorSettingsPanel : EditorPanel
{
    private readonly Shell _shell;
    private readonly List<ToolRow> _rows = [];

    internal EditorSettingsPanel(Shell shell) : base("EditorSettings", "Editor Settings")
    {
        _shell = shell;
        Button entry = new()
        {
            Content = new Label("C++ Tools") { HorizontalAlignment = HorizontalAlignment.Start, Trimming = TextTrimming.End },
        };
        entry.Classes.Add("settings-section");
        entry.Classes.Add("selected");
        StackPanel sections = new();
        sections.Add(entry);
        ScrollView list = new() { Content = sections, Padding = new Thickness(6, 6, 6, 6), Width = 170 };
        list.Classes.Add("settings-list");
        DockPanel.SetDock(list, Dock.Left);

        StackPanel page = new() { Spacing = 6 };
        Label title = new("C++ Tools");
        title.Classes.Add("card-title");
        page.Add(title);
        CppTools tools = shell.Settings.CppTools;
        AddTool(page, "Compiler", () => tools.Compiler, path => tools.Compiler = path, found => found.Compiler);
        AddTool(page, "CMake", () => tools.CMake, path => tools.CMake = path, found => found.CMake);
        AddTool(page, "Ninja", () => tools.Ninja, path => tools.Ninja = path, found => found.Ninja);
        AddTool(page, "Clang", () => tools.Clang, path => tools.Clang = path, found => found.Clang);

        DockPanel all = new();
        all.Add(list);
        all.Add(new ScrollView { Content = page, Padding = new Thickness(12, 10, 12, 10) });
        AddChild(all);
    }

    /// <summary>The tools' rows: Compiler, CMake, Ninja, Clang.</summary>
    internal IReadOnlyList<ToolRow> Rows => _rows;

    protected override void OnAttached(UIRoot root)
    {
        _shell.Settings.CppTools.Forget(); // one may have been installed since
        Refresh();
    }

    private void AddTool(StackPanel page, string name, Func<string?> get, Action<string?> set, Func<FoundCppTools, FoundTool> found)
    {
        ToolRow row = new(name, get, found);
        row.Field.Committed += field => Set(field.Text.Trim());
        row.Browse.Clicked += _ => _shell.ChooseFile(name, OperatingSystem.IsWindows() ? ["exe"] : [], path =>
        {
            if (path is not null)
            {
                Set(path);
            }
        });
        _rows.Add(row);
        page.Add(row);

        void Set(string text)
        {
            string? path = text.Length == 0 ? null : text;
            if (path != get())
            {
                set(path);
                _shell.Settings.CppTools.Forget();
                _shell.SaveSettings();
            }
            Refresh();
        }
    }

    private void Refresh()
    {
        FoundCppTools found = _shell.Settings.CppTools.Find();
        foreach (ToolRow row in _rows)
        {
            row.Show(found);
        }
    }

    /// <summary>A tool: its path if the person set one, else in grey where it was found, and under it what's wrong.</summary>
    internal sealed class ToolRow : UIElement
    {
        private const float NameWidth = 72;

        private readonly Func<string?> _get;
        private readonly Func<FoundCppTools, FoundTool> _of;

        internal ToolRow(string name, Func<string?> get, Func<FoundCppTools, FoundTool> of)
        {
            _get = get;
            _of = of;
            StackPanel rows = new() { Spacing = 2 };
            Label label = new(name) { Width = NameWidth, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(label, Dock.Left);
            DockPanel.SetDock(Browse, Dock.Right);
            Found.Classes.Add("search-hint");
            AnchorPanel field = new();
            AnchorPanel.SetAnchors(Field, Anchors.Fill);
            AnchorPanel.SetAnchors(Found, Anchors.Left);
            field.Add(Field);
            field.Add(Found);
            DockPanel row = new();
            row.Add(label);
            row.Add(Browse);
            row.Add(field);
            rows.Add(row);
            Problem.Classes.Add("hint");
            rows.Add(Problem);
            AddChild(rows);
            Field.TextChanged += _ => ShowFound();
        }

        internal TextField Field { get; } = new();

        internal Label Found { get; } = new() { IsHitTestVisible = false };

        internal Button Browse { get; } = new("…") { Margin = new Thickness(6, 0, 0, 0) };

        internal Label Problem { get; } = new() { Wrap = true, Margin = new Thickness(NameWidth, 0, 0, 0) };

        internal void Show(FoundCppTools found)
        {
            FoundTool tool = _of(found);
            Field.Text = _get() ?? "";
            Found.Text = tool.Path.Length > 0 ? tool.Path : "Not found";
            Problem.Text = tool.Problem switch
            {
                ToolProblem.NotThere => "There's no file here",
                ToolProblem.NotCl => "This isn't Visual Studio's cl.exe",
                ToolProblem.NoLibclang => "There's no libclang beside it",
                _ => "",
            };
            Problem.Visibility = Problem.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowFound();
        }

        private void ShowFound() => Found.Visibility = Field.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
