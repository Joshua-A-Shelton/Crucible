using System.Diagnostics;
using System.Numerics;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Editor;
using Crucible.UI;

namespace Crucible.Particles.Editor;

/// <summary>
/// Effects outside the running game (ADR 0185): the selected ones, or all,
/// playing in the scene being edited; and what their open tabs hold, given
/// to whatever plays them. On the editor's public API alone.
/// </summary>
internal sealed class EffectsEditing(EditorContext editor)
{
    /// <summary>The plugin's ParticleUnlit, what a new emitter has.</summary>
    private static readonly AssetId _plainMaterial = AssetId.Parse("9a871c1e-0185-4000-8000-000000000002");

    private readonly List<ParticleEffectWorkspace> _tabs = [];
    private readonly Dictionary<AssetId, List<EmitterData>?> _read = []; // effects without a tab, for their shapes
    private readonly List<Entity> _playing = [];
    private readonly List<Entity> _ribbons = []; // shown as samples
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<EffectControls> _controls = []; // one for each view that showed them
    private World? _world;
    private ulong _selected;
    private bool _plays;

    public EditorContext Editor => editor;

    /// <summary>Every effect in the scene plays, not only the selected.</summary>
    public bool PlaysAll { get; set; }

    public bool IsPaused { get; set; }

    public float Speed { get; set; } = 1;

    // -----------------------------------------------------------------------
    // The scene
    // -----------------------------------------------------------------------

