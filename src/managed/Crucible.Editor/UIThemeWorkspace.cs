using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Crucible.Assets;
using Crucible.Platform;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// A UI theme edited in place (ADR 0173): its tab, opened from a
/// <c>.crstyle</c>, one per theme. On the left its Tokens and its Styles in
/// file order (drag to reorder: order breaks ties); in the middle the theme
/// live on Controls or a project layout, where the pointer shows :hover and
/// :pressed and a click lists the Applied Styles; on the right the selected
/// style's selector, values (each a value or a token), and transitions. Its
/// own undo history (Ctrl+Z, Ctrl+Y while focus is in it); Ctrl+S saves.
/// </summary>
internal sealed class UIThemeWorkspace : Workspace
{
    /// <summary>The workspace's ID, as registered.</summary>
    internal const string WorkspaceKey = "UITheme";

    private static readonly string[] Easings = ["Linear", "Ease", "EaseIn", "EaseOut", "EaseInOut"];

    private readonly Shell _shell;
    private readonly Label _problem = new() { VerticalAlignment = VerticalAlignment.Center, Trimming = TextTrimming.End };
    private readonly ComboBox _size = new() { Options = UILayoutWorkspace.Sizes, SelectedIndex = 1, Width = 120 };
    private readonly ComboBox _show = new() { Width = 200 };
    private readonly StackPanel _tokens = new() { Spacing = 4 };
    private readonly StackPanel _details = new() { Spacing = 6 };
    private readonly StackPanel _applied = new() { Spacing = 4 };
    private readonly Label _selectorProblem = new() { Wrap = true, Visibility = Visibility.Collapsed };
    private List<string> _layouts = [];
    private string? _themeProblem;
    private string _shownFor = "";
    private string _tokensFor = "";
    private bool _refreshing;

