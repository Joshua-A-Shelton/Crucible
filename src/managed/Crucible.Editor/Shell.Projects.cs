using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Scenes;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// New Project and the Plugins window (ADR 0153): a project made with the
/// official plugins ticked in its checklist, and the same checklist for the
/// open project. A change is applied by opening the project again; turning
/// off a plugin whose components scenes or prefabs use asks first, then
/// removes them from the files.
/// </summary>
internal sealed partial class Shell
{
    private const string ProjectsJitOnly = "The editor runs JIT only (ADR 0016)";
    private NewProjectDialog? _browsingNewProject;
    private Action<string?>? _fileChosen;

    /// <summary>
    /// The system's open-file dialog for an extension (ADR 0112's Import…):
    /// files of the kind named, with those extensions ("png"); the answer,
    /// null if cancelled, goes to <paramref name="chosen"/>.
    /// </summary>
    internal void ChooseFile(string kind, IReadOnlyList<string> extensions, Action<string?> chosen)
    {
        _fileChosen = chosen;
        Platform.Api.ShowOpenFileDialog(Main.Window, kind, string.Join(";", extensions));
    }

    /// <summary>The pending ChooseFile's answer, given by the checks in place of the system's dialog.</summary>
    internal bool AnswerChooseFile(string? answer)
    {
        if (_fileChosen is not { } chosen)
        {
            return false;
        }
        _fileChosen = null;
        chosen(answer);
        return true;
    }
    private Dialog? _stripQuestion;

    /// <summary>The New Project dialog while it's open, for the checks.</summary>
    internal NewProjectDialog? NewProjectDialog { get; private set; }

    /// <summary>The Plugins window while it's open, for the checks.</summary>
    internal PluginsDialog? PluginsDialog { get; private set; }

    /// <summary>The question before plugins' components are removed, while it's open, for the checks.</summary>
    internal Dialog? StripQuestion => _stripQuestion?.IsOpen == true ? _stripQuestion : null;

    private void RegisterProjectCommands()
    {
        Commands.Add(new Command("File.NewProject", "New Project…", () => ShowNewProject()));
        // A mod project uses the official plugins its game does (ADR 0144).
        Commands.Add(new Command("File.Plugins", "Plugins…", () => ShowPlugins(), () => Project is not null));
        Commands.Add(new Command("File.ProjectSettings", "Project Settings…", ShowProjectSettings, () => Project is { IsMod: false }));
        Commands.Add(new Command("File.EditorSettings", "Editor Settings…", ShowEditorSettings));
    }

    /// <summary>Every official plugin beside the editor, by name.</summary>
    internal IReadOnlyList<Plugin> AvailableOfficialPlugins() =>
        Crucible.Assets.OfficialPlugins.Read(Crucible.Assets.OfficialPlugins.Folder, [Crucible.Assets.OfficialPlugins.All], []);

