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
        Toolbar.Add(_problem);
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
        switch (kind)
        {
            case LayoutValueKind.Number or LayoutValueKind.Integer when value.ValueKind == JsonValueKind.Number:
            {
                bool whole = kind == LayoutValueKind.Integer;
                NumberField field = new() { Minimum = -1e6, Maximum = 1e6, Step = whole ? 1 : 1, Value = value.GetDouble(), Width = float.NaN };
                field.ValueChanged += f => Write(Json(writer =>
                {
                    if (whole)
                    {
                        writer.WriteNumberValue((int)Math.Round(f.Value));
                    }
                    else
                    {
                        writer.WriteNumberValue(Math.Round(f.Value, 4));
                    }
                }));
                return field;
            }
            case LayoutValueKind.Bool when value.ValueKind is JsonValueKind.True or JsonValueKind.False:
            {
                Toggle toggle = new() { IsOn = value.GetBoolean(), VerticalAlignment = VerticalAlignment.Center };
                toggle.Changed += t => Write(Json(writer => writer.WriteBooleanValue(t.IsOn)));
                return toggle;
            }
            case LayoutValueKind.Text when value.ValueKind == JsonValueKind.String:
            {
                TextField field = new() { Text = value.GetString()!, MinWidth = 0 };
                field.Committed += f => Write(Json(writer => writer.WriteStringValue(f.Text)));
                return field;
            }
            case LayoutValueKind.TextList when value.ValueKind == JsonValueKind.Array:
            {
                TextField field = new()
                {
                    Text = string.Join('\n', value.EnumerateArray().Select(item => item.ToString())), Multiline = true, MinWidth = 0,
                    ToolTip = "One a line",
                };
                field.Committed += f => Write(Json(writer =>
                {
                    writer.WriteStartArray();
                    foreach (string line in f.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        writer.WriteStringValue(line);
                    }
                    writer.WriteEndArray();
                }));
                return field;
            }
            case LayoutValueKind.Enum when value.ValueKind == JsonValueKind.String:
                return Choice(choices, value.GetString()!, chosen => Write(Json(writer => writer.WriteStringValue(chosen))));
            case LayoutValueKind.Color:
            {
                Vector4 color;
                try
                {
                    color = StyleValues.ReadColor(value);
                }
                catch (InvalidDataException)
                {
                    break;
                }
                ColorField field = new() { HasAlpha = true, Color = Linear(color), HorizontalAlignment = HorizontalAlignment.Stretch };
                field.ColorChanged += f => Write(Json(writer => writer.WriteStringValue(Hex(Srgb(f.Color)))));
                return field;
            }
            case LayoutValueKind.Thickness or LayoutValueKind.Vector2 or LayoutValueKind.Vector4:
            {
                int count = kind == LayoutValueKind.Vector2 ? 2 : 4;
                float[]? numbers = kind == LayoutValueKind.Thickness ? ThicknessNumbers(value) : Numbers(value, count);
                if (numbers is null)
                {
                    break;
                }
                return Numbers(numbers, edited => Write(Json(writer =>
                {
                    writer.WriteStartArray();
                    foreach (float number in edited)
                    {
                        writer.WriteNumberValue(Math.Round(number, 4));
                    }
                    writer.WriteEndArray();
                })));
            }
            case LayoutValueKind.Asset when value.ValueKind == JsonValueKind.String:
                return AssetChoice(assetKind, AssetId.TryParse(value.GetString(), out AssetId held) ? held : AssetId.None,
                    chosen => Write(Json(writer => writer.WriteStringValue(chosen.ToString()))));
            case LayoutValueKind.Anchors:
                return AnchorsField(path, value, Write);
            case LayoutValueKind.GridLengths when value.ValueKind == JsonValueKind.Array:
            {
                TextField field = new()
                {
                    Text = string.Join(", ", value.EnumerateArray().Select(item => item.ToString())), MinWidth = 0,
                    ToolTip = "Separated by commas: a size in units, Auto, or a share of what's left (*, 2*)",
                };
                field.Committed += f => Write(Json(writer =>
                {
                    writer.WriteStartArray();
                    foreach (string item in f.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (double.TryParse(item, NumberStyles.Float, CultureInfo.InvariantCulture, out double pixels))
                        {
                            writer.WriteNumberValue(pixels);
                        }
                        else
                        {
                            writer.WriteStringValue(item);
                        }
                    }
                    writer.WriteEndArray();
                }));
                return field;
            }
        }
        // Anything else (or a value of the wrong shape): its JSON, as typed.
        TextField raw = new() { Text = value.GetRawText(), MinWidth = 0, ToolTip = "Its value as JSON" };
        raw.Committed += f =>
        {
            try
            {
                using JsonDocument parsed = JsonDocument.Parse(f.Text);
                Write(parsed.RootElement.Clone());
            }
            catch (JsonException)
            {
                _shell.Status($"{name}: that isn't JSON");
                f.Text = value.GetRawText();
            }
        };
        return raw;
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

    private UIElement AssetChoice(string kind, AssetId held, Action<AssetId> chosen)
    {
        ComboBox box = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
        List<AssetId> ids = [AssetId.None];
        List<string> labels = ["None"];
        if (_shell.Database is { } database)
        {
            foreach (AssetEntry asset in database.Assets.Where(asset => asset.Importer == kind || asset.Id == held).OrderBy(asset => asset.Path, StringComparer.Ordinal))
            {
                ids.Add(asset.Id);
                labels.Add(asset.Path);
            }
        }
        box.Options = labels;
        box.SelectedIndex = ids.IndexOf(held);
        box.SelectionChanged += b =>
        {
            if (b.SelectedIndex >= 0 && ids[b.SelectedIndex] != held)
            {
                chosen(ids[b.SelectedIndex]);
            }
        };
        return box;
    }

    // A starting value for a property just added: what the element has now, where that's known.
    private static JsonElement DefaultOf(LayoutValueKind kind, string[] choices, UIElement? element, string name) => kind switch
    {
        LayoutValueKind.Number => Json(writer => writer.WriteNumberValue(Math.Round(CurrentNumber(element, name), 4))),
        LayoutValueKind.Integer => Json(writer => writer.WriteNumberValue(0)),
        LayoutValueKind.Bool => Json(writer => writer.WriteBooleanValue(true)),
        LayoutValueKind.TextList or LayoutValueKind.GridLengths => Json(writer =>
        {
            writer.WriteStartArray();
            writer.WriteStringValue(kind == LayoutValueKind.GridLengths ? "*" : "Option");
            writer.WriteEndArray();
        }),
        LayoutValueKind.Enum => Json(writer => writer.WriteStringValue(choices.Length > 0 ? choices[0] : "")),
        LayoutValueKind.Color => Json(writer => writer.WriteStringValue("#ffffffff")),
        LayoutValueKind.Thickness => Json(writer => writer.WriteNumberValue(0)),
        LayoutValueKind.Vector2 => Json(writer =>
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(name == "RenderScale" ? 1 : 0);
            writer.WriteNumberValue(name == "RenderScale" ? 1 : 0);
            writer.WriteEndArray();
        }),
        LayoutValueKind.Vector4 => Json(writer =>
        {
            writer.WriteStartArray();
            for (int i = 0; i < 4; ++i)
            {
                writer.WriteNumberValue(0);
            }
            writer.WriteEndArray();
        }),
        LayoutValueKind.Asset => Json(writer => writer.WriteStringValue(AssetId.None.ToString())),
        LayoutValueKind.Anchors => Json(writer => writer.WriteStringValue("Center")),
        _ => Json(writer => writer.WriteStringValue("")),
    };

    // A styled number's value on the element now (its theme's), so adding it changes nothing yet.
    private static double CurrentNumber(UIElement? element, string name) =>
        element is not null && StyledProperty.Find(name) is StyledProperty<float> styled ? element.GetValue(styled) : 0;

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

    internal static JsonElement Json(Action<Utf8JsonWriter> write)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream))
        {
            write(writer);
        }
        using JsonDocument document = JsonDocument.Parse(stream.ToArray());
        return document.RootElement.Clone();
    }

    private static float[]? Numbers(JsonElement value, int count)
    {
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != count ||
            value.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.Number))
        {
            return null;
        }
        return [.. value.EnumerateArray().Select(item => item.GetSingle())];
    }

    private static float[]? ThicknessNumbers(JsonElement value)
    {
        try
        {
            Thickness t = StyleValues.ReadThickness(value);
            return [t.Left, t.Top, t.Right, t.Bottom];
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    // A row of number fields, one per component.
    private static UIElement Numbers(float[] values, Action<float[]> changed)
    {
        Grid grid = new() { ColumnSpacing = 3 };
        float[] edited = [.. values];
        for (int i = 0; i < values.Length; ++i)
        {
            int index = i;
            grid.Columns.Add(GridLength.Star());
            NumberField field = new() { Minimum = -1e6, Maximum = 1e6, Step = 1, Value = values[i], Width = float.NaN, MinWidth = 0 };
            field.ValueChanged += f =>
            {
                edited[index] = (float)f.Value;
                changed(edited);
            };
            Grid.SetColumn(field, i);
            grid.Add(field);
        }
        return grid;
    }

    private static ComboBox Choice(string[] options, string current, Action<string> chosen)
    {
        ComboBox box = new() { Options = options, SelectedIndex = Array.IndexOf(options, current), HorizontalAlignment = HorizontalAlignment.Stretch };
        box.SelectionChanged += b =>
        {
            if (b.SelectedIndex >= 0 && options[b.SelectedIndex] != current)
            {
                chosen(options[b.SelectedIndex]);
            }
        };
        return box;
    }

    private static Vector4 Linear(Vector4 srgb) => new(ToLinear(srgb.X), ToLinear(srgb.Y), ToLinear(srgb.Z), srgb.W);

    private static Vector4 Srgb(Vector4 linear) => new(ToSrgb(linear.X), ToSrgb(linear.Y), ToSrgb(linear.Z), linear.W);

    private static float ToLinear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    private static float ToSrgb(float c)
    {
        c = Math.Clamp(c, 0, 1);
        return c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1 / 2.4f) - 0.055f;
    }

    internal static string Hex(Vector4 srgb)
    {
        static int Byte(float c) => (int)MathF.Round(Math.Clamp(c, 0, 1) * 255);
        return string.Create(CultureInfo.InvariantCulture, $"#{Byte(srgb.X):x2}{Byte(srgb.Y):x2}{Byte(srgb.Z):x2}{Byte(srgb.W):x2}");
    }

    private static Label Placeholder(string text)
    {
        Label label = new(text) { Wrap = true };
        label.Classes.Add("placeholder");
        return label;
    }

    private static DockPanel Row(string label, UIElement field)
    {
        DockPanel row = new();
        Label name = new(label) { Width = 88, VerticalAlignment = VerticalAlignment.Center, Trimming = TextTrimming.End, ToolTip = label };
        DockPanel.SetDock(name, Dock.Left);
        row.Add(name);
        row.Add(field);
        return row;
    }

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
