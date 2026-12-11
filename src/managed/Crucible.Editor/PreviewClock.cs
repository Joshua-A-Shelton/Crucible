using System.Diagnostics;

namespace Crucible.Editor;

/// <summary>
/// An editor preview's clock (ADR 0161): the asset previews' worlds and the
/// scene's previewed character advance on one of these, not the game's
/// clock, so they move while the game doesn't run.
/// </summary>
internal sealed class PreviewClock
{
    /// <summary>On, each tick moves time on; off, it holds.</summary>
    public bool IsRunning { get; set; } = true;

    /// <summary>1 is real time.</summary>
    public float Speed { get; set; } = 1;

    /// <summary>Seconds it has run (at its speed) since it was made.</summary>
    public double Time { get; private set; }

    /// <summary>
    /// One frame of the editor: the seconds to advance by (0 while it
    /// holds), and the frame's start on the input clock, in nanoseconds,
    /// as the animation runtime takes it.
    /// </summary>
    public float Tick(double deltaSeconds, out ulong frameStartNs)
    {
        frameStartNs = (ulong)(Stopwatch.GetTimestamp() * (1e9 / Stopwatch.Frequency));
        if (!IsRunning)
        {
            return 0;
        }
        float step = (float)(deltaSeconds * Speed);
        Time += step;
        return step;
    }
}
