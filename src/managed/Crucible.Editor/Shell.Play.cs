using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Hosting;
using Crucible.Loop;
using Crucible.Platform;
using Crucible.Scenes;
using Crucible.UI;

namespace Crucible.Editor;

// The project's own code and play mode (ADR 0072). Opening a project builds
// its Code folder and loads the game, so its components are known before a
// scene loads; saving a .cs file rebuilds it and hot-reloads it. Play saves
// the scene to memory and runs the game's systems in the same world (through
// one editor system per phase, PlayPhaseSystems.cs); Stop puts the scene back.
// Pause (ADR 0088) holds the gameplay phases and the game's sound while the
// game still draws; Step runs one fixed tick.
internal sealed partial class Shell
{
    private const string JitOnly = "The editor loads games at runtime, which only JIT builds do (ADR 0001).";

    private GameBuilder? _builder;
    private AssetWatcher? _codeWatcher;
    private LoadedGame? _game;
    // Whether _game is the last successful build's assembly, not an older one
    // kept because the newer wouldn't load (ADR 0110).
    private bool _gameIsCurrent;
    private Schedule? _playSchedule;
    private Dictionary<string, FramePhase[]> _playParts = [];
    // The game's fixed tick in Play (ADR 0179): its own clock, the steps it
    // ran this frame, and how far the frame is between two of its ticks.
    private ulong _playAccumulatorNs;
    private int _playFixedSteps;
    private double _playAlpha;
    private byte[]? _playSnapshot;
    private HashSet<ulong> _keptAtPlay = []; // entities without scene IDs that were there before Play
    private UndoHistory.Saved? _historyAtPlay;
    private InputEvent[] _hiddenEvents = [];
    // Pause and Step (ADR 0088): a step asked for, and the frame running it
    // (one of the game's fixed ticks, ADR 0179).
    private bool _stepPending;
    private bool _stepping;

    /// <summary>Whether the game is playing.</summary>
    public bool IsPlaying { get; private set; }

    /// <summary>
    /// Whether Pause is on (ADR 0088): while playing, the game's gameplay
    /// phases and sound hold; on before Play, Play runs the first tick and
    /// holds. It stays on across Stop.
    /// </summary>
    public bool IsPaused { get; private set; }

    /// <summary>Play started or stopped.</summary>
    public event Action? PlayStateChanged;

    // Every window marked while playing (ADR 0133), for the theme's warning colors.
    private void ShowPlaying()
    {
        foreach (EditorWindow window in _windows)
        {
            window.ShowsPlaying = IsPlaying;
        }
    }

    /// <summary>
    /// A new build of the game is about to replace the old one, which
    /// unloads after: whatever holds the old version's types (the
    /// inspector's sections, an edit in progress) finishes and lets go now,
    /// or it can't unload (ADR 0011).
    /// </summary>
    public event Action? GameReloading;

    /// <summary>The project's game, once built and loaded.</summary>
    public LoadedGame? Game => _game;

    public GameBuilder? Builder => _builder;

    /// <summary>The Game panel's view while it has the game's input; null when the editor keeps it.</summary>
    internal GameView? GameInput { get; set; }

