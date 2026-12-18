using Crucible.Loop;

namespace Crucible.Editor.Tests;

// Which of the game's phases each of the editor's phases runs in Play (ADR
// 0179): a game's own phases after the default one before them, its fixed
// tick at the start of the default one after it.
public class PlayPartsTests
{
    private static ScheduleBuilder Defaults()
    {
        ScheduleBuilder builder = new() { IncludeNativeSystems = false };
        foreach (string phase in (string[])[Phases.BeginFrame, Phases.Input, Phases.FixedTick, Phases.Update,
                     Phases.Animation, Phases.LateUpdate, Phases.RenderPrepare, Phases.RenderSubmit, Phases.EndFrame])
        {
            builder.AddPhase(phase);
        }
        foreach (string phase in (string[])[Phases.PrePhysics, Phases.Physics, Phases.PostPhysics])
        {
            builder.AddFixedPhase(phase);
        }
        return builder;
    }

    private static string Of(Dictionary<string, FramePhase[]> parts, string phase) =>
        string.Join(" ", parts[phase].Select(part => part.Name));

    [Test]
    public async Task TheDefaultFrameRunsEachPhaseInItsOwnAndTheFixedTickBeforeUpdate()
    {
        Dictionary<string, FramePhase[]> parts = PlayParts.Of(Defaults().Build());
        await Assert.That(Of(parts, Phases.Input)).IsEqualTo("Input");
        await Assert.That(Of(parts, Phases.Update)).IsEqualTo("FixedTick Update");
        await Assert.That(Of(parts, Phases.EndFrame)).IsEqualTo("EndFrame");
    }

    [Test]
    public async Task AGamesOwnPhasesRunAfterTheDefaultBeforeThem()
    {
        ScheduleBuilder builder = Defaults()
            .InsertPhaseBefore(Phases.BeginFrame, "First")
            .InsertPhaseAfter(Phases.Update, "Turns")
            .InsertPhaseAfter("Turns", "Rules")
            .InsertPhaseAfter(Phases.EndFrame, "Last")
            .RemovePhase(Phases.Animation);
        Dictionary<string, FramePhase[]> parts = PlayParts.Of(builder.Build());
        await Assert.That(Of(parts, Phases.BeginFrame)).IsEqualTo("First BeginFrame");
        await Assert.That(Of(parts, Phases.Update)).IsEqualTo("FixedTick Update Turns Rules");
        await Assert.That(Of(parts, Phases.Animation)).IsEqualTo("");
        await Assert.That(Of(parts, Phases.EndFrame)).IsEqualTo("EndFrame Last");
    }

    [Test]
    public async Task AMovedFixedTickOrDefaultPhaseKeepsTheGamesOrder()
    {
        // The fixed tick after LateUpdate; Input moved after Update runs as
        // one of the game's own.
        ScheduleBuilder builder = Defaults()
            .RemovePhase(Phases.PrePhysics).RemovePhase(Phases.Physics).RemovePhase(Phases.PostPhysics)
            .RemovePhase(Phases.FixedTick)
            .InsertPhaseAfter(Phases.LateUpdate, Phases.FixedTick)
            .AddFixedPhase(Phases.Physics)
            .RemovePhase(Phases.Input)
            .InsertPhaseAfter(Phases.Update, Phases.Input);
        Dictionary<string, FramePhase[]> parts = PlayParts.Of(builder.Build());
        await Assert.That(Of(parts, Phases.Update)).IsEqualTo("Update Input");
        await Assert.That(Of(parts, Phases.Input)).IsEqualTo("");
        await Assert.That(Of(parts, Phases.RenderPrepare)).IsEqualTo("FixedTick RenderPrepare");
    }
}
