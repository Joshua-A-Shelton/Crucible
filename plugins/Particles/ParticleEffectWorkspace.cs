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
/// An effect's tab (ADR 0185), opened from a <c>.crparticles</c>, one each:
/// its emitters on the left, the effect playing in the middle, the chosen
/// emitter's settings on the right, and its curves and colors over a
/// particle's life along the bottom. It has its own undo history, and Ctrl+S
/// saves the file; until then what's changed shows here and wherever the
/// effect plays in the editor.
/// </summary>
internal sealed class ParticleEffectWorkspace : Workspace
{
    // The preview's own, so what's hidden in it isn't in the scene.
    private readonly AssetId _previewId = AssetId.New();
    private readonly EffectsEditing _editing;
    private readonly StackPanel _rows = new() { Spacing = 2 };
    private readonly EmitterSettings _settings;
    private readonly Label _cost = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 160, ToolTip = "Particles alive now, and how many times over they'd fill this view: less is faster to draw" };
    private readonly Label _problem = new() { VerticalAlignment = VerticalAlignment.Center, Trimming = TextTrimming.End };
    private readonly Slider _speed = EffectControls.SpeedSlider();
    private readonly Button _pause;
    // The preview's wind (ADR 0185), shown while it blows.
    private readonly Slider _wind = new() { Minimum = 0, Maximum = 20, Value = new Wind().Speed, Width = 80, ToolTip = "Wind speed", VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly StackPanel _legend = new() { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(8), VerticalAlignment = VerticalAlignment.End, HorizontalAlignment = HorizontalAlignment.Start, IsHitTestVisible = false };
    private readonly Overlay _overlay;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Entity _entity;
    private int _version = -1;

    public ParticleEffectWorkspace(EffectsEditing editing) : base("Particle Effect")
    {
        _editing = editing;
        Title = NameOf(Asset);
        _settings = new EmitterSettings(this);
        _overlay = new Overlay(this);
        _problem.Classes.Add("warning");
        Preview = new PreviewView { ShowsGrid = true };
        Preview.Camera.Pivot = new Vector3(0, 1, 0);
        _entity = Preview.World.CreateEntity();
        Preview.World.Set(_entity, LocalTransform.Identity);
        Preview.World.Set(_entity, new ParticleEffect { Effect = _previewId });

        Toolbar.Add(new Command("ParticleEffect.Restart", "Restart", Restart), "rotate-ccw");
        _pause = Toolbar.Add(new Command("ParticleEffect.Pause", "Pause", () => IsPaused = !IsPaused), "pause");
        Toolbar.Add(_speed);
        Toolbar.Add(new Command("ParticleEffect.Frame", "Frame", Frame), "scan");
        Toolbar.Add(new Command("ParticleEffect.Overdraw", "Overdraw", () => ShowsOverdraw = !ShowsOverdraw) { IsChecked = () => ShowsOverdraw }, "layers");
        Toolbar.Add(new Command("ParticleEffect.Wind", "Wind", () => HasWind = !HasWind) { IsChecked = () => HasWind }, "wind");
        Toolbar.Add(_wind);
        _wind.ValueChanged += _ => BlowWind();
        Toolbar.Add(_cost);
        Toolbar.Add(_problem);
        AddKey("Undo", KeyModifiers.Ctrl, Keycode.Z, () => Effect?.History.Undo(Preview.World));
        AddKey("Redo", KeyModifiers.Ctrl, Keycode.Y, () => Effect?.History.Redo(Preview.World));
        AddKey("RedoShift", KeyModifiers.Ctrl | KeyModifiers.Shift, Keycode.Z, () => Effect?.History.Redo(Preview.World));
        AddKey("Save", KeyModifiers.Ctrl, Keycode.S, () => Save());

        // sRGB, told apart by colorblind eyes too; the active one is thicker with its points marked.
        Curves.Add(new CurveLine("Size", new Vector4(0.200f, 0.549f, 0.929f, 1), 0, 1000));
        Curves.Add(new CurveLine("Speed", new Vector4(0.922f, 0.384f, 0.388f, 1), -1000, 1000));
        Curves.Add(new CurveLine("Spin", new Vector4(0, 0.659f, 0.533f, 1), -1000, 1000));
        Curves.Add(new CurveLine("Opacity", new Vector4(0.824f, 0.557f, 0.020f, 1), 0, 1));
        Curves.CurveChanged += line => EditSelected($"Change {line.Name} Over Life", "over " + line.Name, one =>
        {
            switch (line.Name)
            {
                case "Size": one.SizeOverLife = line.Curve; break;
                case "Speed": one.SpeedOverLife = line.Curve; break;
                case "Spin": one.SpinOverLife = line.Curve; break;
                default: one.OpacityOverLife = line.Curve; break;
            }
        }, Curves.IsDragging);
        Colors.RampChanged += ramp => EditSelected("Change Color Over Life", "over Color", one => one.ColorOverLife = ramp.Ramp, ramp.IsDragging);

        BuildLegend();
        Grid center = new() { ClipToBounds = true };
        center.Add(Preview);
        center.Add(_overlay);
        center.Add(_legend);
        DockPanel bottom = new();
        DockPanel.SetDock(Colors, Dock.Bottom);
        bottom.Add(Colors);
        bottom.Add(Curves);
        Arrange(new ScrollView { Content = BuildEmitters() }, center, _settings, bottom, 0.45f);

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
        get => _wind.Visibility == Visibility.Visible;
        set
        {
            _wind.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            BlowWind();
        }
    }

    public Slider WindSpeed => _wind;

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
        Api.ChangeParticles(_previewId, [], [], []);
        if (Effect is { IsDirty: true })
        {
            Api.ReloadParticles(Asset); // as saved
        }
    }

    // -----------------------------------------------------------------------
    // The file
    // -----------------------------------------------------------------------

    private string NameOf(AssetId effect) =>
        Editor.Assets.Database?.Find(effect) is { } entry ? Path.GetFileName(entry.Path) : "Particle Effect";

    private ParticleEffectDocument? Load()
    {
        try
        {
            if (_editing.FileOf(Asset) is { } file)
            {
                return ParticleEffectDocument.Parse(File.ReadAllText(file));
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
            effect.Edit("Add Emitter", "", emitters => emitters.Add(EffectsEditing.Fountain(name)));
            Select(effect.Emitters.Count - 1);
        }
    }

    public void DuplicateEmitter()
    {
        if (Effect is { } effect && Selected >= 0)
        {
            EmitterData copy = effect.Emitters[Selected].Clone();
            copy.Name = Unused(copy.Name);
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

    private StackPanel BuildEmitters()
    {
        Label heading = new("Emitters");
        heading.Classes.Add("field-header");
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
        StackPanel all = new() { Spacing = 6, Margin = new Thickness(8) };
        all.Add(heading);
        all.Add(_rows);
        all.Add(bar);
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
        Curve[] curves = shown is null ? new Curve[4] : [shown.SizeOverLife, shown.SpeedOverLife, shown.SpinOverLife, shown.OpacityOverLife];
        for (int i = 0; i < curves.Length; ++i)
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
        _rows.Clear();
        for (int i = 0; i < effect.Emitters.Count; ++i)
        {
            int index = i;
            Toggle shown = new() { IsOn = !effect.Emitters[i].Hidden, ToolTip = "Shown in this preview", VerticalAlignment = VerticalAlignment.Center };
            shown.Changed += toggle => effect.Hide(index, !toggle.IsOn);
            DockPanel row = new();
            DockPanel.SetDock(shown, Dock.Left);
            row.Add(shown);
            Button choose = new() { Content = new Label(effect.Emitters[i].Name) { HorizontalAlignment = HorizontalAlignment.Start, Trimming = TextTrimming.End } };
            choose.Clicked += _ => Select(index);
            choose.Classes.Set("selected", index == Selected);
            row.Add(choose);
            _rows.Add(row);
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
            Api.StepEditedEffects(world.Handle, [_entity], false, 1 / 20f);
            if (i % 6 == 5 && Cost() is { Particles: > 0 } cost)
            {
                low = Vector3.Min(low, cost.BoundsMin);
                high = Vector3.Max(high, cost.BoundsMax);
            }
        }
        Api.RestartEditedEffects(world.Handle);
        if (low.X <= high.X)
        {
            Preview.Camera.Frame((low + high) * 0.5f, Math.Clamp((high - low).Length() * 0.45f, 0.1f, 500));
        }
    }

    private EffectCost Cost()
    {
        EditorCamera camera = Preview.Camera;
        float slope = MathF.Tan(camera.FieldOfViewY * 0.5f);
        Vector2 size = Preview.ActualSize;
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
        Api.StepEditedEffects(Preview.World.Handle, [_entity], false, IsPaused ? 0 : seconds * _speed.Value);
        _cost.Text = EffectsEditing.Say(Cost());
        _legend.Visibility = ShowsOverdraw ? Visibility.Visible : Visibility.Collapsed;
        _overlay.InvalidateVisual();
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
                EmitterShapes.Draw(effect.Emitters[_tab.Selected], Matrix4x4.Identity, point => _tab.Preview.Camera.Project(point, ActualSize), canvas,
                    EmitterShapes.Quiet);
            }
        }
    }
}
