using System.Text;

namespace Crucible.Loop;

/// <summary>
/// Builds a <see cref="Schedule"/> (ADR 0013, 0036): the phase list, edited
/// at startup, and the systems in each phase with their before/after
/// constraints. C++ systems join from the native registry when it builds.
/// Names are placeholders (docs/naming.md).
/// </summary>
/// <remarks>
/// Editing a phase list that doesn't make sense (an unknown or duplicate
/// phase) throws at once. Problems only visible with every system known
/// (unknown phases or systems, constraints across phases, cycles) are all
/// reported together by <see cref="Build"/>, at startup, never per frame.
/// </remarks>
public sealed class ScheduleBuilder
{
    /// <summary>The fixed-tick group's place in the phase list (<see cref="Phases.FixedTick"/>).</summary>
    public const string FixedTick = Phases.FixedTick;

    private readonly List<string> _phases = [];
    private readonly List<string> _fixedPhases = [];
    private readonly List<Entry> _systems = [];
    // C++ systems replaced (or removed, null) by name: they join at Build.
    private readonly Dictionary<string, GameSystem?> _nativeChanges = new(StringComparer.Ordinal);
    // Systems removed: others' constraints naming them are ignored.
    private readonly HashSet<string> _removed = new(StringComparer.Ordinal);

    internal sealed record Entry(string Phase, GameSystem System, string[] Before, string[] After);

    /// <summary>Fixed ticks per second; 60 by default (ADR 0036).</summary>
    public double FixedTickRate { get; set; } = 60;

    /// <summary>The most fixed steps one frame runs; 4 by default (ADR 0036).</summary>
    public int MaxFixedSteps { get; set; } = 4;

    /// <summary>Whether <see cref="Build"/> adds the engine's own C++ systems from the native registry.</summary>
    public bool IncludeNativeSystems { get; set; } = true;

    /// <summary>
    /// Whether <see cref="Build"/> adds the registry's gameplay systems
    /// (physics, audio, native modules', ADR 0074, 0075), which need the
    /// default phases. Off unless asked for: the host asks for a game, the
    /// editor for its play mode, not its own schedule.
    /// </summary>
    public bool IncludeGameplaySystems { get; set; }

    // The editor's Play (ADR 0179): the engine's systems are the editor's, not
    // in the game's schedule, so a game's setup replacing or removing one
    // changes nothing there instead of failing.
    internal bool IgnoresMissingSystems { get; init; }

    /// <summary>
    /// ADR 0036's default frame: BeginFrame, Input, FixedTick (PrePhysics,
    /// Physics, PostPhysics), Update, Animation, LateUpdate, RenderPrepare,
    /// RenderSubmit, EndFrame, with the engine's pacing, input, and present
    /// systems.
    /// </summary>
    public static ScheduleBuilder CreateDefault()
    {
        ScheduleBuilder builder = new();
        foreach (string phase in (string[])[Phases.BeginFrame, Phases.Input, FixedTick, Phases.Update,
                     Phases.Animation, Phases.LateUpdate, Phases.RenderPrepare, Phases.RenderSubmit, Phases.EndFrame])
        {
            builder.AddPhase(phase);
        }
        foreach (string phase in (string[])[Phases.PrePhysics, Phases.Physics, Phases.PostPhysics])
        {
            builder.AddFixedPhase(phase);
        }
        builder.AddSystem(Phases.BeginFrame, new PacingSystem());
        // Scenes loading while frames go on (ADR 0099), after their loads are
        // published; "Assets.Publish" is there once the engine's components
        // are registered.
        bool publishes = NativeSystem.Registered().Any(entry => entry.System.Name == "Assets.Publish");
        builder.AddSystem(Phases.BeginFrame, new Scenes.SceneLoadSystem(), after: publishes ? ["Assets.Publish"] : null);
        // Save games (ADR 0142): play time, and a load's scenes once loaded.
        builder.AddSystem(Phases.BeginFrame, new Saves.SaveGamesSystem(), after: ["Crucible.Scenes.SceneLoadSystem"]);
        builder.AddSystem(Phases.Input, new InputSystem());
        // After the events are read (by insertion order: games may replace
        // InputSystem). Game systems in Input that read what the UI used
        // order themselves after it; those in later phases see it anyway.
        // The game's UI root (ADR 0167): its theme and render step, before its input.
        builder.AddSystem(Phases.Input, new UI.GameUISystem());
        builder.AddSystem(Phases.Input, new UI.UIInputSystem());
        // The game's input actions (ADR 0141), from what the UI didn't use.
        builder.AddSystem(Phases.Input, new Input.InputActionsSystem(), after: ["Crucible.UI.UIInputSystem"]);
        // C++, but not in the C++ registry, which every schedule includes.
        builder.AddSystem(Phases.RenderPrepare, new NativeSystem("crucible.TransformPropagation",
            Crucible.Scenes.Api.TransformPropagationFunction(), 0));
        builder.AddSystem(Phases.RenderSubmit, new RenderSystem());
        return builder;
    }

