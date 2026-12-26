using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using Crucible.Animation;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Editor;
using Crucible.Platform;
using Crucible.Render;
using Crucible.Scenes;
using Crucible.UI;

namespace Crucible.Particles.Editor;

/// <summary>
/// An effect's tab (ADR 0185), opened from a <c>.crparticles</c> or a
/// <c>.crparticles2d</c>, one each:
/// its emitters on the left, the effect playing, its curves and colors over
/// a particle's life under them both, and the chosen emitter's settings in the
/// Inspector. It has its own undo history, and Ctrl+S saves the file; until
/// then what's changed shows here and wherever the effect plays in the editor.
/// </summary>
internal sealed class ParticleEffectWorkspace : Workspace
{
    // The preview's own, so what's hidden in it isn't in the scene.
    private readonly AssetId _previewId = AssetId.New();
    private readonly EffectsEditing _editing;
    private readonly EmitterList _list;
    private readonly StackPanel _rows;
    private EmitterNameField? _renaming;
    private readonly EmitterSettings _settings;
    // Over the preview's corner, not in the toolbar: it's about what's seen there.
    private readonly Label _cost = new() { ToolTip = "Particles alive now, and how many times over they'd fill this view: less is faster to draw" };
    private readonly CostReading _reading = new();
    private readonly Label _problem = new() { VerticalAlignment = VerticalAlignment.Center, Trimming = TextTrimming.End };
    private readonly ValueSlider _speed = EffectControls.SpeedSlider();
    private readonly Button _pause;
    // The preview's wind (ADR 0185), disabled while there's none.
    private readonly ValueSlider _wind = new("Wind", "Wind speed", 20, new Wind().Speed);
    private bool _hasWind;
    private readonly StackPanel _legend = new() { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(8), VerticalAlignment = VerticalAlignment.End, HorizontalAlignment = HorizontalAlignment.Start, IsHitTestVisible = false };
    private readonly Overlay _overlay;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Entity _entity;
    private int _version = -1;

