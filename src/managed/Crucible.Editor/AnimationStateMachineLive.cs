using System.Globalization;
using Crucible.Animation;
using Crucible.Ecs;
using Crucible.Render2D;
using Crucible.UI;
using Machine = Crucible.Assets.AnimationStateMachineDefinition;

namespace Crucible.Editor;

/// <summary>
/// The tab's live view (ADR 0165, step 2): while the selected entity plays
/// this state machine, in Play or in the scene preview its Preview button
/// starts, the graph lights its state (how far through it as a bar) and the
/// transition blending (a dot along it), and the Live section shows its
/// parameters as they are, set on the character, never in the file. What
/// runs is the machine as last saved, so it's matched to the graph by name.
/// </summary>
internal sealed partial class AnimationStateMachineWorkspace
{
    private readonly IconButton _preview = new("play", "Preview");
    private readonly Label _watching = new("") { VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _live = new() { Spacing = 4 };
    private readonly Dictionary<string, Action<float>> _liveShows = new(StringComparer.Ordinal);
    private string _liveFor = "";

    /// <summary>The selected entity, when it plays this state machine; else none.</summary>
    internal Entity Watched { get; private set; }

    /// <summary>Whether the watched entity is animating: in Play, or previewed.</summary>
    internal bool IsLive { get; private set; }

    /// <summary>The state playing (in the graph's names), how far through it, the transition blending (its place in the graph's), and how far.</summary>
    internal (string State, float Phase, int Transition, float Progress)? Live { get; private set; }

    /// <summary>The watched entity's parameters as they are now, by name; empty when it isn't animating.</summary>
    internal Dictionary<string, float> LiveParameters { get; } = new(StringComparer.Ordinal);

    // Its toolbar's part, and its Live section under Parameters.
    private void BuildLive(StackPanel left)
    {
        _preview.VerticalAlignment = VerticalAlignment.Center;
        _preview.Clicked += _ => PreviewOrPause();
        _watching.Classes.Add("placeholder");
        Toolbar.Add(_preview);
        Toolbar.Add(_watching);
        Toolbar.Add(_problem);
        Label heading = new("Live") { Margin = new Thickness(0, 10, 0, 0) };
        heading.Classes.Add("field-header");
        left.Add(heading);
        left.Add(_live);
    }

    /// <summary>The Preview button: the scene preview of the watched entity started, or paused, or run on.</summary>
    internal void PreviewOrPause()
    {
        if (Watched.IsNull || _shell.IsPlaying)
        {
            return;
        }
        if (_shell.IsPreviewing(Watched))
        {
            _shell.ScenePreviewClock.IsRunning = !_shell.ScenePreviewClock.IsRunning;
        }
        else
        {
            _shell.StartScenePreview(Watched, running: true);
        }
    }

    // Each frame: whose machine, whether it's animating, and what it's doing.
    private void TickLive()
    {
        World world = _shell.World;
        Watched = WatchedEntity(world);
        IsLive = !Watched.IsNull && (_shell.IsPlaying || _shell.IsPreviewing(Watched));
        bool running = IsLive && (_shell.IsPlaying || _shell.ScenePreviewClock.IsRunning);
        _preview.Shows = running && !_shell.IsPlaying ? "pause" : "play";
        _preview.ToolTip = Watched.IsNull ? "Select a character playing this state machine"
            : _shell.IsPlaying ? "Playing: the game drives it"
            : running ? "Pause" : "Preview";
        _preview.State = Watched.IsNull || _shell.IsPlaying ? _preview.State | UIState.Disabled : _preview.State & ~UIState.Disabled;
        _watching.Text = Watched.IsNull ? "" : $"Watching: {_shell.LabelOf(Watched)}";

        (string, float, int, float)? live = null;
        LiveParameters.Clear();
        if (IsLive && StateMachine is { } document)
        {
            Machine saved = document.SavedMachine;
            try
            {
                StateMachinePlayback playback = Animator.Playback(world, Watched);
                if (playback.State >= 0 && playback.State < saved.States.Count)
                {
                    int transition = -1;
                    if (playback.Transition >= 0 && playback.Transition < saved.Transitions.Count)
                    {
                        Machine.Transition taken = saved.Transitions[playback.Transition];
                        transition = document.Machine.Transitions.FindIndex(edited => edited.From == taken.From && edited.To == taken.To);
                    }
                    live = (saved.States[playback.State].Name, playback.Phase, transition, playback.TransitionProgress);
                }
                foreach (Machine.Parameter parameter in saved.Parameters)
                {
                    LiveParameters[parameter.Name] = Animator.Parameter(world, Watched, parameter.Name);
                }
            }
            catch (CrucibleException)
            {
                // Not posed yet, or its machine not read: nothing to show this frame.
            }
        }
        if (live != Live)
        {
            Live = live;
            Graph.InvalidateVisual();
        }
        else if (IsLive)
        {
            Graph.InvalidateVisual();
        }
        FillLive();
    }

    // The selected entity, if it's the only one and its source plays this machine.
    private Entity WatchedEntity(World world)
    {
        if (_shell.Selection.All.Count != 1 || Asset.IsNone)
        {
            return Entity.Null;
        }
        Entity entity = _shell.Selection.All[0];
        if (!world.IsAlive(entity))
        {
            return Entity.Null;
        }
        bool plays = world.Has(entity, Components.Of<StateMachineAnimationSource>())
            ? world.Read<StateMachineAnimationSource>(entity).StateMachine == Asset
            : world.Has(entity, Components.Of<StateMachineAnimationSource2D>()) &&
              world.Read<StateMachineAnimationSource2D>(entity).StateMachine == Asset;
        return plays ? entity : Entity.Null;
    }

    // The Live section: made again when what it lists changes, its values followed each frame.
    private void FillLive()
    {
        Machine? saved = StateMachine?.SavedMachine;
        string wanted = IsLive && saved is not null
            ? Watched.Value.ToString(CultureInfo.InvariantCulture) + "|" + string.Join("|", saved.Parameters.Select(parameter => $"{parameter.Name}:{parameter.Type}"))
            : Watched.IsNull ? "none" : "idle";
        if (wanted != _liveFor)
        {
            _liveFor = wanted;
            _live.Clear();
            _liveShows.Clear();
            if (!IsLive || saved is null)
            {
                _live.Add(Placeholder(Watched.IsNull
                    ? "Select a character playing this state machine, then Preview or Play."
                    : "Preview or Play to see its parameters as they are, and set them."));
            }
            else
            {
                foreach (Machine.Parameter parameter in saved.Parameters)
                {
                    _live.Add(LiveRow(parameter));
                }
                if (saved.Parameters.Count == 0)
                {
                    _live.Add(Placeholder("It has no parameters."));
                }
            }
        }
        foreach ((string name, Action<float> show) in _liveShows)
        {
            if (LiveParameters.TryGetValue(name, out float value))
            {
                show(value);
            }
        }
    }

    // A parameter as the character has it: a Float's number, a Bool's box, a Trigger's state and Set.
    private UIElement LiveRow(Machine.Parameter parameter)
    {
        string name = parameter.Name;
        Label label = new(name) { Width = 72, VerticalAlignment = VerticalAlignment.Center, Trimming = TextTrimming.End };
        UIElement field;
        switch (parameter.Type)
        {
        case Crucible.Assets.ParameterType.Float:
        {
            NumberField number = new() { Minimum = -1e6, Maximum = 1e6, Step = 0.1 };
            bool showing = false;
            number.ValueChanged += box =>
            {
                if (!showing)
                {
                    Drive(() => Animator.SetFloat(_shell.World, Watched, name, (float)box.Value));
                }
            };
            _liveShows[name] = value =>
            {
                if (!number.IsFocused && Math.Abs(number.Value - value) > 1e-4)
                {
                    showing = true;
                    number.Value = value;
                    showing = false;
                }
            };
            field = number;
            break;
        }
        case Crucible.Assets.ParameterType.Bool:
        {
            Toggle toggle = new() { VerticalAlignment = VerticalAlignment.Center };
            bool showing = false;
            toggle.Changed += box =>
            {
                if (!showing)
                {
                    Drive(() => Animator.SetBool(_shell.World, Watched, name, box.IsOn));
                }
            };
            _liveShows[name] = value =>
            {
                if (toggle.IsOn != (value != 0))
                {
                    showing = true;
                    toggle.IsOn = value != 0;
                    showing = false;
                }
            };
            field = toggle;
            break;
        }
        default:
        {
            Button set = new("Set") { HorizontalAlignment = HorizontalAlignment.Start };
            set.ToolTip = "Set until a transition testing it is taken";
            set.Clicked += _ => Drive(() => Animator.Trigger(_shell.World, Watched, name));
            _liveShows[name] = value => set.Classes.Set("on", value != 0);
            field = set;
            break;
        }
        }
        DockPanel row = new();
        DockPanel.SetDock(label, Dock.Left);
        row.Add(label);
        row.Add(field);
        return row;
    }

    // Sets something on the watched character; a machine changed under it is let go quietly.
    private void Drive(Action set)
    {
        if (!IsLive)
        {
            return;
        }
        try
        {
            set();
        }
        catch (CrucibleException exception)
        {
            _shell.Status($"Can't set it: {exception.Message}");
        }
    }
}
