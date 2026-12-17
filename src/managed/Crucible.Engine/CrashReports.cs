namespace Crucible;

/// <summary>
/// Crash reports (ADR 0178): a crash leaves a note of what failed, where, and
/// the log's last lines (and on Windows a minidump beside it) in
/// <see cref="Folder"/>. Nothing is sent anywhere; a game that wants them
/// collected reads <see cref="LastRunCrash"/> on its next run and sends it
/// itself, with the player's consent.
/// </summary>
public static class CrashReports
{
    /// <summary>
    /// The folder reports go to: a packaged game's player data folder's
    /// Crashes, the editor's preferences folder's; null for a run from the
    /// build tree, whose crashes go only to the console and the log.
    /// </summary>
    public static string? Folder => Crash.Api.Folder() is { Length: > 0 } folder ? folder : null;

    /// <summary>
    /// The crash note (a .txt file) of the run before this one, if it crashed;
    /// null otherwise. On Windows its minidump is beside it, the same name
    /// ending .dmp. Told once: the run after this one doesn't find it again.
    /// </summary>
    public static string? LastRunCrash => Crash.Api.LastRunCrash() is { Length: > 0 } note ? note : null;

    /// <summary>
    /// NativeAOT on Windows turns a fault in Crucible's C++ (linked into the
    /// same executable as the compiled C#) into a C# exception, a
    /// NullReferenceException for a null pointer, which a catch would
    /// swallow, the game going on in whatever state the C++ was left. Where
    /// the engine catches exceptions to go on (a system's), it hands them
    /// here first: one thrown from native code (its stack trace's first
    /// frame outside the compiled C#) is reported as the crash it is, and
    /// the process ends. Write-barrier faults, which are C#'s, NativeAOT
    /// already places in their C# caller. Nothing to do elsewhere.
    /// </summary>
    internal static void ReportIfNativeFault(Exception exception)
    {
        if (OperatingSystem.IsWindows() && !System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported &&
            exception is NullReferenceException or DivideByZeroException or AccessViolationException &&
            new System.Diagnostics.StackTrace(exception, false).GetFrame(0) is { } frame &&
            System.Diagnostics.StackFrameExtensions.HasNativeImage(frame))
        {
            Crash.Api.ReportNativeFault((ulong)System.Diagnostics.StackFrameExtensions.GetNativeIP(frame), exception.ToString());
        }
    }
}
