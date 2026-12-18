namespace Crucible.Editor;

/// <summary>
/// What the Profiler panel keeps (ADR 0180): the last ten seconds of frame
/// starts and finished scopes, per thread, in the order they ended. On one
/// thread scopes end in time order, so each thread's list is sorted by end,
/// which the timeline searches.
/// </summary>
internal sealed class ProfilerHistory
{
    /// <summary>How much is kept, in nanoseconds before the newest frame's start.</summary>
    public const ulong KeptNs = 10_000_000_000;

    private readonly List<List<ProfilerSample>> _threads = [];
    private readonly List<ulong> _frames = [];

    /// <summary>Frame starts, oldest first; a frame ends where the next starts.</summary>
    public IReadOnlyList<ulong> Frames => _frames;

    /// <summary>Threads by the core's index; some may be empty.</summary>
    public int ThreadCount => _threads.Count;

    public IReadOnlyList<ProfilerSample> Thread(int index) => _threads[index];

    /// <summary>Events as the core gives them: begin, end, and name | thread &lt;&lt; 32 | depth &lt;&lt; 48.</summary>
    public void AddEvents(ReadOnlySpan<ulong> values)
    {
        for (int i = 0; i + 2 < values.Length; i += 3)
        {
            ulong packed = values[i + 2];
            int thread = (int)((packed >> 32) & 0xFFFF);
            while (_threads.Count <= thread)
            {
                _threads.Add([]);
            }
            List<ProfilerSample> samples = _threads[thread];
            ProfilerSample sample = new(values[i], values[i + 1], (uint)packed, (ushort)(packed >> 48));
            // A thread's scopes end in order. The GPU's tracks can be a little
            // out of it: each surface's passes arrive when its own frame does.
            int at = samples.Count;
            while (at > 0 && samples[at - 1].End > sample.End)
            {
                --at;
            }
            samples.Insert(at, sample);
        }
    }

    public void AddFrames(ReadOnlySpan<ulong> starts)
    {
        foreach (ulong start in starts)
        {
            _frames.Add(start);
        }
    }

    /// <summary>Forgets what's older than <see cref="KeptNs"/> before the newest frame.</summary>
    public void Trim()
    {
        if (_frames.Count == 0)
        {
            return;
        }
        ulong newest = _frames[^1];
        ulong cut = newest > KeptNs ? newest - KeptNs : 0;
        int frames = 0;
        while (frames < _frames.Count - 1 && _frames[frames + 1] <= cut)
        {
            ++frames;
        }
        _frames.RemoveRange(0, frames);
        foreach (List<ProfilerSample> thread in _threads)
        {
            int old = FirstEndingAtOrAfter(thread, cut);
            thread.RemoveRange(0, old);
        }
    }

    public void Clear()
    {
        _frames.Clear();
        foreach (List<ProfilerSample> thread in _threads)
        {
            thread.Clear();
        }
    }

    /// <summary>The frame holding the time, or -1 before the first.</summary>
    public int FrameAt(ulong time)
    {
        int low = 0, high = _frames.Count - 1, found = -1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (_frames[middle] <= time)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }
        return found;
    }

    /// <summary>The frame's end: the next frame's start, or null for the newest, still running.</summary>
    public ulong? FrameEnd(int frame) => frame + 1 < _frames.Count ? _frames[frame + 1] : null;

    /// <summary>The first sample on a thread ending at or after the time.</summary>
    public static int FirstEndingAtOrAfter(IReadOnlyList<ProfilerSample> samples, ulong time)
    {
        int low = 0, high = samples.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (samples[middle].End < time)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }
        return low;
    }
}

/// <summary>One finished scope: when, its name's ID, and how many scopes were open around it.</summary>
internal readonly record struct ProfilerSample(ulong Begin, ulong End, uint Name, ushort Depth);