    /// <summary>Each frame, before the views are drawn.</summary>
    public void Step()
    {
        float seconds = (float)Math.Min(_clock.Elapsed.TotalSeconds, 0.1);
        _clock.Restart();
        foreach (EffectControls controls in _controls)
        {
            controls.Refresh();
        }
        World? world = editor.IsPlaying ? null : editor.Scene.World;
        if (world != _world)
        {
            if (_world is { } left && !left.Handle.IsNull)
            {
                Api.StepEditedEffects(left.Handle, [], false, 0, wholeWorld: false);
                Api.ShowRibbonSamples(left.Handle, []);
            }
            _ribbons.Clear();
            (_world, _plays) = (world, false);
        }
        if (world is null)
        {
            return;
        }
        if (editor.Selection.Selected.Value != _selected)
        {
            // Another's: as it is in the game, from its start.
            _selected = editor.Selection.Selected.Value;
            (IsPaused, Speed) = (false, 1);
        }
        _playing.Clear();
        bool sampled = _ribbons.Count > 0;
        _ribbons.Clear();
        try
        {
            (ComponentId effect, ComponentId ribbon) = (Components.Of<ParticleEffect>(), Components.Of<Ribbon>());
            foreach (Entity entity in editor.Selection.All)
            {
                Find(world, entity, effect);
                if (world.IsAlive(entity) && world.Has(entity, ribbon))
                {
                    _ribbons.Add(entity);
                }
            }
        }
        catch (InvalidOperationException)
        {
            // Not registered until the project's code has been built once.
        }
        if (sampled || _ribbons.Count > 0)
        {
            Api.ShowRibbonSamples(world.Handle, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_ribbons));
        }
        if (_playing.Count == 0 && !PlaysAll && !_plays)
        {
            return; // nothing does, nor did
        }
        Api.StepEditedEffects(world.Handle, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_playing), PlaysAll, IsPaused ? 0 : seconds * Speed, wholeWorld: false);
        _plays = _playing.Count > 0 || PlaysAll;
    }

    // An entity's effect, and those under it.
    private void Find(World world, Entity entity, ComponentId effect)
    {
        if (!world.IsAlive(entity))
        {
            return;
        }
        if (world.Has(entity, effect))
        {
            _playing.Add(entity);
        }
        Entity[] children = new Entity[world.ChildrenOf(entity, [])];
        world.ChildrenOf(entity, children);
        foreach (Entity child in children)
        {
            Find(world, child, effect);
        }
    }

    public void Restart()
    {
        IsPaused = false;
        if (_world is { } world)
        {
            Api.RestartEditedEffects(world.Handle);
        }
    }

    /// <summary>How many ribbons show as samples (the checks).</summary>
    internal int Samples => _ribbons.Count;

    /// <summary>What the selected entity's effect has alive.</summary>
    public uint Alive => Cost.Particles;

    /// <summary>As <see cref="Alive"/>, from no camera in particular.</summary>
    public EffectCost Cost => _world is { } world && !world.Handle.IsNull
        ? Api.EffectCost(world.Handle, editor.Selection.Selected, Vector3.Zero, Quaternion.Identity, Vector2.One) : default;

    /// <summary>The selected entity's emitters, and the box around its particles.</summary>
    public void DrawShapes(Entity entity, ToolView view, ToolCanvas canvas)
    {
        if (editor.Scene.World is not { } world)
        {
            return;
        }
        Matrix4x4 place = world.ComputeWorldTransform(entity);
        foreach (EmitterData emitter in EmittersOf(world.Read<ParticleEffect>(entity).Effect) ?? [])
        {
            EmitterShapes.Draw(emitter, place, view.Project, canvas.Canvas, EmitterShapes.Color);
        }
        if (_world is not null)
        {
            EffectCost cost = Api.EffectCost(world.Handle, entity, view.Camera.Position, view.Camera.Rotation, Vector2.One);
            if (cost.Particles > 0)
            {
                EmitterShapes.Box(cost.BoundsMin, cost.BoundsMax, Matrix4x4.Identity, view.Project, canvas.Canvas, EmitterShapes.BoundsColor);
            }
        }
    }

    /// <summary>Restart, Pause, and Speed for the Viewport's corner.</summary>
    public UIElement Controls()
    {
        EffectControls controls = new(this);
        _controls.RemoveAll(old => old.Root is null);
        _controls.Add(controls);
        controls.Refresh();
        return controls;
    }

    /// <summary>The controls shown (the checks).</summary>
    internal EffectControls? Shown => _controls.Find(controls => controls.Root is not null);

    // -----------------------------------------------------------------------
    // Effects and their tabs
    // -----------------------------------------------------------------------

    /// <summary>An effect as its tab has it, or its file; null if it can't be read.</summary>
    public List<EmitterData>? EmittersOf(AssetId effect)
    {
        if (TabOf(effect)?.Effect is { } open)
        {
            return open.Emitters;
        }
        if (!_read.TryGetValue(effect, out List<EmitterData>? emitters))
        {
            try
            {
                emitters = FileOf(effect) is { } file ? ParticlesImporter.Read(File.ReadAllBytes(file)) : null;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
            {
                emitters = null;
            }
            _read[effect] = emitters;
        }
        return emitters;
    }

    public string? FileOf(AssetId effect) =>
        editor.Assets.Database?.Find(effect) is { } entry && editor.Assets.Project is { } project ? project.FileOf(entry.Path) : null;

    private ParticleEffectWorkspace? TabOf(AssetId effect) => _tabs.Find(tab => tab.Asset == effect);

    public void Opened(ParticleEffectWorkspace tab) => _tabs.Add(tab);

    public void Closed(ParticleEffectWorkspace tab) => _tabs.Remove(tab);

    /// <summary>Gives the runtime an effect as it's being edited; what plays it goes on with that.</summary>
    public static void Change(AssetId effect, IEnumerable<EmitterData> emitters)
    {
        EffectTables tables = ParticlesImporter.Pack(emitters);
        Api.ChangeParticles(effect, tables.Emitters, tables.Bursts, tables.Life);
    }

    /// <summary>An asset was imported again: an effect being edited stays as its tab has it.</summary>
    public void Reimported(AssetId asset)
    {
        _read.Remove(asset);
        if (TabOf(asset) is { } tab)
        {
            tab.Reimported();
        }
        else
        {
            Api.ReloadParticles(asset);
        }
    }

    public void AssetsChanged() => _read.Clear();

    public void Open(AssetId effect) => editor.Workspaces.Open(ParticlesExtension.WorkspaceId, effect);

    /// <summary>An entity's effect opened; one without gets a new one, beside the scene.</summary>
    public void Open(Entity entity)
    {
        if (editor.Scene.World is not { } world)
        {
            return;
        }
        ParticleEffect component = world.Read<ParticleEffect>(entity);
        if (component.Effect.IsNone)
        {
            string? scene = editor.Scene.Path is { } file ? editor.Assets.Project?.AssetPathOf(file) : null;
            editor.Undo.BeginGroup("Create Particle Effect");
            try
            {
                if (Write(scene is null ? "" : AssetPaths.FolderOf(scene)) is not { } made)
                {
                    return;
                }
                component.Effect = made;
                editor.Scene.Edit(entity, component, "Create Particle Effect");
            }
            finally
            {
                editor.Undo.EndGroup();
            }
        }
        Open(component.Effect);
    }

    /// <summary>A new effect in a folder, opened.</summary>
    public void Create(string folder)
    {
        if (Write(folder) is { } made)
        {
            Open(made);
        }
    }

    public void CreateEntity(Entity parent)
    {
        editor.Undo.BeginGroup("Create Particle Effect");
        try
        {
            Entity made = editor.Scene.Create("Particle Effect", parent);
            editor.Scene.Add(made, Scenes.LocalTransform.Identity, "Create Particle Effect");
            editor.Scene.Add(made, new ParticleEffect(), "Create Particle Effect");
            editor.Selection.Selected = made;
        }
        finally
        {
            editor.Undo.EndGroup();
        }
    }

    private AssetId? Write(string folder)
    {
        string path = AssetPaths.Join(folder, "New Particle Effect" + ParticlesImporter.FileExtension);
        for (int n = 2; editor.Assets.Project is { } project && File.Exists(project.FileOf(path)); ++n)
        {
            path = AssetPaths.Join(folder, $"New Particle Effect {n}{ParticlesImporter.FileExtension}");
        }
        JsonObject file = new() { ["$guid"] = AssetId.New().ToString() };
        return editor.Assets.WriteText(path, ParticlesImporter.Format(file, [Fountain("Emitter 1")]), "Create Particle Effect")
            ? editor.Assets.Database?.Find(path)?.Id : null;
    }

    /// <summary>What a new effect, and an emitter added to one, starts as: soft dots rising and fading.</summary>
    public static EmitterData Fountain(string name) => new()
    {
        Name = name,
        Rate = 30,
        Radius = 0.15f,
        Angle = 12,
        Lifetime = new ValueRange(1.5f, 2.5f),
        Speed = new ValueRange(1.2f, 1.8f),
        Size = new ValueRange(0.08f, 0.18f),
        OpacityOverLife = new Animation.Curve([new(0, 0), new(0.1f, 1), new(0.6f, 0.8f), new(1, 0)]),
        Gravity = 0.05f,
        Material = _plainMaterial,
    };

    /// <summary>A number of particles and how much they cover, as the tab says it.</summary>
    public static string Say(EffectCost cost) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{cost.Particles} alive, covers {(cost.Coverage < 1 ? $"{cost.Coverage:0.00}" : $"{cost.Coverage:0.0}")}×");
}

