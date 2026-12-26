using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Crucible.Assets;

namespace Crucible.Editor;

/// <summary>
/// Builds a project's native module (ADR 0074): every .cpp file under its
/// Native folder, as a shared library linking the engine's shared core,
/// through a CMake project the editor writes (Cache/Build/Native/CMakeLists.txt)
/// and builds with this machine's tools (<see cref="CppTools"/>, ADR 0191)
/// as the engine was built (CrucibleModule.json, beside the launchers). Headers marked CRUCIBLE_EXPOSE go through the
/// engine's binding generator; the C# lands beside it for the game assembly.
/// </summary>
public sealed partial class NativeBuilder
{
    private readonly Project _project;
    private readonly string _toolkitPath;
    private readonly string _variant;
    private Task<GameBuild>? _running;

    /// <param name="variant">"" for the editor's build; "Shipping" for a
    /// Shipping package's, with the shipping preset's toolkit, kept apart
    /// (Cache/Build/NativeShipping, AotShipping; ADR 0103).</param>
    /// <param name="module">Which module: the game's (null), or a plugin's (ADR 0137).</param>
    public NativeBuilder(Project project, string toolkitPath, string variant = "", NativeModule? module = null)
    {
        _variant = variant;
        _project = project;
        _toolkitPath = toolkitPath;
        Module = module ?? GameModule(project, variant);
    }

    /// <summary>The module it builds.</summary>
    public NativeModule Module { get; }

    /// <summary>The game's module: Project/Native, as "Diorama.Core" (ADR 0074, 0100).</summary>
    public static NativeModule GameModule(Project project, string variant = "")
    {
        string name = GameBuilder.Sanitize(project.Name);
        return new NativeModule($"{name}.Core", project.NativeFolder, Path.Combine(project.CacheFolder, "Build", "Native" + variant),
            char.ToLowerInvariant(name[0]) + name[1..], $"{name}.Interop", []);
    }

    /// <summary>
    /// A project plugin's module (ADR 0137): Plugins/&lt;Name&gt;/Native, as
    /// "&lt;Name&gt;.Native", built in the project's Cache; it may include the
    /// headers of the plugins it uses (<paramref name="uses"/>).
    /// </summary>
    public static NativeModule PluginModule(Project project, Plugin plugin, IEnumerable<Plugin> uses, string variant = "")
    {
        string name = plugin.Name;
        return new NativeModule($"{name}.Native", plugin.NativeFolder,
            Path.Combine(project.CacheFolder, "Build", "NativePlugins" + variant, name),
            char.ToLowerInvariant(name[0]) + name[1..], $"{name}.Interop", [.. uses.Select(used => used.NativeFolder).Where(Directory.Exists)],
            Plugin: name);
    }

    /// <summary>
    /// An official plugin's module (ADR 0138), built with the engine: its
    /// shared library and its static one, as the toolkit names them, and
    /// nothing to build.
    /// </summary>
    public static NativeModule OfficialModule(Project project, OfficialModule official, string variant = "") =>
        new($"{official.Plugin}.Native", "", Path.Combine(project.CacheFolder, "Build", "NativeOfficial" + variant, official.Plugin),
            "crucible", $"Crucible.Interop.{official.Plugin}", [], official.Shared, official.Static);

    /// <summary>
    /// Every module of a project, in the order they load (ADR 0137, 0138):
    /// the official plugins' it uses, built with the engine; its own
    /// plugins' (those with native code, each after the plugins it uses);
    /// then the game's. Those without code are left out.
    /// </summary>
    public static IReadOnlyList<NativeBuilder> ModulesOf(Project project, string toolkitPath, string variant = "")
    {
        List<NativeBuilder> modules = [];
        IReadOnlyList<OfficialModule> officials = ReadToolkit(toolkitPath)?.OfficialModules ?? [];
        foreach (Plugin plugin in project.OfficialPlugins)
        {
            if (officials.FirstOrDefault(official => official.Plugin == plugin.Name) is { } official)
            {
                modules.Add(new NativeBuilder(project, toolkitPath, variant, OfficialModule(project, official, variant)));
            }
        }
        foreach (Plugin plugin in project.Plugins.Where(plugin => plugin.HasNative))
        {
            IEnumerable<Plugin> uses = plugin.Manifest.Uses.Select(project.PluginNamed).OfType<Plugin>();
            modules.Add(new NativeBuilder(project, toolkitPath, variant, PluginModule(project, plugin, uses, variant)));
        }
        NativeBuilder game = new(project, toolkitPath, variant);
        if (game.HasCode)
        {
            modules.Add(game);
        }
        return modules;
    }