    /// <summary>The phase names in order, the fixed-tick group's sub-phases after its name.</summary>
    public IEnumerable<string> PhaseNames =>
        _phases.SelectMany(phase => phase == FixedTick ? [phase, .. _fixedPhases] : (IEnumerable<string>)[phase]);

    /// <summary>Appends a phase to the frame; <see cref="FixedTick"/> places the fixed-tick group.</summary>
    public ScheduleBuilder AddPhase(string name)
    {
        CheckNew(name);
        _phases.Add(name);
        return this;
    }

    /// <summary>Appends a sub-phase to the fixed-tick group.</summary>
    public ScheduleBuilder AddFixedPhase(string name)
    {
        CheckNew(name);
        _fixedPhases.Add(name);
        return this;
    }

    /// <summary>Inserts a phase before another, in the frame or in the fixed-tick group.</summary>
    public ScheduleBuilder InsertPhaseBefore(string existing, string name) => Insert(existing, name, 0);

    /// <summary>Inserts a phase after another, in the frame or in the fixed-tick group.</summary>
    public ScheduleBuilder InsertPhaseAfter(string existing, string name) => Insert(existing, name, 1);

    /// <summary>Removes a phase (its systems must go too, or Build reports them).</summary>
    public ScheduleBuilder RemovePhase(string name)
    {
        if (!_phases.Remove(name) && !_fixedPhases.Remove(name))
        {
            throw new ArgumentException($"There is no phase {name}.", nameof(name));
        }
        return this;
    }

    /// <summary>
    /// Adds a system to a phase, ordered before and after other systems of
    /// the same phase, by name.
    /// </summary>
    public ScheduleBuilder AddSystem(string phase, GameSystem system, string[]? before = null, string[]? after = null)
    {
        _systems.Add(new Entry(phase, system, before ?? [], after ?? []));
        return this;
    }

    /// <summary>
    /// Replaces a system, keeping its phase and constraints: how a game swaps
    /// an engine system. A C++ system is named as it registered.
    /// </summary>
    public ScheduleBuilder ReplaceSystem(string name, GameSystem replacement)
    {
        int index = IndexOfSystem(name);
        if (index >= 0)
        {
            _systems[index] = _systems[index] with { System = replacement };
        }
        else if (index == NativeIndex)
        {
            _nativeChanges[name] = replacement;
        }
        return this;
    }

    /// <summary>
    /// Removes a system, by name; a C++ system as it registered. Other
    /// systems' constraints naming it are then ignored.
    /// </summary>
    public ScheduleBuilder RemoveSystem(string name)
    {
        int index = IndexOfSystem(name);
        _removed.Add(name);
        if (index >= 0)
        {
            _systems.RemoveAt(index);
        }
        else if (index == NativeIndex)
        {
            _nativeChanges[name] = null;
        }
        return this;
    }

    /// <summary>
    /// Sorts each phase's systems and returns the schedule. Throws, listing
    /// every problem, if the systems don't fit together.
    /// </summary>
    public Schedule Build()
    {
        List<string> errors = [];
        if (!(FixedTickRate > 0) || MaxFixedSteps < 1)
        {
            errors.Add($"the fixed tick needs a positive rate and at least one step (rate {FixedTickRate}, " +
                       $"steps {MaxFixedSteps})");
        }
        if (_fixedPhases.Count > 0 && !_phases.Contains(FixedTick))
        {
            errors.Add($"fixed-tick sub-phases ({string.Join(", ", _fixedPhases)}) without a {FixedTick} phase");
        }

        List<Entry> systems = [.. _systems];
        // Native systems are registered for every schedule: one whose phase
        // this schedule doesn't have is left out of it (ADR 0079).
        // Those replaced or removed (ADR 0179) are left out, or swapped.
        foreach (Entry entry in NativeSystem.Registered(IncludeNativeSystems, IncludeGameplaySystems)
                     .Where(entry => _phases.Contains(entry.Phase) || _fixedPhases.Contains(entry.Phase)))
        {
            if (!_nativeChanges.TryGetValue(entry.System.Name, out GameSystem? replacement))
            {
                systems.Add(entry);
            }
            else if (replacement is not null)
            {
                systems.Add(entry with { System = replacement });
            }
        }
        // Native systems this schedule leaves out (gameplay ones while
        // editing): ordering against one is ignored rather than an error, so
        // "Animation.Pose" can run after the gameplay "Animation.Update"
        // where both are (ADR 0079).
        HashSet<string> leftOut = new(NativeSystem.Registered().Select(entry => entry.System.Name), StringComparer.Ordinal);
        leftOut.UnionWith(_removed);
        if (IgnoresMissingSystems)
        {
            // In the editor's Play, the engine's own are the editor's: what's
            // ordered against one in the game still builds here.
            leftOut.UnionWith(CreateDefault()._systems.Select(entry => entry.System.Name));
        }
        leftOut.ExceptWith(systems.Select(entry => entry.System.Name));

        // Which phase each system is in; names must be unique.
        Dictionary<string, Entry> byName = new(StringComparer.Ordinal);
        foreach (Entry entry in systems)
        {
            string name = entry.System.Name;
            if (!byName.TryAdd(name, entry))
            {
                errors.Add($"two systems are named {name}");
            }
            if (entry.Phase == FixedTick)
            {
                errors.Add($"{name}: systems go in the fixed-tick group's sub-phases, not in {FixedTick} itself");
            }
            else if (!_phases.Contains(entry.Phase) && !_fixedPhases.Contains(entry.Phase))
            {
                errors.Add($"{name}: there is no phase {entry.Phase}");
            }
        }

        Dictionary<string, GameSystem[]> sorted = new(StringComparer.Ordinal);
        foreach (string phase in PhaseNames.Where(phase => phase != FixedTick))
        {
            sorted[phase] = Sort(phase, [.. byName.Values.Where(entry => entry.Phase == phase)], byName, leftOut,
                errors);
        }
        if (errors.Count > 0)
        {
            StringBuilder message = new("The schedule can't be built:");
            foreach (string error in errors)
            {
                message.Append("\n  ").Append(error);
            }
            throw new InvalidOperationException(message.ToString());
        }

        FramePhase[] fixedPhases = [.. _fixedPhases.Select(phase => new FramePhase(phase, sorted[phase], [], false))];
        FramePhase[] phases =
        [
            .. _phases.Select(phase => phase == FixedTick
                ? new FramePhase(phase, [], fixedPhases, true)
                : new FramePhase(phase, sorted[phase], [], false)),
        ];
        return new Schedule(phases, (ulong)Math.Round(1e9 / FixedTickRate), MaxFixedSteps);
    }

