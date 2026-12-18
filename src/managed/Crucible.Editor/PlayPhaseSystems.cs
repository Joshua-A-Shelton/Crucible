using Crucible.Loop;
using Crucible.Render;

namespace Crucible.Editor;

// While playing (ADR 0072), each phase of the editor's frame runs that
// phase's game systems from the game's own schedule: one system per phase,
// so the game's run where they would in the game's own loop. The game's own
// phases and its fixed tick run from these too (PlayParts, ADR 0179).

// The editor's frame has no fixed tick of its own: its systems don't need
// one, and its ticks would take the game's input actions' per-tick presses
// before the game's own ticks, which Play runs at the game's rate (ADR 0179).
[ScheduleSetup]
internal sealed class EditorScheduleSetup : IScheduleSetup
{
    public void Configure(ScheduleBuilder builder)
    {
        foreach (string phase in (string[])[Phases.PrePhysics, Phases.Physics, Phases.PostPhysics, Phases.FixedTick])
        {
            builder.RemovePhase(phase);
        }
    }
}

/// <summary>Runs a phase's game systems while the editor plays.</summary>
public abstract class PlayPhaseSystem(string phase) : GameSystem
{
    public override void Run(FrameContext context) => Shell.Current?.RunPlayPhase(phase, context);
}

[System(Phases.BeginFrame)]
public sealed class PlayBeginFrame() : PlayPhaseSystem(Phases.BeginFrame);

// The editor's input actions (ADR 0141) see what the game does: nothing
// unless the Game panel has the input, then its window's pointer and the
// keyboard and gamepad; and while it has them, the editor's UI leaves the
// gamepad alone.
[System(Phases.Input, After = [typeof(Crucible.UI.UIInputSystem)], Before = [typeof(Crucible.Input.InputActionsSystem)])]
public sealed class GameInputGate : GameSystem
{
    public override void Run(FrameContext context) => Shell.Current?.GateGameInput(context);
}

// After the UI has had the input: the game sees what's left of it.
[System(Phases.Input, After = [typeof(Crucible.UI.UIInputSystem)])]
public sealed class PlayInput() : PlayPhaseSystem(Phases.Input);

[System(Phases.Update)]
public sealed class PlayUpdate() : PlayPhaseSystem(Phases.Update);

[System(Phases.Animation)]
public sealed class PlayAnimation() : PlayPhaseSystem(Phases.Animation);

[System(Phases.LateUpdate)]
public sealed class PlayLateUpdate() : PlayPhaseSystem(Phases.LateUpdate);

[System(Phases.RenderPrepare)]
public sealed class PlayRenderPrepare() : PlayPhaseSystem(Phases.RenderPrepare);

[System(Phases.RenderSubmit, Before = [typeof(EditorViewportSystem), typeof(RenderSystem)])]
public sealed class PlayRenderSubmit() : PlayPhaseSystem(Phases.RenderSubmit);

[System(Phases.EndFrame)]
public sealed class PlayEndFrame() : PlayPhaseSystem(Phases.EndFrame);

// Which of the game's phases each of the editor's runs in Play (ADR 0179).
internal static class PlayParts
{
    // The editor's phases that run the game's (PlayPhaseSystems), in order.
    private static readonly string[] _anchors =
    [
        Phases.BeginFrame, Phases.Input, Phases.Update, Phases.Animation, Phases.LateUpdate, Phases.RenderPrepare,
        Phases.RenderSubmit, Phases.EndFrame,
    ];

    /// <summary>
    /// Which of the game's phases each of the editor's runs (ADR 0179): the
    /// game's phase of its name, then the game's own phases after it; phases
    /// before the first default one, at the start of BeginFrame. The fixed-tick
    /// group runs at the start of the default phase after it (Update, by
    /// default), where the editor's own was, after the input actions have
    /// the frame's input. A default phase a game moved out of order runs as
    /// one of its own.
    /// </summary>
    internal static Dictionary<string, FramePhase[]> Of(Schedule schedule)
    {
        List<FramePhase>[] parts = [.. _anchors.Select(_ => new List<FramePhase>())];
        int last = -1;
        List<FramePhase> waiting = [];
        foreach (FramePhase phase in schedule.Phases)
        {
            int index = Array.IndexOf(_anchors, phase.Name);
            if (index > last)
            {
                last = index;
                parts[index].AddRange(waiting);
                waiting.Clear();
                parts[index].Add(phase);
            }
            else if (phase.IsFixedGroup)
            {
                waiting.Add(phase);
            }
            else
            {
                parts[Math.Max(last, 0)].Add(phase);
            }
        }
        parts[^1].AddRange(waiting);
        Dictionary<string, FramePhase[]> result = new(StringComparer.Ordinal);
        for (int i = 0; i < _anchors.Length; ++i)
        {
            result[_anchors[i]] = [.. parts[i]];
        }
        return result;
    }
}
