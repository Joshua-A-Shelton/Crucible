using System.ComponentModel;
using System.Diagnostics;

namespace Crucible.Editor;

/// <summary>
/// The tools a project's C++ is built with (ADR 0191): the compiler, CMake,
/// Ninja, and Clang, whose libclang the binding generator loads. Each is
/// where the person's editor settings say, or else searched for: the PATH,
/// then the folders it's usually installed in, on Windows with Visual
/// Studio's. Where the engine's own build found them isn't used: that was
/// another machine's, maybe.
/// </summary>
public sealed class CppTools
{
    /// <summary>The compiler's path the person set, or null to search for it.</summary>
    public string? Compiler { get; set; }

    /// <summary>CMake's, or null.</summary>
    public string? CMake { get; set; }

    /// <summary>Ninja's, or null.</summary>
    public string? Ninja { get; set; }

    /// <summary>Clang's, or null.</summary>
    public string? Clang { get; set; }

    // The editor's, for whatever builds: set as its settings load.
    internal static CppTools InUse { get; set; } = new();

    private FoundCppTools? _found;

    /// <summary>What's found, searched for once until <see cref="Forget"/>.</summary>
    internal FoundCppTools Find() => _found ??= Search();

    /// <summary>Searches again next time: a tool may have been installed, or its setting changed.</summary>
    internal void Forget() => _found = null;

    internal static bool OnWindows => OperatingSystem.IsWindows();

    private FoundCppTools Search()
    {
        string? studio = OnWindows ? VisualStudio() : null;
        FoundTool compiler = Compiler is { } set
            ? !File.Exists(set) ? new(set, ToolProblem.NotThere)
            : OnWindows && EnvironmentOf(set) is null ? new(set, ToolProblem.NotCl)
            : new(set)
            : First(CompilerPlaces(studio));
        FoundTool clang = Clang is { } clangSet
            ? !File.Exists(clangSet) ? new(clangSet, ToolProblem.NotThere)
            : LibclangOf(clangSet) is null ? new(clangSet, ToolProblem.NoLibclang)
            : new(clangSet)
            : FirstClang(studio);
        return new FoundCppTools(compiler,
            CMake is { } cmake ? Set(cmake) : First(Places("cmake", studio, Path.Combine("CMake", "bin"))),
            Ninja is { } ninja ? Set(ninja) : First(Places("ninja", studio, "Ninja")),
            clang,
            compiler.Problem is null && OnWindows ? EnvironmentOf(compiler.Path)! : "",
            clang.Problem is null ? LibclangOf(clang.Path)! : "");
    }

    private static FoundTool Set(string path) => File.Exists(path) ? new(path) : new(path, ToolProblem.NotThere);

    private static FoundTool First(IEnumerable<string> places) =>
        places.FirstOrDefault(File.Exists) is { } path ? new(path) : new("", ToolProblem.Missing);

    // One with its libclang, if there is one.
    private static FoundTool FirstClang(string? studio)
    {
        string[] found = [.. ClangPlaces(studio).Where(File.Exists)];
        return found.FirstOrDefault(clang => LibclangOf(clang) is not null) is { } whole ? new(whole)
            : found.Length > 0 ? new(found[0], ToolProblem.NoLibclang)
            : new("", ToolProblem.Missing);
    }

    // -----------------------------------------------------------------------
    // Where they usually are
    // -----------------------------------------------------------------------

    private static IEnumerable<string> OnPath(string program)
    {
        string file = OnWindows ? program + ".exe" : program;
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(Path.IsPathRooted).Select(folder => Path.Combine(folder, file));
    }

    private static string ProgramFiles => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

    // An editor started from the desktop may have a short PATH, Homebrew's folders left out.
    private static readonly string[] _unixFolders = ["/usr/bin", "/usr/local/bin", "/opt/homebrew/bin"];

    private static IEnumerable<string> CompilerPlaces(string? studio) => OnWindows
        ? OnPath("cl").Where(cl => EnvironmentOf(cl) is not null).Concat(studio is null ? [] : ToolsetsIn(studio))
        : ((string[])["c++", "g++", "clang++"]).SelectMany(OnPath)
            .Concat(((string[])["c++", "g++", "clang++"]).SelectMany(name => _unixFolders.Select(folder => Path.Combine(folder, name))));

    // CMake and Ninja: Visual Studio has its own of both.
    private static IEnumerable<string> Places(string program, string? studio, string inStudio)
    {
        IEnumerable<string> places = OnPath(program);
        if (!OnWindows)
        {
            return places.Concat(_unixFolders.Select(folder => Path.Combine(folder, program)))
                .Append($"/Applications/CMake.app/Contents/bin/{program}");
        }
        string file = program + ".exe";
        return places
            .Append(Path.Combine(ProgramFiles, "CMake", "bin", file))
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links", file))
            .Concat(studio is null ? [] :
                [Path.Combine(studio, "Common7", "IDE", "CommonExtensions", "Microsoft", "CMake", inStudio, file)]);
    }

