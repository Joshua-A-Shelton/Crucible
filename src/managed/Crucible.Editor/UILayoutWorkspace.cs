using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Crucible.Assets;
using Crucible.Platform;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// A UI layout edited in place (ADR 0167): its tab, opened from a
/// <c>.crui</c>, one per layout. The element tree on the left (drag to
/// reorder or move into another element, F2 to rename, Delete, Ctrl+D to
/// duplicate); the layout built live in the middle, drawn with the game's
/// UI theme at a chosen screen size, where a click selects and an element
/// in an anchor panel drags to move; the selected element's name, classes,
/// and properties on the right. It has its own undo history (Ctrl+Z,
/// Ctrl+Y while focus is in it); Ctrl+S saves the file; the toolbar says
/// what wouldn't build.
/// </summary>
internal sealed partial class UILayoutWorkspace : Workspace
{
    /// <summary>The workspace's ID, as registered.</summary>
    internal const string WorkspaceKey = "UILayout";

    /// <summary>The screen sizes the preview offers; the last is the Game panel's.</summary>
    internal static readonly string[] Sizes = ["1280 × 720", "1920 × 1080", "2560 × 1440", "1080 × 1920", "Game panel"];

    // The element types most layouts use, first in Add Element; the rest under More.
    private static readonly string[] CommonPanels = ["AnchorPanel", "StackPanel", "Grid", "DockPanel", "ScrollView"];

    private static readonly string[] CommonControls =
        ["Label", "Button", "Toggle", "Slider", "Spinner", "ComboBox", "TextField", "NumberField", "ListBox", "Image"];