    public ParticleEffectWorkspace(EffectsEditing editing, bool is2D) : base(is2D ? "Particle Effect 2D" : "Particle Effect")
    {
        (_editing, Is2D) = (editing, is2D);
        _list = new EmitterList(this);
        _rows = _list.Rows;
        Title = NameOf(Asset);
        _settings = new EmitterSettings(this);
        _overlay = new Overlay(this);
        _problem.Classes.Add("warning");
        Preview = new PreviewView { ShowsGrid = true };
        Preview.Camera.Pivot = new Vector3(0, 1, 0);
        _entity = Preview.World.CreateEntity();
        if (is2D)
        {
            // Straight on, and at full resolution: there's no pixel camera in it.
            Preview.Is2D = true;
            Preview.World.Set(_entity, Transform2D.Identity);
            Preview.World.Set(_entity, new ParticleEffect2D { Effect = _previewId });
        }
        else
        {
            Preview.World.Set(_entity, LocalTransform.Identity);
            Preview.World.Set(_entity, new ParticleEffect { Effect = _previewId });
        }

        Toolbar.Add(new Command("ParticleEffect.Restart", "Restart", Restart), "rotate-ccw");
        _pause = Toolbar.Add(new Command("ParticleEffect.Pause", "Pause", () => IsPaused = !IsPaused), "pause");
        Toolbar.Add(_speed);
        Toolbar.Add(Divider());
        Toolbar.Add(new Command("ParticleEffect.Wind", "Wind", () => HasWind = !HasWind) { IsChecked = () => HasWind }, "wind");
        Toolbar.Add(_wind);
        _wind.ValueChanged += _ => BlowWind();
        HasWind = false;
        Toolbar.Add(Divider());
        Toolbar.Add(new Command("ParticleEffect.Frame", "Frame", Frame), "scan");
        Toolbar.Add(new Command("ParticleEffect.Overdraw", "Overdraw", () => ShowsOverdraw = !ShowsOverdraw) { IsChecked = () => ShowsOverdraw }, "layers");
        Toolbar.Add(_problem);
        AddKey("Undo", KeyModifiers.Ctrl, Keycode.Z, () => Effect?.History.Undo(Preview.World));
        AddKey("Redo", KeyModifiers.Ctrl, Keycode.Y, () => Effect?.History.Redo(Preview.World));
        AddKey("RedoShift", KeyModifiers.Ctrl | KeyModifiers.Shift, Keycode.Z, () => Effect?.History.Redo(Preview.World));
        AddKey("Save", KeyModifiers.Ctrl, Keycode.S, () => Save());
        AddKey("Rename", KeyModifiers.None, Keycode.F2, RenameEmitter);

        // sRGB, told apart by colorblind eyes too; the active one is thicker with its points marked.
        Curves.Add(new CurveLine("Size", new Vector4(0.200f, 0.549f, 0.929f, 1), 0, 1000));
        Curves.Add(new CurveLine("Speed", new Vector4(0.922f, 0.384f, 0.388f, 1), -1000, 1000));
        Curves.Add(new CurveLine("Spin", new Vector4(0, 0.659f, 0.533f, 1), -1000, 1000));
        Curves.Add(new CurveLine("Opacity", new Vector4(0.824f, 0.557f, 0.020f, 1), 0, 1));
        if (is2D)
        {
            Curves.Add(new CurveLine("Material Data", new Vector4(0.941f, 0.651f, 1, 1), 0, 1));
        }
        Curves.CurveChanged += line => EditSelected($"Change {line.Name} Over Life", "over " + line.Name, one =>
        {
            switch (line.Name)
            {
                case "Size": one.SizeOverLife = line.Curve; break;
                case "Speed": one.SpeedOverLife = line.Curve; break;
                case "Spin": one.SpinOverLife = line.Curve; break;
                case "Material Data": one.MaterialDataOverLife = line.Curve.Points.IsEmpty ? EmitterData.Rising : line.Curve; break;
                default: one.OpacityOverLife = line.Curve; break;
            }
        }, Curves.IsDragging);
        Colors.RampChanged += ramp => EditSelected("Change Color Over Life", "over Color", one => one.ColorOverLife = ramp.Ramp, ramp.IsDragging);

        BuildLegend();
        Grid center = new() { ClipToBounds = true };
        center.Add(Preview);
        center.Add(_overlay);
        center.Add(_legend);
        StackPanel cost = new() { Margin = new Thickness(8), Padding = new Thickness(7, 3, 7, 3), CornerRadii = new Vector4(4), Background = new Vector4(0.07f, 0.07f, 0.07f, 0.7f), VerticalAlignment = VerticalAlignment.Start, HorizontalAlignment = HorizontalAlignment.Start };
        cost.Add(_cost);
        center.Add(cost);
        DockPanel bottom = new();
        DockPanel.SetDock(Colors, Dock.Bottom);
        bottom.Add(Colors);
        bottom.Add(Curves);
        SplitPanel top = new("columns", Orientation.Horizontal);
        top.Add(BuildEmitters(), 0.24f);
        top.Add(center, 0.76f);
        SplitPanel all = new("rows", Orientation.Vertical);
        all.Add(top, 0.65f);
        all.Add(bottom, 0.35f);
        // The chosen emitter's settings are the Inspector's to show, as an entity's components are.
        InspectorTitle = "Properties";
        InspectorContent = _settings;
        Arrange(all);

        Effect = Load();
        if (Effect is not null)
        {
            _editing.Opened(this);
            Effect.Changed += Refresh;
            Refresh();
            Frame();
        }
    }

    /// <summary>What it edits; null if its file couldn't be read.</summary>
    public ParticleEffectDocument? Effect { get; }

    /// <summary>A 2D effect's.</summary>
    public bool Is2D { get; }

    public EditorContext Editor => _editing.Editor;

