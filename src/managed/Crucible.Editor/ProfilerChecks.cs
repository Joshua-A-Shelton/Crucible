using System.Numerics;
using Crucible.Loop;
using Crucible.UI;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Editor;

/// <summary>
/// The Profiler checking itself (ADR 0180), for CTest's launcher.jit.profiler:
/// run with the Walker's project and <c>--game-arg check-profiler=&lt;folder&gt;</c>.
/// The panel opened records; in Play its timeline holds the main thread's
/// phases with the game's systems in them, the job workers' passes recorded,
/// and the GPU's passes; memory is shown. A click on the frame strip shows
/// that frame, a click on a bar selects it, Pause stops recording, and
/// closing the panel stops it too. The window is saved as profiler.png.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class ProfilerChecks : GameSystem
{
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-profiler", out string? folder))
        {
            Enabled = false;
            return;
        }
        _folder = folder;
        _script = Script().GetEnumerator();
        _wait = 3;
    }

    public override void Run(FrameContext context)
    {
        if (_script is null || _wait-- > 0)
        {
            return;
        }
        try
        {
            if (_script.MoveNext())
            {
                _wait = _script.Current;
                return;
            }
        }
        catch (Exception exception)
        {
            Check(false, "the script ran", exception.ToString());
        }
        _script = null;
        Console.WriteLine(_failures == 0
            ? $"ProfilerChecks: all {_checks} checks passed"
            : $"ProfilerChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        string source = Path.GetDirectoryName(AssetChecks.SourceProjectFile(shell)) ?? "";
        string copy = Path.Combine(Path.GetFullPath(_folder), "profiler-project");
        if (Directory.Exists(copy))
        {
            Directory.Delete(copy, recursive: true);
        }
        AssetChecks.CopyProject(source, copy, AssetChecks.IsWarm(shell));
        shell.OpenProject(Path.Combine(copy, Path.GetFileName(AssetChecks.SourceProjectFile(shell))));
        shell.OpenScene(Path.Combine(copy, "Assets", "Scenes", "Walk.crscene"));
        yield return 3;

        Check(!Diagnostics.Profiler.IsRecording, "nothing records before the panel is open");
        Check(shell.OpenPanel("Profiler"), "the Profiler opens from its ID");
        yield return 2;
        ProfilerPanel? found = shell.Main.DockSpace.Panels.OfType<ProfilerPanel>().FirstOrDefault();
        Check(found is not null, "the Profiler is docked");
        if (found is not { } panel)
        {
            yield break;
        }
        Check(Diagnostics.Profiler.IsRecording, "open, it records");

        Click(shell.Toolbar.PlayButton);
        long started = Environment.TickCount64;
        while (panel.History.Frames.Count < 40 && Environment.TickCount64 - started < 20000)
        {
            yield return 1;
        }
        yield return 4; // GPU passes arrive frames late
        Check(Diagnostics.Profiler.IsRecording, "hidden behind the Game panel Play shows, it still records");
        shell.OpenPanel("Profiler"); // in front again
        yield return 2;
        ProfilerHistory history = panel.History;
        Check(history.Frames.Count >= 40, "frames are recorded", $"{history.Frames.Count} frames");

        Dictionary<string, List<ProfilerSample>> tracks = [];
        for (int t = 0; t < history.ThreadCount; ++t)
        {
            string name = panel.ThreadNameOf(t);
            if (!tracks.TryGetValue(name, out List<ProfilerSample>? samples))
            {
                tracks[name] = samples = [];
            }
            samples.AddRange(history.Thread(t));
        }
        HashSet<string> NamesOn(string track) =>
            tracks.TryGetValue(track, out List<ProfilerSample>? samples) ? [.. samples.Select(s => panel.NameOf(s.Name))] : [];
        HashSet<string> main = NamesOn("Main");
        Check(main.Contains(Phases.Update) && main.Contains($"{Phases.Update} sync"), "the main thread has the editor's phases and sync points");
        Check(main.Contains("Walker.PatrolSystem"), "and the game's systems, run by Play", string.Join(", ", main.Take(40)));
        Check(main.Contains("Render"), "and the renderer's own scopes");
        HashSet<string> workers = [.. tracks.Where(track => track.Key.StartsWith("Worker", StringComparison.Ordinal))
            .SelectMany(track => track.Value.Select(s => panel.NameOf(s.Name)))];
        Check(workers.Contains("Record and submit passes"), "workers record passes, named for the scope that queued them",
            string.Join(", ", workers));
        HashSet<string> gpu = NamesOn("GPU graphics");
        Check(gpu.Count > 0, "the GPU's passes have a track", string.Join(", ", gpu));
        int lastFrame = history.Frames.Count - 2;
        Check(panel.GpuTime(history.Frames[lastFrame - 4], history.Frames[lastFrame]) is > 0,
            "a frame's GPU time is counted");
        Check(panel.Timeline.IsFollowing && panel.Timeline.ShownFrame >= history.Frames.Count - 3,
            "the timeline follows the newest frames", $"frame {panel.Timeline.ShownFrame} of {history.Frames.Count}");

        // A frame picked on the strip.
        ProfilerPanel.FrameGraph graph = panel.Graph;
        Vector2 at = new(graph.Bounds.X + graph.Bounds.Width - 30, graph.Bounds.Y + graph.Bounds.Height - 2);
        int picked = graph.FrameAt(at.X - graph.Bounds.X);
        V.Click(panel.Root!, at);
        yield return 1;
        Check(picked >= 0 && !panel.Timeline.IsFollowing && panel.Timeline.ShownFrame == picked,
            "a click on the strip shows that frame", $"picked {picked}, showing {panel.Timeline.ShownFrame}");

        // Paused: nothing more is recorded.
        panel.SetPaused(true);
        yield return 2;
        Check(!Diagnostics.Profiler.IsRecording, "paused, it stops recording");
        int frames = history.Frames.Count;
        yield return 10;
        Check(history.Frames.Count == frames, "and keeps what it has", $"{frames} then {history.Frames.Count}");

        // A bar clicked: the longest one on the main thread in the frame shown.
        (double start, double end) = panel.Timeline.View;
        int mainIndex = Enumerable.Range(0, history.ThreadCount).First(t => panel.ThreadNameOf(t) == "Main");
        ProfilerSample longest = history.Thread(mainIndex).Where(s => s.Begin >= start && s.End <= end)
            .MaxBy(s => s.End - s.Begin);
        Vector2? bar = panel.Timeline.PointOf(longest, mainIndex);
        Check(bar is not null, "the bar is in view");
        if (bar is { } point)
        {
            V.Click(panel.Root!, point);
            yield return 2;
            Check(panel.Timeline.Selected is { } selected && selected.Sample == longest,
                "a click selects the bar", panel.Timeline.Selected is { } s ? panel.Describe(s.Sample, s.Thread) : "none");
        }
        V.Save(shell.Main.Surface, Path.Combine(_folder, "profiler.png"));

        Click(shell.Toolbar.PlayButton);
        yield return 3;
        shell.ClosePanel("Profiler");
        yield return 2;
        Check(!Diagnostics.Profiler.IsRecording, "closed, nothing records");
    }

    private static void Click(UIElement button) => V.Click(button.Root!, V.Center(button));

    private void Check(bool passed, string what, string detail = "")
    {
        _checks++;
        if (!passed)
        {
            _failures++;
        }
        Console.WriteLine($"ProfilerChecks: {(passed ? "ok" : "FAILED")}: {what}{(detail.Length > 0 ? $" ({detail})" : "")}");
    }
}