/// <summary>Restart, Pause, and Speed: the tab's, and the Viewport's for the selected effect.</summary>
internal sealed class EffectControls : UIElement
{
    private readonly EffectsEditing _editing;
    private readonly Button _pause = EditorIcons.Button("pause", "Pause");
    private readonly ValueSlider _speed = SpeedSlider();
    private readonly CostReading _reading = new();
    private ulong _shownFor;
    private readonly Label _alive = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 64 };

    public EffectControls(EffectsEditing editing)
    {
        _editing = editing;
        Button restart = EditorIcons.Button("rotate-ccw", "Restart");
        restart.Classes.Add("tool");
        _pause.Classes.Add("tool");
        restart.Clicked += _ => _editing.Restart();
        _pause.Clicked += _ => _editing.IsPaused = !_editing.IsPaused;
        _speed.ValueChanged += speed => _editing.Speed = speed.Value;
        StackPanel row = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Classes.Add("viewport-tools");
        row.Add(restart);
        row.Add(_pause);
        row.Add(_speed);
        row.Add(_alive);
        AddChild(row);
        Restart = restart;
    }

    public Button Restart { get; }

    public Button Pause => _pause;

    public ValueSlider Speed => _speed;

    internal string AliveText => _alive.Text;

    public static ValueSlider SpeedSlider() => new("Speed", "Speed: 1, in the middle, is as in the game", 2, 1);

    /// <summary>A pause button as it is: what a press does.</summary>
    public static void ShowPaused(Button button, bool paused)
    {
        button.ToolTip = paused ? "Play" : "Pause";
        if (button.Content is Icon icon)
        {
            icon.Glyph = EditorIcons.Glyph(paused ? "play" : "pause");
        }
    }

    /// <summary>Each frame: as things are.</summary>
    public void Refresh()
    {
        Visibility = _editing.Editor.IsPlaying ? Visibility.Collapsed : Visibility.Visible;
        ShowPaused(_pause, _editing.IsPaused);
        _speed.Value = _editing.Speed;
        ulong selected = _editing.Editor.Selection.Selected.Value;
        if (selected != _shownFor)
        {
            _shownFor = selected;
            _reading.Clear();
        }
        _reading.Add(_editing.Cost);
        _alive.Text = $"{_reading.Shown.Particles} alive";
    }
}
