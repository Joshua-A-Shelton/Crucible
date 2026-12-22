using Crucible.Loop;

namespace Crucible.Diagnostics;

/// <summary>
/// Crash reports checking themselves (ADR 0178), added by the engine for
/// <c>--game-arg check-crash=&lt;what&gt;</c>, with <c>--crash-reports
/// &lt;folder&gt;</c>. <c>native</c> faults, <c>abort</c> calls abort(), and
/// <c>managed</c> throws on a thread of its own, a few frames in; the run
/// after, <c>after-native</c> (and so on) checks that it finds the report,
/// saying what failed, with a stack, the log's last lines, and on Windows a
/// minidump.
/// </summary>
internal sealed class CrashChecks(string what) : GameSystem
{
    private int _frames;
    private int _checks;
    private int _failures;

    public override void Run(FrameContext context)
    {
        if (++_frames < 3)
        {
            return;
        }
        switch (what)
        {
            case "native":
                Log.Warning("CrashChecks: faulting on purpose");
                Crash.Api.CrashForTest(0);
                return;
            case "abort":
                Log.Warning("CrashChecks: aborting on purpose");
                Crash.Api.CrashForTest(1);
                return;
            case "managed":
                Log.Warning("CrashChecks: throwing on a thread on purpose");
                Thread thread = new(() => throw new InvalidOperationException("CrashChecks' exception"));
                thread.Start();
                thread.Join();
                return;
        }
        if (what.StartsWith("after-", StringComparison.Ordinal))
        {
            After(what["after-".Length..]);
        }
        else
        {
            Check(false, $"knows check-crash={what}");
        }
        Console.WriteLine(_failures == 0
            ? $"CrashChecks: all {_checks} checks passed"
            : $"CrashChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private void After(string kind)
    {
        string? note = CrashReports.LastRunCrash;
        Check(note is not null && File.Exists(note) && CrashReports.Folder is { } folder &&
              Path.GetFullPath(Path.GetDirectoryName(note)!) == Path.GetFullPath(folder),
            "the last run's report is found, in the folder", note ?? "none");
        if (note is null || !File.Exists(note))
        {
            return;
        }
        string text = File.ReadAllText(note);
        string expected = kind switch
        {
            // NativeAOT in a debug build on Windows makes it a C# exception first (CrashReports.ReportIfNativeFault).
            "native" => !OperatingSystem.IsWindows() ? "What: SIGSEGV"
                : !System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported &&
                  text.Contains("What: a fault in native code", StringComparison.Ordinal) ? "What: a fault in native code"
                : "What: an access violation",
            "abort" => OperatingSystem.IsWindows() ? "What: abort()" : "What: SIGABRT",
            _ => "What: a C# exception nothing caught",
        };
        Check(text.StartsWith("Crucible crash report\n", StringComparison.Ordinal) && text.Contains(expected, StringComparison.Ordinal),
            "it says what failed", text.Split('\n').FirstOrDefault(line => line.StartsWith("What:", StringComparison.Ordinal)) ?? "");
        Check(kind == "managed" ? text.Contains("CrashChecks' exception", StringComparison.Ordinal)
            : text.Contains("What: a fault in native code", StringComparison.Ordinal)
                ? text.Contains("NullReferenceException", StringComparison.Ordinal) && text.Contains("CrashChecks.Run", StringComparison.Ordinal)
                : System.Text.RegularExpressions.Regex.IsMatch(text, "^Stack[^\n]*:\n  #0 ", System.Text.RegularExpressions.RegexOptions.Multiline),
            "it has the stack");
        Check(text.Contains("Log (last lines):", StringComparison.Ordinal) && text.Contains("CrashChecks: ", StringComparison.Ordinal),
            "it has the log's last lines");
        if (OperatingSystem.IsWindows())
        {
            string dump = Path.ChangeExtension(note, ".dmp");
            Check(File.Exists(dump) && new FileInfo(dump).Length > 0 && text.Contains("Minidump: ", StringComparison.Ordinal),
                "a minidump is beside it");
        }
        Check(CrashReports.LastRunCrash == note, "it's the same while this run lasts");
    }

    private void Check(bool passed, string description, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"CrashChecks: FAILED: {description} {detail}");
        }
    }
}
