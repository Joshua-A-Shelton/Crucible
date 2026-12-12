using Crucible.Animation;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Render2D;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// The Inspector's preview of a character's animation in the scene (ADR
/// 0161), under its Animator or SpriteAnimator: Play/Pause, the time and a
/// slider to scrub it, its speed, and the clip it plays: inherited from its
/// source (its ClipAnimationSource or StateMachineAnimationSource, ADRs 0162
/// and 0163), or one of its model's or sprite sheet's clips. Nothing it does
/// changes the scene (<see cref="Shell.StartScenePreview"/>).
/// </summary>
public sealed class AnimationPreviewStrip : UIElement
{
    private readonly Shell _shell;
    private readonly Entity _entity;
    private readonly IconButton _play = new("play", "Play the preview");
    private readonly Slider _scrub = new() { Minimum = 0, Maximum = 1, Width = float.NaN }; // the theme sizes sliders; this one fills its row
    private readonly Label _state = new("") { VerticalAlignment = VerticalAlignment.Center, Trimming = TextTrimming.End };
    private readonly Label _time = new("") { VerticalAlignment = VerticalAlignment.Center };
    private readonly Label _length = new("") { VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _clip = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly NumberField _speed = new() { Minimum = 0, Maximum = 10, Step = 0.1, Value = 1, Width = 56 };
    private readonly List<AssetId> _clips = [AssetId.None];
    private bool _following;
    private bool _started; // started paused once shown, so its state and time show before Play
    private AssetId _machine;
    private string[] _states = [];

    internal AnimationPreviewStrip(Shell shell, Entity entity)
    {
        _shell = shell;
        _entity = entity;
        Label heading = new("Preview");
        heading.Classes.Add("field-header");
        _play.Clicked += _ => PlayOrPause();
        _scrub.ValueChanged += slider =>
        {
            if (!_following)
            {
                Scrub(slider.Value);
            }
        };
        FillClips();
        _clip.Opening += _ => FillClips();
        // Made again while it plays (the Inspector rebuilt): showing what it plays.
        int playing = shell.IsPreviewing(entity) ? _clips.IndexOf(shell.PreviewedClip) : 0;
        _clip.SelectedIndex = Math.Max(playing, 0);
        _clip.SelectionChanged += box =>
        {
            if (_shell.IsPreviewing(_entity) && box.SelectedIndex >= 0)
            {
                _shell.PreviewClip(_clips[box.SelectedIndex]);
            }
        };
        _speed.ValueChanged += field =>
        {
            if (_shell.IsPreviewing(_entity))
            {
                _shell.ScenePreviewClock.Speed = (float)field.Value;
            }
        };
        // The clip it plays first, then the player: the button, the time
        // and the length at the slider's ends (fixed widths, so it never
        // moves), and under them the state playing.
        DockPanel choices = new();
        Label clip = new("Clip") { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        Label speed = new("Speed") { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
        DockPanel.SetDock(clip, Dock.Left);
        DockPanel.SetDock(_speed, Dock.Right);
        DockPanel.SetDock(speed, Dock.Right);
        choices.Add(clip);
        choices.Add(_speed);
        choices.Add(speed);
        choices.Add(_clip);
        DockPanel times = new();
        DockPanel.SetDock(_play, Dock.Left);
        DockPanel now = Fixed(_time, TimeWidth, Dock.Right);
        DockPanel.SetDock(now, Dock.Left);
        DockPanel length = Fixed(_length, LengthWidth, Dock.Left);
        DockPanel.SetDock(length, Dock.Right);
        now.Margin = new Thickness(4, 0, 6, 0);
        length.Margin = new Thickness(6, 0, 0, 0);
        _state.Classes.Add("placeholder");
        times.Add(_play);
        times.Add(now);
        times.Add(length);
        times.Add(_scrub);
        // One box around it all, so it reads as one thing.
        StackPanel body = new() { Spacing = 4, Margin = new Thickness(0, 6, 0, 0) };
        body.Classes.Add("animation-preview");
        body.Add(heading);
        body.Add(choices);
        body.Add(times);
        body.Add(_state);
        AddChild(body);
        Update();
    }

    internal ComboBox ClipChoice => _clip;

    internal IconButton PlayButton => _play;

    internal Slider Scrubber => _scrub;

    /// <summary>What it shows of the time: the state's name while a state machine plays, then "time / length s".</summary>
    public string TimeText => $"{_state.Text} {_time.Text} / {_length.Text}".Trim();

    // Room for "10.00" and "10.00 s".
    private const float TimeWidth = 36;
    private const float LengthWidth = 48;

    /// <summary>The clips offered: "Inherit from" its source first, then the model's or sprite sheet's, by name.</summary>
    public IReadOnlyList<string> ClipNames => _clip.Options;

    /// <summary>Plays or pauses it, starting the preview if it isn't running (the checks, and the button).</summary>
    public void PlayOrPause()
    {
        if (!_shell.IsPreviewing(_entity))
        {
            Start(running: true);
            return;
        }
        _shell.ScenePreviewClock.IsRunning = !_shell.ScenePreviewClock.IsRunning;
    }

    /// <summary>Chooses a clip by its place in <see cref="ClipNames"/> (0: inherited from its source).</summary>
    public void Choose(int index) => _clip.SelectedIndex = index;

    /// <summary>Pauses it at a share of what it plays (0 to 1), starting the preview if need be.</summary>
    public void Scrub(float share)
    {
        if (!_shell.IsPreviewing(_entity))
        {
            Start(running: false);
        }
        _shell.ScenePreviewClock.IsRunning = false;
        _shell.SetPreviewTime(share * _shell.PreviewLength);
    }

    // Each frame, with the Inspector: the button, the time, and the slider following it.
    internal void Update()
    {
        bool previewing = _shell.IsPreviewing(_entity);
        bool running = previewing && _shell.ScenePreviewClock.IsRunning;
        _play.Shows = running ? "pause" : "play";
        _play.ToolTip = running ? "Pause, to scrub" : "Play the preview";
        Visibility = _shell.IsPlaying ? Visibility.Collapsed : Visibility.Visible;
        if (_shell.IsPlaying)
        {
            _started = false; // started again, paused, when the game stops
        }
        else if (!previewing && !_started)
        {
            // Paused at its start, the character shows its first pose as
            // before, and what it plays and how long are known at once.
            _started = true;
            Start(running: false);
            previewing = _shell.IsPreviewing(_entity);
        }
        if (!previewing)
        {
            _state.Text = "";
            _time.Text = "";
            _length.Text = "";
            Follow(0);
            return;
        }
        float time = _shell.PreviewTime;
        float length = _shell.PreviewLength;
        string state = _clip.SelectedIndex <= 0 ? StateName() : "";
        _state.Text = length <= 0 ? "Loading…" : state.Length > 0 ? $"Current State: {state}" : "";
        _time.Text = length > 0 ? $"{time:0.00}" : "";
        _length.Text = length > 0 ? $"{length:0.00} s" : "";
        if (running && length > 0)
        {
            Follow(time / length);
        }
    }

    private AssetId OwnClip()
    {
        World world = _shell.World;
        return !world.IsAlive(_entity) ? AssetId.None
            : world.Has(_entity, Components.Of<ClipAnimationSource2D>()) ? world.Read<ClipAnimationSource2D>(_entity).Clip
            : AssetId.None;
    }

    // The state machine's current state, by name, read from its file (its
    // states in order); empty without one.
    private string StateName()
    {
        World world = _shell.World;
        if (!world.IsAlive(_entity) || _shell.Database is not { } database)
        {
            return "";
        }
        AssetId machine = world.Has(_entity, Components.Of<StateMachineAnimationSource>()) ? world.Read<StateMachineAnimationSource>(_entity).StateMachine
            : world.Has(_entity, Components.Of<StateMachineAnimationSource2D>()) ? world.Read<StateMachineAnimationSource2D>(_entity).StateMachine
            : AssetId.None;
        int state = Animator.CurrentState(world, _entity);
        if (machine.IsNone || state < 0)
        {
            return "";
        }
        if (machine != _machine)
        {
            _machine = machine;
            _states = [];
            try
            {
                if (database.Find(machine) is { } entry &&
                    System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(database.Project.FileOf(entry.Path)))?["States"] is System.Text.Json.Nodes.JsonArray states)
                {
                    _states = [.. states.Select(each => each?["Name"]?.GetValue<string>() ?? "")];
                }
            }
            catch (Exception exception) when (exception is IOException or System.Text.Json.JsonException or InvalidOperationException)
            {
                // Unreadable: no name shown.
            }
        }
        return state < _states.Length ? _states[state] : "";
    }

    // The first choice, naming what plays it in the game: its state machine
    // source when it has one (that wins), else its clip source.
    private string Inherited()
    {
        World world = _shell.World;
        string? source = !world.IsAlive(_entity) ? null
            : world.Has(_entity, Components.Of<StateMachineAnimationSource>()) ? nameof(StateMachineAnimationSource)
            : world.Has(_entity, Components.Of<ClipAnimationSource>()) ? nameof(ClipAnimationSource)
            : world.Has(_entity, Components.Of<StateMachineAnimationSource2D>()) ? nameof(StateMachineAnimationSource2D)
            : world.Has(_entity, Components.Of<ClipAnimationSource2D>()) ? nameof(ClipAnimationSource2D)
            : null;
        return source is null ? "Inherit (no source)" : $"Inherit from {InspectorPanel.Pretty(source)}";
    }

    private void Start(bool running)
    {
        _shell.StartScenePreview(_entity, running);
        _shell.ScenePreviewClock.Speed = (float)_speed.Value;
        if (_clip.SelectedIndex > 0)
        {
            _shell.PreviewClip(_clips[_clip.SelectedIndex]);
        }
    }

    // A label in a fixed width, at one side of it.
    private static DockPanel Fixed(Label label, float width, Dock side)
    {
        DockPanel panel = new() { Width = width };
        DockPanel.SetDock(label, side);
        panel.Add(label);
        panel.Add(new Label(""));
        return panel;
    }

    private void Follow(float share)
    {
        _following = true;
        _scrub.Value = share;
        _following = false;
    }

    // The clips it could play instead of its own: a skeleton's model's, or
    // the sprite sheet its clip comes from (or its Sprite shows).
    private void FillClips()
    {
        World world = _shell.World;
        if (_shell.Database is not { } database || !world.IsAlive(_entity))
        {
            return;
        }
        AssetId owner = AssetId.None;
        string kind = "";
        if (world.Has(_entity, Components.Of<Animator>()))
        {
            owner = world.Read<Animator>(_entity).Skeleton;
            kind = ".crclip";
        }
        else if (world.Has(_entity, Components.Of<SpriteAnimator>()))
        {
            AssetId own = OwnClip();
            owner = !own.IsNone && database.Find(own) is { Parent.IsNone: false } entry ? entry.Parent
                : world.Has(_entity, Components.Of<Sprite>()) ? world.Read<Sprite>(_entity).Texture
                : AssetId.None;
            kind = Crucible.Assets.Importers.TextureImporter.ClipExtension;
        }
        AssetId chosen = _clip.SelectedIndex > 0 ? _clips[_clip.SelectedIndex] : AssetId.None;
        _clips.Clear();
        _clips.Add(AssetId.None);
        List<string> names = [Inherited()];
        foreach (AssetEntry clip in owner.IsNone ? [] : database.SubAssetsOf(owner))
        {
            if (database.KindOf(clip.Id) == kind)
            {
                _clips.Add(clip.Id);
                names.Add(clip.SubAssetName);
            }
        }
        _clip.Options = names;
        int at = _clips.IndexOf(chosen);
        if (at > 0)
        {
            _clip.SelectedIndex = at;
        }
    }
}