    private static IEnumerable<string> ClangPlaces(string? studio)
    {
        if (OnWindows)
        {
            return OnPath("clang").Append(Path.Combine(ProgramFiles, "LLVM", "bin", "clang.exe"))
                .Concat(studio is null ? [] : [Path.Combine(studio, "VC", "Tools", "Llvm", "x64", "bin", "clang.exe")]);
        }
        // On macOS /usr/bin/clang only forwards to the chosen Xcode's, which has libclang beside it.
        IEnumerable<string> places = OperatingSystem.IsMacOS() && Output("/usr/bin/xcrun", "--find", "clang") is { Length: > 0 } xcode ? [xcode] : [];
        return places.Concat(OnPath("clang")).Concat(_unixFolders.Select(folder => Path.Combine(folder, "clang")))
            .Append("/opt/homebrew/opt/llvm/bin/clang")
            .Concat(Newest("/usr/lib", "llvm-*").Select(folder => Path.Combine(folder, "bin", "clang")));
    }

    /// <summary>
    /// The libclang of a Clang's own installation, as the engine's build
    /// finds it: it finds Clang's headers from where it is, so another's
    /// won't do. Null without one.
    /// </summary>
    internal static string? LibclangOf(string clang)
    {
        string real = File.ResolveLinkTarget(clang, returnFinalTarget: true)?.FullName ?? Path.GetFullPath(clang);
        string bin = Path.GetDirectoryName(real)!;
        if (OnWindows)
        {
            string dll = Path.Combine(bin, "libclang.dll");
            return File.Exists(dll) ? dll : null;
        }
        string prefix = Path.GetDirectoryName(bin) ?? "/";
        string pattern = OperatingSystem.IsMacOS() ? "libclang.dylib" : "libclang.so*";
        return ((string[])["lib", "lib64", "lib/x86_64-linux-gnu", "lib/aarch64-linux-gnu"])
            .Select(folder => Path.Combine(prefix, folder)).Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, pattern).Order(StringComparer.Ordinal))
            .FirstOrDefault();
    }

    // -----------------------------------------------------------------------
    // Visual Studio
    // -----------------------------------------------------------------------

    // The newest with the C++ tools, as its own installer tells.
    private static string? VisualStudio()
    {
        string vswhere = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "Microsoft Visual Studio", "Installer", "vswhere.exe");
        return File.Exists(vswhere) &&
               Output(vswhere, "-latest", "-products", "*", "-requires", "Microsoft.VisualStudio.Component.VC.Tools.x86.x64",
                   "-property", "installationPath", "-utf8") is { Length: > 0 } folder
            ? folder : null;
    }

    private static IEnumerable<string> ToolsetsIn(string studio) =>
        Newest(Path.Combine(studio, "VC", "Tools", "MSVC"), "*").Select(toolset => Path.Combine(toolset, "bin", "Hostx64", "x64", "cl.exe"));

    /// <summary>
    /// The script giving Visual Studio's cl.exe the environment it needs
    /// (vcvars64.bat, in the same Visual Studio); null for any other program.
    /// </summary>
    internal static string? EnvironmentOf(string compiler)
    {
        string path = compiler.Replace('\\', '/');
        int tools = path.IndexOf("/VC/Tools/MSVC/", StringComparison.OrdinalIgnoreCase);
        if (tools < 0 || !Path.GetFileName(path).Equals("cl.exe", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        string script = path[..tools] + "/VC/Auxiliary/Build/vcvars64.bat";
        return File.Exists(script) ? script : null;
    }

    /// <summary>The version of a cl.exe, from its path: its environment is asked for by it, as another may be newer.</summary>
    internal static string VersionOf(string compiler)
    {
        const string key = "/VC/Tools/MSVC/";
        string path = compiler.Replace('\\', '/');
        int at = path.IndexOf(key, StringComparison.OrdinalIgnoreCase);
        return at < 0 ? "" : path[(at + key.Length)..].Split('/')[0];
    }

    // Folders named by version, the newest first.
    private static IEnumerable<string> Newest(string folder, string pattern) =>
        !Directory.Exists(folder) ? [] : Directory.EnumerateDirectories(folder, pattern).OrderByDescending(VersionIn);

    // "14.44.35207", or "llvm-18".
    private static Version VersionIn(string folder)
    {
        string name = Path.GetFileName(folder).Split('-')[^1];
        return Version.TryParse(name.Contains('.', StringComparison.Ordinal) ? name : name + ".0", out Version? version) ? version : new Version(0, 0);
    }

    // What a program prints, or null if it can't run.
    private static string? Output(string program, params string[] arguments)
    {
        try
        {
            ProcessStartInfo start = new(program) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (string argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }
            using Process? process = Process.Start(start);
            string? output = process?.StandardOutput.ReadToEnd().Trim();
            process?.WaitForExit();
            return process?.ExitCode == 0 ? output : null;
        }
        catch (Exception exception) when (exception is Win32Exception or IOException)
        {
            return null;
        }
    }
}

/// <summary>What's wrong with a tool: not found, not where the settings say, not Visual Studio's compiler, or without its libclang.</summary>
internal enum ToolProblem
{
    Missing,
    NotThere,
    NotCl,
    NoLibclang,
}

/// <summary>A tool: its path, "" if it's missing, and what's wrong with it, if anything.</summary>
internal readonly record struct FoundTool(string Path, ToolProblem? Problem = null);

/// <summary>The C++ tools found, and what to say about those that weren't (ADR 0191).</summary>
internal sealed record FoundCppTools(FoundTool Compiler, FoundTool CMake, FoundTool Ninja, FoundTool Clang, string Environment, string Libclang)
{
    /// <summary>Whether everything's there: Clang only counts <paramref name="withClang"/>, for C++ with something exposed to C#.</summary>
    public bool Ready(bool withClang) => !Wrong(withClang).Any();

    private IEnumerable<(string Name, FoundTool Tool)> Wrong(bool withClang)
    {
        IEnumerable<(string Name, FoundTool Tool)> tools = [("compiler", Compiler), ("CMake", CMake), ("Ninja", Ninja)];
        if (withClang)
        {
            tools = tools.Append(("Clang", Clang));
        }
        return tools.Where(tool => tool.Tool.Problem is not null);
    }

    /// <summary>How many aren't there.</summary>
    public int Count(bool withClang) => Wrong(withClang).Count();

    /// <summary>What's wrong, for the Log: "CMake wasn't found".</summary>
    public string Problem(bool withClang) => Say(withClang, inWindow: false);

    private string Say(bool withClang, bool inWindow)
    {
        (string Name, FoundTool Tool)[] wrong = [.. Wrong(withClang)];
        List<string> parts = [];
        string[] missing = [.. wrong.Where(tool => tool.Tool.Problem == ToolProblem.Missing).Select(tool => Installed(tool.Name))];
        if (missing.Length > 0)
        {
            parts.Add($"{And(missing)} {(missing.Length > 1 || missing[0].EndsWith("tools", StringComparison.Ordinal) ? "weren't" : "wasn't")} found");
        }
        (string Name, FoundTool Tool)[] elsewhere = [.. wrong.Where(tool => tool.Tool.Problem == ToolProblem.NotThere)];
        if (elsewhere.Length > 0)
        {
            parts.Add(And([.. elsewhere.Select(tool => $"{(tool.Name == "compiler" ? "the compiler" : tool.Name)} isn't at {tool.Tool.Path}")]) +
                      $", where Editor Settings says {(elsewhere.Length > 1 ? "they are" : "it is")}");
        }
        if (Compiler.Problem == ToolProblem.NotCl)
        {
            parts.Add($"the compiler in Editor Settings{(inWindow ? $", {Compiler.Path}," : "")} isn't Visual Studio's cl.exe");
        }
        if (withClang && Clang.Problem == ToolProblem.NoLibclang)
        {
            parts.Add($"libclang wasn't found beside {Clang.Path}");
        }
        return string.Join(", and ", parts);
    }

    /// <summary>The window's text when a project opens, <paramref name="without"/> being what won't run: "Glow", "the game's own C++".</summary>
    public string Message(bool withClang, IReadOnlyList<string> without)
    {
        string problem = Say(withClang, inWindow: true);
        string[] missing = [.. Wrong(withClang).Where(tool => tool.Tool.Problem == ToolProblem.Missing).Select(tool => tool.Name)];
        string[] wrong = [.. Wrong(withClang).Where(tool => tool.Tool.Problem is ToolProblem.NotThere or ToolProblem.NotCl)
            .Select(tool => tool.Name == "compiler" ? "the compiler" : tool.Name)];
        bool libclang = withClang && Clang.Problem == ToolProblem.NoLibclang;
        string install = (missing.Length, libclang) switch
        {
            (0, true) => "Install libclang",
            (0, false) => "",
            (1, false) => missing[0] == "compiler"
                ? (CppTools.OnWindows ? "Install them, or set where the compiler is" : "Install one, or set where it is")
                : $"Install {missing[0]}, or set where it is",
            _ when wrong.Length == 0 => "Install them, or set where they are",
            _ => $"Install {And([.. missing.Select(Installed), .. libclang ? ["libclang"] : (string[])[]])}, or set where they are",
        };
        string next = wrong.Length == 0
            ? install + (missing.Length > 0 ? " in Editor Settings" : "")
            : install.Length > 0
                ? $"{install}, and correct {And(wrong)} in Editor Settings"
                : $"Correct {(wrong.Length > 1 ? "them" : "it")} in Editor Settings";
        if (!problem.StartsWith("libclang", StringComparison.Ordinal))
        {
            problem = char.ToUpperInvariant(problem[0]) + problem[1..];
        }
        return $"{problem}, so this project's C++ can't be built.\n" +
               $"Without it, {And(without)} won't run.\n\n{next}, then open the project again.";
    }

    // A missing tool, as what to install.
    private static string Installed(string name) =>
        name != "compiler" ? name : CppTools.OnWindows ? "Visual Studio's C++ build tools" : "a C++ compiler";

    internal static string And(IReadOnlyList<string> names) =>
        names.Count < 2 ? string.Concat(names) : $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}";
}
