using System.Numerics;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Editor;
using Crucible.Serialization;
using Crucible.UI;

namespace Crucible.Foliage.Editor;

/// <summary>
/// Foliage (ADR 0183): the brush (Paint, Erase, Smooth, Fill; Size,
/// Strength, Hardness), the ground's density map or the buttons that make
/// one, and its layers. A layer's checkbox says whether the brush changes
/// it; clicking its name shows its values below, to edit, each edit saved
/// and one undo step.
/// </summary>
internal sealed class FoliagePanel : EditorPanel
{
    private readonly FoliageEditing _editing;
    private readonly Label _title = new() { Trimming = TextTrimming.End };
    private readonly Label _hint = new() { Wrap = true };
    private readonly StackPanel _brush = new() { Spacing = 4 };
    private readonly List<(BrushMode Mode, Toggle Button)> _modes = [];
    private readonly List<Action> _brushFields = [];
    private readonly Label _map = new() { Wrap = true };
    private readonly StackPanel _start = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly Button _newFoliage = new("New Foliage");
    private readonly StackPanel _layers = new() { Spacing = 6 };
    private readonly StackPanel _rows = new() { Spacing = 2 };
    private readonly Button _delete = EditorIcons.Button("trash-2", "Delete Layer and what was painted of it");
    private readonly ComboBox _add = new() { MinWidth = 110 };
    private readonly StackPanel _values = new() { Spacing = 3 };
    private readonly List<Action<FoliageLayerData>> _show = []; // puts the selected layer's values into the fields
    private readonly List<(string Label, AssetId Id)> _addModels = [];
    private bool _showing; // the fields are being set, not edited
    private int _version = -1;
    private int _selected;
    private string _rowsKey = "";

    internal FoliagePanel(FoliageEditing editing) : base(FoliageExtension.PanelId, "Foliage")
    {
        _editing = editing;
        _hint.Classes.Add("hint");
        _map.Classes.Add("hint");
        _title.Classes.Add("field-header");

        StackPanel modes = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach ((BrushMode mode, string icon, string tip) in new[]
                 {
                     (BrushMode.Paint, "paintbrush", "Paint: the ticked layers grow where you drag"),
                     (BrushMode.Erase, "eraser", "Erase the ticked layers (Shift, whatever the mode)"),
                     (BrushMode.Smooth, "blend", "Smooth: evens out the ticked layers (Ctrl, whatever the mode)"),
                     (BrushMode.Fill, "paint-bucket", "Fill: a click grows the ticked layers over the whole ground, Shift and a click clears them"),
                 })
        {
            Toggle button = EditorIcons.Toggle(icon, tip);
            button.Changed += toggle =>
            {
                if (!_showing)
                {
                    SetMode(mode);
                }
            };
            _modes.Add((mode, button));
            modes.Add(button);
        }
        _brush.Add(modes);
        BrushField("Size", "Meters across ([ and ])", FoliageEditing.SmallestBrush, FoliageEditing.LargestBrush, 0.5, () => _editing.Size, v => _editing.Size = v);
        BrushField("Strength", "How much of the way one stroke goes", 0.01f, 1, 0.01, () => _editing.Strength, v => _editing.Strength = v);
        BrushField("Hardness", "How much of the brush is at full strength, before it fades to its edge", 0, 1, 0.01, () => _editing.Hardness, v => _editing.Hardness = v);

        Button full = new("Start Full") { ToolTip = "Every layer everywhere, as it is now: to erase from" };
        Button empty = new("Start Empty") { ToolTip = "Nothing anywhere: to paint on" };
        full.Clicked += _ => _editing.CreateMap(full: true);
        empty.Clicked += _ => _editing.CreateMap(full: false);
        _start.Add(full);
        _start.Add(empty);
        _newFoliage.Clicked += _ => _editing.CreateFoliage();
        _newFoliage.HorizontalAlignment = HorizontalAlignment.Start;

        _delete.Clicked += _ => _editing.DeleteLayer(_selected);
        _add.ToolTip = "Add Layer: choose the plant's model";
        _add.Opening += _ => ListModels();
        _add.SelectionChanged += box =>
        {
            if (!_showing && box.SelectedIndex > 0)
            {
                AddLayer(_addModels[box.SelectedIndex].Id);
            }
        };
        ListModels();
        StackPanel bar = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
        bar.Add(_add);
        bar.Add(_delete);
        _layers.Add(Heading("Layers"));
        _layers.Add(_rows);
        _layers.Add(bar);
        _layers.Add(_values);
        BuildValues();

        StackPanel all = new() { Spacing = 8, Margin = new Thickness(8) };
        foreach (UIElement part in (UIElement[])[_title, _hint, _newFoliage, _brush, _map, _start, _layers])
        {
            all.Add(part);
        }
        AddChild(new ScrollView { Content = all });
        Tick();
    }