    /// <summary>The module's library name: "Diorama.Core" (ADR 0100), "Dialogue.Native" (ADR 0137).</summary>
    public string LibraryName => Module.LibraryName;

    public string Folder => Module.Folder;

    public string ProjectFile => Path.Combine(Folder, "CMakeLists.txt");

    /// <summary>Where the built library lands (an official module's: where the engine's build put it).</summary>
    public string OutputPath => Module.Prebuilt ?? Path.Combine(Folder, "bin", LibraryName + LibraryExtension);

    /// <summary>The bindings' C# for the game assembly; there only when the module exposes something.</summary>
    public string BindingsPath => Module.BindingsPath;

    // CMake's suffix for a SHARED library, which modules are (the launcher's moduleExtension too).
    public static string LibraryExtension =>
        OperatingSystem.IsWindows() ? ".dll" : OperatingSystem.IsMacOS() ? ".dylib" : ".so";

    /// <summary>The toolkit file beside an executable (the editor's).</summary>
    public static string ToolkitBeside(string executable) =>
        Path.Combine(Hosting.ApplicationFolder.Of(executable), "CrucibleModule.json");

    /// <summary>Whether the project has native code (a Native folder with .cpp files in it).</summary>
    public bool HasCode => Module.HasCode;

    public bool IsBuilding => _running is { IsCompleted: false };

    /// <summary>Starts a build in the background; false if one is already running.</summary>
    public bool Start()
    {
        if (IsBuilding)
        {
            return false;
        }
        _running = Task.Run(Build);
        return true;
    }

    /// <summary>The finished build, once; null while it's running or if none was started.</summary>
    public GameBuild? TakeFinished()
    {
        if (_running is not { IsCompleted: true } done)
        {
            return null;
        }
        _running = null;
        return done.IsFaulted
            ? new GameBuild(false, null, [new BuildError("", 0, 0, done.Exception?.GetBaseException().Message ?? "the build failed")], "")
            : done.Result;
    }

    /// <summary>Builds now, waiting for it (opening a project, before its code builds).</summary>
    public GameBuild BuildNow()
    {
        _running?.Wait();
        _running = null;
        return Build();
    }

    /// <summary>The toolkit the engine's build wrote; null if it's missing or unreadable.</summary>
    public ModuleToolkit? ReadToolkit() => ReadToolkit(_toolkitPath);

    /// <summary>
    /// What's wrong with the C++ tools this module needs ("CMake wasn't
    /// found"), or null (ADR 0191). Clang is only needed when it exposes
    /// something to C#.
    /// </summary>
    internal string? ToolProblem =>
        !HasCode || Module.Prebuilt is not null || CppTools.InUse.Find().Ready(ExposedHeaders().Any())
            ? null : CppTools.InUse.Find().Problem(ExposedHeaders().Any());