    internal NewProjectDialog ShowNewProject()
    {
        if (NewProjectDialog is { IsOpen: true } open)
        {
            return open;
        }
        // In the user's home: beside the open project could land inside another's folder.
        NewProjectDialog dialog = new(this, AvailableOfficialPlugins(), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        dialog.Closed += _ => NewProjectDialog = null;
        NewProjectDialog = dialog;
        dialog.Open(Main.Root);
        return dialog;
    }

    // Browse…: the folder dialog's answer goes back to the New Project dialog.
    internal void BrowseNewProjectFolder(NewProjectDialog dialog, string start)
    {
        _browsingNewProject = dialog;
        Platform.Api.ShowOpenFolderDialog(Main.Window, start);
    }

    private bool NewProjectFolderChosen(string? folder)
    {
        if (_browsingNewProject is not { } dialog)
        {
            return false;
        }
        _browsingNewProject = null;
        if (folder is not null)
        {
            dialog.Folder = folder;
        }
        return true;
    }

    /// <summary>Why a project can't be made as <paramref name="name"/> in <paramref name="folder"/>; null if it can.</summary>
    internal static string? NewProjectProblem(string folder, string name)
    {
        if (!ProjectPlugins.IsName(name))
        {
            return $"\"{name}\" can't be a project's name: it names its code too, so use letters, digits, and _, not starting with a digit";
        }
        if (folder.Length == 0 || !Path.IsPathFullyQualified(folder))
        {
            return "Choose a folder for it";
        }
        string root = Path.Combine(folder, name);
        return Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any() || File.Exists(root)
            ? $"{root} is there already"
            : null;
    }

    /// <summary>
    /// Makes a project <c>&lt;folder&gt;/&lt;name&gt;</c> using the official
    /// plugins named, and opens it with a new scene (after asking about
    /// unsaved changes). Its project file, or null (saying why).
    /// </summary>
    internal string? NewProject(string folder, string name, IReadOnlyList<string> official)
    {
        if (NewProjectProblem(folder, name) is { } problem)
        {
            LogError($"Can't make the project: {problem}");
            return null;
        }
        string root = Path.Combine(folder, name);
        string file;
        try
        {
            Project project = Project.Create(root, name, official);
            file = project.ProjectFilePath;
            AddStarterUI(project);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogError($"Can't make the project: {exception.Message}");
            return null;
        }
        Log($"Made the project {name} in {root}");
        ConfirmDocuments(() => ConfirmDiscard("opening another project", () =>
        {
            if (OpenProject(file))
            {
                NewScene();
            }
        }));
        return file;
    }

    /// <summary>File name of the font a new project starts with, from the editor's Fonts folder.</summary>
    internal const string StarterFont = "NotoSans-Regular.ttf";

    /// <summary>
    /// What a new project's UI starts with (ADR 0168), since the engine has
    /// no font of its own: the editor's Noto Sans and its licence in
    /// Assets/Fonts, and Assets/UI/Theme.crstyle giving every element that
    /// font, chosen as the project's UI theme. Ordinary assets the project
    /// can change or delete. Files already there are kept and used (ADR
    /// 0173's Add Font and Theme, on an existing project).
    /// </summary>
    private static void AddStarterUI(Project project)
    {
        string fonts = Path.Combine(project.AssetsFolder, "Fonts");
        string ui = Path.Combine(project.AssetsFolder, "UI");
        Directory.CreateDirectory(fonts);
        Directory.CreateDirectory(ui);
        string source = FontsFolder();
        string fontFile = Path.Combine(fonts, StarterFont), fontMeta = fontFile + ".crmeta";
        string licence = Path.Combine(fonts, "OFL.txt"), themeFile = Path.Combine(ui, "Theme.crstyle");
        if (!File.Exists(fontFile))
        {
            File.Copy(Path.Combine(source, StarterFont), fontFile);
        }
        if (!File.Exists(licence))
        {
            File.Copy(Path.Combine(source, "OFL.txt"), licence);
        }
        AssetId font = GuidIn(fontMeta, "Guid") ?? AssetId.New();
        if (!File.Exists(fontMeta))
        {
            File.WriteAllText(fontMeta, $$"""
                {
                  "Guid": "{{font}}",
                  "Importer": "Font"
                }

                """);
        }
        AssetId theme = GuidIn(themeFile, "$guid") ?? AssetId.New();
        if (!File.Exists(themeFile))
        {
            File.WriteAllText(themeFile, $$"""
                {
                  "$guid": "{{theme}}",
                  "Styles": [
                    { "Selector": "*", "Set": { "Font": "{{font}}" } }
                  ]
                }

                """);
        }
        project.SetUITheme(theme);
    }

    // The ID a JSON file holds under `key`; null if there's no file, or no ID in it.
    private static AssetId? GuidIn(string file, string key)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(file));
            return document.RootElement.TryGetProperty(key, out JsonElement value) &&
                   AssetId.TryParse(value.GetString(), out AssetId id) ? id : null;
        }
        catch (Exception exception) when (exception is IOException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// The UI Layout Editor's Add Font and Theme (ADR 0173): the starter font
    /// and theme a new project gets, for a project with no UI theme set,
    /// imported at once. False (and logged) if it has a theme, or the files
    /// can't be written.
    /// </summary>
    internal bool AddFontAndTheme()
    {
        if (Project is not { IsMod: false } project || !project.UITheme.IsNone)
        {
            return false;
        }
        try
        {
            AddStarterUI(project);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogError($"Can't add the font and theme: {exception.Message}");
            return false;
        }
        RefreshAssets();
        Status($"Added {StarterFont} and Assets/UI/Theme.crstyle, chosen as the UI theme");
        return true;
    }

    internal PluginsDialog? ShowPlugins()
    {
        if (Project is not { } project)
        {
            return null;
        }
        if (PluginsDialog is { IsOpen: true } open)
        {
            return open;
        }
        // A mod's are the game's: it doesn't choose them (ADR 0190).
        IReadOnlyList<Plugin>? available = project.IsMod ? null : AvailableOfficialPlugins();
        HashSet<string> used = [.. project.OfficialPlugins.Select(plugin => plugin.Name)];
        PluginsDialog dialog = new(this, available, used, [.. project.Plugins.Where(plugin => !plugin.IsOfficial && !plugin.IsGames)], project.PluginProblems);
        dialog.Closed += _ => PluginsDialog = null;
        PluginsDialog = dialog;
        dialog.Open(Main.Root);
        return dialog;
    }

    /// <summary>
    /// The Plugins window's OK: the project to use the official plugins
    /// named. Nothing if that's what it uses now; otherwise unsaved changes
    /// asked about, the components of those turned off removed from its
    /// scenes and prefabs (asking first, if any use them), the list written,
    /// and the project opened again.
    /// </summary>
    internal void ChangeOfficialPlugins(IReadOnlyList<string> names)
    {
        if (Project is not { IsMod: false } project)
        {
            return;
        }
        string[] used = [.. project.OfficialPlugins.Select(plugin => plugin.Name).Order(StringComparer.Ordinal)];
        string[] chosen = [.. names.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        if (used.SequenceEqual(chosen) && !project.Official.Contains(Crucible.Assets.OfficialPlugins.All))
        {
            return;
        }
        if (used.SequenceEqual(chosen))
        {
            // "*" written as the names, as the checklist always writes them; nothing turned off.
            project.SetOfficial(chosen);
            return;
        }
        string[] off = [.. used.Except(chosen, StringComparer.Ordinal)];
        ConfirmDocuments(() => ConfirmDiscard("changing the project's plugins", () =>
        {
            HashSet<string> components = [.. off.SelectMany(ComponentsOf)];
            string[] files = components.Count > 0 ? [.. FilesUsing(project, components)] : [];
            if (files.Length == 0)
            {
                ApplyOfficialPlugins(project, chosen, off, components, files);
                return;
            }
            if (_stripQuestion?.IsOpen == true)
            {
                return;
            }
            string plugins = off.Length == 1 ? off[0] : string.Join(", ", off[..^1]) + " and " + off[^1];
            string listed = string.Join(", ", files.Take(5)) + (files.Length > 5 ? $", and {files.Length - 5} more" : "");
            _stripQuestion = new Dialog(
                $"Turn off {plugins}? {(off.Length == 1 ? "Its" : "Their")} components are removed from {FileCount(files.Length)}: {listed}. " +
                "This can't be undone in the editor: keep a copy in version control.",
                "Turn Off and Remove", "Cancel");
            _stripQuestion.Chosen += (_, choice) =>
            {
                _stripQuestion = null;
                if (choice == 0)
                {
                    ApplyOfficialPlugins(project, chosen, off, components, files);
                }
            };
            _stripQuestion.Open(Main.Root);
        }));
    }

    private static string FileCount(int count) => count == 1 ? "1 file" : $"{count} files";

    private void ApplyOfficialPlugins(Project project, string[] chosen, string[] off, HashSet<string> components, string[] files)
    {
        int stripped = 0;
        foreach (string path in files)
        {
            try
            {
                string file = project.FileOf(path);
                if (JsonNode.Parse(File.ReadAllText(file)) is { } root && StripComponents(root, components))
                {
                    Files.WriteAtomically(file, System.Text.Encoding.UTF8.GetBytes(
                        root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n"));
                    ++stripped;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                LogError($"Can't remove the components from {path}: {exception.Message}");
            }
        }
        try
        {
            project.SetOfficial(chosen);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            LogError($"Can't change the project's plugins: {exception.Message}");
            return;
        }
        if (off.Length > 0)
        {
            Log($"Turned off {string.Join(", ", off)}" + (stripped > 0
                ? $": removed {(off.Length == 1 ? "its" : "their")} components from {FileCount(stripped)}"
                : ""));
        }
        // Opened again with the new set, on its last scene.
        string projectFile = project.ProjectFilePath;
        if (OpenProject(projectFile))
        {
            NewScene();
            ReopenLastScene();
        }
    }

    /// <summary>
    /// The official plugin the project doesn't use that defines the
    /// component, by its saved name (ADR 0154); null if none does.
    /// </summary>
    internal string? OfficialPluginDefining(string component)
    {
        if (Project is not { IsMod: false } project)
        {
            return null;
        }
        HashSet<string> used = [.. project.OfficialPlugins.Select(plugin => plugin.Name)];
        return AvailableOfficialPlugins().Select(plugin => plugin.Name)
            .FirstOrDefault(name => !used.Contains(name) && ComponentsOf(name).Contains(component, StringComparer.Ordinal));
    }

    /// <summary>Turns on one more official plugin, as ticking it in the Plugins window and OK would.</summary>
    internal void TurnOnOfficialPlugin(string plugin)
    {
        if (Project is { IsMod: false } project)
        {
            ChangeOfficialPlugins([.. project.OfficialPlugins.Select(each => each.Name), plugin]);
        }
    }

    /// <summary>The components an official plugin's runtime assembly defines, by their saved names.</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = ProjectsJitOnly)]
    internal IEnumerable<string> ComponentsOf(string plugin) =>
        (_officialPlugins?.Assemblies ?? [])
        .Where(assembly => assembly.GetName().Name == plugin)
        .SelectMany(TypesOf)
        .Where(type => type.IsDefined(typeof(ComponentAttribute), inherit: false) && type.FullName is not null)
        .Select(type => type.FullName!);

    /// <summary>The project's scenes and prefabs (paths under Assets) using any of the components.</summary>
    internal static IEnumerable<string> FilesUsing(Project project, IReadOnlySet<string> components)
    {
        if (!Directory.Exists(project.AssetsFolder))
        {
            yield break;
        }
        foreach (string file in Directory.EnumerateFiles(project.AssetsFolder, "*", SearchOption.AllDirectories)
                     .Where(file => file.EndsWith(Scene.Extension, StringComparison.OrdinalIgnoreCase) ||
                                    file.EndsWith(Prefab.Extension, StringComparison.OrdinalIgnoreCase))
                     .Order(StringComparer.Ordinal))
        {
            string text;
            try
            {
                text = File.ReadAllText(file);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            if (components.Any(name => text.Contains($"\"{name}\"", StringComparison.Ordinal)) &&
                project.AssetPathOf(file) is { } path)
            {
                yield return path;
            }
        }
    }

    /// <summary>
    /// Removes the components from a scene or prefab file's JSON, wherever
    /// they are: an entity's, an instance's overrides, and the components an
    /// override removed. True if any were.
    /// </summary>
    internal static bool StripComponents(JsonNode node, IReadOnlySet<string> components)
    {
        bool changed = false;
        if (node is JsonObject obj)
        {
            if (obj["Components"] is JsonObject held)
            {
                foreach (string name in held.Select(pair => pair.Key).Where(components.Contains).ToArray())
                {
                    held.Remove(name);
                    changed = true;
                }
            }
            if (obj["Removed"] is JsonArray removed)
            {
                foreach (JsonNode? entry in removed.ToArray())
                {
                    if (entry?.GetValueKind() == JsonValueKind.String && components.Contains(entry.GetValue<string>()))
                    {
                        removed.Remove(entry);
                        changed = true;
                    }
                }
            }
            foreach (JsonNode? child in obj.Select(pair => pair.Value).ToArray())
            {
                changed |= child is not null && StripComponents(child, components);
            }
        }
        else if (node is JsonArray array)
        {
            foreach (JsonNode? child in array.ToArray())
            {
                changed |= child is not null && StripComponents(child, components);
            }
        }
        return changed;
    }
}

/// <summary>
/// File > New Project… (ADR 0153): its name, the folder it goes in, and the
/// official plugins it uses, every one ticked to start with.
/// </summary>
internal sealed class NewProjectDialog : Popup
{
    private readonly Shell _shell;
    private readonly TextField _folder;
    private readonly Label _note = new() { Wrap = true };
    private bool _answered;

    internal NewProjectDialog(Shell shell, IReadOnlyList<Plugin> official, string folder)
    {
        _shell = shell;
        IsModal = true;
        NameField = new TextField("MyGame") { MinWidth = 320 };
        _folder = new TextField(folder) { MinWidth = 320 };
        _note.Classes.Add("hint");
        Create = new Button("Create");
        Create.Classes.Add("primary");
        Button cancel = new("Cancel");
        Button browse = new("Browse…");
        Create.Clicked += _ => Answer(true);
        cancel.Clicked += _ => Answer(false);
        browse.Clicked += _ => shell.BrowseNewProjectFolder(this, Folder);
        NameField.TextChanged += _ => Check();
        _folder.TextChanged += _ => Check();

        Grid fields = new() { ColumnSpacing = 8, RowSpacing = 6 };
        fields.Columns.Add(GridLength.Auto);
        fields.Columns.Add(GridLength.Star(1));
        fields.Columns.Add(GridLength.Auto);
        fields.Rows.Add(GridLength.Auto);
        fields.Rows.Add(GridLength.Auto);
        void Place(UIElement element, int row, int column)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            fields.Add(element);
        }
        Place(new Label("Name") { VerticalAlignment = VerticalAlignment.Center }, 0, 0);
        Place(NameField, 0, 1);
        Place(new Label("Folder") { VerticalAlignment = VerticalAlignment.Center }, 1, 0);
        Place(_folder, 1, 1);
        Place(browse, 1, 2);

        // A form, wider than a question: the theme's cap on dialogs lifted.
        StackPanel body = new() { Spacing = 10, MaxWidth = float.PositiveInfinity };
        body.Classes.Add("dialog");
        body.Add(new Label("New Project") { Classes = { "heading" } });
        body.Add(fields);
        // The plugins scroll, so the dialog fits the start screen's small
        // window (ADR 0166) as well as the editor's.
        body.Add(new ScrollView { Content = PluginsDialog.Checklist(official, _ => true, Toggles), MaxHeight = 200 });
        body.Add(_note);
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.End };
        buttons.Add(cancel);
        buttons.Add(Create);
        body.Add(buttons);
        Content = body;
        Closed += _ => _answered = true;
        Check();
    }

    internal TextField NameField { get; }

    internal Button Create { get; }

    /// <summary>Each official plugin's box, by name.</summary>
    internal Dictionary<string, Toggle> Toggles { get; } = new(StringComparer.Ordinal);

    internal string Folder
    {
        get => _folder.Text.Trim();
        set => _folder.Text = value;
    }

    // What's wrong said, Create disabled until it's right.
    private void Check()
    {
        string? problem = Shell.NewProjectProblem(Folder, NameField.Text.Trim());
        _note.Text = problem ?? $"Made in {Path.Combine(Folder, NameField.Text.Trim())}";
        Create.State = (Create.State & ~UIState.Disabled) | (problem is null ? 0 : UIState.Disabled);
    }

    /// <summary>Create when <paramref name="create"/>, else Cancel.</summary>
    internal void Answer(bool create)
    {
        if (_answered || create && (Create.State & UIState.Disabled) != 0)
        {
            return;
        }
        _answered = true;
        Close();
        if (create)
        {
            _shell.NewProject(Folder, NameField.Text.Trim(), [.. Toggles.Where(pair => pair.Value.IsOn).Select(pair => pair.Key)]);
        }
    }
}

/// <summary>
/// File > Plugins… (ADR 0153): the official plugins the open project uses,
/// as a checklist, and its own plugins, listed. OK applies a change.
/// </summary>
internal sealed class PluginsDialog : Popup
{
    private readonly Shell _shell;
    private bool _answered;

    internal PluginsDialog(Shell shell, IReadOnlyList<Plugin>? official, IReadOnlySet<string> used, IReadOnlyList<Plugin> own,
        IReadOnlyList<string> problems)
    {
        _shell = shell;
        IsModal = true;
        Ok = new Button("OK");
        Ok.Classes.Add("primary");
        Button cancel = new("Cancel");
        Ok.Clicked += _ => Answer(true);
        cancel.Clicked += _ => Answer(false);

        // A form, wider than a question: the theme's cap on dialogs lifted.
        StackPanel body = new() { Spacing = 10, MaxWidth = float.PositiveInfinity };
        body.Classes.Add("dialog");
        body.Add(new Label("Plugins") { Classes = { "heading" } });
        if (official is not null)
        {
            body.Add(Checklist(official, used.Contains, Toggles));
        }
        body.Add(new Label("This project's plugins") { Classes = { "heading" } });
        if (own.Count == 0)
        {
            body.Add(new Label("None") { Classes = { "hint" } });
        }
        foreach (Plugin plugin in own)
        {
            body.Add(new Label(plugin.Manifest.Version.Length > 0 ? $"{plugin.Name} {plugin.Manifest.Version}" : plugin.Name));
            if (plugin.Description.Length > 0)
            {
                body.Add(new Label(plugin.Description) { Classes = { "hint" } });
            }
            Toggle shown = new("Show in Assets")
            {
                IsOn = shell.ShowsAll(plugin),
                ToolTip = "List all of this plugin's assets in the Assets panel, for working on it. Only for you.",
            };
            Shown[plugin.Name] = shown;
            body.Add(shown);
        }
        foreach (string problem in problems)
        {
            body.Add(new Label(problem) { Wrap = true, Classes = { "hint" } });
        }
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.End };
        buttons.Add(cancel);
        buttons.Add(Ok);
        body.Add(buttons);
        Content = body;
        Closed += _ => _answered = true;
    }

    internal Button Ok { get; }

    /// <summary>Each official plugin's box, by name.</summary>
    internal Dictionary<string, Toggle> Toggles { get; } = new(StringComparer.Ordinal);

    /// <summary>Show in Assets for each of the project's own (ADR 0190), by name.</summary>
    internal Dictionary<string, Toggle> Shown { get; } = new(StringComparer.Ordinal);

    /// <summary>OK when <paramref name="apply"/>, else Cancel.</summary>
    internal void Answer(bool apply)
    {
        if (_answered)
        {
            return;
        }
        _answered = true;
        Close();
        if (apply)
        {
            if (Shown.Any(pair => pair.Value.IsOn != (_shell.Project?.PluginNamed(pair.Key) is { } plugin && _shell.ShowsAll(plugin))))
            {
                _shell.SetShownPlugins([.. Shown.Where(pair => pair.Value.IsOn).Select(pair => pair.Key)]);
            }
            _shell.ChangeOfficialPlugins([.. Toggles.Where(pair => pair.Value.IsOn).Select(pair => pair.Key)]);
        }
    }

    /// <summary>"Official plugins": a box for each, with its description under it.</summary>
    internal static UIElement Checklist(IReadOnlyList<Plugin> official, Func<string, bool> ticked, Dictionary<string, Toggle> toggles)
    {
        StackPanel list = new() { Spacing = 4 };
        list.Add(new Label("Official plugins") { Classes = { "heading" } });
        foreach (Plugin plugin in official)
        {
            Toggle toggle = new(plugin.Name) { IsOn = ticked(plugin.Name) };
            toggles[plugin.Name] = toggle;
            list.Add(toggle);
            if (plugin.Description.Length > 0)
            {
                list.Add(new Label(plugin.Description) { Classes = { "hint" }, Margin = new Thickness(24, 0, 0, 2) });
            }
        }
        return list;
    }
}

/// <summary>
/// File > Build Plugins… (ADR 0191), when the project has more than one to
/// build: a box for each, then the folder they're built into.
/// </summary>
internal sealed class BuildPluginsDialog : Popup
{
    internal BuildPluginsDialog(Shell shell, IReadOnlyList<Plugin> plugins)
    {
        IsModal = true;
        Build = new Button("Build…") { State = UIState.Disabled };
        Build.Classes.Add("primary");
        Build.Clicked += _ => shell.ChoosePluginFolder([.. plugins.Where(plugin => Toggles[plugin.Name].IsOn)]);
        Button cancel = new("Cancel");
        cancel.Clicked += _ => Close();

        StackPanel list = new() { Spacing = 4 };
        foreach (Plugin plugin in plugins)
        {
            Toggle toggle = new(plugin.Name);
            toggle.Changed += _ => Build.State = Toggles.Values.Any(each => each.IsOn) ? Build.State & ~UIState.Disabled : Build.State | UIState.Disabled;
            Toggles[plugin.Name] = toggle;
            Label version = new(plugin.Manifest.Version) { Classes = { "hint" }, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(version, Dock.Right);
            DockPanel row = new() { Margin = new Thickness(0, 0, 12, 0) };
            row.Add(version);
            row.Add(toggle);
            list.Add(row);
        }
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.End };
        buttons.Add(Build);
        buttons.Add(cancel);
        StackPanel body = new() { Spacing = 10, MinWidth = 320 };
        body.Classes.Add("dialog");
        body.Add(new Label("Build Plugins") { Classes = { "heading" } });
        body.Add(new ScrollView { Content = list, MaxHeight = 200 });
        body.Add(buttons);
        Content = body;
    }

    internal Button Build { get; }

    /// <summary>Each plugin's box, by name.</summary>
    internal Dictionary<string, Toggle> Toggles { get; } = new(StringComparer.Ordinal);
}
