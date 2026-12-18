using Crucible.Loop;
using ProfilerApi = Crucible.Profiler.Api;

namespace Crucible.Tests;

// The profiler from C# (ADR 0180): Profiler.Scope, and the frame loop timing
// its phases, systems, and sync points. The profiler's state is global, and
// schedule tests run frame loops, so not in parallel with them.
[NotInParallel("schedule")]
public class ProfilerTests
{
    private sealed class ActionSystem(string name, Action<FrameContext> action) : GameSystem
    {
        public override string Name => name;

        public override void Run(FrameContext context) => action(context);
    }

    private readonly record struct Taken(ulong Begin, ulong End, string Name, int Depth);

    private static List<Taken> TakeAll()
    {
        List<Taken> taken = [];
        ulong[] values = new ulong[3 * 1024];
        uint count;
        do
        {
            count = ProfilerApi.TakeEvents(values);
            for (int i = 0; i + 2 < count; i += 3)
            {
                ulong packed = values[i + 2];
                taken.Add(new Taken(values[i], values[i + 1], ProfilerApi.NameText((uint)packed), (int)(packed >> 48)));
            }
        }
        while (count >= values.Length - 2);
        return taken;
    }

    [Test]
    public async Task AScopeRecordsNothingWhileNothingRecords()
    {
        using (Diagnostics.Profiler.Scope("Profiler test: idle"))
        {
        }
        Diagnostics.Profiler.SetRecording(true);
        try
        {
            await Assert.That(TakeAll().Any(each => each.Name == "Profiler test: idle")).IsFalse();
        }
        finally
        {
            Diagnostics.Profiler.SetRecording(false);
        }
    }

    [Test]
    public async Task TheFrameLoopTimesPhasesSystemsAndScopesInThem()
    {
        Schedule schedule = new ScheduleBuilder { IncludeNativeSystems = false }
            .AddPhase("Profiled A")
            .AddPhase("Profiled B")
            .AddSystem("Profiled A", new ActionSystem("Walk", _ =>
            {
                using (Diagnostics.Profiler.Scope("Pathfinding"))
                {
                    Thread.Sleep(1);
                }
            }))
            .Build();
        Diagnostics.Profiler.SetRecording(true);
        List<Taken> taken;
        uint frames;
        try
        {
            new FrameLoop(schedule).Run(new FrameContext(), frameLimit: 2);
            taken = TakeAll();
            frames = ProfilerApi.TakeFrames(new ulong[8]);
        }
        finally
        {
            Diagnostics.Profiler.SetRecording(false);
        }

        await Assert.That(frames).IsEqualTo(2u);
        Taken[] phases = [.. taken.Where(each => each.Name == "Profiled A")];
        Taken[] systems = [.. taken.Where(each => each.Name == "Walk")];
        Taken[] scopes = [.. taken.Where(each => each.Name == "Pathfinding")];
        await Assert.That(phases.Length).IsEqualTo(2);
        await Assert.That(systems.Length).IsEqualTo(2);
        await Assert.That(scopes.Length).IsEqualTo(2);
        await Assert.That(taken.Count(each => each.Name == "Profiled A sync")).IsEqualTo(2);
        await Assert.That(taken.Count(each => each.Name == "Profiled B")).IsEqualTo(2);
        // Each nested in the one before, a level deeper.
        await Assert.That(systems[0].Depth).IsEqualTo(phases[0].Depth + 1);
        await Assert.That(scopes[0].Depth).IsEqualTo(systems[0].Depth + 1);
        await Assert.That(scopes[0].Begin >= systems[0].Begin && scopes[0].End <= systems[0].End).IsTrue();
        await Assert.That(systems[0].Begin >= phases[0].Begin && systems[0].End <= phases[0].End).IsTrue();
        await Assert.That(scopes[0].End - scopes[0].Begin).IsGreaterThanOrEqualTo(1_000_000ul);
    }
}
