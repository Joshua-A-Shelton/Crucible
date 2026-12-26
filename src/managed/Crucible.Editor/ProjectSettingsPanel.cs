using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Serialization;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// The Project Settings window (ADR 0186): its sections listed on the left,
/// the chosen one shown. Input, UI, Sorting Layers, and Physics Layers, then
/// what the project's plugins and its own code declare with
/// <see cref="ProjectSettingsAttribute"/>. Every change is saved at once and
/// can be undone; while the game plays all of it is greyed out.
/// </summary>
internal sealed class ProjectSettingsPanel : EditorPanel
{
    private readonly Shell _shell;
    private readonly StackPanel _list = new() { Spacing = 2 };
    private readonly StackPanel _page = new() { Spacing = 6 };
    private readonly DockPanel _all = new();
    private readonly List<Section> _sections = [];
    private Section? _shown;
    private string _chosen = "";      // the section's key, kept with the layout
    private Action? _refresh;         // puts what's set into the shown section's controls
    private bool _refreshing;
    private object? _builtFor;        // the project the sections are of
    private int _builtGame;           // and its code
    private bool _changed = true;

    // One entry in the list: its key (as remembered), its name, and what shows it.
    private sealed record Section(string Key, string Name, Action Show)
    {
        public Button? Entry { get; set; }
    }

    internal ProjectSettingsPanel(Shell shell) : base("ProjectSettings", "Project Settings")
    {
        _shell = shell;
        UIElement list = new ScrollView { Content = _list, Padding = new Thickness(6, 6, 6, 6), Width = 170 };
        list.Classes.Add("settings-list");
        DockPanel.SetDock(list, Dock.Left);
        _all.Add(list);
        _all.Add(new ScrollView { Content = _page, Padding = new Thickness(12, 10, 12, 10) });
        AddChild(_all);
    }

    public override void SaveState(PanelState state) => state.Set("section", _chosen);

    public override void LoadState(PanelState state)
    {
        _chosen = state.GetString("section");
        _builtFor = null;
    }

    protected override void OnAttached(UIRoot root)
    {
        _shell.SettingsChanged += Changed;
        _shell.AssetsChanged += Changed;
        _changed = true;
    }

    protected override void OnDetached(UIRoot root)
    {
        _shell.SettingsChanged -= Changed;
        _shell.AssetsChanged -= Changed;
    }

    private void Changed() => _changed = true;

    public override void Tick()
    {
        int game = _shell.Game is { } code ? RuntimeHelpers.GetHashCode(code) : 0;
        if (!ReferenceEquals(_builtFor, _shell.Project) || _builtGame != game)
        {
            _builtFor = _shell.Project;
            _builtGame = game;
            Build();
            _changed = true;
        }
        if (_changed)
        {
            _changed = false;
            Refresh();
        }
        _all.State = _shell.IsPlaying || _shell.Project is { IsMod: true } ? _all.State | UIState.Disabled : _all.State & ~UIState.Disabled;
    }

    /// <summary>Lets go of what plugins and the game declare, as their code unloads; made again from what's loaded next.</summary>
    internal void ForgetSections()
    {
        _page.Clear();
        _list.Clear();
        _sections.Clear();
        _shown = null;
        _refresh = null;
        _builtFor = null;
        _builtGame = -1;
    }

    private void Refresh()
    {
        _refreshing = true;
        _refresh?.Invoke();
        _refreshing = false;
    }

    // -----------------------------------------------------------------------
    // The list
    // -----------------------------------------------------------------------

    private void Build()
    {
        _list.Clear();
        _sections.Clear();
        _page.Clear();
        _shown = null;
        _refresh = null;
        if (_shell.Project is not { } project)
        {
            return;
        }
        AddSection(new Section("Input", "Input", ShowInput));
        AddSection(new Section("UI", "UI", ShowUI));
        AddSection(new Section("SortingLayers", "Sorting Layers", ShowSortingLayers));
        AddSection(new Section("PhysicsLayers", "Physics Layers", ShowPhysicsLayers));
        List<DeclaredSettings> declared = _shell.DeclaredSettings(sayTwins: true);
        AddDeclared("PLUGINS", "Plugin:", declared.Where(section => !section.IsGames));
        AddDeclared(project.Name.ToUpperInvariant(), "Game:", declared.Where(section => section.IsGames));
        Choose(_sections.Find(section => section.Key == _chosen) ?? _sections[0]);
    }