    private readonly Shell _shell;
    private readonly StackPanel _details = new() { Spacing = 6 };
    private readonly Label _problem = new() { VerticalAlignment = VerticalAlignment.Center, Trimming = TextTrimming.End };
    // Beside "No font" (ADR 0173): Add Font and Theme with no theme set, else Open Theme.
    private readonly Button _fontFix = new() { VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly ComboBox _size = new() { Options = Sizes, SelectedIndex = 1, Width = 120 };
    private readonly List<UILayoutNode> _rows = [];
    private readonly Dictionary<UILayoutNode, ulong> _idOf = new(ReferenceEqualityComparer.Instance);
    private readonly Button _add;
    private bool _refreshing;
    private string _shownFor = "";
    private TextField? _nameField;

    public UILayoutWorkspace(Shell shell) : base(TitleOf(shell, Opening?.Asset ?? AssetId.None))
    {
        _shell = shell;
        Tree = new LayoutTree(this) { CanDrag = true, ChildrenOf = ChildrenOf, BindRow = BindRow };
        Tree.SelectionChanged += tree =>
        {
            if (!_refreshing)
            {
                Select(tree.SelectedNode is { } id ? PathOf(_rows[(int)id - 1]) : null);
            }
        };
        Tree.Renamed += (_, id, name) => Rename(PathOf(_rows[(int)id - 1]), name);
        Tree.Dropped += (_, drop) => Move(drop);
        Tree.ContextRequested += (_, id, at) => ShowMenu(id is { } node ? PathOf(_rows[(int)node - 1]) : null, at);
        Preview = new UILayoutPreview(this);
        _problem.Classes.Add("warning");
        _add = Toolbar.Add(new Command("UILayout.Add", "Add Element", () => OpenAddMenu()), "plus");
        Toolbar.Add(new Command("UILayout.Duplicate", "Duplicate", DuplicateSelected), "copy");
        Toolbar.Add(new Command("UILayout.Delete", "Delete", DeleteSelected), "trash-2");
        _size.ToolTip = "The screen size the preview lays the layout out at";
        _size.SelectionChanged += _ => Preview.InvalidateVisual();
        Toolbar.Add(_size);
        Toolbar.Add(Preview.Zoom.Bar);
        Toolbar.Add(_problem);
        _fontFix.Clicked += _ => FixFont();
        Toolbar.Add(_fontFix);
        Commands.Add(new Command("UILayout.Undo", "Undo", () => Layout?.Undo()) { Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.Z) });
        Commands.Add(new Command("UILayout.Redo", "Redo", () => Layout?.Redo()) { Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.Y) });
        Commands.Add(new Command("UILayout.RedoShift", "Redo", () => Layout?.Redo())
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl | KeyModifiers.Shift, Keycode.Z),
        });
        Commands.Add(new Command("UILayout.Save", "Save", () => Layout?.Save()) { Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.S) });
        Commands.Add(new Command("UILayout.DuplicateKey", "Duplicate", DuplicateSelected) { Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.D) });

        Label detailsHeading = new("Properties");
        detailsHeading.Classes.Add("field-header");
        StackPanel right = new() { Spacing = 6, Margin = new Thickness(8) };
        right.Add(detailsHeading);
        right.Add(_details);
        Arrange(Tree, Preview, new ScrollView { Content = right });

        if (Load(shell) is { } document)
        {
            Layout = document;
            document.Changed += () =>
            {
                ShowUnsaved(document.IsDirty);
                Refresh();
            };
            Selected = [];
            Refresh();
        }
    }

    /// <summary>What it edits; null if its file couldn't be read.</summary>
    internal UILayoutDocument? Layout { get; }

    internal TreeView Tree { get; }

    /// <summary>An element's node ID in the tree (the checks drag by it).</summary>
    internal ulong IdOf(UILayoutNode node) => _idOf.GetValueOrDefault(node);

    internal UILayoutPreview Preview { get; }

    /// <summary>The selected element, as child indexes from the top (empty: the top one); null for none.</summary>
    internal int[]? Selected { get; private set; }

    /// <summary>What wouldn't build; empty if nothing.</summary>
    internal string Problem => _problem.Text;

    private string? _buildProblem;

    // What's wrong in the toolbar: a layout that won't build, or text the game would draw without a font.
    private void ShowProblem()
    {
        string text = _buildProblem is { } problem ? $"Won't build: {problem}"
            : Layout is not null && Preview.LacksFont ? "No font: text shows once the UI theme sets Font (a \"*\" rule does every element)"
            : "";
        if (_problem.Text != text)
        {
            _problem.Text = text;
            _problem.ToolTip = text;
        }
        bool lacksFont = _buildProblem is null && Layout is not null && Preview.LacksFont;
        AssetId theme = _shell.Project?.UITheme ?? AssetId.None;
        _fontFix.Visibility = lacksFont && _shell.Project is { IsMod: false } ? Visibility.Visible : Visibility.Collapsed;
        string fix = theme.IsNone ? "Add Font and Theme" : "Open Theme";
        if (_fontFix.Text != fix)
        {
            _fontFix.Text = fix;
            _fontFix.ToolTip = theme.IsNone
                ? "Adds Noto Sans and Assets/UI/Theme.crstyle, giving every element that font, and chooses it as the UI theme"
                : "Opens the UI theme, to set Font in it";
        }
    }

    /// <summary>The button beside "No font", as the checks see it; empty while it's hidden.</summary>
    internal string FontFix => _fontFix.Visibility == Visibility.Visible ? _fontFix.Text ?? "" : "";

    internal void FixFont()
    {
        if (_shell.Project is not { } project)
        {
            return;
        }
        if (project.UITheme.IsNone)
        {
            _shell.AddFontAndTheme();
        }
        else if (_shell.Database?.Find(project.UITheme) is { } theme && !_shell.OpenAsset(theme))
        {
            _shell.Status($"Nothing in the editor opens {theme.Path}");
        }
        ShowProblem();
    }

    /// <summary>The preview's screen size, in units.</summary>
    internal Vector2 ScreenSize => _size.SelectedIndex switch
    {
        0 => new Vector2(1280, 720),
        2 => new Vector2(2560, 1440),
        3 => new Vector2(1080, 1920),
        4 => _shell.GameViewSize ?? new Vector2(1920, 1080),
        _ => new Vector2(1920, 1080),
    };

    internal int SizeIndex
    {
        get => _size.SelectedIndex;
        set => _size.SelectedIndex = value;
    }

    /// <summary>One tab per layout.</summary>
    public override bool AllowsSeveral => true;

    public override bool KeepOpen() => Layout is not null && base.KeepOpen();

    internal override UnsavedWork? Unsaved => Layout is { IsDirty: true } layout ? new(layout.Title, layout.Save) : null;

    public override void Tick()
    {
        Preview.Tick();
        ShowProblem();
        // Changed on disk (by hand, or undone in Assets) while nothing here is unsaved: read again.
        if (Layout is { IsDirty: false } layout && _shell.Project is { } project)
        {
            string? text = ReadText(project.FileOf(layout.Path));
            if (text is not null && text != layout.SavedText)
            {
                try
                {
                    layout.Reload(UILayoutNode.Parse(Encoding.UTF8.GetBytes(text)), text);
                }
                catch (InvalidDataException)
                {
                    // Half written, or broken by hand: kept as it was until it reads.
                }
            }
        }
    }

    public override void Closed()
    {
        Preview.Dispose();
        base.Closed();
    }

    // -----------------------------------------------------------------------
    // Selection and edits
    // -----------------------------------------------------------------------

    internal void Select(int[]? path)
    {
        Selected = path;
        Refresh();
    }

    internal void Select(UILayoutNode node) => Select(PathOf(node));

    /// <summary>
    /// Adds an element of <paramref name="type"/>: into the selected one if
    /// it holds more, else after it; then selects it. False if there's
    /// nowhere it fits.
    /// </summary>
    internal bool AddElement(string type)
    {
        if (Layout is not { } document || UILayout.TypeNamed(type) is null)
        {
            return false;
        }
        int[] at = Selected ?? [];
        UILayoutNode target = document.At(at) ?? document.Root;
        UILayoutNode made = new() { Type = type };
        if (type is "Label" or "Button" or "Toggle")
        {
            made.Set("Text", Json(writer => writer.WriteStringValue(type)));
        }
        if (CanHold(target, 1))
        {
            document.Edit("Add Element", "", _ => target.Children.Add(made));
        }
        else if (at.Length > 0 && document.At(at[..^1]) is { } parent && CanHold(parent, 1))
        {
            int index = at[^1] + 1;
            document.Edit("Add Element", "", _ => parent.Children.Insert(index, made));
        }
        else
        {
            _shell.Status($"A {target.Type} holds no more elements");
            return false;
        }
        Select(made);
        return true;
    }

    internal void DeleteSelected()
    {
        if (Layout is not { } document || Selected is not { Length: > 0 } path || document.At(path[..^1]) is not { } parent)
        {
            return;
        }
        int index = path[^1];
        document.Edit("Delete Element", "", _ => parent.Children.RemoveAt(index));
        Select(path[..^1]);
    }

    internal void DuplicateSelected()
    {
        if (Layout is not { } document || Selected is not { Length: > 0 } path || document.At(path) is not { } node ||
            document.At(path[..^1]) is not { } parent || !CanHold(parent, 1))
        {
            return;
        }
        UILayoutNode copy = node.Clone();
        HashSet<string> taken = Names(document.Root);
        foreach ((UILayoutNode each, _) in copy.Walk())
        {
            if (each.Name.Length > 0)
            {
                each.Name = Unused(each.Name, taken);
                taken.Add(each.Name);
            }
        }
        int index = path[^1] + 1;
        document.Edit("Duplicate Element", "", _ => parent.Children.Insert(index, copy));
        Select(copy);
    }

    /// <summary>Names an element (empty: none). False, said in the status bar, if another has that name.</summary>
    internal bool Rename(int[] path, string name)
    {
        name = name.Trim();
        if (Layout is not { } document || document.At(path) is not { } node || name == node.Name)
        {
            return false;
        }
        // An unnamed row shows its type: typing that back leaves it unnamed.
        if (node.Name.Length == 0 && name == node.Type)
        {
            Refresh();
            return false;
        }
        if (name.Length > 0 && document.Root.Walk().Any(each => each.Node != node && each.Node.Name == name))
        {
            _shell.Status($"There's an element named {name} already");
            Refresh();
            return false;
        }
        document.Edit("Rename Element", "", _ => node.Name = name);
        return true;
    }

    /// <summary>Sets a property of the element at <paramref name="path"/> (null: removes it).</summary>
    internal void SetProperty(int[] path, string name, JsonElement? value, string key = "")
    {
        if (Layout?.At(path) is { } node)
        {
            Layout.Edit(value is null ? $"Remove {name}" : $"Change {name}", key, _ => node.Set(name, value));
        }
    }

    /// <summary>
    /// Moves an element in an anchor panel by <paramref name="by"/> units
    /// from <paramref name="start"/>: its anchors' offsets, rounded to whole units.
    /// </summary>
    internal void MoveAnchored(int[] path, Anchors start, Vector2 by)
    {
        Vector2 offsetMin = Round(start.OffsetMin + by), offsetMax = Round(start.OffsetMax + by);
        SetProperty(path, "Anchors", AnchorsJson(start with { OffsetMin = offsetMin, OffsetMax = offsetMax }), "move " + string.Join('.', path));

        static Vector2 Round(Vector2 v) => new(MathF.Round(v.X), MathF.Round(v.Y));
    }

    internal void Move(TreeDrop drop)
    {
        if (Layout is not { } document)
        {
            return;
        }
        UILayoutNode node = _rows[(int)drop.Node - 1], target = _rows[(int)drop.Target - 1];
        UILayoutNode? from = ParentOf(node), into = drop.Position == TreeDropPosition.Inside ? target : ParentOf(target);
        if (from is null || into is null || into != from && !CanHold(into, 1))
        {
            _shell.Status(into is null ? "The top element stays the top" : $"A {into.Type} holds no more elements");
            Refresh();
            return;
        }
        document.Edit("Move Element", "", _ =>
        {
            from.Children.Remove(node);
            int index = drop.Position switch
            {
                TreeDropPosition.Before => into.Children.IndexOf(target),
                TreeDropPosition.After => into.Children.IndexOf(target) + 1,
                _ => into.Children.Count,
            };
            into.Children.Insert(index, node);
        });
        Select(node);
    }

    internal void BeginRename()
    {
        if (Selected is { } path && Layout?.At(path) is { } node && _idOf.TryGetValue(node, out ulong id))
        {
            Tree.BeginRename(id);
        }
    }

    private void OpenAddMenu()
    {
        ContextMenu menu = new();
        Menu add = AddMenu();
        menu.Add(new MenuItem("Add Element") { Submenu = add });
        menu.Open(_add, new Vector2(_add.Bounds.X, _add.Bounds.Bottom));
    }

    private Menu AddMenu()
    {
        Menu menu = new();
        string[] all = [.. UILayout.Types.Select(type => type.Name)];
        foreach (string type in CommonPanels.Where(all.Contains))
        {
            menu.Add(type, () => AddElement(type));
        }
        menu.AddSeparator();
        foreach (string type in CommonControls.Where(all.Contains))
        {
            menu.Add(type, () => AddElement(type));
        }
        string[] rest = [.. all.Where(type => !CommonPanels.Contains(type) && !CommonControls.Contains(type))];
        if (rest.Length > 0)
        {
            Menu more = new();
            foreach (string type in rest)
            {
                more.Add(type, () => AddElement(type));
            }
            menu.AddSeparator();
            menu.Add(new MenuItem("More") { Submenu = more });
        }
        return menu;
    }

    private void ShowMenu(int[]? path, Vector2 at)
    {
        if (path is not null)
        {
            Select(path);
        }
        ContextMenu menu = new();
        Menu add = AddMenu();
        menu.Add(new MenuItem("Add Element") { Submenu = add });
        if (path is { Length: > 0 })
        {
            menu.Add("Rename", BeginRename).Shortcut = new Shortcut(KeyModifiers.None, Keycode.F2);
            menu.Add("Duplicate", DuplicateSelected).Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.D);
            menu.Add("Delete", DeleteSelected).Shortcut = new Shortcut(KeyModifiers.None, Keycode.Delete);
        }
        menu.Open(Tree, at);
    }

    // -----------------------------------------------------------------------
    // The parts, made again after each change
    // -----------------------------------------------------------------------

    private void Refresh()
    {
        if (Layout is not { } document || _refreshing)
        {
            return;
        }
        _refreshing = true;
        try
        {
            if (Selected is { } path && document.At(path) is null)
            {
                Selected = null;
            }
            _rows.Clear();
            _idOf.Clear();
            foreach ((UILayoutNode node, _) in document.Root.Walk())
            {
                _rows.Add(node);
                _idOf[node] = (ulong)_rows.Count;
            }
            Tree.Refresh();
            if (Selected is { } selected && document.At(selected) is { } chosen)
            {
                ulong id = _idOf[chosen];
                Tree.SetSelection([id]);
                for (UILayoutNode? up = ParentOf(chosen); up is not null; up = ParentOf(up))
                {
                    Tree.SetExpanded(_idOf[up], true);
                }
            }
            else
            {
                Tree.SetSelection([]);
            }
            _buildProblem = Preview.Show(document.Root);
            ShowProblem();
            string shown = document.Root.Write() + "|" + (Selected is null ? "-" : string.Join('.', Selected));
            if (shown != _shownFor)
            {
                _shownFor = shown;
                FillDetails(document);
            }
            Preview.InvalidateVisual();
        }
        finally
        {
            _refreshing = false;
        }
    }

    private IReadOnlyList<ulong> ChildrenOf(ulong? id)
    {
        if (Layout is not { } document)
        {
            return [];
        }
        if (id is not { } node)
        {
            return _idOf.TryGetValue(document.Root, out ulong top) ? [top] : [];
        }
        return [.. _rows[(int)node - 1].Children.Select(child => _idOf[child])];
    }

    private void BindRow(TreeRow row)
    {
        UILayoutNode node = _rows[(int)row.Node - 1];
        row.Text = node.Name.Length > 0 ? node.Name : node.Type;
        row.ToolTip = node.Name.Length > 0 ? $"{node.Name}: a {node.Type}" : $"A {node.Type}, unnamed";
        row.Icon.IconFont = EditorIcons.Font;
        row.Icon.Glyph = EditorIcons.Glyph(IconOf(node.Type));
    }

    private static string IconOf(string type) => type switch
    {
        "AnchorPanel" => "anchor",
        "StackPanel" => "rows-3",
        "Grid" => "grid-3x3",
        "DockPanel" => "panel-left",
        "ScrollView" => "scroll-text",
        "Label" => "type",
        "Button" => "mouse-pointer-click",
        "Toggle" => "toggle-left",
        "Slider" => "sliders-horizontal",
        "Spinner" or "ComboBox" => "chevrons-up-down",
        "TextField" => "text-cursor-input",
        "NumberField" => "hash",
        "ListBox" => "list",
        "Image" => "image",
        _ => UILayout.TypeNamed(type) is { } t && UILayout.ChildLimit(t) > 0 ? "square-dashed" : "square",
    };

    private void FillDetails(UILayoutDocument document)
    {
        _details.Clear();
        _nameField = null;
        if (Selected is not { } path || document.At(path) is not { } node)
        {
            _details.Add(Placeholder("Select an element in the tree or the preview. Add Element puts one in the selected element, or after it."));
            return;
        }
        UILayoutNode? parent = path.Length > 0 ? document.At(path[..^1]) : null;
        Type? type = UILayout.TypeNamed(node.Type);
        Label heading = new(type is null ? $"{node.Type} (no such type)" : node.Type);
        heading.Classes.Add("field-header");
        _details.Add(heading);
        TextField name = new() { Text = node.Name, MinWidth = 0, ToolTip = "What code finds it by: layout.Find<T>(name)" };
        _nameField = name;
        name.Committed += field =>
        {
            if (!Rename(path, field.Text))
            {
                field.Text = node.Name;
            }
        };
        _details.Add(Row("Name", name));
        TextField classes = new() { Text = string.Join(' ', node.Classes), MinWidth = 0, ToolTip = "The theme's classes it has, separated by spaces" };
        classes.Committed += field =>
        {
            List<string> wanted = [.. field.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct()];
            document.Edit("Change Classes", "", _ => node.Classes = wanted);
        };
        _details.Add(Row("Classes", classes));
        if (type is null)
        {
            return;
        }
        foreach ((string property, JsonElement value) in node.Properties.ToList())
        {
            UIElement field = LayoutProperties.Describe(property, type) is { } described
                ? Field(path, property, value, described.Kind, described.Choices, described.AssetKind)
                : Placeholder($"{type.Name} has no property {property}");
            Button remove = EditorIcons.Button("x", "Remove");
            remove.VerticalAlignment = VerticalAlignment.Center;
            remove.Clicked += _ => SetProperty(path, property, null);
            DockPanel line = new();
            DockPanel.SetDock(remove, Dock.Right);
            remove.Margin = new Thickness(4, 0, 0, 0);
            line.Add(remove);
            line.Add(Row(property, field));
            _details.Add(line);
        }
        string[] unset = [.. LayoutProperties.Available(type, parent is null ? null : UILayout.TypeNamed(parent.Type))
            .Where(property => node.Get(property) is null)];
        ComboBox adder = new() { Options = ["Add Property…", .. unset], SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        adder.SelectionChanged += box =>
        {
            if (box.SelectedIndex > 0 && LayoutProperties.Describe(unset[box.SelectedIndex - 1], type) is { } described)
            {
                SetProperty(path, unset[box.SelectedIndex - 1], DefaultOf(described.Kind, described.Choices, Preview.ElementOf(node), unset[box.SelectedIndex - 1]));
            }
        };
        _details.Add(adder);
    }

    // A property's field: whatever it holds, written back as the file writes it.
    private UIElement Field(int[] path, string name, JsonElement value, LayoutValueKind kind, string[] choices, string assetKind)
    {
        string key = name + " " + string.Join('.', path);
        void Write(JsonElement written) => SetProperty(path, name, written, key);
        return kind == LayoutValueKind.Anchors ? AnchorsField(path, value, Write)
            : PropertyFields.Field(_shell, name, value, kind, choices, assetKind, Write);
    }

    // A preset, or Custom: its anchor points and offsets.
    private UIElement AnchorsField(int[] path, JsonElement value, Action<JsonElement> write)
    {
        string current = value.ValueKind == JsonValueKind.String ? value.GetString()! : "Custom";
        string[] presets = [.. LayoutProperties.AnchorPresets, "Custom"];
        StackPanel field = new() { Spacing = 3 };
        field.Add(Choice(presets, current, chosen =>
        {
            if (chosen == "Custom")
            {
                Anchors now = Preview.ElementOf(Layout?.At(path)) is { } element ? element.Anchors : Anchors.Fill;
                write(AnchorsJson(now));
            }
            else
            {
                write(Json(writer => writer.WriteStringValue(chosen)));
            }
        }));
        if (current == "Custom")
        {
            Anchors anchors;
            try
            {
                anchors = LayoutProperties.ReadAnchors(value);
            }
            catch (InvalidDataException)
            {
                return field;
            }
            void Part(string label, Vector2 part, Func<Anchors, Vector2, Anchors> with) =>
                field.Add(Row(label, Numbers([part.X, part.Y], edited => write(AnchorsJson(with(anchors, new Vector2(edited[0], edited[1])))))));
            Part("Min", anchors.Min, (a, v) => a with { Min = v });
            Part("Max", anchors.Max, (a, v) => a with { Max = v });
            Part("Offset min", anchors.OffsetMin, (a, v) => a with { OffsetMin = v });
            Part("Offset max", anchors.OffsetMax, (a, v) => a with { OffsetMax = v });
        }
        return field;
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    private UILayoutNode? ParentOf(UILayoutNode node) =>
        Layout?.Root.Walk().FirstOrDefault(each => each.Node == node).Parent;

    private int[] PathOf(UILayoutNode node)
    {
        List<int> path = [];
        for (UILayoutNode at = node; ParentOf(at) is { } parent; at = parent)
        {
            path.Insert(0, parent.Children.IndexOf(at));
        }
        return [.. path];
    }

    private static bool CanHold(UILayoutNode node, int more) =>
        UILayout.TypeNamed(node.Type) is { } type && node.Children.Count + more <= UILayout.ChildLimit(type);

    private static HashSet<string> Names(UILayoutNode root) =>
        [.. root.Walk().Select(each => each.Node.Name).Where(name => name.Length > 0)];

    private static string Unused(string name, HashSet<string> taken)
    {
        string stem = name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        for (int i = 2; ; ++i)
        {
            string candidate = stem + i.ToString(CultureInfo.InvariantCulture);
            if (!taken.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    internal static JsonElement AnchorsJson(Anchors anchors) => Json(writer =>
    {
        writer.WriteStartObject();
        Pair("Min", anchors.Min);
        Pair("Max", anchors.Max);
        Pair("OffsetMin", anchors.OffsetMin);
        Pair("OffsetMax", anchors.OffsetMax);
        writer.WriteEndObject();

        void Pair(string name, Vector2 value)
        {
            writer.WriteStartArray(name);
            writer.WriteNumberValue(Math.Round(value.X, 4));
            writer.WriteNumberValue(Math.Round(value.Y, 4));
            writer.WriteEndArray();
        }
    });

    internal static JsonElement Json(Action<Utf8JsonWriter> write) => PropertyFields.Json(write);

    internal static string Hex(Vector4 srgb) => PropertyFields.Hex(srgb);

    private static UIElement Numbers(float[] values, Action<float[]> changed) => PropertyFields.Numbers(values, changed);

    private static ComboBox Choice(string[] options, string current, Action<string> chosen) => PropertyFields.Choice(options, current, chosen);

    private static Label Placeholder(string text) => PropertyFields.Placeholder(text);

    private static DockPanel Row(string label, UIElement field) => PropertyFields.Row(label, field);

    private static JsonElement DefaultOf(LayoutValueKind kind, string[] choices, UIElement? element, string name) =>
        PropertyFields.DefaultOf(kind, choices, element, name);

    private static string TitleOf(Shell shell, AssetId asset) => Path.GetFileName(shell.Database?.Find(asset)?.Path ?? "?");

    private static string? ReadText(string file)
    {
        try
        {
            return File.Exists(file) ? File.ReadAllText(file) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // The file, read; null (and logged) if it can't be.
    private UILayoutDocument? Load(Shell shell)
    {
        string path = shell.Database?.Find(Asset)?.Path ?? "";
        if (path.Length == 0 || shell.Project is not { } project || ReadText(project.FileOf(path)) is not { } text)
        {
            return null;
        }
        try
        {
            return new UILayoutDocument(shell, Asset, path, UILayoutNode.Parse(Encoding.UTF8.GetBytes(text)), text);
        }
        catch (InvalidDataException exception)
        {
            shell.Log($"Can't open {path}: {exception.Message}");
            return null;
        }
    }

    // The tree, with the keys that act on the selected element.
    private sealed class LayoutTree(UILayoutWorkspace workspace) : TreeView
    {
        protected override void OnKeyDown(KeyEvent e)
        {
            if (e.Keycode is Keycode.Delete && e.Modifiers == KeyModifiers.None)
            {
                workspace.DeleteSelected();
                e.Handled = true;
                return;
            }
            if (e.Keycode == Keycode.F2)
            {
                workspace.BeginRename();
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }
    }
}
