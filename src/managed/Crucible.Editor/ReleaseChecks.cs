using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Platform;
using Crucible.UI;
using H = Crucible.Editor.HierarchyChecks;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Editor;

/// <summary>
/// Releases, patches, and DLC checking themselves (ADR 0143), for CTest's
/// launcher.jit.releases: run with the Walker's project and
/// <c>--game-arg check-releases=&lt;folder&gt;</c>. On a copy of the project
/// (in the folder), as JIT Development packages: version 1.0.0 built, run,
/// and marked as a release; a bad version typed and refused; 1.0.1 typed,
/// Patch From set to the release, an entity added to the Level, and the
/// update built: the release's Game.crpak as it shipped and a patch, which
/// the package runs (13 entities, patched to 1.0.1); the patch made to name
/// another release, refused (12 entities, as released); marking the update
/// refused; a DLC added and cooked into Data/DLC.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class ReleaseChecks : GameSystem
{
    private const int ScancodeReturn = 40;
    private static readonly AssetId _level = AssetId.Parse("28fe2d80-33ef-4ee4-a409-cc43b935bcc6");

    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-releases", out string? folder))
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
            ? $"ReleaseChecks: all {_checks} checks passed"
            : $"ReleaseChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        string source = Path.GetDirectoryName(AssetChecks.SourceProjectFile(shell)) ?? "";
        string folder = Path.GetFullPath(_folder);
        string copy = Path.Combine(folder, "releases-project");
        if (Directory.Exists(copy))
        {
            Directory.Delete(copy, recursive: true);
        }
        AssetChecks.CopyProject(source, copy, AssetChecks.IsWarm(shell));
        string projectFile = Path.Combine(copy, Path.GetFileName(AssetChecks.SourceProjectFile(shell)));
        // Quick packages: JIT, Development, not precompiled; the Level alone.
        Project.Open(projectFile).SaveBuild(new BuildSettings
        {
            Scenes = [_level],
            Configuration = PackageConfiguration.Development,
            Runtime = PackageRuntime.Jit,
            ReadyToRun = false,
        });
        shell.OpenProject(projectFile);
        shell.OpenScene(Path.Combine(copy, "Assets", "Scenes", "Level.crscene"));
        shell.RestoreLayout(null);
        shell.TogglePanel("BuildSettings");
        yield return 3;
        BuildSettingsPanel panel = shell.Main.DockSpace.Panels.OfType<BuildSettingsPanel>().Single();
        UIRoot root = shell.Main.Root;
        Project project = shell.Project!;
        Check(panel.VersionField.Text == "1.0.0", "a project's version starts at 1.0.0", panel.VersionField.Text);
        Check(string.Join(",", panel.PatchFromChoice.Options) == "None (a full build)", "no releases to patch yet",
            string.Join(",", panel.PatchFromChoice.Options));

        // The release: built, run as a player runs it, and kept.
        string package = Path.Combine(folder, "releases-package");
        string data = Path.Combine(Project.PackageRoot(package, Project.ThisPlatform), "Data");
        PackageResult? released = shell.Build(package);
        Check(released is { Succeeded: true }, "version 1.0.0 builds", string.Join("; ", released?.Errors ?? []));
        foreach (int wait in RunPackage(shell, package))
        {
            yield return wait;
        }
        Check(_run.Contains("12 entities at the top", StringComparison.Ordinal) && !_run.Contains("patched", StringComparison.Ordinal),
            "the release runs as built", Tail(_run));
        string? kept = shell.MarkRelease(data);
        Check(kept == Path.Combine(project.ReleasesFolder, "1.0.0") &&
              File.ReadAllBytes(Path.Combine(kept, Cooker.ArchiveName)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(data, Cooker.ArchiveName))),
            "Mark as Release keeps its Game.crpak as it shipped", kept ?? Log(shell));
        yield return 2;
        Check(panel.PatchFromChoice.Options.Contains("Release 1.0.0"), "the release is offered to patch from",
            string.Join(",", panel.PatchFromChoice.Options));

        // A bad version is refused; 1.0.1 is set.
        foreach (int wait in TypeVersion(root, panel, "1.0"))
        {
            yield return wait;
        }
        Check(project.Build.Version == "1.0.0" && H.Descendants(panel).OfType<Label>()
                .Any(label => label.Text.Contains("isn't a version", StringComparison.Ordinal) && label.Visibility == Visibility.Visible),
            "a version that isn't major.minor.patch is refused, and why", project.Build.Version);
        foreach (int wait in TypeVersion(root, panel, "1.0.1"))
        {
            yield return wait;
        }
        Check(project.Build.Version == "1.0.1", "a version typed is saved", project.Build.Version);
        panel.PatchFromChoice.SelectedIndex = Array.IndexOf([.. panel.PatchFromChoice.Options], "Release 1.0.0");
        yield return 2;
        Check(project.Build.PatchFrom == "1.0.0", "Patch From is saved", project.Build.PatchFrom);

        // The update: an entity added to the Level, built as a patch.
        shell.CreateEmpty(Entity.Null);
        Check(shell.SaveScene(), "the Level is saved with one more entity");
        yield return 2;
        PackageResult? update = shell.Build(package);
        Check(update is { Succeeded: true, Cook.Patched: > 0 }, "the update builds as a patch",
            string.Join("; ", update?.Errors ?? []) + $" ({update?.Cook?.Patched})");
        Check(File.ReadAllBytes(Path.Combine(data, Cooker.ArchiveName)).AsSpan()
                .SequenceEqual(File.ReadAllBytes(Path.Combine(project.ReleasesFolder, "1.0.0", Cooker.ArchiveName))) &&
              File.Exists(Path.Combine(data, GameArchives.PatchFile)),
            "its package has the release's Game.crpak as it shipped, and Patch.crpak");
        foreach (int wait in RunPackage(shell, package))
        {
            yield return wait;
        }
        Check(_run.Contains("patched to 1.0.1", StringComparison.Ordinal) && _run.Contains("13 entities at the top", StringComparison.Ordinal),
            "the update runs patched, with the Level's new entity", Tail(_run));

        // A patch built for another release is refused: the game runs as released.
        string patch = Path.Combine(data, GameArchives.PatchFile);
        byte[] other = File.ReadAllBytes(patch);
        Guid.NewGuid().TryWriteBytes(other.AsSpan(80, 16));
        File.WriteAllBytes(patch, other);
        foreach (int wait in RunPackage(shell, package))
        {
            yield return wait;
        }
        Check(_run.Contains("the patch was built for another build of the game", StringComparison.Ordinal) &&
              _run.Contains("12 entities at the top", StringComparison.Ordinal),
            "a patch for another release is refused, and the game runs as released", Tail(_run));
        Check(shell.MarkRelease(data) is null && Log(shell).Contains("Can't mark a release: the last build is an update", StringComparison.Ordinal),
            "an update can't be marked as a release");

        // A DLC: added in the window, its scene set, cooked into Data/DLC.
        // Below the fold: focused, the window scrolls to it.
        panel.AddDlcButton.Focus();
        yield return 2;
        V.Click(root, V.Center(panel.AddDlcButton));
        yield return 2;
        Check(project.Build.Dlc.Count == 1 && project.Build.Dlc[0].Name == "DLC1" &&
              panel.DlcSections.Children.OfType<UIElement>().Count(child => child.Classes.Contains("dlc-section")) == 1,
            "Add DLC adds one, named DLC1, and its section", string.Join(",", project.Build.Dlc.Select(dlc => dlc.Name)));
        BuildSettings build = BuildSettingsPanel.Copy(project.Build);
        build.Dlc[0].Scenes.Add(shell.Database!.Find("Scenes/Walk.crscene")!.Id);
        project.SaveBuild(build);
        PackageResult? withDlc = shell.Build(package);
        Check(withDlc is { Succeeded: true } && withDlc.Cook!.Dlc.SingleOrDefault().Name == "DLC1" &&
              File.Exists(Path.Combine(data, GameArchives.DlcFolder, "DLC1.crpak")),
            "the DLC is cooked into Data/DLC", string.Join("; ", withDlc?.Errors ?? []));
        V.Save(shell.Main.Surface, Path.Combine(folder, "releases.png"));
        yield return 2;
    }

    private string _run = "";

    // The package run as a player runs it, until it ends.
    private IEnumerable<int> RunPackage(Shell shell, string package)
    {
        int ended = Count(Log(shell), "The standalone run ended");
        Check(shell.RunPackage(package, "--headless", "--frames", "30"), "the package starts");
        long started = Environment.TickCount64;
        while (Count(Log(shell), "The standalone run ended") == ended && Environment.TickCount64 - started < 120000)
        {
            yield return 2;
        }
        string[] lines = Log(shell).Split('\n');
        int start = Array.FindLastIndex(lines, line => line.StartsWith("Running ", StringComparison.Ordinal));
        _run = string.Join("\n", lines[Math.Max(start, 0)..]);
    }

    private static IEnumerable<int> TypeVersion(UIRoot root, BuildSettingsPanel panel, string version)
    {
        panel.VersionField.Focus();
        panel.VersionField.SelectAll();
        H.Type(root, version);
        H.Send(root, H.KeyDown(ScancodeReturn, Keycode.Return));
        yield return 2;
    }

    private static string Log(Shell shell) => shell.LogPanel is { } log ? string.Join("\n", log.Lines) : "";

    private static int Count(string log, string text) =>
        log.Split('\n').Count(line => line.Contains(text, StringComparison.Ordinal));

    private static string Tail(string log) => string.Join(" | ", log.Split('\n').TakeLast(8));

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"ReleaseChecks: FAILED: {what} {detail}");
        }
    }
}