    /// <summary>The layer whose values show; -1 for none.</summary>
    public int Selected => _selected < _editing.Layers.Count ? _selected : -1;

    /// <summary>The selected layer's fields by their names (the checks).</summary>
    internal Dictionary<string, UIElement> Fields { get; } = [];

    /// <summary>The buttons shown when there's no map: Start Full, Start Empty (the checks).</summary>
    internal bool OffersMap => _start.Visibility == Visibility.Visible;

    public override void SaveState(PanelState state)
    {
        state.Set("size", _editing.Size);
        state.Set("strength", _editing.Strength);
        state.Set("hardness", _editing.Hardness);
    }

    public override void LoadState(PanelState state)
    {
        _editing.Size = (float)state.GetNumber("size", _editing.Size);
        _editing.Strength = (float)state.GetNumber("strength", _editing.Strength);
        _editing.Hardness = (float)state.GetNumber("hardness", _editing.Hardness);
    }

    /// <summary>A mode chosen: the tool is turned on with it.</summary>
    internal void SetMode(BrushMode mode)
    {
        _editing.Mode = mode;
        _editing.Editor.Panels.Open("Viewport"); // it may be behind the Game's tab
        _editing.Editor.Tools.Activate(FoliageExtension.ToolId);
        ShowBrush();
    }

    internal void Select(int layer)
    {
        _selected = Math.Max(layer, 0);
        _version = -1;
    }

    internal bool AddLayer(AssetId model)
    {
        bool added = _editing.AddLayer(model);
        if (added)
        {
            Select(_editing.Layers.Count - 1);
        }
        ListModels();
        return added;
    }

    // -----------------------------------------------------------------------
    // Following what's worked on
    // -----------------------------------------------------------------------

    public override void Tick()
    {
        _editing.Refresh();
        ShowBrush();
        bool ground = _editing.HasGround && _editing.Alone.IsNone, foliage = !_editing.Foliage.IsNone;
        _title.Text = !foliage ? ground ? _editing.NameOf(_editing.Ground) : ""
            : ground ? $"{_editing.NameOf(_editing.Ground)}: {_editing.FileNameOf(_editing.Foliage)}" : _editing.FileNameOf(_editing.Foliage);
        Show(_title, _title.Text.Length > 0);
        string hint = !foliage
            ? ground ? "Nothing grows on this ground yet." : "Add a Ground Cover to a mesh to grow plants on it. The one selected shows here."
            : _editing.Error.Length > 0 ? _editing.Error
            : !_editing.CanEditLayers ? "These layers are read-only here."
            : _editing.Layers.Count == 0 ? "No layers yet: add one by choosing a plant's model."
            : !ground ? "No ground in this scene grows this, so there's nothing to paint." : "";
        _hint.Text = hint;
        Show(_hint, hint.Length > 0);
        Show(_newFoliage, ground && !foliage);
        Show(_brush, ground && _editing.Layers.Count > 0);
        bool mapless = ground && _editing.Layers.Count > 0 && _editing.Map.IsNone;
        _map.Text = mapless ? "No density map: every layer grows everywhere. To paint, start one:"
            : ground && !_editing.Map.IsNone ? $"Density map: {_editing.FileNameOf(_editing.Map)}" : "";
        Show(_map, _map.Text.Length > 0);
        Show(_start, mapless);
        Show(_layers, foliage && _editing.Error.Length == 0);

        string key = string.Join('\n', _editing.Layers.Select(layer => $"{layer.Name}{(_editing.IsTicked(layer.Name) ? '+' : '-')}")) +
                     $"\n{Selected}{_editing.Foliage}{ground}";
        if (key != _rowsKey)
        {
            _rowsKey = key;
            BuildRows(ground);
        }
        if (_version != _editing.Version)
        {
            _version = _editing.Version;
            _selected = Math.Clamp(_selected, 0, Math.Max(_editing.Layers.Count - 1, 0));
            ShowValues();
        }
    }

