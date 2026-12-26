using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Platform;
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
/// editor needs a restart. And the C++ tools (ADR 0191): one missing, and set
/// right in Editor Settings; and plugins with C++ built to share, used by a
/// second copy the package tests run.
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

        // One whose C# calls its C++ (ADR 0191), and another with none exposed.
        string calls = Path.Combine(copy, "Plugins", "Chimes");
        Directory.CreateDirectory(Path.Combine(calls, "Native", "Notes"));
        Directory.CreateDirectory(Path.Combine(calls, "Code"));
        File.WriteAllText(Path.Combine(calls, "Chimes.crplugin"),
            """{ "Name": "Chimes", "Version": "1.0.0", "Description": "Rings.", "Uses": [] }""");
        File.WriteAllText(Path.Combine(calls, "Native", "Chimes.h"),
            "#pragma once\n\n#include <crucible/Expose.h>\n\n#include <cstdint>\n\nnamespace chimes {\n\nCRUCIBLE_EXPOSE uint32_t strikes();\n\n} // namespace chimes\n");
        File.WriteAllText(Path.Combine(calls, "Native", "Chimes.cpp"), """
            #include "Chimes.h"

            #include <crucible/Module.h>

            uint32_t chimes::strikes()
            {
                return
            #include "Notes/Count.inl"
                    ;
            }

            CRUCIBLE_MODULE_EXPORT bool crucibleModuleStart()
            {
                return true;
            }

            CRUCIBLE_MODULE_EXPORT void crucibleModuleStop() {}

            """);
        File.WriteAllText(Path.Combine(calls, "Native", "Notes", "Count.inl"), "12\n");
        File.WriteAllText(Path.Combine(calls, "Native", ".hidden"), "");
        File.WriteAllText(Path.Combine(calls, "Code", "Bell.cs"), """
            using Crucible.Diagnostics;
            using Crucible.Loop;

            namespace Chimes;

            [System(Phases.Update)]
            public sealed class Bell : GameSystem
            {
                public override void Start(FrameContext context) => Log.Info($"Chimes: {Api.Strikes()} strikes");

                public override void Run(FrameContext context)
                {
                }
            }
            """);
        string projectFile = Path.Combine(copy, Path.GetFileName(AssetChecks.SourceProjectFile(shell)));
        foreach (int wait in WithoutTools(shell, projectFile))
        {
            yield return wait;
        }

        // Opening the project: the module built and loaded, then the C# with its bindings.
        shell.OpenProject(projectFile);
        string log = Log(shell);
        Check(shell.ToolsDialog is null, "with every tool there, no window about them");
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
        foreach (int wait in ChoosingPlugins(shell))
        {
            yield return wait;
        }
        BuiltPlugins(shell, copy);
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

    // The C++ tools (ADR 0191): one that isn't there said as the project
    // opens, packages, and builds a plugin, then set right in Editor Settings.
    private IEnumerable<int> WithoutTools(Shell shell, string projectFile)
    {
        CppTools tools = shell.Settings.CppTools;
        tools.CMake = "/nowhere/cmake";
        shell.OpenProject(projectFile);
        yield return 2;
        const string Where = "CMake isn't at /nowhere/cmake, where Editor Settings says it is";
        string said = shell.ToolsDialog?.Message ?? "";
        Check(said == $"{Where}, so this project's C++ can't be built.\nWithout it, Chimes, Glow and the game's own C++ won't run.\n\n" +
              "Correct it in Editor Settings, then open the project again.", "a window says which tool isn't there, and what won't run", said);
        Check(shell.Project is not null && Log(shell).Contains($"Can't build Glow.Native: {Where}", StringComparison.Ordinal),
            "the project's open all the same, the Log saying it too", Tail(Log(shell)));
        Check(!shell.BuildPlugin(shell.Project!.PluginNamed("Glow")!, Path.Combine(Path.GetFullPath(_folder), "native-shared")) &&
              Log(shell).Contains($"Build Plugins: {Where}, and Glow has C++ code", StringComparison.Ordinal),
            "Build Plugins says it", Tail(Log(shell)));
        PackageResult? package = shell.Build(Path.Combine(Path.GetFullPath(_folder), "native-toolless"));
        Check(package is { Succeeded: false } && package.Errors.SequenceEqual([$"{Where}, and Chimes, Glow and the game have C++ code"]),
            "and there's no package", string.Join(" | ", package?.Errors ?? []));

        // Its button opens the settings; clearing the field finds CMake.
        UIRoot root = shell.Main.Root;
        Button? button = Buttons(shell.ToolsDialog).FirstOrDefault(each => (each.Content as Label)?.Text == "Editor Settings…");
        Check(button is not null, "the window has a button for the settings");
        if (button is not null)
        {
            ViewportChecks.Click(root, ViewportChecks.Center(button));
        }
        yield return 3;
        EditorSettingsPanel? panel = shell.Main.DockSpace.Panels.OfType<EditorSettingsPanel>().FirstOrDefault();
        Check(panel is not null && shell.ToolsDialog is null, "which opens them");
        if (panel is null)
        {
            tools.CMake = null;
            tools.Forget();
            yield break;
        }
        EditorSettingsPanel.ToolRow compiler = panel.Rows[0], cmake = panel.Rows[1];
        Check(cmake.Field.Text == "/nowhere/cmake" && cmake.Problem.Text == "There's no file here" && cmake.Found.Visibility == Visibility.Collapsed,
            "a path that isn't there has a line under it", cmake.Problem.Text);
        Check(compiler.Field.Text.Length == 0 && File.Exists(compiler.Found.Text) && compiler.Problem.Text.Length == 0,
            "one that's searched for shows where it was found", compiler.Found.Text);
        ViewportChecks.Save(shell.Main.Surface, Path.Combine(Path.GetFullPath(_folder), "editor-settings.png"));
        yield return 2;
        ViewportChecks.Click(root, ViewportChecks.Center(cmake.Browse));
        Check(shell.AnswerChooseFile(compiler.Found.Text) && tools.CMake == compiler.Found.Text && cmake.Field.Text == tools.CMake,
            "… sets a path", cmake.Field.Text);
        ViewportChecks.Click(root, ViewportChecks.Center(cmake.Field));
        yield return 1;
        cmake.Field.SelectAll();
        H.Send(root, H.KeyDown(42, Keycode.Backspace));
        H.Send(root, H.KeyDown(40, Keycode.Return));
        yield return 2;
        Check(tools.CMake is null && File.Exists(cmake.Found.Text) && cmake.Found.Visibility == Visibility.Visible,
            "cleared, it's searched for", $"{tools.CMake} {cmake.Found.Text}");
    }

    private static IEnumerable<Button> Buttons(UIElement? element) => element is null ? []
        : element.Children.SelectMany(child => child is Button button ? [button] : Buttons(child));

    // The Build Plugins window (ADR 0191): several ticked and built at once,
    // one that can't be not stopping the other.
    private IEnumerable<int> ChoosingPlugins(Shell shell)
    {
        string chosen = Path.Combine(Path.GetFullPath(_folder), "native-chosen");
        if (Directory.Exists(chosen))
        {
            Directory.Delete(chosen, recursive: true);
        }
        Directory.CreateDirectory(chosen);
        shell.Commands.Find("File.BuildPlugins")!.Execute();
        yield return 2;
        BuildPluginsDialog? dialog = shell.BuildPluginsDialog;
        Check(dialog is not null && dialog.Toggles.Keys.SequenceEqual(["Chimes", "Glow"]) && dialog.Toggles.Values.All(toggle => !toggle.IsOn) &&
              !dialog.Build.IsEnabled, "Build Plugins lists them, none ticked, with nothing to build");
        if (dialog is null)
        {
            yield break;
        }
        yield return 40;
        ViewportChecks.Save(shell.Main.Surface, Path.Combine(Path.GetFullPath(_folder), "build-plugins-none.png"));
        yield return 2;
        dialog.Toggles["Chimes"].IsOn = dialog.Toggles["Glow"].IsOn = true;
        yield return 40;
        Check(dialog.Build.IsEnabled, "ticked, there is");
        ViewportChecks.Save(shell.Main.Surface, Path.Combine(Path.GetFullPath(_folder), "build-plugins.png"));
        yield return 2;
        ViewportChecks.Click(shell.Main.Root, ViewportChecks.Center(dialog.Build));
        shell.PluginFolderChosen(null);
        Check(dialog.IsOpen && dialog.Toggles["Glow"].IsOn, "with no folder chosen, it's still there, the ticks kept");
        ViewportChecks.Click(shell.Main.Root, ViewportChecks.Center(dialog.Build));
        shell.PluginFolderChosen(chosen);
        Check(!dialog.IsOpen && File.Exists(Path.Combine(chosen, "Chimes", "Chimes.crplugin")) && File.Exists(Path.Combine(chosen, "Glow", "Glow.crplugin")) &&
              shell.Main.StatusBar.Text == "Built 2 plugins", "both are built into the folder", shell.Main.StatusBar.Text);

        string code = Path.Combine(shell.Project!.PluginNamed("Chimes")!.Folder, "Code", "Bell.cs"), before = File.ReadAllText(code);
        File.WriteAllText(code, "broken");
        shell.ChoosePluginFolder([.. shell.Project!.Plugins.Where(plugin => !plugin.IsCompiled)]);
        shell.PluginFolderChosen(chosen);
        File.WriteAllText(code, before);
        Check(shell.Main.StatusBar.Text == "Built 1 plugin, Chimes didn't build", "one that doesn't build leaves the rest to", shell.Main.StatusBar.Text);
    }

    // Build Plugins with C++ (ADR 0191): the C# compiled with its bindings, the
    // C++ as source. The second copy, using them, is for the package tests:
    // another project's modules can't load in this process.
    private void BuiltPlugins(Shell shell, string copy)
    {
        string shared = Path.Combine(Path.GetFullPath(_folder), "native-shared"), other = Path.Combine(Path.GetFullPath(_folder), "native-compiled-project");
        foreach (string folder in (string[])[shared, other])
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        bool glow = shell.BuildPlugin(shell.Project!.PluginNamed("Glow")!, shared), chimes = shell.BuildPlugin(shell.Project!.PluginNamed("Chimes")!, shared);
        string log = Log(shell);
        Check(glow && chimes && log.Contains($"Built Glow into {Path.Combine(shared, "Glow")}, with its C++ as source", StringComparison.Ordinal),
            "Build Plugins builds plugins with C++, and says it goes as source", Tail(log));
        if (!glow || !chimes)
        {
            return;
        }
        Check(File.Exists(Path.Combine(shared, "Chimes", "Native", "Notes", "Count.inl")) && File.Exists(Path.Combine(shared, "Glow", "Native", "Glow.cpp")) &&
              !File.Exists(Path.Combine(shared, "Chimes", "Native", ".hidden")) && !Directory.Exists(Path.Combine(shared, "Glow", "Code")),
            "its whole Native folder with it but what's hidden, and no C#");
        Check(File.ReadAllText(Path.Combine(shared, "Chimes", "Chimes.crplugin")).Contains("\"Rings.\"", StringComparison.Ordinal), "and its description");
        AssetChecks.CopyProject(copy, other);
        foreach (string name in (string[])["Glow", "Chimes"])
        {
            Directory.Delete(Path.Combine(other, "Plugins", name), recursive: true);
            AssetChecks.CopyProject(Path.Combine(shared, name), Path.Combine(other, "Plugins", name));
        }
        (IReadOnlyList<Plugin> plugins, _) = ProjectPlugins.Read(Path.Combine(other, "Plugins"));
        Project user = Project.Open(Path.Combine(other, Path.GetFileName(AssetChecks.SourceProjectFile(shell))));
        string before = Shell.CompiledSignature(user), notes = Path.Combine(other, "Plugins", "Chimes", "Native", "Notes", "Count.inl");
        File.AppendAllText(notes, "// Twelve.\n");
        Check(before.Length > 0 && Shell.CompiledSignature(user) != before, "and a change to it is noticed, as one to their C# is");
        Check(plugins.Count(plugin => plugin is { IsCompiled: true, HasNative: true, HasCode: true }) == 2, "used compiled, their C++ is the project's to build");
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
