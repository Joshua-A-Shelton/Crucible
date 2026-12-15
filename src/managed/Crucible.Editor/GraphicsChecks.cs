using Crucible.Loop;
using Crucible.Render;

namespace Crucible.Editor;

/// <summary>
/// Choosing the GPU checking itself (ADR 0172): the GPU running is listed,
/// with a name and an ID; nothing is shown in the status bar when it's the one
/// asked for; and <see cref="Graphics.Restart"/> starts the editor again on the
/// GPU chosen. The first run leaves a marker naming that GPU and restarts; the
/// second finds it, checks, and removes it. Run with
/// <c>--game-arg check-graphics=&lt;folder&gt;</c>.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class GraphicsChecks : GameSystem
{
    private string _marker = "";
    private int _wait = 3;
    private int _checks;
    private int _failures;

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-graphics", out string? folder))
        {
            Enabled = false;
            return;
        }
        _marker = Path.Combine(folder, "graphics-restart.txt");
    }

    public override void Run(FrameContext context)
    {
        if (_wait-- > 0)
        {
            return;
        }
        Enabled = false;
        GpuInfo? device = Graphics.Device;
        Check(device is not null, "a GPU is running");
        if (device is not { } gpu)
        {
            Finish(context);
            return;
        }
        if (!File.Exists(_marker))
        {
            IReadOnlyList<GpuInfo> listed = Graphics.Devices;
            Check(listed.Any(other => other.Index == gpu.Index && other.Id == gpu.Id), "it's among those listed",
                string.Join(", ", listed.Select(other => $"{other.Name} ({other.Id})")));
            Check(gpu.Name.Length > 0 && gpu.Id.Length == 9, "it has a name and an ID", $"{gpu.Name} ({gpu.Id})");
            // Without a hardware GPU (hosted CI), WARP is the chain's end,
            // and the status bar says so.
            Check(gpu.Type == GpuType.Software
                    ? Graphics.Fallback == GraphicsFallback.Software && Shell.GpuWarning(gpu, Graphics.Fallback) != ""
                    : Graphics.Fallback == GraphicsFallback.None && Shell.GpuWarning(gpu, Graphics.Fallback) == "",
                "the status bar warns only of a fallback or software GPU", $"{Graphics.Fallback}, {gpu.Type}");
            Check(Shell.GpuWarning(gpu with { Type = GpuType.Discrete }, GraphicsFallback.OtherBackend)
                    .Contains(gpu.Backend.ToString(), StringComparison.Ordinal),
                "a hardware GPU's fallback would be shown");
            if (_failures > 0)
            {
                Finish(context);
                return;
            }
            File.WriteAllText(_marker, $"{gpu.Backend} {gpu.Id}");
            Console.WriteLine($"GraphicsChecks: {_checks} checks passed; restarting on {gpu.Name} ({gpu.Id})");
            Graphics.Restart(context, new GraphicsChoice { Backend = gpu.Backend, Gpu = gpu.Id });
            return;
        }
        string asked = File.ReadAllText(_marker);
        File.Delete(_marker);
        // Asked for by its ID, even WARP starts with no fallback.
        Check(asked == $"{gpu.Backend} {gpu.Id}" && Graphics.Fallback == GraphicsFallback.None,
            "restarted on the GPU and backend chosen", $"asked {asked}, running {gpu.Backend} {gpu.Id}, {Graphics.Fallback}");
        Finish(context);
    }

    private void Finish(FrameContext context)
    {
        Console.WriteLine(_failures == 0
            ? $"GraphicsChecks: all {_checks} checks passed"
            : $"GraphicsChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"GraphicsChecks: FAILED: {what} {detail}");
        }
    }
}