    private void AddSection(Section section)
    {
        Button entry = new()
        {
            Content = new Label(section.Name) { HorizontalAlignment = HorizontalAlignment.Start, Trimming = TextTrimming.End },
        };
        entry.Classes.Add("settings-section");
        entry.Clicked += _ => Choose(section);
        section.Entry = entry;
        _sections.Add(section);
        _list.Add(entry);
    }

    // The sections some code declares, under a heading; none, no heading.
    private void AddDeclared(string heading, string prefix, IEnumerable<DeclaredSettings> declared)
    {
        DeclaredSettings[] sections = [.. declared.OrderBy(section => section.Name, StringComparer.OrdinalIgnoreCase)];
        if (sections.Length == 0)
        {
            return;
        }
        Label title = new(heading) { Trimming = TextTrimming.End };
        title.Classes.Add("settings-heading");
        _list.Add(title);
        foreach (DeclaredSettings section in sections)
        {
            AddSection(new Section(prefix + section.Name, section.Name, () => ShowDeclared(section)));
        }
    }

    private void Choose(Section section)
    {
        _chosen = section.Key;
        _shown = section;
        foreach (Section each in _sections)
        {
            each.Entry!.Classes.Set("selected", each == section);
        }
        _page.Clear();
        _refresh = null;
        Label title = new(section.Name);
        title.Classes.Add("card-title");
        _page.Add(title);
        section.Show();
        Refresh();
    }

    private Label Hint(string text)
    {
        Label hint = new(text) { Wrap = true };
        hint.Classes.Add("hint");
        _page.Add(hint);
        return hint;
    }

    // -----------------------------------------------------------------------
    // Input and UI
    // -----------------------------------------------------------------------

    private void ShowInput() => AssetChoice("Input Actions", "The game's input asset", ".crinp", "None",
        project => project.Input, _shell.SetInputActions);

    private void ShowUI() => AssetChoice("UI Theme", "The game's theme, over the engine's own", ".crstyle", "Default",
        project => project.UITheme, _shell.SetUITheme);

    private void AssetChoice(string name, string hint, string kind, string none, Func<Project, AssetId> get, Action<AssetId> set)
    {
        ComboBox box = new();
        AssetId[] choices = [];
        _page.Add(BuildSettingsPanel.ChoiceRow(name, box));
        Hint(hint);
        box.SelectionChanged += _ =>
        {
            if (!_refreshing && box.SelectedIndex >= 0 && box.SelectedIndex < choices.Length)
            {
                set(choices[box.SelectedIndex]);
            }
        };
        _refresh = () =>
        {
            if (_shell.Project is not { } project)
            {
                return;
            }
            // None, then the project's by path; one no longer there by its ID.
            AssetEntry[] assets = [.. (_shell.Database?.Assets ?? []).Where(asset => _shell.Database!.KindOf(asset.Id) == kind)
                .OrderBy(asset => asset.Path, StringComparer.OrdinalIgnoreCase)];
            choices = [AssetId.None, .. assets.Select(asset => asset.Id)];
            string[] names = [none, .. assets.Select(asset => asset.Path)];
            AssetId current = get(project);
            if (!choices.Contains(current))
            {
                choices = [.. choices, current];
                names = [.. names, $"{current} (missing)"];
            }
            box.Options = names;
            box.SelectedIndex = Array.IndexOf(choices, current);
        };
        Choice = box;
    }

    // -----------------------------------------------------------------------
    // Sorting layers
    // -----------------------------------------------------------------------

    // The columns' widths, the header's and the rows' alike.
    private const float FlagWidth = 74, BinWidth = 28, GripWidth = 22;

    private void ShowSortingLayers()
    {
        Hint("Sprites in a lower row draw in front. Drag to reorder.");
        DockPanel header = new();
        header.Classes.Add("layer-header");
        LayerRow.Dock(header, new Label("") { Width = BinWidth }, Dock.Right);
        foreach ((string label, string tip) in (IEnumerable<(string, string)>)[("Unlit", "2D lights don't change it"),
                     ("Behind 3D", "Drawn under the 3D, through a pixel camera"), ("Y Sort", "Sprites lower on the screen draw in front")])
        {
            Label column = new(label) { ToolTip = tip };
            column.Classes.Add("hint");
            AnchorPanel cell = new() { Width = FlagWidth };
            AnchorPanel.SetAnchors(column, Anchors.Center);
            cell.Add(column);
            LayerRow.Dock(header, cell, Dock.Right);
        }
        header.Add(new Label(""));
        _page.Add(header);
        Layers = new LayerList(this);
        _page.Add(Layers);
        Button add = new("+ Add") { HorizontalAlignment = HorizontalAlignment.Start };
        add.Clicked += _ => _shell.AddSortingLayer();
        _page.Add(add);
        AddLayer = add;
        LayerList rows = Layers;
        _refresh = () =>
        {
            rows.Show(_shell.Project?.SortingLayers ?? []);
            bool full = rows.Rows.Count >= Shell.MostSortingLayers;
            add.State = full ? add.State | UIState.Disabled : add.State & ~UIState.Disabled;
        };
    }

