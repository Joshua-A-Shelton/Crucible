using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Platform;
using Crucible.Render;

namespace Crucible.Hosting;

/// <summary>
/// The engine's single managed entry point, called by the native launcher
/// (ADR 0011).
/// </summary>
public static class Host
{
    /// <summary>
    /// Runs the engine until quit and returns the process exit code. The
    /// launcher has started the platform and the renderer, and stops them
    /// after this returns (ADR 0011).
    /// </summary>
    // JIT hosting finds this method by name; in a NativeAOT build it is
    // exported as crucible_engine_run for the AOT launcher to call.
    [UnmanagedCallersOnly(EntryPoint = "crucible_engine_run")]
    public static int Run(LaunchOptions options)
    {
        // An exception escaping into native code crashes the process with no
        // useful message, so nothing may leave this method (ADR 0030).
        try
        {
            CoreLibraryResolver.Register();
            // A C# exception nothing caught, on any thread, ends the process:
            // reported first (ADR 0178), as the native handler can't see it.
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                if (e.ExceptionObject is Exception exception)
                {
                    CrashReports.ReportIfNativeFault(exception);
                }
                Crash.Api.ReportManaged(e.ExceptionObject.ToString() ?? "");
            };
            // A game's console output joins the log (ADR 0103), reaching a
            // package's log file; the editor keeps its console for itself.
            if (!options.Editor)
            {
                Diagnostics.Log.CatchConsole();
            }
#if DEBUG
            // ADR 0017's startup check: every C# struct mirror must match the
            // C++ layout, or shared native memory would be misread.
            if (Interop.LayoutChecks.Verify() is { } mismatch)
            {
                Diagnostics.Log.Error($"Crucible.Hosting: C#/C++ layout mismatch: {mismatch}");
                return 1;
            }
#endif
            Diagnostics.Log.Info($"Crucible.Hosting: {EngineInfo.Name} running on .NET {Environment.Version}" +
                              (options.NoGpu ? ", without a GPU" : options.Headless ? ", headless" : ""));
            return options.NoGpu ? RunWithoutGpu() : options.Headless ? RunHeadless(options) : RunWindowed(options);
        }
        catch (Exception exception)
        {
            Diagnostics.Log.Error($"Crucible.Hosting: unhandled exception: {exception}");
            CrashReports.ReportIfNativeFault(exception);
            return 1;
        }
    }

    // --no-gpu (ADR 0146): no renderer, no frames; the game's NoGpuEntry runs.
    private static int RunWithoutGpu()
    {
        if (LoadGame()?.Assembly?.GetCustomAttributes(typeof(NoGpuEntryAttribute), false).OfType<NoGpuEntryAttribute>()
                .FirstOrDefault() is not { } attribute)
        {
            Diagnostics.Log.Error("Crucible.Hosting: --no-gpu runs a game's NoGpuEntry, and this game has none");
            return 1;
        }
        INoGpuEntry entry = (INoGpuEntry)(Activator.CreateInstance(attribute.EntryType) ??
                                          throw new InvalidOperationException($"Could not create {attribute.EntryType}."));
        return entry.Run(GameArguments());
    }

    // No window: the frames render into an offscreen surface of the default
    // window's size, so a headless run still exercises RenderSubmit on the GPU.
    private static int RunHeadless(LaunchOptions options)
    {
        SurfaceHandle surface = Render.Api.CreateOffscreenSurface(1280, 720);
        try
        {
            return RunLoop(options, default, surface);
        }
        finally
        {
            Render.Api.DestroySurface(surface);
        }
    }

    private static int RunWindowed(LaunchOptions options)
    {
        // Window and surface creation failing is unexpected, so they throw
        // (ADR 0030); Run reports it.
        WindowHandle window = Platform.Api.CreateWindow(1280, 720, EngineInfo.Name);
        try
        {
            SurfaceHandle surface = Render.Api.CreateSurface(window);
            // Crucible's mixer on the default audio device (ADR 0082); without
            // one, the null audio stays and the game is silent.
            StartAudio();
            try
            {
                return RunLoop(options, window, surface);
            }
            finally
            {
                Audio.Api.StopMixing();
                Render.Api.DestroySurface(surface);
            }
        }
        finally
        {
            Platform.Api.DestroyWindow(window);
        }
    }

    private static void StartAudio()
    {
        if (!Audio.Api.StartMixing())
        {
            Diagnostics.Log.Info("Crucible.Hosting: no audio device: silent");
            return;
        }
        Diagnostics.Log.Info($"Crucible.Hosting: audio: {Audio.AudioMixer.MixRate} Hz stereo, " +
                          $"about {Audio.AudioMixer.Stats.LatencyEstimate * 1000:0} ms of output latency (estimated)");
    }

    private static int RunLoop(LaunchOptions options, WindowHandle window, SurfaceHandle surface)
    {
        string? latencyLog = LatencyLogPath();
        // The main world (ADR 0036): the engine's, so every system, C++ ones
        // too, can rely on it.
        using World world = new();
        // --game: the game's systems join the engine's (ADR 0036).
        // Components first (systems use them from Start), then services.
        Dictionary<string, string> arguments = GameArguments();
        // A packaged game's archives, its patch, and the player's mods
        // (ADR 0143, 0144) before its code: mods' code joins the game's.
        if (!options.Editor)
        {
            ProjectStartup.OpenArchives(arguments);
        }
        LoadedGame? game = LoadGame();
        game?.AddMods(Mods.ModLoader.Assemblies);
        game?.RegisterComponents();
        Services services = new();
        game?.RegisterServices(services);
        // The engine's components and default subsystems (2D physics and
        // audio, ADR 0075; 3D physics is a plugin's, ADR 0156) before the
        // schedule is built.
        Scenes.EngineComponents.Register();
        // A game runs the gameplay systems; the editor plays them in its play
        // mode, not in its own schedule.
        ScheduleBuilder builder = ScheduleBuilder.CreateDefault();
        builder.IncludeGameplaySystems = !options.Editor;
        game?.RegisterSystems(builder);
        if (arguments.TryGetValue("check-crash", out string? crash))
        {
            builder.AddSystem(Phases.Update, new Diagnostics.CrashChecks(crash));
        }
        // --project and --scene: the project's scene, there before the game's
        // systems start (ADR 0073); the editor opens its own.
        if (!options.Editor)
        {
            ProjectStartup.Open(world, arguments);
        }
        FrameContext context = new()
        {
            World = world,
            Services = services,
            GameArguments = arguments,
            Window = window,
            Surface = surface,
            Pacing = !options.NoPacing,
            Latency = latencyLog is null
                ? null
                : new LatencyRecorder
                {
                    // Offscreen frames are never presented.
                    RecordsPresents = window.Value != 0 && !options.NoPacing && Render.Api.PacingWaitsForPresent(),
                },
        };

        if (context.Latency is not null)
        {
            StartLatencyHarness(surface);
        }
        ulong frames;
        try
        {
            // The game's own loop driver if it names one (ADR 0076), else the engine's.
            Schedule schedule = builder.Build();
            ILoopDriver driver = game?.CreateLoopDriver(schedule) ??
                                 new FrameLoop(schedule) { FrameRate = options.FrameRate, FixedClock = options.FixedClock };
            // The game's UI root (ADR 0167); the editor starts it with each Play.
            if (!options.Editor)
            {
                UI.GameUI.Begin(window, null);
            }
            frames = driver.Run(context, options.FrameLimit);
        }
        finally
        {
            UI.GameUI.End();
            // Loads still on jobs finish while what they publish into is
            // still there (ADR 0099).
            Crucible.Assets.Api.WaitForLoads();
            // GPU timing stays on until Finish has collected the last frames'
            // times; DestroySurface stops it.
            if (context.Latency is not null)
            {
                Platform.Api.StopLatencyMarkers();
            }
            // The renderer outlives C#'s steps: they're released while C# runs.
            RenderSchedule.RemoveAll();
        }

        if (context.Latency is not null && latencyLog is not null)
        {
            Console.Write(context.Latency.Finish(surface, latencyLog));
        }
        if (context.Failure != Status.Ok)
        {
            Diagnostics.Log.Error(
                $"Crucible.Hosting: {context.FailedSystem} failed with {context.Failure} on frame {context.FrameNumber}");
            return 1;
        }
        Diagnostics.Log.Info($"Crucible.Hosting: ran {frames} frames");
        // The sound timing it ended with (ADR 0147), when the mixer ran: what to judge on a device.
        if (Audio.AudioMixer.Stats is { ScheduleDelay: > 0 } mixed)
        {
            bool adaptive = Audio.AudioMixer.AdaptiveScheduleDelay;
            Diagnostics.Log.Info($"Crucible.Hosting: audio: sounds {mixed.ScheduleDelay * 1000:0} ms after their events at the end (" +
                                 (adaptive ? $"adaptive, at most {MathF.Max(mixed.ScheduleDelayPeak, mixed.ScheduleDelay) * 1000:0} ms" : "fixed") +
                                 $"), {mixed.LateStarts} late");
        }
        return 0;
    }

    private static void StartLatencyHarness(SurfaceHandle surface)
    {
        Status status = Platform.Api.StartLatencyMarkers(LatencyRecorder.MarkerIntervalUs);
        if (status < 0)
        {
            throw new CrucibleException(status, "crucible::platform::startLatencyMarkers");
        }
        if (surface.Value != 0)
        {
            status = Render.Api.SetGpuTiming(surface, true);
            if (status < 0)
            {
                throw new CrucibleException(status, "crucible::render::setGpuTiming");
            }
        }
    }

    // --game <file> (crucible/Launch.h): loaded into a collectible context,
    // which only a JIT can do. A NativeAOT engine compiles its game in
    // instead (ADR 0011), so it refuses the option.
    private static LoadedGame? LoadGame()
    {
        string path = Api.GamePath();
        // A NativeAOT package's game, compiled in (ADR 0101).
        if (path.Length == 0 && GameLoader.CompiledIn is { } compiledIn)
        {
            Diagnostics.Log.Info($"Crucible.Hosting: {compiledIn.GetName().Name} compiled in");
            return GameLoader.LoadCompiledIn(compiledIn);
        }
        if (path.Length == 0)
        {
            return null;
        }
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            throw new InvalidOperationException("--game needs the JIT engine: NativeAOT builds compile their game in.");
        }
        return LoadJit(path);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "Only reached under a JIT (checked above), where nothing is trimmed.")]
    [UnconditionalSuppressMessage("AOT", "IL3050",
        Justification = "Only reached under a JIT (checked above).")]
    private static LoadedGame LoadJit(string path)
    {
        LoadedGame game = GameLoader.IsPackaged(path) ? GameLoader.LoadPackaged(path) : GameLoader.Load(path);
        Diagnostics.Log.Info($"Crucible.Hosting: loaded {Path.GetFileName(path)}");
        return game;
    }

    // --game-arg key=value pairs; the launcher checked each has a key.
    private static Dictionary<string, string> GameArguments()
    {
        Dictionary<string, string> arguments = new(StringComparer.Ordinal);
        uint count = Api.GameArgumentCount();
        for (uint i = 0; i < count; ++i)
        {
            string argument = Api.GameArgument(i);
            int split = argument.IndexOf('=');
            arguments[argument[..split]] = argument[(split + 1)..];
        }
        return arguments;
    }

    // --latency <file>, stored by the launcher (crucible/Launch.h); null when off.
    private static string? LatencyLogPath()
    {
        Span<byte> buffer = stackalloc byte[512];
        int length = (int)Api.LatencyLogPath(buffer);
        if (length > buffer.Length)
        {
            buffer = new byte[length];
            Api.LatencyLogPath(buffer);
        }
        return length == 0 ? null : Encoding.UTF8.GetString(buffer[..length]);
    }
}