    private static void Show(UIElement element, bool shown) => element.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;

    private void ShowBrush()
    {
        _showing = true;
        foreach ((BrushMode mode, Toggle button) in _modes)
        {
            button.IsOn = mode == _editing.Mode;
        }
        foreach (Action show in _brushFields)
        {
            show();
        }
        _showing = false;
    }

    private void BrushField(string name, string tip, float least, float most, double step, Func<float> get, Action<float> set)
    {
        Slider slider = new() { Minimum = least, Maximum = most, Step = (float)step, ToolTip = tip, Width = float.NaN, VerticalAlignment = VerticalAlignment.Center };
        NumberField field = new() { Minimum = least, Maximum = most, Step = step, Width = 56, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center };
        slider.ValueChanged += s =>
        {
            if (!_showing)
            {
                set(s.Value);
            }
        };
        field.ValueChanged += f =>
        {
            if (!_showing)
            {
                set((float)f.Value);
            }
        };
        _brushFields.Add(() =>
        {
            slider.Value = get();
            if (!field.IsFocused)
            {
                field.Value = Math.Round(get(), 2);
            }
        });
        DockPanel both = new();
        DockPanel.SetDock(field, Dock.Right);
        both.Add(field);
        both.Add(slider);
        _brush.Add(Row(name, both));
    }

    // -----------------------------------------------------------------------
    // The layers
    // -----------------------------------------------------------------------

    private void BuildRows(bool ground)
    {
        _rows.Clear();
        for (int i = 0; i < _editing.Layers.Count; ++i)
        {
            int index = i;
            string name = _editing.Layers[i].Name;
            Toggle tick = new() { IsOn = _editing.IsTicked(name), ToolTip = "The brush changes it", VerticalAlignment = VerticalAlignment.Center };
            tick.Changed += toggle => _editing.Tick(name, toggle.IsOn);
            Show(tick, ground);
            DockPanel row = new() { Margin = new Thickness(2) };
            DockPanel.SetDock(tick, Dock.Left);
            row.Add(tick);
            Button choose = new() { Content = new Label(name) { HorizontalAlignment = HorizontalAlignment.Start, Trimming = TextTrimming.End }, ToolTip = "Its values, below" };
            choose.Clicked += _ => Select(index);
            choose.Classes.Set("selected", index == Selected);
            row.Add(choose);
            _rows.Add(row);
        }
        Show(_delete, _editing.Layers.Count > 0);
    }

    // The add box's list: what it is, then every model.
    private void ListModels()
    {
        _addModels.Clear();
        _addModels.Add(("Add Layer…", AssetId.None));
        _addModels.AddRange(AssetsOf(".crmesh"));
        _showing = true;
        _add.Options = [.. _addModels.Select(model => model.Label)];
        _add.SelectedIndex = 0;
        _showing = false;
    }

    private IEnumerable<(string Label, AssetId Id)> AssetsOf(params string[] kinds) =>
        _editing.Editor.Assets.Database is { } database
            ? database.Assets.Where(asset => kinds.Contains(database.KindOf(asset.Id))).Select(asset => (asset.Path, asset.Id))
            : [];