    /// <summary>The sorting layers' rows, one dragged showing where it goes.</summary>
    internal sealed class LayerList : UIElement
    {
        private readonly ProjectSettingsPanel _panel;
        private readonly StackPanel _rows = new() { Spacing = 2 };
        private int _dragged = -1;
        private int _gap = -1; // the row it goes before, as they are now

        public LayerList(ProjectSettingsPanel panel)
        {
            _panel = panel;
            AddChild(_rows);
        }

        public IReadOnlyList<LayerRow> Rows => [.. _rows.Children.OfType<LayerRow>()];

        public void Show(IReadOnlyList<SortingLayer> layers)
        {
            _dragged = _gap = -1;
            _rows.Clear();
            for (int i = 0; i < layers.Count; ++i)
            {
                _rows.Add(new LayerRow(_panel, this, layers[i], i, layers.Count));
            }
        }

        internal void Begin(int row)
        {
            _dragged = row;
            _gap = row;
        }

        internal void Drag(Vector2 position)
        {
            if (_dragged < 0)
            {
                return;
            }
            IReadOnlyList<LayerRow> rows = Rows;
            int gap = rows.Count(row => position.Y > row.Bounds.Y + row.Bounds.Height * 0.5f);
            if (gap != _gap)
            {
                _gap = gap;
                foreach (LayerRow row in rows)
                {
                    row.Classes.Set("drop-before", IsMove && row.Index == _gap);
                    row.Classes.Set("drop-after", IsMove && _gap == rows.Count && row.Index == rows.Count - 1);
                }
            }
        }

        // On either side of itself is where it is.
        private bool IsMove => _gap >= 0 && _gap != _dragged && _gap != _dragged + 1;

        internal void End(bool drop)
        {
            int from = _dragged, to = _gap > _dragged ? _gap - 1 : _gap;
            bool move = IsMove && from >= 0 && drop;
            _dragged = _gap = -1;
            foreach (LayerRow row in Rows)
            {
                row.Classes.Remove("drop-before");
                row.Classes.Remove("drop-after");
            }
            if (move)
            {
                _panel._shell.MoveSortingLayer(from, to);
            }
        }
    }

    /// <summary>A sorting layer: a grip, its name (double-clicked, a box to rename it in), its checkboxes, and a bin.</summary>
    internal sealed class LayerRow : UIElement
    {
        private readonly ProjectSettingsPanel _panel;
        private readonly DockPanel _row = new();
        private readonly Label _name;

        public LayerRow(ProjectSettingsPanel panel, LayerList list, SortingLayer layer, int index, int count)
        {
            _panel = panel;
            Index = index;
            Grip = new LayerGrip(list, index);
            Dock(_row, Grip, UI.Dock.Left);
            Bin = new IconButton("trash-2", "Delete") { Width = BinWidth };
            Bin.State |= count < 2 ? UIState.Disabled : 0;
            Bin.Clicked += _ => _panel.DeletePrompt = _panel._shell.DeleteSortingLayer(index);
            Dock(_row, Bin, UI.Dock.Right);
            Unlit = Flag("Unlit", layer.Unlit, (each, on) => each.Unlit = on);
            Behind3D = Flag("Behind 3D", layer.Behind3D, (each, on) => each.Behind3D = on);
            YSort = Flag("Y Sort", layer.YSort, (each, on) => each.YSort = on);
            _name = new Label(layer.Name) { VerticalAlignment = VerticalAlignment.Center, Trimming = TextTrimming.End };
            _name.PointerDown += (_, e) =>
            {
                if (e.Button == PointerButton.Left && e.ClickCount == 2)
                {
                    e.Handled = true;
                    Rename();
                }
            };
            _row.Add(_name);
            Classes.Add("layer-row");
            AddChild(_row);
        }

        public int Index { get; }

        public LayerGrip Grip { get; }

        public Toggle YSort { get; }

        public Toggle Behind3D { get; }

        public Toggle Unlit { get; }

        public IconButton Bin { get; }

