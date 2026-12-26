using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Crucible.Assets;

namespace Crucible.Editor;

/// <summary>
/// Makes a project's package (ADR 0100, 0101): a folder a player runs as it
/// is, for the platform the editor runs on. For a JIT game: at its top, the
/// launcher renamed after the game and the engine's core library (on
/// Windows also .NET's nethost and the Agility SDK's D3D12Core); in Data,
/// the game's assembly with its own .NET runtime and the engine's
/// assemblies, ReadyToRun unless the build settings say not, the game's C++
/// module if it has one, and Game.crpak. For a NativeAOT game: one
/// executable holding the launcher, the core, the engine, the game, and its
/// C++ module, and Data/Game.crpak (and D3D12Core on Windows). A Shipping
/// package (ADR 0103) is made from the shipping preset's build, its game
/// compiled with information messages out; a Development one from the
/// editor's own build. On macOS (ADR 0181) all of that is in an app bundle's
/// Contents/Resources, but for the executable in its Contents/MacOS; the
/// package folder holds the bundle, which is ad-hoc signed.
/// </summary>
/// <remarks>
/// The package is made in a folder beside the target and moved into place
/// once whole, so a failed build leaves the last package as it was. A
/// target that isn't empty and has no Data folder isn't a package, and is
/// never replaced.
/// </remarks>
internal sealed class Packager(Project project, GameBuilder editorBuilder, NativeBuilder? editorNative,
    Func<string, CookResult?> cook, Action<string> log, AssetDatabase? database = null)
{
    // The builders and the build they package from: the editor's, or the
    // shipping preset's for a Shipping package.
    private GameBuilder _builder = editorBuilder;
    private NativeBuilder? _native = editorNative;
    // Every module with code, in the order they load: plugins' then the game's (ADR 0137).
    private IReadOnlyList<NativeBuilder> _modules = [];

    /// <summary>A JIT package's modules, in load order, one file name a line (Data/Modules.txt; ADR 0137).</summary>
    public const string ModuleListFile = "Modules.txt";

    /// <summary>This machine's Steamworks SDK (ADR 0145), from the editor's settings; null if it isn't set.</summary>
    public string? SteamworksSdk { get; init; }

    // A game on Steam (ADR 0145): an app ID, and the official Steam plugin used.
    private bool OnSteam => project.Build.SteamAppId != 0 && project.PluginNamed("Steam") is { IsOfficial: true };

    /// <summary>The SDK's steam_api library for this platform: what a package of a game on Steam gets beside it.</summary>
    public static string SteamLibrary(string sdk) => OperatingSystem.IsWindows()
        ? Path.Combine(sdk, "redistributable_bin", "win64", "steam_api64.dll")
        : OperatingSystem.IsMacOS()
        ? Path.Combine(sdk, "redistributable_bin", "osx", "libsteam_api.dylib")
        : Path.Combine(sdk, "redistributable_bin", "linux64", "libsteam_api.so");

    /// <summary>Why an SDK folder can't give a package steam_api; null when it can.</summary>
    public static string? SteamLibraryProblem(string? sdk) =>
        sdk is not { Length: > 0 } ? "Set the Steamworks SDK's folder (Valve's download, unzipped): packages need its steam_api library."
        : !File.Exists(SteamLibrary(sdk)) ? $"{sdk} isn't a Steamworks SDK: it has no {Path.GetRelativePath(sdk, SteamLibrary(sdk)).Replace('\\', '/')}."
        : null;

    /// <summary>Steam Input's in-game actions file for an app (ADR 0145), as Steam names it.</summary>
    public static string SteamInputActionsFile(uint app) => $"game_actions_{app}.vdf";

    // Why there's no building it for want of a C++ tool (ADR 0191), or null.
    private string? ToolProblem(bool aot)
    {
        CppTools.InUse.Forget();
        FoundCppTools tools = CppTools.InUse.Find();
        NativeModule[] lacking = [.. _modules.Where(module => module.ToolProblem is not null).Select(module => module.Module)];
        if (lacking.Length > 0)
        {
            return $"{tools.Problem(lacking.Any(module => module.ExposedHeaders().Any()))}, and " +
                   $"{FoundCppTools.And([.. lacking.Select(module => module.Plugin ?? "the game")])} {(lacking.Length > 1 ? "have" : "has")} C++ code";
        }
        if (!aot || tools.Ready(withClang: false))
        {
            return null;
        }
        return $"{tools.Problem(withClang: false)}, and NativeAOT packages need {(tools.Count(withClang: false) > 1 ? "them" : "it")}";
    }

    public PackageResult Package(string folder)
    {
        List<string> errors = [];
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any() &&
            !Directory.Exists(Path.Combine(Project.PackageRoot(folder, Project.ThisPlatform), "Data")))
        {
            return Failed($"{folder} isn't empty and isn't a package, so it's not replaced");
        }
        if (_native?.ReadToolkit() is not { } editorToolkit)
        {
            return Failed("the module toolkit isn't beside the editor (CrucibleModule.json): the engine's build writes it");
        }
        if (OnSteam && SteamLibraryProblem(SteamworksSdk) is { } steam)
        {
            return Failed($"the game is on Steam (app ID {project.Build.SteamAppId}): {steam}");
        }
        if (OperatingSystem.IsMacOS() && BundleIdentifierProblem(project.Build.BundleIdentifier) is { } identifier)
        {
            return Failed(identifier);
        }
        ModuleToolkit toolkit = editorToolkit;
        _modules = NativeBuilder.ModulesOf(project, NativeBuilder.ToolkitBeside(Environment.ProcessPath ?? ""));
        if (project.Build.Configuration == PackageConfiguration.Shipping)
        {
            string shipping = editorToolkit.ShippingToolkit;
            _native = new NativeBuilder(project, shipping, "Shipping");
            _modules = NativeBuilder.ModulesOf(project, shipping, "Shipping");
            if (!File.Exists(shipping) || _native.ReadToolkit() is not { Shipping: true } shippingToolkit)
            {
                string preset = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(shipping))))!;
                return Failed($"a Shipping package comes from the shipping preset's build, which isn't at {preset}: " +
                              "build it (cmake --preset shipping, then cmake --build --preset shipping), or choose Development");
            }
            toolkit = shippingToolkit;
            _builder = new GameBuilder(project, Path.Combine(toolkit.EngineDirectory, "Crucible.Engine.dll"));
        }
        bool aot = project.Build.Runtime == PackageRuntime.NativeAot;
        if (ToolProblem(aot) is { } tools)
        {
            return Failed(tools);
        }
        string launcher = toolkit.Launcher;
        string core = toolkit.CoreRuntime;
        if (!aot && (!File.Exists(launcher) || !File.Exists(core)))
        {
            return Failed($"the game launcher or the engine's core isn't where its build put it ({launcher}, {core})");
        }

        string staging = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + ".building";
        DeleteFolder(staging);
        // Where the files go, Data among them: the package's folder, or its app bundle's Contents/Resources.
        string root = Project.PackageRoot(staging, Project.ThisPlatform, project.AppBundleName);
        string data = Path.Combine(root, "Data");
        Directory.CreateDirectory(data);
        try
        {
            // The C++ modules first: the C# compiles their bindings (ADR 0074, 0137).
            foreach (NativeBuilder module in _modules)
            {
                log($"Building {module.LibraryName}…");
                GameBuild built = module.BuildNow();
                if (!built.Succeeded)
                {
                    return Failed([.. built.Errors.Select(error => error.ToString())]);
                }
            }

            CookResult? cooked = cook(data);
            if (cooked is not { Succeeded: true })
            {
                return Failed([.. cooked?.Errors ?? ["the cook failed"]]);
            }

            string executablePath = Project.PackageExecutable(staging, Project.ThisPlatform, _builder.AssemblyName, project.AppBundleName);
            string executable = Path.GetFileName(executablePath);
            Directory.CreateDirectory(Path.GetDirectoryName(executablePath)!);
            if (aot)
            {
                if (LinkAot(executablePath) is { } problems)
                {
                    return Failed(problems);
                }
            }
            else
            {
                log($"Publishing {_builder.AssemblyName} with .NET{(project.Build.ReadyToRun ? ", ReadyToRun" : "")}…");
                GameBuild published = _builder.Publish(data, project.Build.ReadyToRun);
                if (!published.Succeeded)
                {
                    return Failed([.. published.Errors.Select(error => error.ToString())]);
                }
            }

            if (!aot && _modules.Count > 0)
            {
                // The modules beside the game, and the order they load in (ADR 0137).
                foreach (NativeBuilder module in _modules)
                {
                    File.Copy(module.OutputPath, Path.Combine(data, module.LibraryName + NativeBuilder.LibraryExtension));
                }
                File.WriteAllLines(Path.Combine(data, ModuleListFile), _modules.Select(module => module.LibraryName + NativeBuilder.LibraryExtension));
            }
            if (!aot)
            {
                File.Copy(launcher, executablePath);
                File.Copy(core, Path.Combine(root, Path.GetFileName(core)));
            }
            if (OnSteam && WriteSteam(staging, root) is { } steamProblem)
            {
                return Failed(steamProblem);
            }
            // Its icon (ADR 0140): the window's, the executable's, the desktop's.
            if (WriteIcons(root, executable) is { } iconProblem)
            {
                log(iconProblem);
            }
            if (OperatingSystem.IsWindows())
            {
                UseWindowsSubsystem(executablePath);
            }
            if (OperatingSystem.IsWindows())
            {
                // The JIT launcher's nethost, and the Agility SDK's runtime,
                // which D3D12 loads from D3D12 beside the executable; its
                // debug layer stays out of packages.
                string beside = Path.GetDirectoryName(launcher)!;
                if (!aot)
                {
                    File.Copy(Path.Combine(beside, "nethost.dll"), Path.Combine(staging, "nethost.dll"));
                }
                string agility = Path.Combine(beside, "D3D12", "D3D12Core.dll");
                if (File.Exists(agility))
                {
                    Directory.CreateDirectory(Path.Combine(staging, "D3D12"));
                    File.Copy(agility, Path.Combine(staging, "D3D12", "D3D12Core.dll"));
                }
            }
            if (OperatingSystem.IsMacOS() && FinishAppBundle(Path.Combine(staging, project.AppBundleName), executable) is { } bundleProblem)
            {
                return Failed(bundleProblem);
            }

            long size = Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length);
            DeleteFolder(folder);
            Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
            Directory.Move(staging, folder);
            return new PackageResult(true, folder, [], cooked, size);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Failed(exception.Message);
        }
        finally
        {
            DeleteFolder(staging);
        }

        PackageResult Failed(params string[] problems)
        {
            errors.AddRange(problems);
            return new PackageResult(false, folder, errors, null, 0);
        }
    }

    // NativeAOT (ADR 0101): the game and engine compiled into a static
    // library, then linked with the launcher, the core, and the game's C++
    // module into the executable, copied to `executable` without its debug
    // information, which stays in the Cache. The problems, if it failed.
    private string[]? LinkAot(string executable)
    {
        if (_native is null || _native.ReadToolkit() is not { } toolkit)
        {
            return ["the module toolkit isn't beside the editor (CrucibleModule.json)"];
        }
        log($"Compiling {_builder.AssemblyName} with NativeAOT…");
        GameBuild compiled = _builder.PublishAot([.. _modules.Select(module => module.LibraryName)], toolkit.AotInstructionSet);
        if (!compiled.Succeeded)
        {
            return [.. compiled.Errors.Select(error => error.ToString())];
        }
        log($"Linking {Path.GetFileName(executable)}…");
        GameBuild linked = _native.LinkAot(_builder.AssemblyName, compiled.Assembly!, _builder.AotLinkInputs,
            [.. _modules.Select(module => module.Module)]);
        if (!linked.Succeeded)
        {
            return [.. linked.Errors.Select(error => error.ToString())];
        }
        File.Copy(linked.Assembly!, executable);
        return null;
    }

    // A game opens no console window (ADR 0100): the launcher is linked as a
    // console program, which suits the editor's runs, so a package's copy is
    // marked a GUI one, the PE header's Subsystem field, as editbin
    // /SUBSYSTEM:WINDOWS would. Its entry point stays the same, and output
    // still reaches whatever a parent redirects it to.
    internal static void UseWindowsSubsystem(string executable)
    {
        const ushort windowsGui = 2;
        using FileStream file = new(executable, FileMode.Open, FileAccess.ReadWrite);
        Span<byte> header = stackalloc byte[4];
        file.Position = 0x3C; // e_lfanew: where the PE header starts
        file.ReadExactly(header);
        // "PE\0\0", the file header (20 bytes), then the optional header,
        // whose Subsystem is at 68 in PE32 and PE32+ alike.
        long start = BitConverter.ToUInt32(header);
        file.Position = start;
        file.ReadExactly(header);
        if (!header.SequenceEqual("PE\0\0"u8))
        {
            throw new IOException($"{executable} isn't a Windows executable");
        }
        file.Position = start + 4 + 20 + 68;
        BitConverter.TryWriteBytes(header, windowsGui);
        file.Write(header[..2]);
    }

    // Steam (ADR 0145): its library with the package's files (in `root`); in a
    // Development package, steam_appid.txt, so it runs under Steam without
    // starting through it; and Steam Input's in-game actions, from the
    // input asset, in SteamInput/ to upload, in the package's folder
    // (`staging`), outside a macOS app bundle. Null if all's well.
    private string? WriteSteam(string staging, string root)
    {
        string library = SteamLibrary(SteamworksSdk!);
        File.Copy(library, Path.Combine(root, Path.GetFileName(library)));
        if (project.Build.Configuration == PackageConfiguration.Development)
        {
            File.WriteAllText(Path.Combine(root, "steam_appid.txt"),
                project.Build.SteamAppId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        if (project.Input.IsNone)
        {
            return null;
        }
        if (database?.Find(project.Input) is not { } input || !File.Exists(project.FileOf(input.Path)))
        {
            return $"the project's input actions ({project.Input}) aren't an asset, so Steam Input's actions can't be written";
        }
        try
        {
            string text = SteamInputActions.Write(File.ReadAllBytes(project.FileOf(input.Path)), project.Name);
            Directory.CreateDirectory(Path.Combine(staging, "SteamInput"));
            File.WriteAllText(Path.Combine(staging, "SteamInput", SteamInputActionsFile(project.Build.SteamAppId)), text);
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or InvalidDataException)
        {
            return $"Steam Input's actions can't be written from {input.Path}: {exception.Message}";
        }
        return null;
    }

    private static void DeleteFolder(string folder)
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }
    /// <summary>A package's icon file in Data, which the launcher gives its windows (ADR 0140).</summary>
    public const string IconFile = "Icon.png";

    // The game's icon (Build Settings' image, else Crucible's beside the
    // editor) as the windows' (Data/Icon.png), the executable's on Windows,
    // on Linux a PNG and a desktop entry beside the executable, and on macOS
    // the app bundle's. `root` holds the package's files. A
    // problem, said but not failing the package: it runs without an icon.
    private string? WriteIcons(string root, string executable)
    {
        string beside = Hosting.ApplicationFolder.Current;
        byte[]? png = null, ico = null, icns = null;
        string? problem = null;
        if (!project.Build.Icon.IsNone)
        {
            string? source = database?.Find(project.Build.Icon) is { } entry ? project.FileOf(entry.Path) : null;
            if (source is not null && File.Exists(source) && IconFiles.Make(File.ReadAllBytes(source)) is var (made, madeIco))
            {
                (png, ico) = (made, madeIco);
                icns = OperatingSystem.IsMacOS() ? IconFiles.MakeIcns(File.ReadAllBytes(source)) : null;
            }
            else
            {
                problem = $"The game's icon ({source ?? project.Build.Icon.ToString()}) can't be read: the package has Crucible's";
            }
        }
        string crucible = Path.Combine(beside, "Crucible.png"), crucibleIco = Path.Combine(beside, "Crucible.ico");
        string crucibleIcns = Path.Combine(beside, "Crucible.icns");
        bool own = png is not null;
        png ??= File.Exists(crucible) ? File.ReadAllBytes(crucible) : null;
        ico ??= File.Exists(crucibleIco) ? File.ReadAllBytes(crucibleIco) : null;
        icns ??= !own && File.Exists(crucibleIcns) ? File.ReadAllBytes(crucibleIcns) : null;
        if (png is null)
        {
            return problem ?? $"No icon: Crucible.png isn't beside the editor ({beside})";
        }
        File.WriteAllBytes(Path.Combine(root, "Data", IconFile), png);
        string name = Path.GetFileNameWithoutExtension(executable);
        if (OperatingSystem.IsWindows())
        {
            if (ico is null || !SetExecutableIcon(Path.Combine(root, executable), ico))
            {
                problem ??= $"{executable}'s icon can't be written";
            }
        }
        else if (OperatingSystem.IsLinux())
        {
            File.WriteAllBytes(Path.Combine(root, name + ".png"), png);
            File.WriteAllText(Path.Combine(root, name + ".desktop"), DesktopEntry(name, FinalFolderOf(root)));
        }
        else if (OperatingSystem.IsMacOS())
        {
            if (icns is null)
            {
                problem ??= "The app bundle has no icon: Crucible.icns isn't beside the editor";
            }
            else
            {
                File.WriteAllBytes(Path.Combine(root, AppIconFile), icns); // Contents/Resources, where macOS looks
            }
        }
        return problem;
    }

    /// <summary>A macOS app bundle's icon in its Contents/Resources (ADR 0181), as its Info.plist names it.</summary>
    public const string AppIconFile = "AppIcon.icns";

    /// <summary>A bundle identifier when Build Settings has none (ADR 0181): com.example.&lt;the executable&gt;, '_' made '-' as identifiers allow.</summary>
    public static string DefaultBundleIdentifier(string executable) => "com.example." + executable.Replace('_', '-');

    /// <summary>
    /// Why a bundle identifier can't be one (ADR 0181), null when it can, or
    /// is empty (the default's used): Apple allows letters, digits, '-' and
    /// '.', and the parts between dots can't be empty.
    /// </summary>
    public static string? BundleIdentifierProblem(string identifier) =>
        identifier.Length == 0 || identifier.Split('.').All(part => part.Length > 0 && part.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            ? null
            : $"\"{identifier}\" isn't a bundle identifier: reverse DNS like com.studio.mygame, of letters, digits, '-' and '.'.";

    // macOS (ADR 0181): the app bundle's Info.plist, then its ad-hoc
    // signature. The problem, if it failed.
    private string? FinishAppBundle(string app, string executable)
    {
        string identifier = project.Build.BundleIdentifier is { Length: > 0 } own ? own : DefaultBundleIdentifier(_builder.AssemblyName);
        File.WriteAllText(Path.Combine(app, "Contents", "Info.plist"),
            InfoPlist(executable, identifier, project.Name, project.Build.Version, "public.app-category.games"));
        log($"Signing {Path.GetFileName(app)} (ad hoc)…");
        return SignAdHoc(app);
    }

    /// <summary>
    /// A macOS app bundle's Info.plist (ADR 0181): its executable, bundle
    /// identifier, name, version, category, and icon (<see cref="AppIconFile"/>),
    /// on macOS 26 or later (Crucible's, as Slag's).
    /// </summary>
    internal static string InfoPlist(string executable, string identifier, string name, string version, string category)
    {
        static string Escape(string text) => System.Security.SecurityElement.Escape(text)!;
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>
                <key>CFBundleDevelopmentRegion</key>
                <string>en</string>
                <key>CFBundleDisplayName</key>
                <string>{Escape(name)}</string>
                <key>CFBundleExecutable</key>
                <string>{Escape(executable)}</string>
                <key>CFBundleIconFile</key>
                <string>{Path.GetFileNameWithoutExtension(AppIconFile)}</string>
                <key>CFBundleIdentifier</key>
                <string>{Escape(identifier)}</string>
                <key>CFBundleInfoDictionaryVersion</key>
                <string>6.0</string>
                <key>CFBundleName</key>
                <string>{Escape(name)}</string>
                <key>CFBundlePackageType</key>
                <string>APPL</string>
                <key>CFBundleShortVersionString</key>
                <string>{Escape(version)}</string>
                <key>CFBundleVersion</key>
                <string>{Escape(version)}</string>
                <key>LSApplicationCategoryType</key>
                <string>{Escape(category)}</string>
                <key>LSMinimumSystemVersion</key>
                <string>26.0</string>
                <key>NSHighResolutionCapable</key>
                <true/>
            </dict>
            </plist>

            """;
    }

    /// <summary>
    /// Signs a macOS app bundle ad hoc (ADR 0181): each library in its
    /// Contents/Resources, then the bundle, which signs its executable and
    /// seals the rest (the assemblies, Data) as its resources. Ad hoc, a
    /// bundle runs where it was made and, once allowed, on test Macs;
    /// Developer ID comes when a game ships. The problem, if codesign failed.
    /// </summary>
    internal static string? SignAdHoc(string app)
    {
        string resources = Path.Combine(app, "Contents", "Resources");
        string[] code = [.. Directory.EnumerateFiles(resources, "*", SearchOption.AllDirectories).Where(IsMachOCode).Order(StringComparer.Ordinal)];
        foreach (string[] paths in (string[][])[code, [app]])
        {
            if (paths.Length == 0)
            {
                continue;
            }
            ProcessStartInfo start = new("codesign") { RedirectStandardError = true, RedirectStandardOutput = true };
            foreach (string argument in (string[])["--force", "--sign", "-", "--timestamp=none", .. paths])
            {
                start.ArgumentList.Add(argument);
            }
            try
            {
                using Process process = Process.Start(start)!;
                Task<string> output = process.StandardOutput.ReadToEndAsync();
                string error = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0)
                {
                    // Without its note on every file it signed again, which would bury the reason.
                    IEnumerable<string> reason = (error + output.Result).Split('\n')
                        .Where(line => line.Trim().Length > 0 && !line.EndsWith(": replacing existing signature", StringComparison.Ordinal));
                    return $"signing {Path.GetFileName(app)} failed ({process.ExitCode}): {string.Join('\n', reason)}";
                }
            }
            catch (System.ComponentModel.Win32Exception exception)
            {
                return $"codesign can't be run ({exception.Message}): it comes with Xcode's command line tools (xcode-select --install)";
            }
        }
        return null;
    }

    /// <summary>
    /// Whether a file is code codesign signs (ADR 0181): a Mach-O executable,
    /// library, or loadable bundle, or a universal binary; not object files
    /// or anything else.
    /// </summary>
    internal static bool IsMachOCode(string file)
    {
        Span<byte> header = stackalloc byte[16];
        try
        {
            using FileStream stream = File.OpenRead(file);
            if (stream.Read(header) < header.Length)
            {
                return false;
            }
        }
        catch (IOException)
        {
            return false;
        }
        const uint thin = 0xFEEDFACF, universal = 0xCAFEBABE;
        const uint execute = 2, dylib = 6, bundle = 8;
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) == thin)
        {
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(header[12..]);
            return type is execute or dylib or bundle;
        }
        // A universal binary's header is big-endian, its architecture count
        // small; a Java class file's magic is the same, its version after it.
        return BinaryPrimitives.ReadUInt32BigEndian(header) == universal && BinaryPrimitives.ReadUInt32BigEndian(header[4..]) is > 0 and < 20;
    }

    // The folder a staging folder becomes once it's moved into place.
    private static string FinalFolderOf(string staging) =>
        Path.GetFullPath(staging.EndsWith(".building", StringComparison.Ordinal) ? staging[..^".building".Length] : staging);

    /// <summary>
    /// A Linux desktop entry for a package (ADR 0140): its executable and its
    /// icon by their paths where it was made. An installer that moves the
    /// package writes them again; copied into ~/.local/share/applications, the
    /// desktop lists the game and shows its icon. Linux's, so its paths are
    /// joined with '/' wherever it's made.
    /// </summary>
    internal static string DesktopEntry(string name, string folder) => $"""
        [Desktop Entry]
        Type=Application
        Name={name}
        Exec="{folder}/{name}"
        Path={folder}
        Icon={folder}/{name}.png
        Terminal=false
        Categories=Game;
        StartupWMClass={name}

        """;

    /// <summary>
    /// Writes an ICO's images into a Windows executable as its icon (ADR
    /// 0140): group 1, which Windows shows for the file, replacing the
    /// launcher's own (CrucibleIcons.rc writes the same IDs, language
    /// neutral). False if it can't.
    /// </summary>
    internal static bool SetExecutableIcon(string executable, byte[] ico)
    {
        if (!OperatingSystem.IsWindows() || ico.Length < 6)
        {
            return false;
        }
        int count = BitConverter.ToUInt16(ico, 4);
        nint update = BeginUpdateResourceW(executable, false);
        if (update == 0)
        {
            return false;
        }
        bool written = true;
        using MemoryStream group = new();
        using (BinaryWriter writer = new(group, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)count);
            for (int i = 0; i < count && written; ++i)
            {
                int entry = 6 + 16 * i;
                int size = BitConverter.ToInt32(ico, entry + 8), offset = BitConverter.ToInt32(ico, entry + 12);
                if (offset < 0 || size <= 0 || offset + size > ico.Length)
                {
                    written = false;
                    break;
                }
                byte[] image = ico.AsSpan(offset, size).ToArray();
                written = UpdateResourceW(update, RtIcon, i + 1, 0, image, (uint)image.Length);
                writer.Write(ico, entry, 12); // width, height, colours, reserved, planes, bits, size
                writer.Write((ushort)(i + 1));
            }
        }
        byte[] directory = group.ToArray();
        written = written && UpdateResourceW(update, RtGroupIcon, 1, 0, directory, (uint)directory.Length);
        return EndUpdateResourceW(update, !written) && written;
    }

    private const nint RtIcon = 3, RtGroupIcon = 14;

    // The editor runs on the JIT (ADR 0016), where these marshal as they are.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint BeginUpdateResourceW(string fileName, bool deleteExisting);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateResourceW(nint update, nint type, nint name, ushort language, byte[] data, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool EndUpdateResourceW(nint update, bool discard);
}

/// <summary>A finished build: whether it succeeded, where, its problems, its cook, and the package's size in bytes.</summary>
public sealed record PackageResult(bool Succeeded, string Folder, IReadOnlyList<string> Errors, CookResult? Cook, long Size);