    public UIThemeWorkspace(Shell shell) : base(TitleOf(shell, Opening?.Asset ?? AssetId.None))
    {
        _shell = shell;
        Tree = new StylesTree(this) { CanDrag = true, ChildrenOf = ChildrenOf, BindRow = BindRow };
        Tree.SelectionChanged += tree =>
        {
            if (!_refreshing)
            {
                Select(tree.SelectedNode is { } id ? (int)id - 1 : null);
            }
        };
        Tree.Dropped += (_, drop) => MoveStyle((int)drop.Node - 1, (int)drop.Target - 1, drop.Position);
        Tree.ContextRequested += (_, id, at) => ShowMenu(id is { } node ? (int)node - 1 : null, at);
        Preview = new UIThemePreview(this);
        _problem.Classes.Add("warning");
        _selectorProblem.Classes.Add("warning");
        Toolbar.Add(new Command("UITheme.Add", "Add Style", AddStyle), "plus");
        Toolbar.Add(new Command("UITheme.Duplicate", "Duplicate", DuplicateSelected), "copy");
        Toolbar.Add(new Command("UITheme.Delete", "Delete", DeleteSelected), "trash-2");
        _show.ToolTip = "What the preview shows: every control, or a layout of the project";
        _show.SelectionChanged += _ => Preview.InvalidateVisual();
        Toolbar.Add(_show);
        _size.ToolTip = "The screen size the preview lays out at";
        _size.SelectionChanged += _ => Preview.InvalidateVisual();
        Toolbar.Add(_size);
        Toolbar.Add(_problem);
        Commands.Add(new Command("UITheme.Undo", "Undo", () => Theme?.Undo()) { Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.Z) });
        Commands.Add(new Command("UITheme.Redo", "Redo", () => Theme?.Redo()) { Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.Y) });
        Commands.Add(new Command("UITheme.RedoShift", "Redo", () => Theme?.Redo())
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl | KeyModifiers.Shift, Keycode.Z),
        });
        Commands.Add(new Command("UITheme.Save", "Save", () => Theme?.Save()) { Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.S) });
        Commands.Add(new Command("UITheme.DuplicateKey", "Duplicate", DuplicateSelected) { Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.D) });

        // Left: the tokens, then the styles filling the rest.
        DockPanel left = new();
        StackPanel top = new() { Spacing = 4, Margin = new Thickness(6) };
        top.Add(Heading("Tokens"));
        top.Add(new ScrollView { Content = _tokens, MaxHeight = 220 });
        Button addToken = new() { Text = "Add Token", HorizontalAlignment = HorizontalAlignment.Start };
        addToken.Clicked += _ => AddToken();
        top.Add(addToken);
        top.Add(Heading("Styles"));
        DockPanel.SetDock(top, Dock.Top);
        left.Add(top);
        left.Add(Tree);

        StackPanel right = new() { Spacing = 6, Margin = new Thickness(8) };
        right.Add(Heading("Style"));
        right.Add(_details);
        right.Add(Heading("Applied Styles"));
        right.Add(_applied);
        Arrange(left, Preview, new ScrollView { Content = right });
        Columns?.SetSizes([0.22f, 0.44f, 0.34f]); // a value with its token's opacity and buttons needs more room than a layout's

        if (Load(shell) is { } document)
        {
            Theme = document;
            document.Changed += () =>
            {
                ShowUnsaved(document.IsDirty);
                Refresh();
            };
            Selected = document.File.Styles.Count > 0 ? 0 : null;
            Refresh();
        }
    }

    /// <summary>What it edits; null if its file couldn't be read.</summary>
    internal UIThemeDocument? Theme { get; }

    internal TreeView Tree { get; }

    internal UIThemePreview Preview { get; }

    /// <summary>The selected style's index; null for none.</summary>
    internal int? Selected { get; private set; }

    /// <summary>What's wrong, in the toolbar; empty if nothing.</summary>
    internal string Problem => _problem.Text;

    /// <summary>Why the selector typed doesn't parse; empty if it does.</summary>
    internal string SelectorProblem => _selectorProblem.Visibility == Visibility.Visible ? _selectorProblem.Text ?? "" : "";

    /// <summary>Applied Styles' lines, as shown (the checks read them).</summary>
    internal IReadOnlyList<string> AppliedLines => [.. H(_applied).OfType<Label>().Select(label => label.Text ?? "")];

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

    /// <summary>What the preview shows: "Controls", or a layout's path under Assets.</summary>
    internal string Showing
    {
        get => _show.SelectedIndex > 0 && _show.SelectedIndex <= _layouts.Count ? _layouts[_show.SelectedIndex - 1] : "Controls";
        set
        {
            RefreshLayouts();
            _show.SelectedIndex = Math.Max(_layouts.IndexOf(value) + 1, 0);
        }
    }

    /// <summary>One tab per theme.</summary>
    public override bool AllowsSeveral => true;

    public override bool KeepOpen() => Theme is not null && base.KeepOpen();

    internal override UnsavedWork? Unsaved => Theme is { IsDirty: true } theme ? new(theme.Title, theme.Save) : null;

    public override void Tick()
    {
        RefreshLayouts();
        Preview.ShowContent(Showing == "Controls" ? "" : Showing);
        Preview.Tick();
        ShowProblem();
        // Changed on disk (by hand, or undone in Assets) while nothing here is unsaved: read again.
        if (Theme is { IsDirty: false } theme && _shell.Project is { } project)
        {
            string? text = ReadText(project.FileOf(theme.Path));
            if (text is not null && text != theme.SavedText)
            {
                try
                {
                    theme.Reload(UIThemeFile.Parse(text), text);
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
    // Edits
    // -----------------------------------------------------------------------

    internal void Select(int? index)
    {
        Selected = index;
        Refresh();
    }

    /// <summary>A new style, <c>*</c> setting nothing, after the selected one (else last); then selected.</summary>
    internal void AddStyle()
    {
        if (Theme is not { } document)
        {
            return;
        }
        int at = Selected is { } index ? index + 1 : document.File.Styles.Count;
        document.Edit("Add Style", "", file => file.Styles.Insert(at, new UIThemeStyle { Selector = "*" }));
        Select(at);
    }

    internal void DuplicateSelected()
    {
        if (Theme is not { } document || Selected is not { } index || index >= document.File.Styles.Count)
        {
            return;
        }
        document.Edit("Duplicate Style", "", file =>
        {
            UIThemeStyle copy = UIThemeFile.Parse(Wrap(file.Styles[index])).Styles[0];
            file.Styles.Insert(index + 1, copy);
        });
        Select(index + 1);
    }

    internal void DeleteSelected()
    {
        if (Theme is not { } document || Selected is not { } index || index >= document.File.Styles.Count)
        {
            return;
        }
        document.Edit("Delete Style", "", file => file.Styles.RemoveAt(index));
        Select(document.File.Styles.Count == 0 ? null : Math.Min(index, document.File.Styles.Count - 1));
    }

    /// <summary>Moves a style before or after another (a drag in Styles); onto one, after it.</summary>
    internal void MoveStyle(int from, int target, TreeDropPosition position)
    {
        if (Theme is not { } document || from == target || from < 0 || target < 0 ||
            from >= document.File.Styles.Count || target >= document.File.Styles.Count)
        {
            Refresh();
            return;
        }
        UIThemeStyle moved = document.File.Styles[from];
        document.Edit("Move Style", "", file =>
        {
            UIThemeStyle onto = file.Styles[target];
            file.Styles.RemoveAt(from);
            int at = file.Styles.IndexOf(onto);
            file.Styles.Insert(position == TreeDropPosition.Before ? at : at + 1, moved);
        });
        Select(document.File.Styles.IndexOf(moved));
    }

    /// <summary>Sets a style's selector; false (and said under the field) if it doesn't parse, the file unchanged.</summary>
    internal bool SetSelector(int index, string text)
    {
        text = text.Trim();
        if (SelectorError(text) is { } error)
        {
            ShowSelectorProblem(error);
            return false;
        }
        ShowSelectorProblem(null);
        Theme?.Edit("Change Selector", "", file => file.Styles[index].Selector = text);
        return true;
    }

    /// <summary>Sets a value a style sets (null: removes it).</summary>
    internal void SetValue(int index, string name, JsonElement? value, string key = "") =>
        Theme?.Edit(value is null ? $"Remove {name}" : $"Change {name}", key, file => Put(file.Styles[index].Set, name, value));

    /// <summary>Sets a style's transition of a property (null: removes it).</summary>
    internal void SetTransition(int index, string name, JsonElement? value, string key = "") =>
        Theme?.Edit(value is null ? $"Remove {name} Transition" : $"Change {name} Transition", key,
            file => Put(file.Styles[index].Transitions, name, value));

    /// <summary>A new token, named token (numbered if taken), white.</summary>
    internal string? AddToken()
    {
        if (Theme is not { } document)
        {
            return null;
        }
        string name = "token";
        for (int i = 2; document.File.Tokens.Any(token => token.Key == name); ++i)
        {
            name = "token" + i.ToString(CultureInfo.InvariantCulture);
        }
        document.Edit("Add Token", "", file => file.Tokens.Add(KeyValuePair.Create(name, PropertyFields.Json(writer => writer.WriteStringValue("#ffffffff")))));
        return name;
    }

    /// <summary>Sets a token's value (null: removes it).</summary>
    internal void SetToken(string name, JsonElement? value, string key = "") =>
        Theme?.Edit(value is null ? $"Remove Token {name}" : $"Change Token {name}", key, file => Put(file.Tokens, name, value));

    /// <summary>
    /// Renames a token, and every use of it in the theme. False (said in the
    /// status bar) for a name that's taken or not a token name.
    /// </summary>
    internal bool RenameToken(string from, string to)
    {
        to = to.Trim();
        if (Theme is not { } document || from == to)
        {
            return false;
        }
        if (to.Length == 0 || !to.All(c => char.IsLetterOrDigit(c) || c is '_' or '-'))
        {
            _shell.Status($"\"{to}\" isn't a token name: letters, digits, - and _");
            Refresh(force: true);
            return false;
        }
        if (document.File.Tokens.Any(token => token.Key == to))
        {
            _shell.Status($"There's a token named {to} already");
            Refresh(force: true);
            return false;
        }
        document.Edit("Rename Token", "", file =>
        {
            int at = file.Tokens.FindIndex(token => token.Key == from);
            file.Tokens[at] = KeyValuePair.Create(to, file.Tokens[at].Value);
            for (int i = 0; i < file.Tokens.Count; ++i)
            {
                file.Tokens[i] = KeyValuePair.Create(file.Tokens[i].Key, Renamed(file.Tokens[i].Value, from, to));
            }
            foreach (UIThemeStyle style in file.Styles)
            {
                for (int i = 0; i < style.Set.Count; ++i)
                {
                    style.Set[i] = KeyValuePair.Create(style.Set[i].Key, Renamed(style.Set[i].Value, from, to));
                }
            }
        });
        return true;
    }

    // A value naming @from (or @from/N%) names @to instead.
    private static JsonElement Renamed(JsonElement value, string from, string to)
    {
        if (value.ValueKind != JsonValueKind.String || value.GetString() is not { } text || !text.StartsWith('@'))
        {
            return value;
        }
        string name = text[1..].Split('/')[0];
        return name == from ? PropertyFields.Json(writer => writer.WriteStringValue("@" + to + text[(1 + from.Length)..])) : value;
    }

    private static void Put(List<KeyValuePair<string, JsonElement>> values, string name, JsonElement? value)
    {
        int at = values.FindIndex(each => each.Key == name);
        if (value is not { } set)
        {
            if (at >= 0)
            {
                values.RemoveAt(at);
            }
        }
        else if (at >= 0)
        {
            values[at] = KeyValuePair.Create(name, set);
        }
        else
        {
            values.Add(KeyValuePair.Create(name, set));
        }
    }

    // Why a selector doesn't parse, or null.
    internal static string? SelectorError(string text)
    {
        if (text.Trim().Length == 0)
        {
            return "A selector names an element type, classes, or states: Button.primary:hover; * is every element";
        }
        try
        {
            Selector.Parse(text);
            return null;
        }
        catch (Exception exception) when (exception is InvalidDataException or ArgumentException or FormatException)
        {
            return exception.Message;
        }
    }

    private void ShowSelectorProblem(string? problem)
    {
        _selectorProblem.Text = problem ?? "";
        _selectorProblem.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowMenu(int? index, Vector2 at)
    {
        if (index is not null)
        {
            Select(index);
        }
        ContextMenu menu = new();
        menu.Add("Add Style", AddStyle);
        if (index is not null)
        {
            menu.Add("Duplicate", DuplicateSelected).Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.D);
            menu.Add("Delete", DeleteSelected).Shortcut = new Shortcut(KeyModifiers.None, Keycode.Delete);
        }
        menu.Open(Tree, at);
    }

    // -----------------------------------------------------------------------
    // The parts, made again after each change
    // -----------------------------------------------------------------------

    private void Refresh(bool force = false)
    {
        if (Theme is not { } document || _refreshing)
        {
            return;
        }
        _refreshing = true;
        try
        {
            if (Selected is { } index && index >= document.File.Styles.Count)
            {
                Selected = document.File.Styles.Count > 0 ? document.File.Styles.Count - 1 : null;
            }
            Tree.Refresh();
            Tree.SetSelection(Selected is { } selected ? [(ulong)selected + 1] : []);
            string text = document.File.Write();
            _themeProblem = Preview.ShowTheme(text);
            ShowProblem();
            string tokens = force ? "" : string.Join("|", document.File.Tokens.Select(token => token.Key + "=" + token.Value.GetRawText()));
            if (tokens != _tokensFor || force)
            {
                _tokensFor = tokens;
                FillTokens(document);
            }
            string shown = text + "|" + (Selected?.ToString(CultureInfo.InvariantCulture) ?? "-");
            if (shown != _shownFor || force)
            {
                _shownFor = shown;
                FillDetails(document);
            }
            FillApplied();
            Preview.InvalidateVisual();
        }
        finally
        {
            _refreshing = false;
        }
    }

    // What's wrong in the toolbar: a theme that won't read, a layout that won't build, text without a font, comments.
    private void ShowProblem()
    {
        string shown = _themeProblem is { } problem ? $"Won't read: {problem}"
            : Preview.ContentProblem is { } content ? content
            : Preview.LacksFont ? "No font: text shows once a style sets Font (a \"*\" style does every element)"
            : "";
        string text = Theme is { HadComments: true }
            ? shown.Length > 0 ? $"Saving here drops the file's comments. {shown}" : "Saving here drops the file's comments"
            : shown;
        if (_problem.Text != text)
        {
            _problem.Text = text;
            _problem.ToolTip = text;
        }
    }

    private void RefreshLayouts()
    {
        List<string> layouts = _shell.Database is { } database
            ? [.. database.Assets.Where(asset => asset.Importer == "UILayout").Select(asset => asset.Path).Order(StringComparer.Ordinal)]
            : [];
        if (layouts.SequenceEqual(_layouts) && _show.Options.Count == layouts.Count + 1)
        {
            return;
        }
        string showing = Showing;
        _layouts = layouts;
        _show.Options = ["Controls", .. layouts];
        _show.SelectedIndex = Math.Max(layouts.IndexOf(showing) + 1, 0);
    }

    private IReadOnlyList<ulong> ChildrenOf(ulong? id) =>
        id is null && Theme is { } document ? [.. Enumerable.Range(1, document.File.Styles.Count).Select(i => (ulong)i)] : [];

    private void BindRow(TreeRow row)
    {
        if (Theme is not { } document || (int)row.Node - 1 >= document.File.Styles.Count)
        {
            return;
        }
        UIThemeStyle style = document.File.Styles[(int)row.Node - 1];
        bool parses = SelectorError(style.Selector) is null;
        row.Text = style.Selector.Length > 0 ? style.Selector : "(no selector)";
        row.ToolTip = parses
            ? $"{style.Selector}: sets {(style.Set.Count == 0 ? "nothing" : string.Join(", ", style.Set.Select(value => value.Key)))}"
            : $"{style.Selector}: won't parse";
        row.Icon.IconFont = EditorIcons.Font;
        row.Icon.Glyph = EditorIcons.Glyph(parses ? "paintbrush" : "triangle-alert");
    }

    private void FillTokens(UIThemeDocument document)
    {
        _tokens.Clear();
        if (document.File.Tokens.Count == 0)
        {
            _tokens.Add(PropertyFields.Placeholder("None: a token is a value styles share, as @name"));
            return;
        }
        foreach ((string name, JsonElement value) in document.File.Tokens.ToList())
        {
            TextField nameField = new() { Text = name, Width = 80, MinWidth = 0, ToolTip = "Its name: styles use it as @" + name };
            nameField.Committed += field => RenameToken(name, field.Text);
            (LayoutValueKind kind, string[] choices) = TokenKind(value);
            UIElement valueField = PropertyFields.Field(_shell, name, value, kind, choices, "", written => SetToken(name, written, "token " + name));
            Button remove = EditorIcons.Button("x", "Remove");
            remove.VerticalAlignment = VerticalAlignment.Center;
            remove.Clicked += _ => SetToken(name, null);
            DockPanel line = new();
            DockPanel.SetDock(nameField, Dock.Left);
            DockPanel.SetDock(remove, Dock.Right);
            nameField.Margin = new Thickness(0, 0, 4, 0);
            remove.Margin = new Thickness(4, 0, 0, 0);
            line.Add(nameField);
            line.Add(remove);
            line.Add(valueField);
            _tokens.Add(line);
        }
    }

    // A token's field, by what its value looks like: a colour, a number, else its text (another token's name) or JSON.
    private static (LayoutValueKind Kind, string[] Choices) TokenKind(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number)
        {
            return (LayoutValueKind.Number, []);
        }
        if (value.ValueKind == JsonValueKind.String && value.GetString()!.StartsWith('#'))
        {
            try
            {
                StyleValues.ReadColor(value);
                return (LayoutValueKind.Color, []);
            }
            catch (InvalidDataException)
            {
            }
        }
        return value.ValueKind == JsonValueKind.String ? (LayoutValueKind.Text, []) : (LayoutValueKind.Vector4, []);
    }

    private void FillDetails(UIThemeDocument document)
    {
        _details.Clear();
        ShowSelectorProblem(null);
        if (Selected is not { } index || index >= document.File.Styles.Count)
        {
            _details.Add(PropertyFields.Placeholder("Select a style in Styles. Add Style puts one after the selected one."));
            return;
        }
        UIThemeStyle style = document.File.Styles[index];
        TextField selector = new()
        {
            Text = style.Selector, MinWidth = 0,
            ToolTip = "Element type, classes and states (Button.primary:hover); A B is a B inside an A, A > B directly inside",
        };
        selector.TextChanged += field => ShowSelectorProblem(SelectorError(field.Text));
        selector.Committed += field => SetSelector(index, field.Text);
        _details.Add(PropertyFields.Row("Selector", selector));
        _details.Add(_selectorProblem);
        if (SelectorError(style.Selector) is { } error)
        {
            ShowSelectorProblem(error);
        }

        foreach ((string name, JsonElement value) in style.Set.ToList())
        {
            _details.Add(Removable(name, ValueField(index, name, value), () => SetValue(index, name, null)));
        }
        string[] unset = [.. StyledProperty.All.Select(property => property.Name).Distinct().Order(StringComparer.Ordinal)
            .Where(name => style.Get(name) is null)];
        ComboBox adder = new() { Options = ["Add Property…", .. unset], SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        adder.SelectionChanged += box =>
        {
            if (box.SelectedIndex > 0 && LayoutProperties.DescribeStyled(unset[box.SelectedIndex - 1]) is { } described)
            {
                string name = unset[box.SelectedIndex - 1];
                SetValue(index, name, PropertyFields.DefaultOf(described.Kind, described.Choices, Preview.Picked, name));
            }
        };
        _details.Add(adder);

        _details.Add(Heading("Transitions"));
        foreach ((string name, JsonElement value) in style.Transitions.ToList())
        {
            _details.Add(Removable(name, TransitionField(index, name, value), () => SetTransition(index, name, null)));
        }
        string[] open = [.. style.Set.Select(value => value.Key)
            .Concat(StyledProperty.All.Select(property => property.Name).Distinct().Order(StringComparer.Ordinal))
            .Distinct().Where(name => style.Transition(name) is null && StyledProperty.Find(name) is not null)];
        ComboBox transitions = new() { Options = ["Add Transition…", .. open], SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        transitions.ToolTip = "Animates a property when a style change sets it (a button fading to its hover colour)";
        transitions.SelectionChanged += box =>
        {
            if (box.SelectedIndex > 0)
            {
                SetTransition(index, open[box.SelectedIndex - 1], Transition(0.12, "EaseOut"));
            }
        };
        _details.Add(transitions);
    }

    // A value's field, or its token's: a value switches to a token with @, a token back to a value with its button.
    private UIElement ValueField(int index, string name, JsonElement value)
    {
        if (LayoutProperties.DescribeStyled(name) is not { } described || StyledProperty.Find(name) is not { } property)
        {
            return PropertyFields.Placeholder($"{name} isn't a styled property");
        }
        string key = $"{name} {index}";
        string[] tokens = TokensFor(property);
        if (value.ValueKind == JsonValueKind.String && value.GetString()!.StartsWith('@'))
        {
            string text = value.GetString()!;
            string token = text[1..].Split('/')[0];
            float? opacity = text.Contains('/') && float.TryParse(text[(text.IndexOf('/') + 1)..].TrimEnd('%'), NumberStyles.Float,
                CultureInfo.InvariantCulture, out float percent) ? percent : null;
            string[] options = tokens.Contains(token) ? tokens : [token, .. tokens];
            UIElement chosen = Shrinking(PropertyFields.Choice(options, token,
                picked => SetValue(index, name, TokenValue(picked, opacity), key)));
            DockPanel line = new();
            Button asValue = EditorIcons.Button("pencil", "Use a value instead of the token");
            asValue.VerticalAlignment = VerticalAlignment.Center;
            asValue.Margin = new Thickness(4, 0, 0, 0);
            asValue.Clicked += _ => SetValue(index, name, PropertyFields.DefaultOf(described.Kind, described.Choices, Preview.Picked, name));
            DockPanel.SetDock(asValue, Dock.Right);
            line.Add(asValue);
            if (described.Kind == LayoutValueKind.Color)
            {
                NumberField percentField = new()
                {
                    Minimum = 0, Maximum = 100, Step = 5, Value = opacity ?? 100, Width = 48, MinWidth = 0,
                    ToolTip = "The token's colour at this opacity, in percent",
                };
                percentField.ValueChanged += f => SetValue(index, name, TokenValue(token, f.Value >= 100 ? null : (float)f.Value), key);
                DockPanel.SetDock(percentField, Dock.Right);
                percentField.Margin = new Thickness(4, 0, 0, 0);
                line.Add(percentField);
            }
            line.Add(chosen);
            return line;
        }
        UIElement field = PropertyFields.Field(_shell, name, value, described.Kind, described.Choices, described.AssetKind,
            written => SetValue(index, name, written, key));
        if (tokens.Length == 0)
        {
            return field;
        }
        DockPanel withToken = new();
        Button useToken = EditorIcons.Button("at-sign", "Use a token: " + string.Join(", ", tokens.Select(token => "@" + token)));
        useToken.VerticalAlignment = VerticalAlignment.Center;
        useToken.Margin = new Thickness(4, 0, 0, 0);
        useToken.Clicked += _ => SetValue(index, name, TokenValue(tokens[0], null));
        DockPanel.SetDock(useToken, Dock.Right);
        withToken.Add(useToken);
        withToken.Add(field);
        return withToken;
    }

    private static JsonElement TokenValue(string token, float? opacity) => PropertyFields.Json(writer => writer.WriteStringValue(
        opacity is { } percent ? string.Create(CultureInfo.InvariantCulture, $"@{token}/{percent:0.##}%") : "@" + token));

    // The tokens a property can use: those that read as its value, directly or through another token.
    private string[] TokensFor(StyledProperty property)
    {
        if (Theme is not { } document)
        {
            return [];
        }
        Dictionary<string, JsonElement> tokens = document.File.Tokens.ToDictionary(token => token.Key, token => token.Value);
        return [.. tokens.Keys.Where(name => Reads(name, []))];

        bool Reads(string name, HashSet<string> seen)
        {
            if (!seen.Add(name) || !tokens.TryGetValue(name, out JsonElement value))
            {
                return false;
            }
            if (value.ValueKind == JsonValueKind.String && value.GetString()!.StartsWith('@'))
            {
                return Reads(value.GetString()![1..].Split('/')[0], seen);
            }
            try
            {
                property.ReadJson(value);
                return true;
            }
            catch (Exception exception) when (exception is InvalidDataException or InvalidOperationException or FormatException)
            {
                return false;
            }
        }
    }

    // A transition: its duration in seconds and its easing.
    private UIElement TransitionField(int index, string name, JsonElement value)
    {
        string key = $"transition {name} {index}";
        double duration = value.ValueKind == JsonValueKind.Object && value.TryGetProperty("Duration", out JsonElement d) &&
                          d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0.12;
        JsonElement? easing = value.ValueKind == JsonValueKind.Object && value.TryGetProperty("Easing", out JsonElement e) ? e : null;
        string named = easing is { ValueKind: JsonValueKind.String } text ? text.GetString()! : easing is null ? "Ease" : "";
        DockPanel line = new();
        NumberField seconds = new()
        {
            Minimum = 0, Maximum = 10, Step = 0.01, Value = duration, Width = 52, MinWidth = 0, ToolTip = "Its duration, in seconds",
            Margin = new Thickness(0, 0, 4, 0),
        };
        DockPanel.SetDock(seconds, Dock.Left);
        seconds.ValueChanged += f => SetTransition(index, name, Transition(Math.Round(f.Value, 3), named.Length > 0 ? named : null, easing), key);
        line.Add(seconds);
        UIElement easingField = named.Length > 0 || easing is null
            ? Shrinking(PropertyFields.Choice(Easings, named, chosen => SetTransition(index, name, Transition(duration, chosen))))
            : new Label(easing.Value.GetRawText()) { ToolTip = "A cubic Bézier easing, as written in the file", VerticalAlignment = VerticalAlignment.Center };
        line.Add(easingField);
        return line;
    }

    private static JsonElement Transition(double duration, string? easing, JsonElement? curve = null) => PropertyFields.Json(writer =>
    {
        writer.WriteStartObject();
        writer.WriteNumber("Duration", duration);
        if (easing is not null)
        {
            writer.WriteString("Easing", easing);
        }
        else if (curve is { } custom)
        {
            writer.WritePropertyName("Easing");
            custom.WriteTo(writer);
        }
        writer.WriteEndObject();
    });

    private static UIElement Shrinking(UIElement field)
    {
        field.MinWidth = 0;
        field.Width = float.NaN;
        return field;
    }

    private static DockPanel Removable(string name, UIElement field, Action remove)
    {
        Button button = EditorIcons.Button("x", "Remove");
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Clicked += _ => remove();
        DockPanel line = new();
        DockPanel.SetDock(button, Dock.Right);
        button.Margin = new Thickness(4, 0, 0, 0);
        line.Add(button);
        line.Add(PropertyFields.Row(name, field));
        return line;
    }

    // -----------------------------------------------------------------------
    // Applied Styles
    // -----------------------------------------------------------------------

    /// <summary>The preview picked an element (a click): its applied styles are listed.</summary>
    internal void Picked(UIElement? element) => FillApplied();

    // The styles matching the picked element, most specific first (later first among equals): a value
    // another style above sets, or code set on the element, is marked overridden.
    private void FillApplied()
    {
        _applied.Clear();
        if (Preview.Picked is not { Root: not null } element || Preview.Theme is not { } theme || Theme is not { } document)
        {
            _applied.Add(PropertyFields.Placeholder("Click an element in the preview to see the styles that apply to it."));
            return;
        }
        Label what = new(Describe(element)) { Wrap = true };
        what.Classes.Add("field-header");
        _applied.Add(what);
        var matching = theme.Styles.Select((style, i) => (Style: style, Index: i))
            .Where(each => each.Style.Selector.Matches(element))
            .OrderByDescending(each => each.Style.Selector.Specificity).ThenByDescending(each => each.Index).ToList();
        if (matching.Count == 0)
        {
            _applied.Add(PropertyFields.Placeholder("No style matches it."));
            return;
        }
        HashSet<StyledProperty> set = [];
        foreach ((Style style, int i) in matching)
        {
            int own = i - Preview.DefaultStyles;
            bool inFile = own >= 0 && own < document.File.Styles.Count;
            Button heading = new()
            {
                Text = inFile ? style.Selector.Text : $"{style.Selector.Text} (default theme)",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ToolTip = inFile ? "Select this style" : "The default theme's: a game's theme goes over it",
            };
            if (!inFile)
            {
                heading.State |= UIState.Disabled;
            }
            heading.Clicked += _ => Select(own);
            _applied.Add(heading);
            IEnumerable<(string Name, string Value)> values = inFile
                ? document.File.Styles[own].Set.Select(value => (value.Key, UIThemeFile.Compact(value.Value)))
                : style.Values.Select(value => (value.Key.Name, Shown(value.Value)));
            foreach ((string name, string value) in values)
            {
                StyledProperty? property = StyledProperty.Find(name);
                bool overridden = property is not null && (set.Contains(property) || element.IsSet(property));
                if (property is not null)
                {
                    set.Add(property);
                }
                Label line = new(overridden ? $"{name}: {value} (overridden)" : $"{name}: {value}")
                {
                    Wrap = true, Margin = new Thickness(12, 0, 0, 0), Opacity = overridden ? 0.45f : 1,
                };
                _applied.Add(line);
            }
        }
    }

    // An element as a selector would name it: its type, classes, and states.
    private static string Describe(UIElement element)
    {
        StringBuilder text = new(element.GetType().Name);
        foreach (string name in element.Classes)
        {
            text.Append('.').Append(name);
        }
        foreach (UIState state in new[] { UIState.Hover, UIState.Pressed, UIState.Focus, UIState.Disabled })
        {
            if ((element.State & state) != 0)
            {
                text.Append(':').Append(state.ToString().ToLowerInvariant());
            }
        }
        return text.ToString();
    }

    private static string Shown(object value) => value switch
    {
        Vector4 color => PropertyFields.Hex(color),
        Thickness { Left: var l, Top: var t, Right: var r, Bottom: var b } => l == t && t == r && r == b
            ? Shown(l)
            : $"[{Shown(l)}, {Shown(t)}, {Shown(r)}, {Shown(b)}]",
        float number => number.ToString("0.##", CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    private static IEnumerable<UIElement> H(UIElement element)
    {
        foreach (UIElement child in element.Children)
        {
            yield return child;
            foreach (UIElement inner in H(child))
            {
                yield return inner;
            }
        }
    }

    private static string Wrap(UIThemeStyle style)
    {
        UIThemeFile one = new() { Styles = [style] };
        return one.Write();
    }

    private static Label Heading(string text)
    {
        Label heading = new(text);
        heading.Classes.Add("field-header");
        return heading;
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
    private UIThemeDocument? Load(Shell shell)
    {
        string path = shell.Database?.Find(Asset)?.Path ?? "";
        if (path.Length == 0 || shell.Project is not { } project || ReadText(project.FileOf(path)) is not { } text)
        {
            return null;
        }
        try
        {
            return new UIThemeDocument(shell, Asset, path, UIThemeFile.Parse(text), text);
        }
        catch (InvalidDataException exception)
        {
            shell.LogError($"Can't open {path}: {exception.Message}");
            return null;
        }
    }

    private sealed class StylesTree(UIThemeWorkspace workspace) : TreeView
    {
        protected override void OnKeyDown(KeyEvent e)
        {
            if (e.Keycode is Keycode.Delete && e.Modifiers == KeyModifiers.None)
            {
                workspace.DeleteSelected();
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }
    }
}
