using Crucible.Animation;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Render2D;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// The Inspector's preview of a character's animation in the scene (ADR
/// 0161), under its Animator or SpriteAnimator: Play/Pause, the time and a
/// slider to scrub it, its speed, and the clip it plays: its own clip or
/// state machine, or one of its model's or sprite sheet's clips. Nothing it
/// does changes the scene (<see cref="Shell.StartScenePreview"/>).
/// </summary>
public sealed class AnimationPreviewStrip : UIElement
{
    private readonly Shell _shell;
    private readonly Entity _entity;
    private readonly IconButton _play = new("play", "Play the preview");
    private readonly Slider _scrub = new() { Minimum = 0, Maximum = 1, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Label _time = new("") { VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _clip = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly NumberField _speed = new() { Minimum = 0, Maximum = 10, Step = 0.1, Value = 1, Width = 56 };
    private readonly List<AssetId> _clips = [AssetId.None];
    private bool _following;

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
        _clip.SelectedIndex = 0;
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
        DockPanel times = new();
        DockPanel.SetDock(_play, Dock.Left);
        DockPanel.SetDock(_time, Dock.Right);
        _time.Margin = new Thickness(6, 0, 0, 0);
        _scrub.Margin = new Thickness(6, 0, 0, 0);
        times.Add(_play);
        times.Add(_time);
        times.Add(_scrub);
        DockPanel choices = new();
        Label speed = new("Speed") { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
        DockPanel.SetDock(_speed, Dock.Right);
        DockPanel.SetDock(speed, Dock.Right);
        choices.Add(_speed);
        choices.Add(speed);
        choices.Add(_clip);
        StackPanel body = new() { Spacing = 4, Margin = new Thickness(0, 4, 0, 0) };
        body.Add(heading);
        body.Add(times);
        body.Add(choices);
        AddChild(body);
        Update();
    }

    /// <summary>The clips offered: "Its own" first, then the model's or sprite sheet's, by name.</summary>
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

    /// <summary>Chooses a clip by its place in <see cref="ClipNames"/> (0: its own).</summary>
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
        if (!previewing)
        {
            _time.Text = "";
            Follow(0);
            return;
        }
        float time = _shell.PreviewTime;
        float length = _shell.PreviewLength;
        _time.Text = length > 0 ? $"{time:0.00} / {length:0.00} s" : "Loading…";
        if (running && length > 0)
        {
            Follow(time / length);
        }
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
            AssetId own = world.Read<SpriteAnimator>(_entity).Clip;
            owner = !own.IsNone && database.Find(own) is { Parent.IsNone: false } entry ? entry.Parent
                : world.Has(_entity, Components.Of<Sprite>()) ? world.Read<Sprite>(_entity).Texture
                : AssetId.None;
            kind = Crucible.Assets.Importers.TextureImporter.ClipExtension;
        }
        AssetId chosen = _clip.SelectedIndex > 0 ? _clips[_clip.SelectedIndex] : AssetId.None;
        _clips.Clear();
        _clips.Add(AssetId.None);
        List<string> names = ["Its own"];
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