    public PreviewView Preview { get; }

    public CurveGraph Curves { get; } = new() { Margin = new Thickness(0, 4, 0, 0) };

    public ColorRampEditor Colors { get; } = new();

    internal EmitterSettings Settings => _settings;

    internal string CostText => _cost.Text;

    internal string ProblemText => _problem.Text;

    /// <summary>The chosen emitter, whose settings show; -1 without any.</summary>
    public int Selected { get; private set; }

    public bool IsPaused { get; set; }

    public bool ShowsOverdraw { get => Preview.ShowsOverdraw; set => Preview.ShowsOverdraw = value; }

    /// <summary>Whether a wind blows in the preview: a new Wind's, at the slider's speed. Never saved.</summary>
    public bool HasWind
    {
        get => _hasWind;
        set
        {
            _hasWind = value;
            _wind.State = (_wind.State & ~UIState.Disabled) | (value ? 0 : UIState.Disabled);
            _wind.Opacity = value ? 1 : 0.45f; // as the theme's disabled controls
            BlowWind();
        }
    }

    public ValueSlider WindSpeed => _wind;

    public ValueSlider Speed => _speed;

    private UIElement Divider() => new() { Width = 1, Height = 18, Margin = new Thickness(6, 0, 6, 0), Background = _editing.Editor.Theme.Color("edge"), VerticalAlignment = VerticalAlignment.Center };

    private void BlowWind()
    {
        if (HasWind)
        {
            Preview.World.Set(_entity, new Wind { Speed = _wind.Value });
        }
        else if (Preview.World.Has(_entity, Components.Of<Wind>()))
        {
            Preview.World.Remove(_entity, Components.Of<Wind>());
        }
    }

    /// <summary>One tab per effect.</summary>
    public override bool AllowsSeveral => true;

    public override bool KeepOpen() => Effect is not null && base.KeepOpen();

    protected override UnsavedWork? Unsaved => Effect is { IsDirty: true } ? new(NameOf(Asset), Save) : null;

    public override void Closed()
    {
        _editing.Closed(this);
        Api.ChangeParticles(_previewId, [], [], [], []);
        if (Effect is { IsDirty: true })
        {
            Api.ReloadParticles(Asset); // as saved
        }
    }

    // -----------------------------------------------------------------------
    // The file
    // -----------------------------------------------------------------------

    private string NameOf(AssetId effect) =>
        Editor.Assets.Database?.Find(effect) is { } entry ? Path.GetFileName(entry.Path) : Is2D ? "Particle Effect 2D" : "Particle Effect";

