using Crucible.Assets;
using Crucible.UI;

namespace Crucible.Editor;

// The project's native modules (ADR 0074, 0137, 0138): the official
// plugins' it uses (built with the engine), its plugins' (each
// Plugins/<Name>/Native), and the game's (Project/Native). Opening a project
// builds them, in the order they load, before its C# (whose bindings come
// from them), and loads them into the editor; saving a C++ file rebuilds its
// module in the background. Native code can't be unloaded safely, so a
// rebuilt module is used by the next standalone run at once and by the
// editor at its next start.
internal sealed partial class Shell
{
    // The modules loaded into this process, by library name: once each.
    private static readonly HashSet<string> _loadedModules = new(StringComparer.Ordinal);
    // Those of them that are official plugins' (ADR 0138).
    private static readonly HashSet<string> _officialModules = new(StringComparer.Ordinal);

    private NativeBuilder? _native;
    private List<(NativeBuilder Module, AssetWatcher? Watcher)> _modules = [];

    /// <summary>The game's module's builder.</summary>
    public NativeBuilder? NativeBuilder => _native;

    /// <summary>Every module of the project with code, in the order they load: its plugins', then the game's.</summary>
    internal IEnumerable<NativeBuilder> NativeModules => _modules.Select(module => module.Module);

    private void OpenProjectNative(Project project)
    {
        foreach ((NativeBuilder _, AssetWatcher? watcher) in _modules)
        {
            watcher?.Dispose();
        }
        CppTools.InUse.Forget(); // one may have been installed since
        string toolkit = NativeBuilder.ToolkitBeside(Environment.ProcessPath ?? "");
        _native = new NativeBuilder(project, toolkit);
        // The game's is watched even before it has code, so its first .cpp builds.
        List<NativeBuilder> modules = [.. NativeBuilder.ModulesOf(project, toolkit).Where(module => module.LibraryName != _native.LibraryName), _native];
        // A compiled plugin's C++ goes with its C#, compiled already: a change
        // to it waits for the project to open again (ADR 0191).
        _modules = [.. modules.Select(module => (module,
            project.PluginNamed(module.Module.Plugin ?? "") is { IsCompiled: true } ? null : Watch(module.Module.SourceFolder)))];
        List<string> without = [];
        bool withClang = false;
        foreach (NativeBuilder module in modules.Where(module => module.HasCode))
        {
            if (ToolsMissing(module))
            {
                without.Add(module.Module.Plugin ?? "the game's own C++");
                withClang |= module.Module.ExposedHeaders().Any();
                continue;
            }
            if (module.Module.Prebuilt is null)
            {
                Log($"Building {module.LibraryName}…");
            }
            NativeBuilt(module, module.BuildNow());
        }
        if (without.Count > 0)
        {
            AskForTools(CppTools.InUse.Find().Message(withClang, without));
        }
    }

    // Whether a module can't be built for want of a tool, saying so in the Log.
    private bool ToolsMissing(NativeBuilder module)
    {
        if (module.ToolProblem is not { } problem)
        {
            return false;
        }
        LogError($"Can't build {module.LibraryName}: {problem}");
        return true;
    }

    private Dialog? _toolsDialog;

    /// <summary>The window saying which C++ tools are missing (ADR 0191) while it's open, for the checks.</summary>
    internal Dialog? ToolsDialog => _toolsDialog?.IsOpen == true ? _toolsDialog : null;

    private void AskForTools(string message)
    {
        _toolsDialog?.Close();
        _toolsDialog = new Dialog(message, "Editor Settings…", "OK");
        _toolsDialog.Chosen += (_, choice) =>
        {
            if (choice == 0)
            {
                ShowEditorSettings();
            }
        };
        _toolsDialog.Open(Main.Root);
    }

    private AssetWatcher? Watch(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return null;
        }
        try
        {
            return new AssetWatcher(folder);
        }
        catch (Exception exception) when (exception is IOException or ArgumentException)
        {
            Log($"Can't watch {folder} for changes: {exception.Message}");
            return null;
        }
    }

    // Each frame: native changes that settled start a build; a finished one is reported.
    internal void PollNative()
    {
        foreach ((NativeBuilder module, AssetWatcher? watcher) in _modules)
        {
            if (watcher is not null && watcher.TakeSettled(out _, out _) && module.HasCode && !ToolsMissing(module) && module.Start())
            {
                Status($"Building {module.LibraryName}…");
            }
            if (module.TakeFinished() is { } build && NativeBuilt(module, build))
            {
                // Its bindings may have changed: the C# builds again.
                if (_builder is { HasCode: true } builder && builder.Start())
                {
                    Status($"Building {builder.AssemblyName}…");
                }
            }
        }
    }

    /// <summary>Builds the project's native modules now, and loads those not loaded yet; false if one didn't build.</summary>
    public bool BuildNative()
    {
        bool built = true;
        foreach (NativeBuilder module in NativeModules.Where(module => module.HasCode))
        {
            built &= !ToolsMissing(module) && NativeBuilt(module, module.BuildNow());
        }
        return built && NativeModules.Any(module => module.HasCode);
    }

    /// <summary>Whether a module was loaded into the editor.</summary>
    public static bool ModuleLoaded => Api.ModuleCount() > 0;

    private bool NativeBuilt(NativeBuilder module, GameBuild build)
    {
        if (!build.Succeeded || build.Assembly is null)
        {
            foreach (BuildError error in build.Errors)
            {
                Log($"Build error: {error}");
            }
            Status($"{module.LibraryName} didn't build");
            return false;
        }
        // An official module (ADR 0138) never changes, and is the same
        // whichever project loaded it: once is enough, and one left loaded
        // by another project is no reason to restart.
        if (module.Module.Prebuilt is not null && _loadedModules.Contains(module.LibraryName))
        {
            return true;
        }
        // Loaded already, or another project's are: the next start loads it.
        string[] ours = [.. NativeModules.Select(each => each.LibraryName)];
        if (_loadedModules.Contains(module.LibraryName) ||
            _loadedModules.Any(loaded => !ours.Contains(loaded) && !_officialModules.Contains(loaded)) ||
            ModuleLoaded && _loadedModules.Count == 0)
        {
            Log($"Built {module.LibraryName}: restart the editor to load it");
            return true;
        }
        // A copy is loaded, so the build can replace the library while the
        // editor holds it (Windows locks a loaded DLL). Its file name stays
        // the module's, which its bindings find it by. An official module
        // is never rebuilt, so it's loaded where it is (ADR 0138).
        string copy = module.Module.Prebuilt is not null
            ? build.Assembly
            : Path.Combine(module.Folder, "Loaded", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Path.GetFileName(build.Assembly));
        try
        {
            if (copy != build.Assembly)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(build.Assembly, copy, overwrite: true);
            }
            Api.LoadModule(copy);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CrucibleException)
        {
            Log($"Can't load {module.LibraryName}: {exception.Message}");
            return false;
        }
        _loadedModules.Add(module.LibraryName);
        if (module.Module.Prebuilt is not null)
        {
            _officialModules.Add(module.LibraryName);
        }
        Log($"Loaded {module.LibraryName}");
        return true;
    }
}