    private static ModuleToolkit? ReadToolkit(string path)
    {
        try
        {
            return File.Exists(path) &&
                   JsonSerializer.Deserialize(File.ReadAllBytes(path), ModuleToolkitJson.Default.ModuleToolkit) is { } toolkit
                ? Resolved(toolkit, Path.GetDirectoryName(Path.GetFullPath(path))!)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // An installed editor's toolkit (ADR 0166) names its files relative to
    // its own folder, so the folder can be anywhere; a build's are absolute
    // and stay as they are.
    private static ModuleToolkit Resolved(ModuleToolkit toolkit, string folder)
    {
        string At(string path) => path.Length == 0 || Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(folder, path));
        List<string>? All(IReadOnlyList<string>? paths) => paths?.Select(At).ToList();
        // The C++ tools are this machine's, not where the engine's build had them (ADR 0191).
        FoundCppTools tools = CppTools.InUse.Find();
        return toolkit with
        {
            Cmake = tools.CMake.Path,
            Ninja = tools.Ninja.Path,
            CxxCompiler = tools.Compiler.Path,
            Environment = tools.Environment,
            Clang = tools.Clang.Path,
            Libclang = tools.Libclang,
            Dotnet = File.Exists(toolkit.Dotnet) ? toolkit.Dotnet : GameBuilder.DotnetPath() ?? toolkit.Dotnet,
            IncludeDirectories = All(toolkit.IncludeDirectories)!,
            CoreLibrary = At(toolkit.CoreLibrary),
            CoreHeaders = At(toolkit.CoreHeaders),
            Bindgen = At(toolkit.Bindgen),
            AotObjects = All(toolkit.AotObjects),
            AotLibraries = All(toolkit.AotLibraries),
            Launcher = At(toolkit.Launcher),
            CoreRuntime = At(toolkit.CoreRuntime),
            EngineDirectory = At(toolkit.EngineDirectory),
            ShippingToolkit = At(toolkit.ShippingToolkit),
            OfficialModules = toolkit.OfficialModules?.Select(module => module with { Shared = At(module.Shared), Static = At(module.Static) })
                .ToList(),
        };
    }

    /// <summary>The CMake project's text, for this toolkit.</summary>
    public string ProjectText(ModuleToolkit toolkit)
    {
        string native = Escape(Module.SourceFolder);
        bool exposes = ExposedHeaders().Any();
        StringBuilder text = new();
        text.Append("# Written by the Crucible editor (ADR 0074); rewritten before every build.\n");
        text.Append("cmake_minimum_required(VERSION 3.25)\n");
        text.Append(MacDeploymentTarget);
        text.Append($"project({LibraryName.Replace('.', '_')} LANGUAGES CXX)\n\n");
        text.Append($"file(GLOB_RECURSE sources CONFIGURE_DEPENDS \"{native}/*.cpp\")\n");
        text.Append($"add_library({LibraryName} SHARED ${{sources}})\n");
        if (exposes)
        {
            // The bindings: C ABI shims in the module, C# for the game assembly.
            text.Append($"file(GLOB_RECURSE headers CONFIGURE_DEPENDS \"{native}/*.h\")\n");
            text.Append($"file(GLOB engineHeaders \"{Escape(toolkit.CoreHeaders)}/*.h\")\n");
            text.Append("set(bindgen)\n");
            text.Append("foreach(header IN LISTS headers)\n    list(APPEND bindgen --header \"${header}\")\nendforeach()\n");
            text.Append("foreach(header IN LISTS engineHeaders)\n    list(APPEND bindgen --extern-header \"${header}\")\nendforeach()\n");
            foreach (string directory in (string[])[Module.SourceFolder, .. Module.Includes, .. toolkit.IncludeDirectories])
            {
                text.Append($"list(APPEND bindgen --include-dir \"{Escape(directory)}\")\n");
            }
            text.Append("add_custom_command(\n");
            text.Append($"    OUTPUT \"${{CMAKE_CURRENT_SOURCE_DIR}}/Bindings.g.cpp\" \"{Escape(BindingsPath)}\"\n");
            text.Append($"    COMMAND \"{Escape(toolkit.Dotnet)}\" \"{Escape(toolkit.Bindgen)}\"\n");
            text.Append($"        --libclang \"{Escape(toolkit.Libclang)}\" --clang \"{Escape(toolkit.Clang)}\"\n");
            text.Append("        --output-cpp \"${CMAKE_CURRENT_SOURCE_DIR}/Bindings.g.cpp\"\n");
            text.Append($"        --output-cs \"{Escape(BindingsPath)}\"\n");
            text.Append("        --depfile \"${CMAKE_CURRENT_BINARY_DIR}/Bindings.d\"\n");
            text.Append($"        --library {LibraryName} --root-namespace {Module.RootNamespace}\n");
            text.Append($"        --interop-namespace {Module.InteropNamespace}\n");
            text.Append("        --export-macro CRUCIBLE_MODULE_EXPORT --export-header crucible/Module.h\n");
            text.Append("        ${bindgen}\n");
            text.Append("    DEPENDS ${headers}\n");
            text.Append("    VERBATIM)\n");
            text.Append($"target_sources({LibraryName} PRIVATE \"${{CMAKE_CURRENT_SOURCE_DIR}}/Bindings.g.cpp\")\n");
        }
        text.Append($"set_target_properties({LibraryName} PROPERTIES\n");
        text.Append($"    PREFIX \"\" OUTPUT_NAME {LibraryName}\n");
        text.Append("    CXX_STANDARD 20 CXX_STANDARD_REQUIRED ON\n");
        text.Append("    CXX_VISIBILITY_PRESET hidden VISIBILITY_INLINES_HIDDEN ON\n");
        text.Append("    LIBRARY_OUTPUT_DIRECTORY \"${CMAKE_CURRENT_SOURCE_DIR}/bin\"\n");
        text.Append("    RUNTIME_OUTPUT_DIRECTORY \"${CMAKE_CURRENT_SOURCE_DIR}/bin\")\n");
        text.Append($"target_include_directories({LibraryName} PRIVATE \"{native}\"");
        foreach (string directory in (string[])[.. Module.Includes, .. toolkit.IncludeDirectories])
        {
            text.Append($"\n    \"{Escape(directory)}\"");
        }
        text.Append(")\n");
        if (toolkit.CompileDefinitions.Count > 0)
        {
            text.Append($"target_compile_definitions({LibraryName} PRIVATE {string.Join(' ', toolkit.CompileDefinitions)})\n");
        }
        if (toolkit.CompileOptions.Count > 0)
        {
            text.Append($"target_compile_options({LibraryName} PRIVATE {string.Join(' ', toolkit.CompileOptions)})\n");
        }
        text.Append($"target_link_libraries({LibraryName} PRIVATE \"{Escape(toolkit.CoreLibrary)}\")\n");
        return text.ToString();
    }

    /// <summary>Where a NativeAOT executable is linked (ADR 0101): Cache/Build/Aot/Link (AotShipping for a Shipping package).</summary>
    public string AotFolder => Path.Combine(_project.CacheFolder, "Build", "Aot" + _variant, "Link");

    /// <summary>
    /// The CMake project linking a game's NativeAOT executable (ADR 0101):
    /// the AOT launcher's objects, the module's sources if it has any (with
    /// their bindings and a file linking it in), the game's NativeAOT static
    /// library and the runtime's libraries it lists, and the core's static
    /// libraries. On Linux the debug information is moved to its own file.
    /// </summary>
    public string AotProjectText(ModuleToolkit toolkit, string executable, string gameLibrary, string linkInputs,
        IReadOnlyList<NativeModule>? modules = null)
    {
        // Every module with code, each its own object library: its entry
        // points renamed so several sit in one executable (ADR 0137).
        NativeModule[] linked = [.. (modules ?? (HasCode ? [Module] : [])).Where(module => module.HasCode)];
        StringBuilder text = new();
        text.Append("# Written by the Crucible editor (ADR 0101); rewritten before every build.\n");
        text.Append("cmake_minimum_required(VERSION 3.25)\n");
        text.Append(MacDeploymentTarget);
        // The static C runtime, as the engine's libraries are built (ADR 0031).
        text.Append("set(CMAKE_MSVC_RUNTIME_LIBRARY MultiThreaded)\n");
        text.Append($"project({executable}_Aot LANGUAGES CXX)\n\n");
        text.Append($"add_executable({executable}");
        foreach (string objectFile in toolkit.AotObjects ?? [])
        {
            text.Append($"\n    \"{Escape(objectFile)}\"");
        }
        text.Append(")\n");
        if (linked.Length > 0)
        {
            text.Append($"target_sources({executable} PRIVATE \"${{CMAKE_CURRENT_SOURCE_DIR}}/LinkedModule.cpp\")\n");
            text.Append($"target_include_directories({executable} PRIVATE");
            foreach (string directory in toolkit.IncludeDirectories)
            {
                text.Append($"\n    \"{Escape(directory)}\"");
            }
            text.Append(")\n");
            if (toolkit.CompileDefinitions.Count > 0)
            {
                text.Append($"target_compile_definitions({executable} PRIVATE {string.Join(' ', toolkit.CompileDefinitions)})\n");
            }
            if (toolkit.CompileOptions.Count > 0)
            {
                text.Append($"target_compile_options({executable} PRIVATE {string.Join(' ', toolkit.CompileOptions)})\n");
            }
        }
        foreach (NativeModule module in linked.Where(module => module.Prebuilt is null))
        {
            string target = module.LinkSymbol + "_objects";
            string native = Escape(module.SourceFolder);
            text.Append($"\nfile(GLOB_RECURSE {target}_sources CONFIGURE_DEPENDS \"{native}/*.cpp\")\n");
            text.Append($"add_library({target} OBJECT ${{{target}_sources}})\n");
            string bindings = Path.Combine(module.Folder, "Bindings.g.cpp");
            if (File.Exists(bindings))
            {
                text.Append($"target_sources({target} PRIVATE \"{Escape(bindings)}\")\n");
            }
            text.Append($"target_include_directories({target} PRIVATE \"{native}\"");
            foreach (string directory in (string[])[.. module.Includes, .. toolkit.IncludeDirectories])
            {
                text.Append($"\n    \"{Escape(directory)}\"");
            }
            text.Append(")\n");
            text.Append($"target_compile_definitions({target} PRIVATE crucibleModuleStart=crucibleModuleStart_{module.LinkSymbol} " +
                        $"crucibleModuleStop=crucibleModuleStop_{module.LinkSymbol} {string.Join(' ', toolkit.CompileDefinitions)})\n");
            if (toolkit.CompileOptions.Count > 0)
            {
                text.Append($"target_compile_options({target} PRIVATE {string.Join(' ', toolkit.CompileOptions)})\n");
            }
            text.Append($"set_target_properties({target} PROPERTIES CXX_STANDARD 20 CXX_STANDARD_REQUIRED ON)\n");
            text.Append($"target_sources({executable} PRIVATE $<TARGET_OBJECTS:{target}>)\n");
        }
        text.Append($"set_target_properties({executable} PROPERTIES\n");
        // Without the module's sources it's object files alone, which say no language.
        text.Append("    CXX_STANDARD 20 CXX_STANDARD_REQUIRED ON LINKER_LANGUAGE CXX\n");
        text.Append("    RUNTIME_OUTPUT_DIRECTORY \"${CMAKE_CURRENT_SOURCE_DIR}/bin\")\n");
        // The game first: it refers to the core and the runtime, which
        // follow (static libraries resolve left to right). On Linux, one
        // group, so their references to each other resolve in any order;
        // Apple's linker has no groups and needs none, as it searches every
        // library until nothing is left to resolve.
        // Official modules (ADR 0138) are static libraries the engine's build
        // made, entry points renamed already; they refer to the core too.
        List<string> libraries = [$"\"{Escape(gameLibrary)}\"",
            .. linked.Select(module => module.PrebuiltStatic).OfType<string>().Select(library => $"\"{Escape(library)}\""),
            .. (toolkit.AotLibraries ?? []).Select(library => $"\"{Escape(library)}\""),
            $"\"LINKER:@{Escape(linkInputs)}\""];
        bool group = OperatingSystem.IsLinux();
        text.Append($"target_link_libraries({executable} PRIVATE");
        if (group)
        {
            text.Append("\n    -Wl,--start-group");
        }
        foreach (string library in libraries)
        {
            text.Append($"\n    {library}");
        }
        if (group)
        {
            text.Append("\n    -Wl,--end-group");
        }
        // Quoted: "-framework Cocoa" is one item, or CMake links a library named Cocoa.
        foreach (string library in toolkit.AotSystemLibraries ?? [])
        {
            text.Append($"\n    \"{library}\"");
        }
        text.Append(")\n");
        // Its debug information beside it, for crash reports, not in the
        // package (ADR 0101): a .debug file on Linux, a .dSYM bundle on
        // macOS (ADR 0181), where it's dsymutil's from the object files.
        if (OperatingSystem.IsLinux())
        {
            text.Append($"add_custom_command(TARGET {executable} POST_BUILD\n");
            text.Append($"    COMMAND \"${{CMAKE_OBJCOPY}}\" --only-keep-debug \"$<TARGET_FILE:{executable}>\" \"$<TARGET_FILE:{executable}>.debug\"\n");
            text.Append($"    COMMAND \"${{CMAKE_OBJCOPY}}\" --strip-debug \"--add-gnu-debuglink=$<TARGET_FILE:{executable}>.debug\" \"$<TARGET_FILE:{executable}>\"\n");
            text.Append("    VERBATIM)\n");
        }
        else if (OperatingSystem.IsMacOS())
        {
            text.Append($"add_custom_command(TARGET {executable} POST_BUILD\n");
            text.Append($"    COMMAND xcrun dsymutil \"$<TARGET_FILE:{executable}>\" -o \"$<TARGET_FILE:{executable}>.dSYM\"\n");
            text.Append($"    COMMAND \"${{CMAKE_STRIP}}\" -S \"$<TARGET_FILE:{executable}>\"\n");
            text.Append("    VERBATIM)\n");
        }
        return text.ToString();
    }

    /// <summary>
    /// Links a game's NativeAOT executable (ADR 0101) from its static library
    /// and the runtime's link inputs, waiting for it; the result's assembly is
    /// the executable's path.
    /// </summary>
    public GameBuild LinkAot(string executable, string gameLibrary, string linkInputs, IReadOnlyList<NativeModule>? modules = null)
    {
        NativeModule[] linkedModules = [.. (modules ?? (HasCode ? [Module] : [])).Where(module => module.HasCode)];
        if (!CppTools.InUse.Find().Ready(withClang: false))
        {
            return new GameBuild(false, null, [new BuildError("", 0, 0, CppTools.InUse.Find().Problem(withClang: false))], "");
        }
        if (ReadToolkit() is not { AotObjects.Count: > 0 } toolkit)
        {
            return new GameBuild(false, null,
                [new BuildError("", 0, 0, $"no AOT launcher in the module toolkit at {_toolkitPath}: the engine's build writes it")], "");
        }
        Directory.CreateDirectory(AotFolder);
        string projectFile = Path.Combine(AotFolder, "CMakeLists.txt");
        string text = AotProjectText(toolkit, executable, gameLibrary, linkInputs, linkedModules);
        if (!File.Exists(projectFile) || File.ReadAllText(projectFile) != text)
        {
            File.WriteAllText(projectFile, text);
        }
        if (linkedModules.Length > 0)
        {
            // Each module's entry points by their renamed names, linked in the
            // order they'd load: plugins' first, then the game's (ADR 0137).
            StringBuilder declared = new(), linking = new();
            foreach (NativeModule module in linkedModules)
            {
                declared.Append($"extern \"C\" bool crucibleModuleStart_{module.LinkSymbol}();\n");
                declared.Append($"extern \"C\" void crucibleModuleStop_{module.LinkSymbol}();\n");
                linking.Append($"    crucible::linkModule(\"{module.LibraryName}\", &crucibleModuleStart_{module.LinkSymbol}, " +
                               $"&crucibleModuleStop_{module.LinkSymbol});\n");
            }
            string linked = $$"""
                // Written by the Crucible editor (ADR 0101, 0137): the modules linked into the
                // NativeAOT executable, started where loaded ones would be, in the same order.
                #include <crucible/Module.h>

                {{declared}}
                namespace {
                const bool linked = [] {
                {{linking}}    return true;
                }();
                }

                """;
            string linkedFile = Path.Combine(AotFolder, "LinkedModule.cpp");
            if (!File.Exists(linkedFile) || File.ReadAllText(linkedFile) != linked)
            {
                File.WriteAllText(linkedFile, linked);
            }
        }
        string build = Path.Combine(AotFolder, "build");
        string output = Path.Combine(AotFolder, "bin", executable + (OperatingSystem.IsWindows() ? ".exe" : ""));
        StringBuilder log = new();
        int code = 0;
        ClearIfMoved(build);
        ClearIfRetooled(build, toolkit);
        if (!File.Exists(Path.Combine(build, "CMakeCache.txt")))
        {
            code = Run(toolkit, log, toolkit.Cmake, "-S", AotFolder, "-B", build, "-G", "Ninja",
                $"-DCMAKE_MAKE_PROGRAM={toolkit.Ninja}", $"-DCMAKE_CXX_COMPILER={toolkit.CxxCompiler}",
                $"-DCMAKE_BUILD_TYPE={toolkit.BuildType}");
        }
        if (code == 0)
        {
            code = Run(toolkit, log, toolkit.Cmake, "--build", build);
        }
        string all = log.ToString();
        List<BuildError> errors = [.. Errors(all)];
        bool built = code == 0 && File.Exists(output);
        if (!built && errors.Count == 0)
        {
            string last = all.Split('\n').Select(line => line.Trim()).LastOrDefault(line => line.Length > 0) ?? "";
            errors.Add(new BuildError("", 0, 0, $"linking the NativeAOT executable failed ({code}): {last}"));
        }
        return new GameBuild(built, built ? output : null, errors, all);
    }

    // The oldest macOS a game runs on, as the engine's build sets it and its
    // Info.plist says (ADR 0181): CMake's default is the building Mac's own.
    private static string MacDeploymentTarget =>
        OperatingSystem.IsMacOS() ? "set(CMAKE_OSX_DEPLOYMENT_TARGET \"26.0\" CACHE STRING \"\")\n" : "";

    // CMake won't build in a folder configured somewhere else: a project
    // moved (or copied) with its Cache configures afresh (ADR 0110).
    internal static void ClearIfMoved(string build)
    {
        string cache = Path.Combine(build, "CMakeCache.txt");
        if (!File.Exists(cache))
        {
            return;
        }
        const string key = "CMAKE_CACHEFILE_DIR:INTERNAL=";
        string? configured = File.ReadLines(cache).FirstOrDefault(line => line.StartsWith(key, StringComparison.Ordinal))?[key.Length..];
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (configured is null ||
            !string.Equals(Path.GetFullPath(configured).TrimEnd('/', '\\'), Path.GetFullPath(build).TrimEnd('/', '\\'), comparison))
        {
            Directory.Delete(build, recursive: true);
        }
    }

    // A build folder keeps the tools it was configured with: with others it
    // configures afresh (ADR 0191).
    private static void ClearIfRetooled(string build, ModuleToolkit toolkit)
    {
        string file = Path.Combine(build, "Tools.txt");
        string tools = string.Join('\n', toolkit.Cmake, toolkit.Ninja, toolkit.CxxCompiler);
        if (File.Exists(file) && File.ReadAllText(file) == tools)
        {
            return;
        }
        if (Directory.Exists(build))
        {
            Directory.Delete(build, recursive: true);
        }
        Directory.CreateDirectory(build);
        File.WriteAllText(file, tools);
    }

    private IEnumerable<string> ExposedHeaders() => Module.ExposedHeaders();

    private GameBuild Build()
    {
        if (Module.Prebuilt is { } prebuilt)
        {
            // An official module (ADR 0138): built with the engine.
            return File.Exists(prebuilt)
                ? new GameBuild(true, prebuilt, [], "", UpToDate: true)
                : new GameBuild(false, null, [new BuildError("", 0, 0, $"{LibraryName} isn't where the engine's build put it ({prebuilt})")], "");
        }
        if (ReadToolkit() is not { } toolkit)
        {
            return new GameBuild(false, null,
                [new BuildError("", 0, 0, $"no module toolkit at {_toolkitPath}: the engine's build writes it")], "");
        }
        if (ToolProblem is { } problem)
        {
            return new GameBuild(false, null, [new BuildError("", 0, 0, problem)], "");
        }
        Directory.CreateDirectory(Folder);
        string text = ProjectText(toolkit);
        // Unchanged, it's left alone, so the build stays incremental.
        if (!File.Exists(ProjectFile) || File.ReadAllText(ProjectFile) != text)
        {
            File.WriteAllText(ProjectFile, text);
        }
        if (!ExposedHeaders().Any() && File.Exists(BindingsPath))
        {
            File.Delete(BindingsPath);
        }
        string build = Path.Combine(Folder, "build");
        StringBuilder output = new();
        int code = 0;
        ClearIfMoved(build);
        ClearIfRetooled(build, toolkit);
        if (!File.Exists(Path.Combine(build, "CMakeCache.txt")))
        {
            code = Run(toolkit, output, toolkit.Cmake, "-S", Folder, "-B", build, "-G", "Ninja",
                $"-DCMAKE_MAKE_PROGRAM={toolkit.Ninja}", $"-DCMAKE_CXX_COMPILER={toolkit.CxxCompiler}",
                $"-DCMAKE_BUILD_TYPE={toolkit.BuildType}");
        }
        if (code == 0)
        {
            code = Run(toolkit, output, toolkit.Cmake, "--build", build);
        }
        string all = output.ToString();
        List<BuildError> errors = [.. Errors(all)];
        bool built = code == 0 && File.Exists(OutputPath);
        if (!built && errors.Count == 0)
        {
            string last = all.Split('\n').Select(line => line.Trim()).LastOrDefault(line => line.Length > 0) ?? "";
            errors.Add(new BuildError("", 0, 0, $"the native build failed ({code}): {last}"));
        }
        return new GameBuild(built, built ? OutputPath : null, errors, all);
    }

    // On Windows, through the compiler's environment script (vcvars64.bat).
    private static int Run(ModuleToolkit toolkit, StringBuilder output, string program, params string[] arguments)
    {
        ProcessStartInfo start;
        if (toolkit.Environment.Length > 0 && OperatingSystem.IsWindows())
        {
            string command = string.Join(' ', arguments.Select(argument => $"\"{argument}\""));
            // As one string: cmd doesn't read the escaping ArgumentList would add.
            start = new ProcessStartInfo("cmd.exe")
            {
                Arguments = $"/d /s /c \"call \"{toolkit.Environment}\" -vcvars_ver={CppTools.VersionOf(toolkit.CxxCompiler)} >nul && \"{program}\" {command}\"",
            };
        }
        else
        {
            start = new ProcessStartInfo(program);
            foreach (string argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }
        }
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        using Process process = Process.Start(start) ?? throw new InvalidOperationException($"{program} didn't start");
        Task<string> error = process.StandardError.ReadToEndAsync();
        output.Append(process.StandardOutput.ReadToEnd());
        process.WaitForExit();
        output.Append(error.Result);
        return process.ExitCode;
    }

    // GCC and Clang: "path:12:5: error: message"; MSVC: "path(12): error C2065: message"
    // (with a column only under /diagnostics:column).
    [GeneratedRegex(@"^(?<file>[^\r\n]+?)(:(?<line>\d+):(?<column>\d+):| ?\((?<line>\d+)(,(?<column>\d+))?\):) (fatal )?error( (?<code>\w+))?: (?<message>[^\r\n]*)$",
        RegexOptions.Multiline)]
    private static partial Regex ErrorLine();

    internal static IEnumerable<BuildError> Errors(string output) =>
        ErrorLine().Matches(output).Select(match => new BuildError(match.Groups["file"].Value.Trim(),
                int.Parse(match.Groups["line"].Value, System.Globalization.CultureInfo.InvariantCulture),
                match.Groups["column"].Success
                    ? int.Parse(match.Groups["column"].Value, System.Globalization.CultureInfo.InvariantCulture)
                    : 0,
                match.Groups["code"].Success
                    ? $"{match.Groups["code"].Value}: {match.Groups["message"].Value.Trim()}"
                    : match.Groups["message"].Value.Trim()))
            .Distinct();

    private static string Escape(string path) => path.Replace('\\', '/');
}

/// <summary>
/// What the engine's build records for building native modules
/// (CrucibleModule.json, ADR 0074), and for linking a game's NativeAOT
/// executable (ADR 0101): the AOT launcher's objects, the core's static
/// libraries and the system's, and the NativeAOT compiler's instruction set.
/// </summary>
public sealed record ModuleToolkit(
    string Cmake,
    string Ninja,
    string CxxCompiler,
    string Environment,
    string BuildType,
    IReadOnlyList<string> IncludeDirectories,
    IReadOnlyList<string> CompileDefinitions,
    IReadOnlyList<string> CompileOptions,
    string CoreLibrary,
    string CoreHeaders,
    string Dotnet,
    string Bindgen,
    string Libclang,
    string Clang,
    IReadOnlyList<string>? AotObjects = null,
    IReadOnlyList<string>? AotLibraries = null,
    IReadOnlyList<string>? AotSystemLibraries = null,
    string AotInstructionSet = "",
    string Launcher = "",
    string CoreRuntime = "",
    string EngineDirectory = "",
    bool Shipping = false,
    string ShippingToolkit = "",
    IReadOnlyList<OfficialModule>? OfficialModules = null);

/// <summary>An official plugin's module as the engine's build made it (ADR 0138): shared, and static for NativeAOT.</summary>
public sealed record OfficialModule(string Plugin, string Shared, string Static);

[System.Text.Json.Serialization.JsonSerializable(typeof(ModuleToolkit))]
internal sealed partial class ModuleToolkitJson : System.Text.Json.Serialization.JsonSerializerContext;

/// <summary>
/// A native module (ADR 0074, 0137): the game's (Project/Native), a
/// project plugin's (Plugins/&lt;Name&gt;/Native), or an official plugin's,
/// built with the engine (<c>Prebuilt</c>, <c>PrebuiltStatic</c>; ADR 0138). Its library's name, its
/// sources, where it's built, its exposed declarations' C++ namespace and
/// their C# bindings', and the folders of the plugins it uses, whose headers
/// it may include; and the plugin's name, for one's.
/// </summary>
public sealed record NativeModule(
    string LibraryName, string SourceFolder, string Folder, string RootNamespace, string InteropNamespace, IReadOnlyList<string> Includes,
    string? Prebuilt = null, string? PrebuiltStatic = null, string? Plugin = null)
{
    /// <summary>Whether it has code: .cpp files in its source folder, or an official module's library (ADR 0138).</summary>
    public bool HasCode => Prebuilt is not null
        ? File.Exists(Prebuilt)
        : Directory.Exists(SourceFolder) && Directory.EnumerateFiles(SourceFolder, "*.cpp", SearchOption.AllDirectories).Any();

    /// <summary>Its bindings' C#, for its assembly (the game's or the plugin's), there when it exposes something.</summary>
    public string BindingsPath => Path.Combine(Folder, "Bindings.g.cs");

    /// <summary>Its entry points' suffix when it's linked into an executable beside others (ADR 0137): "crucibleModuleStart_Dialogue_Native".</summary>
    public string LinkSymbol => LibraryName.Replace('.', '_');

    internal IEnumerable<string> ExposedHeaders() =>
        Directory.Exists(SourceFolder)
            ? Directory.EnumerateFiles(SourceFolder, "*.h", SearchOption.AllDirectories)
                .Where(header => File.ReadAllText(header).Contains("CRUCIBLE_EXPOSE", StringComparison.Ordinal))
            : [];
}