    // A topological sort of one phase's before/after edges. Of the systems
    // free to go next, the ordinally smallest name goes first, so the order
    // never depends on the order systems were added in (ADR 0013).
    private static GameSystem[] Sort(string phase, List<Entry> entries, Dictionary<string, Entry> byName,
        HashSet<string> leftOut, List<string> errors)
    {
        Dictionary<string, List<string>> next = new(StringComparer.Ordinal);
        Dictionary<string, int> waitingOn = new(StringComparer.Ordinal);
        foreach (Entry entry in entries)
        {
            next[entry.System.Name] = [];
            waitingOn[entry.System.Name] = 0;
        }
        foreach (Entry entry in entries)
        {
            string name = entry.System.Name;
            foreach ((string other, bool isBefore) in entry.Before.Select(other => (other, true))
                         .Concat(entry.After.Select(other => (other, false))))
            {
                if (!byName.TryGetValue(other, out Entry? target) && leftOut.Contains(other))
                {
                    continue;
                }
                if (target is null)
                {
                    errors.Add($"{name}: {(isBefore ? "before" : "after")} {other}, which isn't a system");
                    continue;
                }
                if (target.Phase != phase)
                {
                    errors.Add($"{name} (in {phase}): {(isBefore ? "before" : "after")} {other}, which is in " +
                               $"{target.Phase}; constraints only order systems within a phase");
                    continue;
                }
                (string first, string second) = isBefore ? (name, other) : (other, name);
                next[first].Add(second);
                waitingOn[second]++;
            }
        }

        PriorityQueue<string, string> ready = new(StringComparer.Ordinal);
        foreach ((string name, int count) in waitingOn.Where(pair => pair.Value == 0))
        {
            ready.Enqueue(name, name);
        }
        List<GameSystem> order = [];
        while (ready.TryDequeue(out string? name, out _))
        {
            order.Add(byName[name].System);
            foreach (string after in next[name])
            {
                if (--waitingOn[after] == 0)
                {
                    ready.Enqueue(after, after);
                }
            }
        }
        if (order.Count < entries.Count)
        {
            IEnumerable<string> stuck = waitingOn.Where(pair => pair.Value > 0).Select(pair => pair.Key)
                .Order(StringComparer.Ordinal);
            errors.Add($"{phase}: the constraints between {string.Join(", ", stuck)} form a cycle");
        }
        return [.. order];
    }

    private ScheduleBuilder Insert(string existing, string name, int offset)
    {
        CheckNew(name);
        List<string> list = _phases.Contains(existing) ? _phases
            : _fixedPhases.Contains(existing) ? _fixedPhases
            : throw new ArgumentException($"There is no phase {existing}.", nameof(existing));
        list.Insert(list.IndexOf(existing) + offset, name);
        return this;
    }

    private void CheckNew(string name)
    {
        if (_phases.Contains(name) || _fixedPhases.Contains(name))
        {
            throw new ArgumentException($"There is already a phase {name}.", nameof(name));
        }
    }

    private const int NativeIndex = -2;

    // The C# system's index; NativeIndex for a C++ system (they join at
    // Build); -1 for none, where that's allowed.
    private int IndexOfSystem(string name)
    {
        int index = _systems.FindIndex(entry => entry.System.Name == name);
        if (index >= 0)
        {
            return index;
        }
        if (NativeSystem.Registered().Any(entry => entry.System.Name == name))
        {
            return NativeIndex;
        }
        return IgnoresMissingSystems ? -1 : throw new ArgumentException($"There is no system {name}.", nameof(name));
    }
}