    private ParticleEffectDocument? Load()
    {
        try
        {
            if (_editing.FileOf(Asset) is { } file)
            {
                return ParticleEffectDocument.Parse(File.ReadAllText(file), Is2D);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            Editor.LogError($"Can't open {NameOf(Asset)}: {exception.Message}");
        }
        return null;
    }

    /// <summary>Writes the file; false, and logged, if it can't.</summary>
    public bool Save()
    {
        if (Effect is not { } effect || Editor.Assets.Database?.Find(Asset) is not { } entry || _editing.FileOf(Asset) is not { } file)
        {
            return false;
        }
        if (!Editor.Assets.CanWrite(entry.Path))
        {
            Editor.LogError($"Can't save {entry.Path}: it's read-only here");
            return false;
        }
        string text = effect.Text();
        try
        {
            File.WriteAllText(file, text);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Editor.LogError($"Can't save {entry.Path}: {exception.Message}");
            return false;
        }
        effect.MarkSaved(text);
        Editor.Assets.Reimport(Asset);
        Editor.Status = $"Saved {Path.GetFileName(entry.Path)}";
        return true;
    }

    /// <summary>Its file was imported again: read, if someone else changed it and nothing here is unsaved.</summary>
    public void Reimported()
    {
        if (Effect is { IsDirty: false } effect && _editing.FileOf(Asset) is { } file)
        {
            try
            {
                string text = File.ReadAllText(file);
                if (text != effect.SavedText)
                {
                    effect.Reload(text);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                // Half written, or broken by hand: as it was, until it reads.
            }
        }
        ShowInScene();
    }

    // What plays the effect in the editor plays it as it is here.
    private void ShowInScene()
    {
        if (Effect is { Problem: "" } effect)
        {
            EffectsEditing.Change(Asset, effect.Emitters);
        }
    }

    // -----------------------------------------------------------------------
    // Edits
    // -----------------------------------------------------------------------

    /// <summary>Changes the chosen emitter as one undo step; see <see cref="ParticleEffectDocument.Edit"/>.</summary>
    public void EditSelected(string title, string key, Action<EmitterData> change, bool held = false)
    {
        if (Effect is { } effect && Selected >= 0)
        {
            int index = Selected;
            effect.Edit(title, key.Length > 0 ? $"{index} {key}" : "", emitters => change(emitters[index]), held);
        }
    }

    public void Select(int emitter)
    {
        Selected = emitter;
        _version = -1;
        Refresh();
    }

    public void AddEmitter()
    {
        if (Effect is { } effect)
        {
            string name = Unused("Emitter 1");
            effect.Edit("Add Emitter", "", emitters => emitters.Add(EffectsEditing.Fountain(name, Is2D)));
            Select(effect.Emitters.Count - 1);
        }
    }

    public void DuplicateEmitter()
    {
        if (Effect is { } effect && Selected >= 0)
        {
            EmitterData copy = effect.Emitters[Selected].Clone();
            copy.Name = Unused(copy.Name);
            copy.Identity = new object();
            effect.Edit("Duplicate Emitter", "", emitters => emitters.Insert(Selected + 1, copy));
            Select(Selected + 1);
        }
    }

    public void DeleteEmitter()
    {
        if (Selected >= 0)
        {
            Effect?.Edit("Delete Emitter", "", emitters => emitters.RemoveAt(Selected));
        }
    }

    /// <summary>An emitter to another place in the list, and chosen. In 2D those higher are in front.</summary>
    public void MoveEmitter(int from, int to)
    {
        Effect?.Edit("Move Emitter", "", emitters =>
        {
            EmitterData moved = emitters[from];
            emitters.RemoveAt(from);
            emitters.Insert(to, moved);
        });
        Select(to);
    }

    /// <summary>The chosen emitter's name in the list, as a box to type a new one in.</summary>
    public void RenameEmitter()
    {
        if (Effect is not { } effect || Selected < 0 || _renaming is not null ||
            _rows.Children[Selected] is not DockPanel row || row.Children.OfType<Button>().FirstOrDefault() is not { } name)
        {
            return;
        }
        int index = Selected;
        string was = effect.Emitters[index].Name;
        EmitterNameField field = new(was) { MinWidth = 0 };
        _renaming = field;
        field.TextChanged += typed => InspectorTitleDetail = typed.Text.Trim() is { Length: > 0 } text ? text : was;
        field.Ended += keep =>
        {
            if (_renaming != field)
            {
                return; // leaving the box, after Enter or Escape
            }
            _renaming = null;
            bool typing = field.IsFocused;
            string text = field.Text.Trim();
            InspectorTitleDetail = was;
            row.Remove(field);
            row.Add(name);
            if (typing)
            {
                name.Focus(); // so F2 and Ctrl+Z still reach this tab
            }
            if (keep && text.Length > 0)
            {
                effect.Edit("Rename Emitter", "", emitters => emitters[index].Name = text);
            }
        };
        row.Remove(name);
        row.Add(field);
        field.Focus();
        field.SelectAll();
    }

    // A right-click's menu on an emitter, which it chooses.
    private void OpenEmitterMenu(Vector2 at)
    {
        ContextMenu menu = new();
        menu.Add("Rename", RenameEmitter).Shortcut = new Shortcut(KeyModifiers.None, Keycode.F2);
        menu.Add("Duplicate", DuplicateEmitter);
        menu.Add("Delete", DeleteEmitter);
        menu.Open(_rows, at);
    }

    internal EmitterNameField? Renaming => _renaming;

    internal UIElement EmitterRow(int index) => ((DockPanel)_rows.Children[index]).Children[2];

    internal UIElement GripOf(int index) => ((DockPanel)_rows.Children[index]).Children[0];

    // "Sparks" taken: "Sparks 2"; "Emitter 1": "Emitter 2".
    private string Unused(string name)
    {
        string stem = name.TrimEnd("0123456789".ToCharArray()).TrimEnd();
        stem = stem.Length == 0 ? name : stem;
        for (int n = 2; Effect!.Emitters.Exists(emitter => emitter.Name == name); ++n)
        {
            name = $"{stem} {n}";
        }
        return name;
    }

    // -----------------------------------------------------------------------
    // The parts
    // -----------------------------------------------------------------------

    private void AddKey(string id, KeyModifiers modifiers, uint key, Action run) =>
        Commands.Add(new Command("ParticleEffect." + id, id, run) { Shortcut = new Shortcut(modifiers, key) });

    private DockPanel BuildEmitters()
    {
        SectionTitle heading = new("Emitters");
        Button add = new("+ Add") { ToolTip = "A new emitter" };
        add.Clicked += _ => AddEmitter();
        Button duplicate = EditorIcons.Button("copy", "Duplicate");
        duplicate.Clicked += _ => DuplicateEmitter();
        Button delete = EditorIcons.Button("trash-2", "Delete");
        delete.Clicked += _ => DeleteEmitter();
        StackPanel bar = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
        bar.Add(add);
        bar.Add(duplicate);
        bar.Add(delete);
        // The list scrolls; the buttons stay under it.
        bar.Margin = new Thickness(8, 6, 8, 8);
        _list.Margin = new Thickness(8, 8, 8, 0);
        DockPanel all = new();
        DockPanel.SetDock(heading, Dock.Top);
        DockPanel.SetDock(bar, Dock.Bottom);
        all.Add(heading);
        all.Add(bar);
        all.Add(new ScrollView { Content = _list });
        return all;
    }

    // What the heat view's colors are (overdrawHeat.slang's, as shown).
    private void BuildLegend()
    {
        foreach ((string layers, Vector4 color) in new[]
                 {
                     ("1", new Vector4(0.21f, 0.11f, 0.44f, 1)), ("4", new Vector4(0.68f, 0.19f, 0.48f, 1)),
                     ("8", new Vector4(0.98f, 0.53f, 0.19f, 1)), ("16 or more", new Vector4(1, 0.98f, 0.8f, 1)),
                 })
        {
            StackPanel one = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
            one.Add(new UIElement { Width = 12, Height = 12, CornerRadii = new Vector4(2), Background = color, VerticalAlignment = VerticalAlignment.Center });
            one.Add(new Label(layers) { VerticalAlignment = VerticalAlignment.Center });
            _legend.Add(one);
        }
        _legend.Add(new Label("particles over a pixel") { VerticalAlignment = VerticalAlignment.Center });
    }

    private void Refresh()
    {
        if (Effect is not { } effect)
        {
            return;
        }
        Selected = Math.Clamp(Selected, Math.Min(0, effect.Emitters.Count - 1), effect.Emitters.Count - 1);
        _problem.Text = effect.Problem.Length > 0 ? $"Won't import: {effect.Problem}" : "";
        _problem.ToolTip = _problem.Text;
        if (_version == effect.Version)
        {
            return;
        }
        _version = effect.Version;
        BuildRows(effect);
        EmitterData? shown = Selected >= 0 ? effect.Emitters[Selected] : null;
        _settings.Show(shown);
        InspectorTitleDetail = shown?.Name ?? "";
        Curve[] curves = shown is null ? new Curve[5]
            : [shown.SizeOverLife, shown.SpeedOverLife, shown.SpinOverLife, shown.OpacityOverLife, shown.MaterialDataOverLife];
        for (int i = 0; i < Curves.Lines.Count; ++i)
        {
            Curves.Lines[i].Curve = curves[i];
        }
        Curves.Refresh();
        Colors.Ramp = shown?.ColorOverLife ?? default;
        if (effect.Problem.Length == 0)
        {
            EffectsEditing.Change(_previewId, effect.Emitters.Select(emitter =>
            {
                EmitterData seen = emitter.Clone();
                seen.MaxParticles = emitter.Hidden ? 0 : seen.MaxParticles;
                return seen;
            }));
            if (effect.IsDirty || effect.History.CanRedo)
            {
                ShowInScene();
            }
        }
    }

    private string _rowsShown = "";

    private void BuildRows(ParticleEffectDocument effect)
    {
        // Made again only when they change, so a click isn't lost to a scrub's redraw.
        string rows = string.Join('\n', effect.Emitters.Select(emitter => $"{emitter.Name}{(emitter.Hidden ? '-' : '+')}")) + $"\n{Selected}";
        if (rows == _rowsShown)
        {
            return;
        }
        _rowsShown = rows;
        bool focused = false;
        for (UIElement? at = Root?.FocusedElement; at is not null && !focused; at = at.Parent)
        {
            focused = at == _rows;
        }
        _renaming = null; // its emitter may be gone
        _list.Cancel();
        _rows.Clear();
        for (int i = 0; i < effect.Emitters.Count; ++i)
        {
            int index = i;
            Toggle shown = new() { IsOn = !effect.Emitters[i].Hidden, ToolTip = "Shown in this preview", VerticalAlignment = VerticalAlignment.Center };
            shown.Changed += toggle => effect.Hide(index, !toggle.IsOn);
            DockPanel row = new();
            EmitterGrip grip = new(_list, index);
            DockPanel.SetDock(grip, Dock.Left);
            row.Add(grip);
            DockPanel.SetDock(shown, Dock.Left);
            row.Add(shown);
            Button choose = new() { Content = new Label(effect.Emitters[i].Name) { HorizontalAlignment = HorizontalAlignment.Start, Trimming = TextTrimming.End } };
            bool twice = false;
            choose.PointerDown += (_, e) =>
            {
                twice = e.Button == PointerButton.Left && e.ClickCount == 2;
                if (e.Button == PointerButton.Right)
                {
                    e.Handled = true;
                    Vector2 at = e.Position;
                    Select(index);
                    OpenEmitterMenu(at);
                }
            };
            choose.Clicked += _ =>
            {
                Select(index);
                if (twice)
                {
                    twice = false;
                    RenameEmitter();
                }
            };
            choose.Classes.Set("selected", index == Selected);
            row.Add(choose);
            _rows.Add(row);
            if (focused && index == Selected)
            {
                choose.Focus(); // the one pressed is gone, and keys go where focus is
            }
        }
    }

    // -----------------------------------------------------------------------
    // Playing
    // -----------------------------------------------------------------------

    public void Restart()
    {
        IsPaused = false;
        Api.RestartEditedEffects(Preview.World.Handle);
    }

    /// <summary>The camera where the effect's first seconds fit, then from the start.</summary>
    public void Frame()
    {
        World world = Preview.World;
        Vector3 low = new(float.MaxValue), high = new(float.MinValue);
        Api.RestartEditedEffects(world.Handle);
        for (int i = 0; i < 90; ++i)
        {
            Api.StepEditedEffects(world.Handle, [_entity], false, 1 / 20f, wholeWorld: true);
            if (i % 6 == 5 && Cost() is { Particles: > 0 } cost)
            {
                low = Vector3.Min(low, cost.BoundsMin);
                high = Vector3.Max(high, cost.BoundsMax);
            }
        }
        Api.RestartEditedEffects(world.Handle);
        if (low.X <= high.X && Is2D)
        {
            Preview.Camera.Pivot = new Vector3((low.X + high.X) * 0.5f, (low.Y + high.Y) * 0.5f, 0);
            Preview.Camera.Distance = 50;
            Preview.ViewHeight = Math.Clamp(MathF.Max(high.Y - low.Y, (high.X - low.X) * Preview.ActualSize.Y / MathF.Max(Preview.ActualSize.X, 1)) * 1.2f, 0.1f, 1000);
        }
        else if (low.X <= high.X)
        {
            Preview.Camera.Frame((low + high) * 0.5f, Math.Clamp((high - low).Length() * 0.45f, 0.1f, 500));
        }
    }

    private EffectCost Cost()
    {
        EditorCamera camera = Preview.Camera;
        Vector2 size = Preview.ActualSize;
        if (Is2D)
        {
            // From so far that every particle is as large as it looks from here.
            const float far = 1000;
            float slope2D = Preview.ViewHeight * 0.5f / far;
            return Api.EffectCost(Preview.World.Handle, _entity, camera.Pivot with { Z = -far }, Quaternion.Identity,
                new Vector2(slope2D * size.X / MathF.Max(size.Y, 1), slope2D));
        }
        float slope = MathF.Tan(camera.FieldOfViewY * 0.5f);
        return Api.EffectCost(Preview.World.Handle, _entity, camera.Position, camera.Rotation, new Vector2(slope * size.X / MathF.Max(size.Y, 1), slope));
    }

    public override void Tick()
    {
        float seconds = (float)Math.Min(_clock.Elapsed.TotalSeconds, 0.1);
        _clock.Restart();
        if (Effect is not { } effect || Preview.IsDisposed)
        {
            return;
        }
        if (!Curves.IsDragging && !Colors.IsDragging && !_settings.IsHeld)
        {
            effect.EndHeld();
        }
        Preview.IsRunning = !IsPaused;
        Preview.Speed = _speed.Value;
        EffectControls.ShowPaused(_pause, IsPaused);
        Api.StepEditedEffects(Preview.World.Handle, [_entity], false, IsPaused ? 0 : seconds * _speed.Value, wholeWorld: true);
        _reading.Add(Cost());
        _cost.Text = EffectsEditing.Say(_reading.Shown);
        _legend.Visibility = ShowsOverdraw ? Visibility.Visible : Visibility.Collapsed;
        _overlay.InvalidateVisual();
    }

    // Where a point in the preview's world is seen.
    private Vector2? Project(Vector3 point, Vector2 size)
    {
        if (!Is2D)
        {
            return Preview.Camera.Project(point, size);
        }
        float pixels = size.Y / Preview.ViewHeight;
        return new Vector2(size.X * 0.5f + (point.X - Preview.Camera.Pivot.X) * pixels, size.Y * 0.5f - (point.Y - Preview.Camera.Pivot.Y) * pixels);
    }

    // The chosen emitter's shape, over the preview.
    private sealed class Overlay : UIElement
    {
        private readonly ParticleEffectWorkspace _tab;

        public Overlay(ParticleEffectWorkspace tab)
        {
            _tab = tab;
            IsHitTestVisible = false;
            ClipToBounds = true;
        }

        protected override void OnDraw(Canvas canvas)
        {
            if (_tab.Effect is { } effect && _tab.Selected >= 0 && !_tab.ShowsOverdraw)
            {
                if (_tab.Is2D)
                {
                    EmitterShapes.Draw2D(effect.Emitters[_tab.Selected], Matrix4x4.Identity, point => _tab.Project(point, ActualSize), canvas, EmitterShapes.Quiet);
                    return;
                }
                EmitterShapes.Draw(effect.Emitters[_tab.Selected], Matrix4x4.Identity, point => _tab.Project(point, ActualSize), canvas,
                    EmitterShapes.Quiet);
            }
        }
    }
}