    private void RegisterPlayCommands()
    {
        Commands.Add(new Command("Play.Toggle", "Play", TogglePlay, () => _context.HasWorld)
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.P),
            IsChecked = () => IsPlaying,
        });
        Commands.Add(new Command("Play.Pause", "Pause", () => Pause(!IsPaused), () => _context.HasWorld)
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl | KeyModifiers.Shift, Keycode.P),
            IsChecked = () => IsPaused,
        });
        Commands.Add(new Command("Play.Step", "Step", Step, () => IsPlaying && IsPaused)
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl | KeyModifiers.Alt, Keycode.P),
        });
    }

    /// <summary>Turns Pause on or off (ADR 0088); while playing, the game holds or goes on from where it was.</summary>
    public void Pause(bool paused)
    {
        if (paused == IsPaused)
        {
            return;
        }
        IsPaused = paused;
        if (IsPlaying)
        {
            Audio.Api.PauseAll(paused);
        }
        if (!paused)
        {
            _stepPending = false;
        }
        UpdateTitle();
        ShowPlaying();
        PlayStateChanged?.Invoke();
        Status(paused ? "Paused" : IsPlaying ? $"Playing {_builder?.AssemblyName}" : "Pause off");
    }

    /// <summary>While paused, runs the game for one fixed tick on the next frame, sound included.</summary>
    public void Step()
    {
        if (!IsPlaying || !IsPaused || _stepPending)
        {
            return;
        }
        _stepPending = true;
    }

    private void TogglePlay()
    {
        if (IsPlaying)
        {
            Stop();
        }
        else
        {
            Play();
        }
    }

    // -----------------------------------------------------------------------
    // Building and loading
    // -----------------------------------------------------------------------

    // Opening a project: its code built now (its components must be known
    // before a scene loads), and watched from then on.
    private void OpenProjectCode(Project project)
    {
        // The native module first: the game's C# uses its bindings.
        OpenProjectNative(project);
        _codeWatcher?.Dispose();
        _codeWatcher = null;
        // Another project's extensions close, their panels with them, and
        // its compiled plugins with them; this one's load (ADR 0118).
        OpenProjectPlugins(project);
        _builder = new GameBuilder(project);
        // Another project's game may still be loaded: this one's replaces it.
        _gameIsCurrent = false;
        if (Directory.Exists(project.CodeFolder))
        {
            try
            {
                _codeWatcher = new AssetWatcher(project.CodeFolder);
            }
            catch (Exception exception) when (exception is IOException or ArgumentException)
            {
                Log($"Can't watch {project.CodeFolder} for changes: {exception.Message}");
            }
        }
        if (!_builder.HasCode)
        {
            ResolvePending(); // no code, so no extension panels
            return;
        }
        if (_builder.IsUpToDate())
        {
            // ADR 0110: the last build's assembly is current, so nothing builds.
            Log($"{Path.GetFileName(_builder.OutputPath)} is up to date");
        }
        else
        {
            Log($"Building {_builder.AssemblyName}…");
        }
        Loaded(_builder.BuildNow());
    }

    // Each frame: code changes that settled start a build; a finished build is loaded.
    internal void PollCode()
    {
        if (_builder is null)
        {
            return;
        }
        PollPlugins();
        if (_codeWatcher is not null && _codeWatcher.TakeSettled(out _, out _) && _builder.HasCode && _builder.Start())
        {
            Status($"Building {_builder.AssemblyName}…");
        }
        if (_builder.TakeFinished() is { } build)
        {
            Loaded(build);
        }
        if (_builder.TakeSymbolCheck() is { } check)
        {
            SymbolChecked(check);
        }
    }

    // ADR 0116: what packages will meet, said while it's still fresh.
    internal void SymbolChecked(GameBuild check)
    {
        if (check.Succeeded || _builder is null)
        {
            return;
        }
        string game = _builder.AssemblyName;
        foreach (BuildError error in check.Errors.Count > 0 ? check.Errors : [new BuildError("", 0, 0, "the build failed")])
        {
            LogWarning($"{game} doesn't build without {GameBuilder.EditorSymbol}: {Relative(error)}");
        }
    }

    // An error's file as a path in the project, as the rest of the Log names files.
    private string Relative(BuildError error) =>
        Project is { } project && error.File.Length > 0 && Path.IsPathRooted(error.File)
            ? (error with { File = Path.GetRelativePath(project.Root, error.File).Replace('\\', '/') }).ToString()
            : error.ToString();

    /// <summary>Builds the project's code now, and loads it if it built.</summary>
    public bool BuildCode()
    {
        if (_builder is null || !_builder.HasCode)
        {
            return false;
        }
        return Loaded(_builder.BuildNow());
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = JitOnly)]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = JitOnly)]
    private bool Loaded(GameBuild build)
    {
        if (!build.Succeeded || build.Assembly is null)
        {
            foreach (BuildError error in build.Errors)
            {
                Log($"Build error: {error}");
            }
            Status(_game is null ? "The game didn't build" : "The game didn't build: still running the last build");
            return false;
        }
        // A change that changed nothing (a file saved as it was): the
        // assembly loaded is already the one a build makes (ADR 0110).
        if (build.UpToDate && _game is not null && _gameIsCurrent)
        {
            Status("Game up to date");
            return true;
        }
        bool wasPlaying = IsPlaying;
        if (wasPlaying)
        {
            StopSystems();
        }
        try
        {
            // The editor assembly (ADR 0116) and the source plugins' (ADR
            // 0118) in the game's context, with it.
            GameFiles files = new(build.Assembly)
            {
                Editor = build.EditorAssembly,
                Plugins = build.PluginAssemblies,
                PluginEditors = build.PluginEditorAssemblies,
            };
            string[] names =
            [
                .. build.PluginAssemblies, build.Assembly, .. build.PluginEditorAssemblies,
                .. build.EditorAssembly is { } editor ? [editor] : Array.Empty<string>(),
            ];
            string loaded = names.Length == 1
                ? Path.GetFileName(names[0])
                : $"{string.Join(", ", names[..^1].Select(Path.GetFileName))} and {Path.GetFileName(names[^1])}";
            if (_game is null)
            {
                _game = GameLoader.Load(files);
                _game.RegisterComponents();
                Log($"Loaded {loaded}");
            }
            else
            {
                // ADR 0117: the extensions go first, their panels kept as placeholders.
                StopExtensions(keepPanels: true);
                LoadedGame old = _game;
                GameReloading?.Invoke();
                _game = GameLoader.Reload(old, files, out IReadOnlyList<MigrationNote> notes);
                _game.RegisterComponents();
                foreach (MigrationNote note in notes)
                {
                    Log($"Reload: {note}");
                }
                WeakReference unloaded = old.Unload();
                // ADR 0011: an old version that won't unload is a leak worth knowing about.
                if (!GameLoader.WaitForUnload(unloaded))
                {
                    Log("The previous build didn't unload: something still holds on to it");
                }
                Log($"Reloaded {loaded}");
            }
        }
        catch (Exception exception) when (exception is IOException or BadImageFormatException or InvalidOperationException)
        {
            Log($"Can't load {build.Assembly}: {exception.Message}");
            _gameIsCurrent = false;
            return false;
        }
        _gameIsCurrent = true;
        StartExtensions();
        // Game code using CRUCIBLE_EDITOR checked to build without it, as a package will.
        if (_builder is { UsesEditorSymbol: true } builder)
        {
            builder.StartSymbolCheck();
        }
        if (wasPlaying)
        {
            StartSystems();
        }
        Status(wasPlaying ? "Reloaded while playing" : "Game built");
        return true;
    }

    // -----------------------------------------------------------------------
    // Play and Stop
    // -----------------------------------------------------------------------

    /// <summary>Saves the scene to memory and runs the game's systems on it.</summary>
    public void Play()
    {
        if (IsPlaying || !_context.HasWorld)
        {
            return;
        }
        // The scene's document in front (ADR 0151): a prefab's tab can't be
        // changed while the game plays, so it comes back after Stop.
        ShowSceneDocument();
        EndScenePreview(); // the game starts from the scene as authored (ADR 0161)
        World world = SceneWorld;
        _playSnapshot = Scene.Save(world, SceneId, Prefabs);
        // Kept for recovery first (ADR 0148): a crash in Play loses nothing since.
        WriteRecovery(_playSnapshot);
        _keptAtPlay = [.. world.Contents().Select(item => item.Entity)
            .Where(entity => SceneIds.IdOf(world, entity) == 0).Select(entity => entity.Value)];
        _historyAtPlay = History.Save();
        IsPlaying = true;
        _playDelayPeak = 0;
        _lateAtPlay = Audio.AudioMixer.Stats.LateStarts;
        if (IsPaused)
        {
            // Started paused: the first tick runs, then it holds.
            Audio.Api.PauseAll(true);
            _stepPending = true;
        }
        StartSystems();
        // The Game panel shown (opened if it was closed: it draws through the
        // world's camera, a pixel camera too), with the input.
        if (!_open.ContainsKey("Game"))
        {
            OpenPanel("Game");
        }
        if (_open.GetValueOrDefault("Game") is GamePanel game)
        {
            game.Group?.Activate(game);
            game.View.TakeInput(true);
        }
        UpdateTitle();
        ShowPlaying();
        PlayStateChanged?.Invoke();
        Log(_game is null ? "Playing (no game code: nothing runs)" : $"Playing {_builder?.AssemblyName}");
    }

    /// <summary>Stops the game's systems and puts the scene back as it was at Play.</summary>
    public void Stop()
    {
        if (!IsPlaying)
        {
            return;
        }
        StopSystems();
        // The game's sounds stop with it, music and sources too (ADR 0082);
        // let go first if paused, so their fades run.
        if (IsPaused)
        {
            Audio.Api.PauseAll(false);
        }
        _stepPending = _stepping = false;
        Audio.Api.StopAll(0.1f);
        IsPlaying = false;
        GameInput = null;
        World world = SceneWorld;
        ulong[] selected = [.. Selection.All.Select(entity => SceneIds.IdOf(world, entity))];
        // Everything made since Play goes, then the scene comes back with its IDs.
        foreach (Entity entity in world.Contents().Select(item => item.Entity).ToArray())
        {
            if (!_keptAtPlay.Contains(entity.Value) && world.IsAlive(entity) && world.ParentOf(entity).IsNull)
            {
                world.Destroy(entity);
            }
        }
        if (_playSnapshot is { } snapshot)
        {
            Scene.Load(world, snapshot, prefabs: Prefabs);
        }
        _playSnapshot = null;
        if (_historyAtPlay is { } saved)
        {
            History.Restore(saved);
        }
        Selection.Set([.. selected.Select(id => SceneIds.Find(world, id))]);
        SceneChanged?.Invoke();
        UpdateTitle();
        ShowPlaying();
        PlayStateChanged?.Invoke();
        Log("Stopped: the scene is as it was");
        // The sound timing this Play had (ADR 0147), as a game's run ends with it.
        if (Audio.AudioMixer.Stats is { ScheduleDelay: > 0 } mixed)
        {
            Log($"Audio: sounds {mixed.ScheduleDelay * 1000:0} ms after their events at the end (" +
                (Audio.AudioMixer.AdaptiveScheduleDelay
                    ? $"adaptive, at most {MathF.Max(_playDelayPeak, mixed.ScheduleDelay) * 1000:0} ms while playing"
                    : "fixed") +
                $"), {mixed.LateStarts - _lateAtPlay} late");
        }
    }

    // The schedule delay's largest this Play, and the late starts before it (ADR 0147).
    private float _playDelayPeak;
    private uint _lateAtPlay;

    // The game's systems in a schedule of their own, run phase by phase from
    // the editor's; started.
    private void StartSystems()
    {
        // The engine's native systems are in the editor's schedule already;
        // gameplay ones (physics, audio, a native module's) are the game's
        // (ADR 0074, 0075). The engine's C# systems are the editor's too: a
        // game's setup replacing or removing one changes nothing here (ADR 0179).
        ScheduleBuilder builder = new()
        {
            IncludeNativeSystems = false,
            IncludeGameplaySystems = true,
            IgnoresMissingSystems = true,
        };
        foreach (string phase in (string[])[Phases.BeginFrame, Phases.Input, ScheduleBuilder.FixedTick, Phases.Update,
                     Phases.Animation, Phases.LateUpdate, Phases.RenderPrepare, Phases.RenderSubmit, Phases.EndFrame])
        {
            builder.AddPhase(phase);
        }
        foreach (string phase in (string[])[Phases.PrePhysics, Phases.Physics, Phases.PostPhysics])
        {
            builder.AddFixedPhase(phase);
        }
        _game?.RegisterSystems(builder);
        _playSchedule = builder.Build();
        _playParts = PlayParts.Of(_playSchedule);
        _playAccumulatorNs = 0;
        _playFixedSteps = 0;
        _playAlpha = 0;
        // The game's UI root (ADR 0167), started empty before its systems
        // start; it draws on no surface until the Game panel's is known.
        GameUI.Begin(Main.Window, default(Crucible.Render.SurfaceHandle));
        UpdateGameUI();
        foreach (GameSystem system in _playSchedule.Systems)
        {
            Guard(system, () => system.Start(_context));
        }
    }

    private void StopSystems()
    {
        if (_playSchedule is null)
        {
            return;
        }
        GameSystem[] systems = [.. _playSchedule.Systems];
        for (int i = systems.Length - 1; i >= 0; --i)
        {
            GameSystem system = systems[i];
            Guard(system, () => system.Stop(_context));
        }
        GameUI.End(); // cleared: the next Play, or a reload's start, begins empty
        _playSchedule = null;
        _playParts = [];
    }

    /// <summary>
    /// Runs the game's systems of a phase, while playing (the phase's editor
    /// system calls it). The game sees the frame's input only while the Game
    /// panel has it, with pointer positions in the panel's pixels.
    /// </summary>
    internal void RunPlayPhase(string phase, FrameContext context)
    {
        if (phase == Phases.EndFrame)
        {
            _playDelayPeak = MathF.Max(_playDelayPeak, Audio.AudioMixer.Stats.ScheduleDelay);
        }
        if (!IsPlaying || _playSchedule is null)
        {
            return;
        }
        double stepSeconds = _playSchedule.FixedStepNs / 1e9;
        if (phase == Phases.BeginFrame)
        {
            _stepping = IsPaused && _stepPending;
            if (_stepping)
            {
                _stepPending = false;
                Audio.Api.AdvancePaused((float)stepSeconds);
            }
            _playFixedSteps = 0;
        }
        bool drawing = phase is Phases.RenderPrepare or Phases.RenderSubmit;
        bool runs = !IsPaused || _stepping || drawing; // paused: gameplay holds, drawing goes on
        if (runs && _playParts.TryGetValue(phase, out FramePhase[]? parts) && parts.Length > 0)
        {
            // The game's fixed tick, not the editor's (ADR 0179); a step is
            // exactly one tick, and the rest of its frame one tick long.
            double delta = context.DeltaSeconds, step = context.FixedStepSeconds, alpha = context.FixedAlpha;
            int steps = context.FixedSteps;
            context.FixedStepSeconds = stepSeconds;
            context.FixedSteps = _playFixedSteps;
            context.FixedAlpha = _stepping ? 1 : _playAlpha;
            if (_stepping && !drawing)
            {
                context.DeltaSeconds = stepSeconds;
            }
            try
            {
                for (int i = 0; i < parts.Length; ++i)
                {
                    // The game's phase, under the editor's Play system (ADR 0180).
                    bool timed = Diagnostics.Profiler.Begin(parts[i].ProfilerName);
                    try
                    {
                        if (parts[i].IsFixedGroup)
                        {
                            RunPlayFixedTicks(parts[i], context, delta);
                        }
                        else
                        {
                            context.RefreshNativeContext();
                            RunPlaySystems(parts[i].SystemArray, context);
                        }
                    }
                    finally
                    {
                        if (timed)
                        {
                            Diagnostics.Profiler.End();
                        }
                    }
                    // Each phase's sync point; the last one's is the editor's phase's.
                    if (i < parts.Length - 1)
                    {
                        bool timedSync = Diagnostics.Profiler.Begin(parts[i].ProfilerSyncName);
                        context.ApplyCommands();
                        if (timedSync)
                        {
                            Diagnostics.Profiler.End();
                        }
                    }
                }
            }
            finally
            {
                context.DeltaSeconds = delta;
                context.FixedStepSeconds = step;
                context.FixedSteps = steps;
                context.FixedAlpha = alpha;
                context.RefreshNativeContext();
            }
        }
        if (phase == Phases.EndFrame && _stepping)
        {
            _stepping = false;
            Status("Stepped one tick");
        }
    }

    // The game's fixed-tick group (ADR 0179): its sub-phases as many times as
    // its own clock owes, at its rate and up to its cap, as FrameLoop runs them.
    private void RunPlayFixedTicks(FramePhase group, FrameContext context, double frameDelta)
    {
        ulong stepNs = _playSchedule!.FixedStepNs;
        int steps = 1;
        if (!_stepping)
        {
            ulong maxNs = stepNs * (ulong)_playSchedule.MaxFixedSteps;
            _playAccumulatorNs += Math.Min((ulong)(frameDelta * 1e9), maxNs);
            steps = (int)Math.Min(_playAccumulatorNs / stepNs, (ulong)_playSchedule.MaxFixedSteps);
            _playAccumulatorNs -= (ulong)steps * stepNs;
            _playAccumulatorNs %= stepNs; // anything still owed past the cap
        }
        context.FixedSteps = _playFixedSteps = steps;
        for (int tick = 0; tick < steps; ++tick)
        {
            Crucible.Input.Api.BeginFixedTick();
            try
            {
                foreach (FramePhase subPhase in group.SubPhaseArray)
                {
                    bool timed = Diagnostics.Profiler.Begin(subPhase.ProfilerName);
                    context.RefreshNativeContext();
                    RunPlaySystems(subPhase.SystemArray, context);
                    context.ApplyCommands();
                    if (timed)
                    {
                        Diagnostics.Profiler.End();
                    }
                }
            }
            finally
            {
                Crucible.Input.Api.EndFixedTick();
            }
        }
        _playAlpha = (double)_playAccumulatorNs / stepNs;
        context.FixedAlpha = _stepping ? 1 : _playAlpha;
    }

    private void RunPlaySystems(GameSystem[] systems, FrameContext context)
    {
        if (systems.Length == 0)
        {
            return;
        }
        int count = context.Events.Length;
        if (_hiddenEvents.Length < count)
        {
            _hiddenEvents = new InputEvent[Math.Max(count, 64)];
        }
        context.Events.CopyTo(_hiddenEvents);
        ShowGameInput(context, count);
        try
        {
            foreach (GameSystem system in systems)
            {
                if (system.Enabled)
                {
                    bool timed = Diagnostics.Profiler.Begin(system.ProfilerName);
                    Guard(system, () => system.Run(context));
                    if (timed)
                    {
                        Diagnostics.Profiler.End();
                    }
                }
            }
        }
        finally
        {
            _hiddenEvents.AsSpan(0, count).CopyTo(context.EventBuffer);
            context.SetEventCount(count);
        }
    }

    // The input actions see only what the game would (GameInputGate), and
    // the editor's windows leave the gamepad and keyboard to the game while
    // it has the input; Escape, which the editor's UI no longer sees then,
    // gives the input back here.
    private const int ScancodeEscape = 41;

    internal void GateGameInput(FrameContext context) => GateGameInput(context.Events);

    /// <summary>The gate over these events; <paramref name="mark"/> false for the checks, whose events aren't the frame's.</summary>
    internal void GateGameInput(ReadOnlySpan<InputEvent> events, bool mark = true)
    {
        bool game = IsPlaying && GameInput is { Root: not null };
        WindowHandle? window = game && WindowOf(GameInput!) is { } shown ? shown.Window : null;
        if (mark)
        {
            UpdateGameUI();
        }
        for (int i = 0; i < events.Length; ++i)
        {
            if (game && events[i].Type == InputEventType.KeyDown && events[i].Code == ScancodeEscape)
            {
                // The editor's key, not the game's.
                if (mark)
                {
                    Crucible.Input.Api.MarkEventHandled((uint)i);
                }
                GameInput!.TakeInput(false);
                game = false;
                window = null;
                continue;
            }
            bool pointer = events[i].Type is InputEventType.MouseMotion or InputEventType.MouseButtonDown or
                InputEventType.MouseButtonUp or InputEventType.MouseWheel;
            if (mark && (window is null || (pointer && events[i].Window.Value != window.Value.Value)))
            {
                Crucible.Input.Api.MarkEventHandled((uint)i);
            }
        }
        LeaveInputToGame(game);
    }

    /// <summary>Whether the editor's windows leave the gamepad and keyboard to the game.</summary>
    internal void LeaveInputToGame(bool game)
    {
        foreach (EditorWindow each in Windows)
        {
            each.Root.TakesGamepad = !game;
            each.Root.TakesKeyboard = !game;
        }
    }

    // The game's UI root follows the Game panel (ADR 0167): it draws only on
    // the panel's image, takes the panel's window's input only while the
    // panel has it, with pointer positions from the panel's top left.
    private void UpdateGameUI()
    {
        if (!GameUI.IsActive)
        {
            return;
        }
        UIRoot game = GameUI.Root;
        GameView? view = (_open.GetValueOrDefault("Game") as GamePanel)?.View;
        game.DrawsOn = view?.Surface ?? default(Crucible.Render.SurfaceHandle);
        game.TakesInput = IsPlaying && GameInput is { Root: not null } && GameInput == view;
        if (view is { Root: { } root } && WindowOf(view) is { } window)
        {
            if (game.Window.Value != window.Window.Value)
            {
                game.Window = window.Window;
            }
            game.PointerOrigin = new Vector2(view.Bounds.X * root.Scale, view.Bounds.Y * root.Scale);
        }
    }

    // What the game sees of the frame's events: none, unless the Game panel
    // has its input; then its window's pointer moved into the panel's pixels.
    private void ShowGameInput(FrameContext context, int count)
    {
        if (GameInput is not { Root: { } root } view || WindowOf(view) is not { } window)
        {
            context.SetEventCount(0);
            return;
        }
        Vector2 origin = new(view.Bounds.X * root.Scale, view.Bounds.Y * root.Scale);
        Span<InputEvent> buffer = context.EventBuffer;
        int kept = 0;
        for (int i = 0; i < count; ++i)
        {
            InputEvent input = _hiddenEvents[i];
            bool pointer = input.Type is InputEventType.MouseMotion or InputEventType.MouseButtonDown or
                InputEventType.MouseButtonUp or InputEventType.MouseWheel;
            if (pointer)
            {
                if (input.Window.Value != window.Window.Value)
                {
                    continue;
                }
                input = input with { X = input.X - origin.X, Y = input.Y - origin.Y };
            }
            buffer[kept++] = input;
        }
        context.SetEventCount(kept);
    }

    // A game system's exception is reported and play goes on, as the frame loop does (ADR 0036).
    private void Guard(GameSystem system, Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            ++system.ExceptionCount;
            Log($"{system.Name} threw: {exception.GetType().Name}: {exception.Message}");
            Console.Error.WriteLine($"Crucible.Editor: {system.Name} threw: {exception}");
        }
    }
}