        /// <summary>Its name, to double-click.</summary>
        public Label NameLabel => _name;

        /// <summary>The box its name is being typed in.</summary>
        public LayerNameField? Renaming { get; private set; }

        internal static void Dock(DockPanel row, UIElement part, Dock side)
        {
            DockPanel.SetDock(part, side);
            row.Add(part);
        }

        private Toggle Flag(string label, bool on, Action<SortingLayer, bool> set)
        {
            Toggle box = new() { IsOn = on, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            AnchorPanel cell = new() { Width = FlagWidth };
            AnchorPanel.SetAnchors(box, Anchors.Center);
            cell.Add(box);
            box.Changed += toggle => _panel._shell.SetSortingLayerFlag(Index, label, set, toggle.IsOn);
            Dock(_row, cell, UI.Dock.Right);
            return box;
        }

        private void Rename()
        {
            LayerNameField field = new(_name.Text) { MinWidth = 0 };
            Renaming = field;
            field.Ended += keep =>
            {
                if (Renaming != field)
                {
                    return; // leaving the box, after Enter or Escape
                }
                Renaming = null;
                _row.Remove(field);
                _row.Add(_name);
                if (keep)
                {
                    _panel._shell.RenameSortingLayer(Index, field.Text);
                }
            };
            _row.Remove(_name);
            _row.Add(field);
            field.Focus();
            field.SelectAll();
        }

        // Where a dragged row goes: a line over this one, or under the last.
        protected override void OnDraw(Canvas canvas)
        {
            bool before = Classes.Contains("drop-before");
            if (before || Classes.Contains("drop-after"))
            {
                canvas.FillRect(new Vector2(0, before ? -2 : ActualSize.Y), new Vector2(ActualSize.X, 2), Shell.ThemeColor("accent"), 1);
            }
        }
    }

    /// <summary>What a layer's row is dragged by.</summary>
    internal sealed class LayerGrip : UIElement
    {
        private readonly LayerList _list;
        private readonly int _index;
        private bool _dragging;

        public LayerGrip(LayerList list, int index)
        {
            _list = list;
            _index = index;
            Width = GripWidth;
            Icon icon = EditorIcons.Icon("grip-vertical");
            icon.Classes.Add("small");
            AddChild(icon);
            Classes.Add("layer-grip");
        }

        protected override void OnPointerDown(PointerEvent e)
        {
            if (e.Button == PointerButton.Left)
            {
                e.Handled = true;
                _dragging = true;
                _list.Begin(_index);
            }
        }

        protected override void OnPointerMove(PointerEvent e)
        {
            if (_dragging)
            {
                e.Handled = true;
                _list.Drag(e.Position);
            }
        }

        protected override void OnPointerUp(PointerEvent e)
        {
            if (_dragging)
            {
                _dragging = false;
                _list.End(drop: true);
            }
        }

        protected override void OnDetached(UIRoot root) => _dragging = false;
    }

    /// <summary>A layer's name being typed: ended by Enter or leaving it, which keep it, or Escape, which doesn't.</summary>
    internal sealed class LayerNameField(string text) : TextField(text)
    {
        private const int ScancodeReturn = 40, ScancodeEscape = 41, ScancodeKeypadEnter = 88;

        public event Action<bool>? Ended;

        protected override void OnKeyDown(KeyEvent e)
        {
            int code = e.Scancode;
            base.OnKeyDown(e);
            if (code is ScancodeReturn or ScancodeKeypadEnter or ScancodeEscape)
            {
                e.Handled = true;
                Ended?.Invoke(code != ScancodeEscape);
            }
        }

        protected override void OnLostFocus(UIEvent e)
        {
            base.OnLostFocus(e);
            Ended?.Invoke(true);
        }
    }

    // -----------------------------------------------------------------------
    // Physics layers
    // -----------------------------------------------------------------------

    private void ShowPhysicsLayers()
    {
        TextField[] names = new TextField[32];
        for (int i = 0; i < names.Length; ++i)
        {
            int layer = i;
            TextField name = names[i] = new TextField();
            name.Committed += field => _shell.RenamePhysicsLayer(layer, field.Text.Trim());
            Label number = new($"{i}") { VerticalAlignment = VerticalAlignment.Center };
            number.Classes.Add("layer-number");
            DockPanel row = new();
            LayerRow.Dock(row, number, Dock.Left);
            row.Add(name);
            _page.Add(row);
        }
        _refresh = () =>
        {
            IReadOnlyList<string> set = _shell.Project?.PhysicsLayers ?? [];
            for (int i = 0; i < names.Length; ++i)
            {
                string name = i < set.Count ? set[i] : "";
                if (names[i].Text != name)
                {
                    names[i].Text = name;
                }
            }
        };
        PhysicsNames = names;
    }

