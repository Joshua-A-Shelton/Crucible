using System.Collections.Concurrent;
using ProfilerApi = Crucible.Profiler.Api;

namespace Crucible.Diagnostics;

/// <summary>
/// The profiler (ADR 0180): named scopes timed on every thread, shown on the
/// editor's Profiler panel's timeline while it's open. The frame loop times
/// each phase, sync point, and system; a game or plugin marks its own work
/// with <see cref="Scope"/>, which shows nested under the system that ran
/// it. A Shipping build compiles it out.
/// </summary>
/// <example>
/// <code>
/// using (Profiler.Scope("Pathfinding"))
/// {
///     FindPaths();
/// }
/// </code>
/// </example>
public static class Profiler
{
    private static readonly ConcurrentDictionary<string, uint> _names = new();
#if CRUCIBLE_SHIPPING
    private const bool _recording = false; // compiled out
#else
    private static volatile bool _recording;
#endif

    /// <summary>
    /// Times from now until the result is disposed, on this thread, as a
    /// scope named <paramref name="name"/>. While nothing records it costs
    /// one check; recording, a lookup of the name and two calls into the core.
    /// </summary>
    public static ProfilerScope Scope(string name)
    {
#if CRUCIBLE_SHIPPING
        return default;
#else
        ArgumentNullException.ThrowIfNull(name);
        return _recording ? new ProfilerScope(Begin(NameId(name))) : default;
#endif
    }

    /// <summary>Whether scopes are being recorded: the editor's Profiler panel is open.</summary>
    public static bool IsRecording => _recording;

    /// <summary>Starts or stops recording; starting forgets anything not yet taken.</summary>
    internal static void SetRecording(bool on)
    {
#if !CRUCIBLE_SHIPPING
        ProfilerApi.SetRecording(on);
        _recording = on;
#endif
    }

    /// <summary>The core's ID for a name, looked up once per name.</summary>
    internal static uint NameId(string name) =>
        _names.TryGetValue(name, out uint id) ? id : _names.GetOrAdd(name, ProfilerApi.NameId(name));

    /// <summary>Opens a scope if recording; true if it did, and <see cref="End"/> must close it.</summary>
    internal static bool Begin(uint name)
    {
#if CRUCIBLE_SHIPPING
        return false;
#else
        if (!_recording)
        {
            return false;
        }
        ProfilerApi.Begin(name);
        return true;
#endif
    }

    internal static void End() => ProfilerApi.End();

    /// <summary>A frame starts now; the frame loop calls it.</summary>
    internal static void MarkFrame()
    {
#if !CRUCIBLE_SHIPPING
        if (_recording)
        {
            ProfilerApi.MarkFrame();
        }
#endif
    }
}

/// <summary>An open <see cref="Profiler.Scope"/>; disposing it closes it.</summary>
public readonly ref struct ProfilerScope
{
    private readonly bool _open;

    internal ProfilerScope(bool open) => _open = open;

    public void Dispose()
    {
        if (_open)
        {
            Profiler.End();
        }
    }
}
