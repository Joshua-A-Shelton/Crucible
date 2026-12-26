using Crucible.Assets;

namespace Crucible.Editor.Tests;

// Building a project's native module (ADR 0074): the CMake project the editor
// writes, with the bindings only when a header exposes something, and the
// compilers' errors read back with their file, line, and column. A real
// build, loaded and played, is launcher.jit.native.
public class NativeBuildTests
{
    private static readonly ModuleToolkit _toolkit = new("/usr/bin/cmake", "/usr/bin/ninja", "/usr/bin/c++", "",
        "Debug", ["/engine/include", "/slag/include"], ["SLAG_BACKEND_VULKAN"], ["-fno-exceptions", "-fno-rtti"],
        "/engine/Crucible.Core.so", "/engine/include/crucible", "/usr/bin/dotnet", "/tools/Crucible.BindGen.dll",
        "/usr/lib/libclang.so", "/usr/bin/clang");

    [Test]
    public async Task TheGeneratedProjectBuildsTheNativeFolderAgainstTheCore()
    {
        string folder = Path.Combine(Path.GetTempPath(), "crucible-native-" + Guid.NewGuid().ToString("N"));
        try
        {
            Project project = Project.Create(folder, "Tiny Game");
            NativeBuilder builder = new(project, Path.Combine(folder, "missing.json"));
            await Assert.That(builder.LibraryName).IsEqualTo("TinyGame.Core");
            await Assert.That(Path.GetFileName(builder.OutputPath)).IsEqualTo("TinyGame.Core" + NativeBuilder.LibraryExtension);
            await Assert.That(builder.HasCode).IsFalse();
            await Assert.That(builder.ReadToolkit()).IsNull();
            GameBuild missing = builder.BuildNow();
            await Assert.That(missing.Succeeded).IsFalse();
            await Assert.That(missing.Errors[0].Message).Contains("no module toolkit");

            Directory.CreateDirectory(project.NativeFolder);
            File.WriteAllText(Path.Combine(project.NativeFolder, "Tiny.cpp"), "int tiny() { return 1; }\n");
            await Assert.That(builder.HasCode).IsTrue();
            string text = builder.ProjectText(_toolkit);
            await Assert.That(text).Contains("add_library(TinyGame.Core SHARED ${sources})");
            await Assert.That(text).Contains("\"/engine/Crucible.Core.so\"");
            await Assert.That(text).Contains("\"/slag/include\"");
            await Assert.That(text).Contains("SLAG_BACKEND_VULKAN");
            await Assert.That(text).Contains("-fno-exceptions -fno-rtti");
            await Assert.That(text).DoesNotContain("Crucible.BindGen.dll"); // nothing exposed

            File.WriteAllText(Path.Combine(project.NativeFolder, "Tiny.h"),
                "#include <crucible/Expose.h>\nnamespace tinyGame { CRUCIBLE_EXPOSE int tiny(); }\n");
            text = builder.ProjectText(_toolkit);
            await Assert.That(text).Contains("Crucible.BindGen.dll");
            await Assert.That(text).Contains("--root-namespace tinyGame");
            await Assert.That(text).Contains("--library TinyGame.Core");
            await Assert.That(text).Contains("--interop-namespace TinyGame.Interop");
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    private const string Again = ", then open the project again.";

    // What's said of tools that aren't there (ADR 0191), as the owner worded it.
    [Test]
    public async Task MissingToolsAreSaid()
    {
        bool windows = OperatingSystem.IsWindows();
        FoundTool here = new("/usr/bin/tool"), missing = new("", ToolProblem.Missing), cmakeSet = new("/opt/cmake", ToolProblem.NotThere),
            ninjaSet = new("/opt/ninja", ToolProblem.NotThere), clangAlone = new("/usr/bin/clang", ToolProblem.NoLibclang);

        FoundCppTools all = new(here, here, here, here, "", "");
        await Assert.That(all.Ready(withClang: true)).IsTrue();
        FoundCppTools noClang = all with { Clang = missing };
        await Assert.That(noClang.Ready(withClang: false)).IsTrue();
        await Assert.That(noClang.Problem(withClang: true)).IsEqualTo("Clang wasn't found");
        await Assert.That((all with { CMake = missing }).Message(true, ["Glow", "the game's own C++"])).IsEqualTo(
            "CMake wasn't found, so this project's C++ can't be built.\nWithout it, Glow and the game's own C++ won't run.\n\n" +
            "Install CMake, or set where it is in Editor Settings" + Again);
        await Assert.That((all with { CMake = missing, Ninja = missing, Clang = missing }).Message(true, ["Glow"])).IsEqualTo(
            "CMake, Ninja and Clang weren't found, so this project's C++ can't be built.\nWithout it, Glow won't run.\n\n" +
            "Install them, or set where they are in Editor Settings" + Again);
        FoundCppTools noCompiler = all with { Compiler = missing };
        await Assert.That(noCompiler.Problem(false)).IsEqualTo(windows ? "Visual Studio's C++ build tools weren't found" : "a C++ compiler wasn't found");
        await Assert.That(noCompiler.Message(false, ["Glow"])).EndsWith(windows
            ? "Install them, or set where the compiler is in Editor Settings" + Again
            : "Install one, or set where it is in Editor Settings" + Again);
        await Assert.That((all with { CMake = cmakeSet, Clang = missing }).Message(true, ["Glow"])).IsEqualTo(
            "Clang wasn't found, and CMake isn't at /opt/cmake, where Editor Settings says it is, so this project's C++ can't be built.\n" +
            "Without it, Glow won't run.\n\nInstall Clang, or set where it is, and correct CMake in Editor Settings" + Again);
        await Assert.That((all with { CMake = cmakeSet, Ninja = ninjaSet }).Message(true, ["Glow"])).IsEqualTo(
            "CMake isn't at /opt/cmake and Ninja isn't at /opt/ninja, where Editor Settings says they are, so this project's C++ can't be built.\n" +
            "Without it, Glow won't run.\n\nCorrect them in Editor Settings" + Again);
        await Assert.That((all with { Clang = clangAlone }).Message(true, ["Glow"])).IsEqualTo(
            "libclang wasn't found beside /usr/bin/clang, so this project's C++ can't be built.\nWithout it, Glow won't run.\n\n" +
            "Install libclang" + Again);
        FoundCppTools notCl = all with { Compiler = new("C:/LLVM/bin/clang++.exe", ToolProblem.NotCl) };
        await Assert.That(notCl.Problem(false)).IsEqualTo("the compiler in Editor Settings isn't Visual Studio's cl.exe");
        await Assert.That(notCl.Message(false, ["Glow"])).IsEqualTo(
            "The compiler in Editor Settings, C:/LLVM/bin/clang++.exe, isn't Visual Studio's cl.exe, so this project's C++ can't be built.\n" +
            "Without it, Glow won't run.\n\nCorrect it in Editor Settings" + Again);
    }

    [Test]
    public async Task ErrorsAreReadFromEachCompiler()
    {
        const string output = """
            /home/me/Game/Native/Bob.cpp:12:5: error: expected ';' before '}' token
            /home/me/Game/Native/Bob.cpp:3:1: warning: unused variable
            C:\Game\Native\Bob.cpp(7,9): error C2065: 'x': undeclared identifier
            C:\Game\Native\Bob.cpp(9): error C2059: syntax error: '}'
            /home/me/Game/Native/Bob.h:2:10: fatal error: missing.h: No such file or directory
            """;
        BuildError[] errors = [.. NativeBuilder.Errors(output)];
        await Assert.That(errors.Length).IsEqualTo(4);
        await Assert.That(errors[0].ToString()).IsEqualTo("/home/me/Game/Native/Bob.cpp(12,5): expected ';' before '}' token");
        await Assert.That(errors[1].ToString()).IsEqualTo("C:\\Game\\Native\\Bob.cpp(7,9): C2065: 'x': undeclared identifier");
        await Assert.That(errors[2].ToString()).IsEqualTo("C:\\Game\\Native\\Bob.cpp(9,0): C2059: syntax error: '}'"); // MSVC: no column
        await Assert.That(errors[3].Line).IsEqualTo(2);
    }

    [Test]
    public async Task TheToolkitIsBesideTheEditor()
    {
        await Assert.That(NativeBuilder.ToolkitBeside(Path.Combine("bin", "CrucibleEditor")))
            .IsEqualTo(Path.Combine("bin", "CrucibleModule.json"));
    }
}