    private void ShowValues()
    {
        Show(_values, Selected >= 0);
        if (Selected < 0)
        {
            return;
        }
        FoliageLayerData layer = _editing.Layers[Selected];
        _showing = true;
        foreach (Action<FoliageLayerData> show in _show)
        {
            show(layer);
        }
        _showing = false;
    }

    // An edit that wasn't taken shows what's there again.
    private void Set(string key, JsonNode? value)
    {
        if (!_showing && Selected >= 0)
        {
            _editing.Set(Selected, key, value);
            _version = -1;
        }
    }

    private void BuildValues()
    {
        TextField name = new() { VerticalAlignment = VerticalAlignment.Center };
        name.LostFocus += (_, _) => _version = -1;
        name.Committed += field =>
        {
            if (!_showing && Selected >= 0)
            {
                _editing.RenameLayer(Selected, field.Text);
            }
        };
        _show.Add(layer =>
        {
            if (!name.IsFocused)
            {
                name.Text = layer.Name;
            }
        });
        Value("Name", "A density map knows the layer by it, and it seeds where its plants stand", name);
        Asset("Model", "The plant: a tuft of several blades, its import's LodMethod Thin", layer => layer.Model, optional: false, ".crmesh");
        Asset("Material", "In place of the model's own", layer => layer.Material, optional: true, ".crmat", MaterialUse.Mesh);
        Number("Density", "Density", "The most plants per square meter", 0.001f, 256, 0.1, layer => layer.Density);
        Number("Min Scale", "MinScale", "The smallest plants' size", 0.001f, 1000, 0.05, layer => layer.MinScale);
        Number("Max Scale", "MaxScale", "The largest plants' size", 0.001f, 1000, 0.05, layer => layer.MaxScale);
        Number("Max Slope", "MaxSlope", "The steepest ground it grows on, in degrees", 0, 90, 1, layer => layer.MaxSlope);
        Flag("Follow Slope", "FollowSlope", "Square to the ground, rather than upright", layer => layer.FollowSlope);
        Color("Color A", "ColorA", layer => layer.ColorA);
        Color("Color B", "ColorB", layer => layer.ColorB);
        Number("View Distance", "ViewDistance", "How far it's drawn, in meters: whole to a third of it, then thinning out", 1, FoliageImporter.FurthestView, 1, layer => layer.ViewDistance);
        Flag("Cast Shadows", "CastShadows", "Into the sun's shadows", layer => layer.CastShadows);
        _values.Add(Heading("Clumps"));
        Number("Size", "Clumps/Size", "How wide a clump is, in meters", 0.05f, 1000, 0.1, layer => layer.Clumps.Size);
        Number("Height", "Clumps/Height", "How much of its size a plant shares with its clump", 0, 1, 0.05, layer => layer.Clumps.Height);
        Number("Color", "Clumps/Color", "How much of its color a plant shares with its clump", 0, 1, 0.05, layer => layer.Clumps.Color);
        Number("Turn", "Clumps/Turn", "How much of its turn a plant shares with its clump", 0, 1, 0.05, layer => layer.Clumps.Turn);
        Number("Lean", "Clumps/Lean", "How far a clump leans over together", 0, 1, 0.05, layer => layer.Clumps.Lean);
    }

    private void Value(string label, string tip, UIElement field, string? key = null)
    {
        field.ToolTip = tip;
        Fields[key ?? label] = field;
        _values.Add(Row(label, field));
    }

