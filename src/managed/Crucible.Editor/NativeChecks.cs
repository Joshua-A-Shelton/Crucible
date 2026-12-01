using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Scenes;
using Crucible.UI;
using H = Crucible.Editor.HierarchyChecks;

namespace Crucible.Editor;

/// <summary>
/// Native modules checking themselves headless (ADR 0074), for CTest's
/// launcher.jit.native: run with the Diorama's project,
/// <c>--game-arg check-native=&lt;folder&gt;</c>, and a settings file of its
/// own. On a copy of the project (in the folder): opening it builds and
/// loads its module before its C#; Bob is known and on the lamp lights;
/// playing bobs them, C# reads the module's count through the bindings, and
/// Stop puts them back; a standalone run loads the module too; a broken C++
/// file is reported with its file and line, and the fixed build says the
/// editor needs a restart.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class NativeChecks : GameSystem
{
    private const string Light = "232be8fc53b98f30";

    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-native", out string? folder))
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
            ? $"NativeChecks: all {_checks} checks passed"
            : $"NativeChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    // The Glow plugin's C++ (ADR 0137).
    private const string GlowHeader = """
        #pragma once

        #include <crucible/Expose.h>

        namespace glow {

        struct CRUCIBLE_EXPOSE Pulse
        {
            float rate;
        };

        } // namespace glow

        """;

    private const string GlowSource = """
        #include "Glow.h"

        #include <crucible/Log.h>
        #include <crucible/Module.h>

        CRUCIBLE_MODULE_EXPORT bool crucibleModuleStart()
        {
            crucible::linkEngineComponents();
            crucible::ecs::registerComponent<glow::Pulse>("Glow.Pulse");
            crucible::log::info("Glow: the plugin's module started");
            return true;
        }

        CRUCIBLE_MODULE_EXPORT void crucibleModuleStop() {}

        """;

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        string source = Path.GetDirectoryName(AssetChecks.SourceProjectFile(shell)) ?? "";
        string copy = Path.Combine(Path.GetFullPath(_folder), "native-project");
        if (Directory.Exists(copy))
        {
            Directory.Delete(copy, recursive: true);
        }
        AssetChecks.CopyProject(source, copy, AssetChecks.IsWarm(shell));
        // A plugin of its own with C++ (ADR 0137): a component exposed to C#, and a line when it starts.
        string glow = Path.Combine(copy, "Plugins", "Glow");
        Directory.CreateDirectory(Path.Combine(glow, "Native"));
        File.WriteAllText(Path.Combine(glow, "Glow.crplugin"), """{ "Name": "Glow", "Version": "1.0.0", "Uses": [] }""");
        File.WriteAllText(Path.Combine(glow, "Native", "Glow.h"), GlowHeader);
        File.WriteAllText(Path.Combine(glow, "Native", "Glow.cpp"), GlowSource);
        // Its C# half, as a game's (Bob.cs): registered and saved.
        Directory.CreateDirectory(Path.Combine(glow, "Code"));
        File.WriteAllText(Path.Combine(glow, "Code", "Pulse.cs"),
            "using Crucible.Ecs;\nusing Crucible.Serialization;\n\nnamespace Glow;\n\n[Component, Serialized]\npublic partial struct Pulse;\n");

        // Opening the project: the module built and loaded, then the C# with its bindings.
        shell.OpenProject(Path.Combine(copy, Path.GetFileName(AssetChecks.SourceProjectFile(shell))));
        string log = Log(shell);
        Check(Shell.ModuleLoaded && log.Contains("Loaded Diorama.Core", StringComparison.Ordinal),
            "opening the project builds and loads its module", Tail(log));
        // "Loaded Glow.dll and Diorama.dll": the plugin's assembly with the game's.
        Check(log.IndexOf("Loaded Diorama.Core", StringComparison.Ordinal) < log.IndexOf("Diorama.dll", StringComparison.Ordinal),
            "before its C#");
        Check(log.Contains("Loaded Glow.Native", StringComparison.Ordinal) &&
              log.IndexOf("Loaded Glow.Native", StringComparison.Ordinal) < log.IndexOf("Loaded Diorama.Core", StringComparison.Ordinal),
            "a plugin's module is built and loaded first (ADR 0137)", Tail(log));
        Check(SavedComponents.Find("Glow.Pulse") is not null, "and its component is known to C#, from its bindings in its assembly");
        SavedComponent? bob = SavedComponents.Find("Diorama.Bob");
        Check(bob is not null, "Bob is known to C#");
        Check(bob is not null && EditorIcons.OfComponent(bob.Type) == "arrow-up-down", "with the icon its C++ names (ADR 0131)",
            bob is null ? "" : EditorIcons.OfComponent(bob.Type));
        shell.OpenScene(Path.Combine(copy, "Assets", "Scenes", "Village.crscene"));
        yield return 3;
        World world = shell.World;
        Entity light = SceneIds.Find(world, Convert.ToUInt64(Light, 16));
        Check(!light.IsNull && bob is not null && world.Has(light, bob.Id), "the lamp light has its Bob");
        if (light.IsNull)
        {
            yield break;
        }
        float placed = world.Read<LocalTransform>(light).Position.Y;

        // Playing: the module's system moves it, and C# calls into the module.
        shell.Play();
        yield return 20;
        float playing = world.Read<LocalTransform>(light).Position.Y;
        Check(MathF.Abs(playing - placed) > 1e-4f, "playing bobs the light", $"{placed} then {playing}");
        Check(BobbedLastFrame(shell) == 4, "C# reads the module's count through the bindings",
            $"{BobbedLastFrame(shell)}");
        shell.Stop();
        yield return 2;
        light = SceneIds.Find(world, Convert.ToUInt64(Light, 16));
        Check(!light.IsNull && world.Read<LocalTransform>(light).Position.Y == placed, "Stop puts it back");

        // Standalone: the game loads the module itself.
        Check(shell.RunStandalone("--headless", "--frames", "30"), "a standalone run starts");
        long started = Environment.TickCount64;
        while (!Log(shell).Contains("The standalone run ended", StringComparison.Ordinal) &&
               Environment.TickCount64 - started < 120000)
        {
            yield return 2;
        }
        log = Log(shell);
        Check(log.Contains("[game] Crucible.Hosting: ran 30 frames", StringComparison.Ordinal) &&
              log.Contains("The standalone run ended (exit code 0)", StringComparison.Ordinal),
            "and runs with the module", Tail(log));
        Check(!log.Contains("which nothing registered", StringComparison.Ordinal), "with Bob known", Tail(log));
        Check(log.Contains("Glow: the plugin's module started", StringComparison.Ordinal), "and the plugin's module", Tail(log));

        // A broken C++ file: its file and line in the Log; fixed, a restart is asked for.
        string broken = Path.Combine(copy, "Native", "Broken.cpp");
        File.WriteAllText(broken, "int broken() { return }\n");
        started = Environment.TickCount64;
        while (!Log(shell).Contains("Broken.cpp(1", StringComparison.Ordinal) && Environment.TickCount64 - started < 120000)
        {
            yield return 2;
        }
        Check(Log(shell).Contains("Build error: ", StringComparison.Ordinal) &&
              Log(shell).Contains("Broken.cpp(1", StringComparison.Ordinal), "a C++ error names its file and line",
            Tail(Log(shell)));
        File.Delete(broken);
        started = Environment.TickCount64;
        while (!Log(shell).Contains("Built Diorama.Core: restart the editor to load it", StringComparison.Ordinal) &&
               Environment.TickCount64 - started < 120000)
        {
            yield return 2;
        }
        Check(Log(shell).Contains("Built Diorama.Core: restart the editor to load it", StringComparison.Ordinal),
            "the fixed build asks for a restart", Tail(Log(shell)));
    }

    // Diorama.Api.BobbedLastFrame, from the game's generated bindings.
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The editor runs JIT only (ADR 0016)")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "The editor runs JIT only (ADR 0016)")]
    private static long BobbedLastFrame(Shell shell)
    {
        Assembly? game = shell.Game?.Context.Assemblies.FirstOrDefault(assembly => assembly.GetName().Name == "Diorama");
        MethodInfo? method = game?.GetType("Diorama.Api")?.GetMethod("BobbedLastFrame");
        return method?.Invoke(null, null) is uint count ? count : -1;
    }

    private static string Log(Shell shell) =>
        shell.LogPanel is { } log
            ? string.Join("\n", log.Lines)
            : "";

    private static string Tail(string log) => string.Join(" | ", log.Split('\n').TakeLast(8));

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"NativeChecks: FAILED: {what} {detail}");
        }
    }
}