    // -----------------------------------------------------------------------
    // What code declares
    // -----------------------------------------------------------------------

    // Its values are drawn as a component's are.
    private void ShowDeclared(DeclaredSettings section)
    {
        Declaration owner = new(_shell, section.Name, section.Fields, section.Full);
        foreach (SerializedField field in section.Fields)
        {
            if (field.Header is { } text)
            {
                Label heading = new(text);
                heading.Classes.Add("field-header");
                _page.Add(heading);
            }
            FieldEditor editor = new(owner, field, owner.LabelOf(field.Name), [field.Name]) { NameWidth = 160 };
            owner.Editors.Add(editor);
            _page.Add(editor);
        }
        Fields = owner.Editors;
        _refresh = owner.Refresh;
    }

    // A section's values, as its fields edit them.
    private sealed class Declaration(Shell shell, string section, IReadOnlyList<SerializedField> fields, Func<JsonObject?, JsonObject> full) : IFieldOwner
    {
        private readonly JsonObject _starting = full(null);
        private JsonObject _values = full(null);

        public List<FieldEditor> Editors { get; } = [];

        Shell IFieldOwner.Shell => shell;

        Entity IFieldOwner.Entity => Entity.Null;

        bool IFieldOwner.IsSeveral => false;

        public string LabelOf(string field) =>
            fields.First(each => each.Name == field).Label ?? InspectorPanel.Pretty(field);

        public void Refresh()
        {
            try
            {
                _values = full(shell.Project?.Settings.Of(section));
            }
            catch (JsonException)
            {
                _values = (JsonObject)_starting.DeepClone(); // as it runs; ProjectSettings.Get says so
            }
            foreach (FieldEditor editor in Editors)
            {
                if (editor.Field.ShownWhen is { } when)
                {
                    editor.Visibility = editor.Field.ShownFor(_values[when]) ? Visibility.Visible : Visibility.Collapsed;
                }
                JsonNode? value = _values[editor.Field.Name];
                editor.Update(value, !JsonNode.DeepEquals(value, _starting[editor.Field.Name]));
            }
        }

        JsonNode? IFieldOwner.ValueAt(IReadOnlyList<object> path) => ComponentSection.Json.Get(_values, path);

        void IFieldOwner.Edit(IReadOnlyList<object> path, JsonNode? value, string title)
        {
            JsonObject changed = (JsonObject)_values.DeepClone();
            if (!ComponentSection.Json.Set(changed, path, value))
            {
                return;
            }
            string field = (string)path[0];
            JsonObject? kept = SettingsValues.Differing(_starting, changed);
            shell.SetSetting(section, field, LabelOf(field), kept?[field], changed[JsonValues.VersionProperty]);
        }

        void IFieldOwner.EditEach(IReadOnlyList<object> path, Func<JsonNode?, JsonNode?> change, string title) =>
            ((IFieldOwner)this).Edit(path, change(ComponentSection.Json.Get(_values, path)), title);

        void IFieldOwner.Revert(string field) => shell.SetSetting(section, field, LabelOf(field), null, _starting[JsonValues.VersionProperty]);

        // A drag's title is the field editor's, "Edit Trample Distance": the setting's own instead.
        void IFieldOwner.BeginGroup(string title) =>
            shell.History.BeginGroup(title.StartsWith("Edit ", StringComparison.Ordinal) ? "Change " + title[5..] : title);

        void IFieldOwner.EndGroup() => shell.History.EndGroup();
    }

    // For ProjectSettingsChecks.
    internal string Chosen => _chosen;

    internal IReadOnlyList<string> Listed => [.. _list.Children.Select(entry => entry is Label heading ? heading.Text : ((Label)((Button)entry).Content!).Text)];

    internal Button? EntryOf(string name) => _sections.Find(section => section.Name == name)?.Entry;

    internal ComboBox? Choice { get; private set; }

    internal LayerList? Layers { get; private set; }

    internal Button? AddLayer { get; private set; }

    internal Dialog? DeletePrompt { get; private set; }

    internal TextField[] PhysicsNames { get; private set; } = [];

    internal IReadOnlyList<FieldEditor> Fields { get; private set; } = [];

    internal bool IsGreyed => (_all.State & UIState.Disabled) != 0;
}
