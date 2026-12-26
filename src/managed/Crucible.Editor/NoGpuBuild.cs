using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Crucible.Assets;
using Crucible.Hosting;

[assembly: NoGpuEntry(typeof(Crucible.Editor.NoGpuBuild))]

namespace Crucible.Editor;

/// <summary>
/// The editor's <c>--build</c> without a GPU (ADR 0146): run with
/// <c>--no-gpu --project &lt;file&gt; --build &lt;folder&gt;</c>, it builds the
/// project's package as Build does and exits, never starting the renderer
/// or opening a window: the plugins' importers loaded, the assets imported,
/// the code built, cooked, and packaged. So a machine with no GPU Slag can
/// use (WSL, a server) builds its platform's packages. Exits 0 if the
/// package was built, 1 if not, its problems logged. With
/// <c>--game-arg identify=1</c> it only prints this Crucible's build and
/// platform, for a remote build's check (<see cref="RemoteBuild"/>).
/// </summary>
public sealed class NoGpuBuild : INoGpuEntry
{
    private const string JitOnly = "The editor runs JIT only (ADR 0016).";

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = JitOnly)]
    public int Run(IReadOnlyDictionary<string, string> arguments)
    {
        // A remote build's question (ADR 0146): which Crucible, on which platform.
        if (arguments.ContainsKey("identify"))
        {
            Console.WriteLine($"crucible-build {CrucibleVersion.Build} {Project.ThisPlatform}");
            return 0;
        }
        if (!arguments.TryGetValue("project", out string? projectFile) || !arguments.TryGetValue("build", out string? folder))
        {
            Diagnostics.Log.Error("Crucible.Editor: --no-gpu builds a package: give it --project <file> and --build <folder>");
            return 1;
        }
        string editorFolder = Path.GetDirectoryName(GameBuilder.EditorAssembly())!;
        Crucible.Assets.OfficialPlugins.Folder = Path.Combine(editorFolder, "Plugins");
        // As the Shell does: .NET hosted by the launcher has no base directory to find it by.
        Crucible.Assets.Importers.ShaderImporter.LibraryFolder = Path.Combine(editorFolder, "shaders");
        // What a remote build sent (ADR 0146): its deletions done, its list kept.
        RemoteBuild.Apply(Path.GetDirectoryName(Path.GetFullPath(projectFile))!);
        EditorSettings settings = EditorSettings.Load(arguments.GetValueOrDefault("settings") ?? EditorSettings.DefaultPath);
        CppTools.InUse = settings.CppTools;
        Project project;
        try
        {
            project = Project.Open(projectFile);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException
                                              or System.Text.Json.JsonException or ArgumentException)
        {
            Diagnostics.Log.Error($"Crucible.Editor: can't open {projectFile}: {exception.Message}");
            return 1;
        }
        foreach (string problem in project.PluginProblems)
        {
            Diagnostics.Log.Warning($"Crucible.Editor: {problem}");
        }

        // The importers: the editor's, and its plugins' (official and compiled), from their editor assemblies.
        Plugin[] editors = [.. project.Plugins.Where(plugin => plugin.IsCompiled && plugin.HasEditorAssembly)];
        List<Importer> importers = [.. Shell.BuiltInImporters()];
        List<ImportExtension> extensions = [];
        if (editors.Length > 0)
        {
            LoadedPlugins loaded = GameLoader.LoadPlugins([.. editors.Select(plugin =>
                (plugin.HasCode ? plugin.Assembly : null, (string?)plugin.EditorAssembly))]);
            importers.AddRange(Shell.ImportersIn(loaded.EditorAssemblies, message => Diagnostics.Log.Error($"Crucible.Editor: {message}")));
            extensions.AddRange(Shell.ImportExtensionsIn(loaded.EditorAssemblies, message => Diagnostics.Log.Error($"Crucible.Editor: {message}")));
        }
        AssetDatabase database = AssetDatabase.Open(project, importers, extensions);
        foreach (ImportResult result in database.ImportAll().Where(result => result.Outcome == ImportOutcome.Failed))
        {
            Diagnostics.Log.Error($"Crucible.Editor: can't import {result.Path}: {result.Error}");
        }

        string target = Path.GetFullPath(folder);
        Diagnostics.Log.Info($"Crucible.Editor: building {project.Name} into {target}, without a GPU…");
        GameBuilder builder = new(project);
        NativeBuilder native = new(project, NativeBuilder.ToolkitBeside(Environment.ProcessPath ?? ""));
        PackageResult package = new Packager(project, builder, native, Cook, message => Diagnostics.Log.Info($"Crucible.Editor: {message}"), database)
        {
            SteamworksSdk = settings.SteamworksSdk,
        }.Package(target);
        if (!package.Succeeded)
        {
            foreach (string error in package.Errors)
            {
                Diagnostics.Log.Error($"Crucible.Editor: can't build: {error}");
            }
            return 1;
        }
        Diagnostics.Log.Info($"Crucible.Editor: built {project.Name}: {package.Cook!.AssetCount} assets, {package.Size / 1024.0 / 1024.0:0.0} MiB in all, into {target}");
        return 0;

        CookResult? Cook(string into)
        {
            database.Refresh();
            database.ImportAll();
            CookResult cooked = new Cooker(database).Cook(into);
            foreach (string error in cooked.Errors)
            {
                Diagnostics.Log.Error($"Crucible.Editor: can't cook: {error}");
            }
            return cooked;
        }
    }
}