    // Saved when a scrub is let go: every save places the whole field again.
    private void Number(string label, string key, string tip, float least, float most, double step, Func<FoliageLayerData, float> get)
    {
        NumberField field = new() { Minimum = least, Maximum = most, Step = step, VerticalAlignment = VerticalAlignment.Center };
        bool held = false;
        void Commit()
        {
            held = false;
            Set(key, JsonValue.Create((float)field.Value));
        }
        field.ValueChanged += f =>
        {
            if (_showing)
            {
                return;
            }
            held = (f.State & UIState.Pressed) != 0;
            if (!held)
            {
                Commit();
            }
        };
        void Release()
        {
            if (held)
            {
                Commit();
            }
        }
        field.PointerUp += (_, _) => Release();
        field.LostFocus += (_, _) => Release();
        _show.Add(layer =>
        {
            if (!held)
            {
                field.Value = Math.Round(get(layer), 4);
            }
        });
        Value(label, tip, field, key);
    }

    private void Flag(string label, string key, string tip, Func<FoliageLayerData, bool> get)
    {
        Toggle toggle = new() { VerticalAlignment = VerticalAlignment.Center };
        toggle.Changed += t => Set(key, JsonValue.Create(t.IsOn));
        _show.Add(layer => toggle.IsOn = get(layer));
        Value(label, tip, toggle, key);
    }

    // The file's colors are sRGB, a ColorField's linear.
    private void Color(string label, string key, Func<FoliageLayerData, float[]> get)
    {
        ColorField field = new() { HasAlpha = false, MinWidth = 64 };
        bool changed = false;
        field.ColorChanged += _ => changed |= !_showing;
        field.Picker.Closed += _ =>
        {
            if (changed)
            {
                changed = false;
                Vector4 color = field.Color;
                Set(key, new JsonArray([.. ((float[])[color.X, color.Y, color.Z]).Select(c => (JsonNode)JsonValue.Create(MathF.Round(ToSrgb(c), 3)))]));
            }
        };
        _show.Add(layer =>
        {
            if (!field.Picker.IsOpen)
            {
                float[] color = get(layer);
                field.Color = new Vector4(ToLinear(color[0]), ToLinear(color[1]), ToLinear(color[2]), 1);
            }
        });
        Value(label, "Each plant multiplies its color by one between Color A and Color B", field, key);
    }

    private static float ToLinear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    private static float ToSrgb(float c) => Math.Clamp(c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1 / 2.4f) - 0.055f, 0, 1);

    private void Asset(string key, string tip, Func<FoliageLayerData, AssetId> get, bool optional, string kind, MaterialUse? use = null)
    {
        ComboBox box = new() { VerticalAlignment = VerticalAlignment.Center };
        List<AssetId> ids = [];
        void List(AssetId held)
        {
            List<(string Label, AssetId Id)> choices = [.. optional ? [("None", AssetId.None)] : Array.Empty<(string, AssetId)>(), .. AssetsOf(kind).Where(asset => use is null || _editing.Editor.Assets.IsMaterialFor(asset.Id, use.Value))];
            if (!held.IsNone && choices.All(choice => choice.Id != held))
            {
                choices.Add((_editing.FileNameOf(held), held));
            }
            ids = [.. choices.Select(choice => choice.Id)];
            box.Options = [.. choices.Select(choice => choice.Label)];
            box.SelectedIndex = ids.IndexOf(held);
        }
        void Refill()
        {
            if (Selected >= 0)
            {
                _showing = true;
                List(get(_editing.Layers[Selected]));
                _showing = false;
            }
        }
        box.Opening += _ => Refill();
        box.SelectionChanged += b =>
        {
            if (!_showing && b.SelectedIndex >= 0)
            {
                AssetId chosen = ids[b.SelectedIndex];
                Set(key, chosen.IsNone ? null : JsonValue.Create(chosen.ToString()));
            }
        };
        _show.Add(layer => List(get(layer)));
        Value(key, tip, box);
    }

    private static UIElement Row(string label, UIElement field)
    {
        Label name = new(label) { Width = 96, VerticalAlignment = VerticalAlignment.Center };
        DockPanel row = new();
        DockPanel.SetDock(name, Dock.Left);
        row.Add(name);
        row.Add(field);
        return row;
    }

    private static Label Heading(string text)
    {
        Label heading = new(text);
        heading.Classes.Add("field-header");
        return heading;
    }
}
