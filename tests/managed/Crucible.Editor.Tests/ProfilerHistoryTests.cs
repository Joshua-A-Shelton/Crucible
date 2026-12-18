namespace Crucible.Editor.Tests;

// What the Profiler panel keeps (ADR 0180): samples per thread in the order
// they end, frames, and only the last ten seconds.
public class ProfilerHistoryTests
{
    private static ulong Packed(uint name, int thread, int depth) =>
        name | ((ulong)thread << 32) | ((ulong)depth << 48);

    private static string Names(ProfilerHistory history, int thread) =>
        string.Join(" ", history.Thread(thread).Select(sample => sample.Name));

    [Test]
    public async Task SamplesAreKeptPerThreadInTheOrderTheyEnd()
    {
        ProfilerHistory history = new();
        history.AddEvents([10, 20, Packed(1, 0, 1), 5, 30, Packed(2, 0, 0), 12, 18, Packed(3, 2, 0)]);
        // A GPU pass arriving after one that ended later goes before it.
        history.AddEvents([1, 15, Packed(4, 2, 0)]);

        await Assert.That(history.ThreadCount).IsEqualTo(3);
        await Assert.That(Names(history, 0)).IsEqualTo("1 2");
        await Assert.That(history.Thread(0)[0].Depth).IsEqualTo((ushort)1);
        await Assert.That(history.Thread(1).Count).IsEqualTo(0);
        await Assert.That(Names(history, 2)).IsEqualTo("4 3");
        await Assert.That(ProfilerHistory.FirstEndingAtOrAfter(history.Thread(0), 21)).IsEqualTo(1);
        await Assert.That(ProfilerHistory.FirstEndingAtOrAfter(history.Thread(0), 31)).IsEqualTo(2);
    }

    [Test]
    public async Task FramesEndWhereTheNextStarts()
    {
        ProfilerHistory history = new();
        history.AddFrames([100, 200, 300]);

        await Assert.That(history.FrameAt(50)).IsEqualTo(-1);
        await Assert.That(history.FrameAt(100)).IsEqualTo(0);
        await Assert.That(history.FrameAt(250)).IsEqualTo(1);
        await Assert.That(history.FrameEnd(1)).IsEqualTo(300ul);
        await Assert.That(history.FrameEnd(2)).IsNull();
    }

    [Test]
    public async Task OnlyTheLastTenSecondsAreKept()
    {
        const ulong second = 1_000_000_000;
        ProfilerHistory history = new();
        history.AddFrames([1 * second, 2 * second, 12 * second, 13 * second]);
        history.AddEvents([1 * second, 2 * second, Packed(1, 0, 0), 2 * second, 3 * second, Packed(2, 0, 0),
            12 * second, 13 * second, Packed(3, 0, 0)]);

        history.Trim();

        // Kept from three seconds in: the frame holding that time on.
        await Assert.That(string.Join(" ", history.Frames.Select(frame => frame / second))).IsEqualTo("2 12 13");
        await Assert.That(Names(history, 0)).IsEqualTo("2 3");
    }
}
