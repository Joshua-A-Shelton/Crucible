using Crucible.Assets;
using Crucible.Loop;
using Crucible.Platform;
using Crucible.UI;
using H = Crucible.Editor.HierarchyChecks;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Editor;

/// <summary>
/// Packages for both platforms checking themselves (ADR 0146), for CTest's
/// launcher.jit.remote: run with the Walker's project and
/// <c>--game-arg check-remote=&lt;folder&gt;</c>. On a copy of the project (in
/// the folder): Build Settings' platforms, the other one turned on and the
/// Other Machine section shown; a build with no other machine set, this
/// machine's package built and the other's refused, saying why; the other
/// machine set to "local" (this machine, its projects in the folder, this
/// editor its Crucible), checked; one answering with another build refused;
/// one of this platform refused as the other; this platform's package built
/// "remotely": the project sent, built without a GPU, brought back, and run;
/// built again, nothing sent; a deleted file deleted there too. With
/// <c>other-host=</c> and <c>other-editor=</c> (run by hand: CI has no
/// second machine), the other platform's package built on that machine too.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class RemoteChecks : GameSystem
{
    private static readonly AssetId _level = AssetId.Parse("28fe2d80-33ef-4ee4-a409-cc43b935bcc6");

    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";
    private string? _otherHost;
    private string? _otherEditor;

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-remote", out string? folder))
        {
            Enabled = false;
            return;
        }
        _folder = folder;
        _otherHost = context.GameArguments.GetValueOrDefault("other-host");
        _otherEditor = context.GameArguments.GetValueOrDefault("other-editor");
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
            ? $"RemoteChecks: all {_checks} checks passed"
            : $"RemoteChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        string source = Path.GetDirectoryName(AssetChecks.SourceProjectFile(shell)) ?? "";
        string folder = Path.GetFullPath(_folder);
        string copy = Path.Combine(folder, "remote-project");
        string builds = Path.Combine(folder, "remote-builds");
        foreach (string old in (string[])[copy, builds])
        {
            if (Directory.Exists(old))
            {
                Directory.Delete(old, recursive: true);
            }
        }
        AssetChecks.CopyProject(source, copy, AssetChecks.IsWarm(shell));
        string projectFile = Path.Combine(copy, Path.GetFileName(AssetChecks.SourceProjectFile(shell)));
        Project.Open(projectFile).SaveBuild(new BuildSettings
        {
            Scenes = [_level],
            Configuration = PackageConfiguration.Development,
            Runtime = PackageRuntime.Jit,
            ReadyToRun = false,
        });
        ForgetMachines(shell);
        shell.OpenProject(projectFile);
        shell.RestoreLayout(null);
        shell.TogglePanel("BuildSettings");
        yield return 3;
        BuildSettingsPanel panel = shell.Main.DockSpace.Panels.OfType<BuildSettingsPanel>().Single();
        Project project = shell.Project!;
        // The other platforms: the next two after this one, in the enum's order.
        PackagePlatform here = Project.ThisPlatform;
        PackagePlatform[] others = [.. Enum.GetValues<PackagePlatform>().Where(platform => platform != here)];
        PackagePlatform other = others[0], third = others[1];
        Check(panel.ToggleFor(here).IsOn && others.All(platform => !panel.ToggleFor(platform).IsOn &&
                  panel.RemoteFor(platform).Section.Visibility == Visibility.Collapsed),
            "a project builds this machine's package alone, with no machine cards");

        // Another platform on: saved, and its card alone shown.
        panel.ToggleFor(other).IsOn = true;
        yield return 2;
        Check(project.PackagePlatforms.Count == 2 && Project.Open(projectFile).Build.Platforms.Contains(other) &&
              panel.RemoteFor(other).Section.Visibility == Visibility.Visible &&
              panel.RemoteFor(third).Section.Visibility == Visibility.Collapsed,
            $"turning {other} on saves it and shows its machine's card alone", string.Join(",", project.PackagePlatforms));
        // The third on too: both cards; then off again.
        panel.ToggleFor(third).IsOn = true;
        yield return 2;
        Check(Project.Open(projectFile).Build.Platforms.Count == 3 && panel.RemoteFor(third).Section.Visibility == Visibility.Visible &&
              panel.RemoteFor(other).Section.Visibility == Visibility.Visible,
            "every platform on shows a card for each other one", string.Join(",", project.PackagePlatforms));

        // MacOS among them: its Bundle Identifier (ADR 0181), refused unless
        // it's one, kept when it is, and empty again for the rest.
        Check(panel.BundleIdentifierRow.Visibility == Visibility.Visible &&
              panel.BundleIdentifierHint.Text.Contains("com.example.Walker", StringComparison.Ordinal),
            "with MacOS on, the Bundle Identifier shows, its default named", panel.BundleIdentifierHint.Text);
        foreach (int wait in TypeBundleIdentifier(shell.Main.Root, panel, "com.studio.my_game"))
        {
            yield return wait;
        }
        Check(Project.Open(projectFile).Build.BundleIdentifier.Length == 0 && panel.BundleIdentifierHint.Classes.Contains("log-error") &&
              panel.BundleIdentifierHint.Text.Contains("isn't a bundle identifier", StringComparison.Ordinal),
            "a bundle identifier with '_' is refused, saying why", panel.BundleIdentifierHint.Text);
        foreach (int wait in TypeBundleIdentifier(shell.Main.Root, panel, "com.studio.walker"))
        {
            yield return wait;
        }
        Check(Project.Open(projectFile).Build.BundleIdentifier == "com.studio.walker" && !panel.BundleIdentifierHint.Classes.Contains("log-error"),
            "a reverse-DNS bundle identifier is saved", panel.BundleIdentifierHint.Text);
        V.Save(shell.Main.Surface, Path.Combine(folder, "remote-bundle-identifier.png"));
        foreach (int wait in TypeBundleIdentifier(shell.Main.Root, panel, ""))
        {
            yield return wait;
        }
        panel.ToggleFor(third).IsOn = false;
        yield return 2;
        Check(Project.ThisPlatform == PackagePlatform.MacOS || panel.BundleIdentifierRow.Visibility == Visibility.Collapsed,
            "with MacOS off, the Bundle Identifier is hidden");

        // No machine for it: this machine's package built, the other's refused.
        PackageResult? first = shell.Build();
        string card = BuildSettingsPanel.RemoteCardTitle(other);
        Check(first is { Succeeded: true } && Directory.Exists(project.PackageFolderFor(here)) &&
              Log(shell).Contains($"Can't build: the {other} package is built on a {other} machine: " +
                                  $"set it in Build Settings' {card}", StringComparison.Ordinal),
            "with no machine for the other platform, this machine's package builds and the other's is refused, saying why");

        // A machine: this one ("local"), its projects in the check's folder,
        // set as the machine for this platform's packages, which no card shows.
        string editor = $"\"{Environment.ProcessPath}\" --managed-dir \"{Path.GetDirectoryName(GameBuilder.EngineAssembly())}\"";
        SetLocal(shell, here, editor, builds);
        string status = shell.CheckRemoteMachine(here);
        Check(status == $"Connected: local builds {here} packages with this same Crucible build.", "Check Connection finds this same build", status);
        // The same machine set for the other platform: its card shows it, and Check Connection says it's the wrong one.
        SetLocal(shell, other, editor, builds);
        Check(panel.RemoteFor(other).Host.Text == "local" && panel.RemoteFor(other).Editor.Text == editor &&
              panel.RemoteFor(third).Host.Text.Length == 0,
            "the platform's card shows the machine set, and only that one", panel.RemoteFor(other).Editor.Text);
        status = shell.CheckRemoteMachine(other);
        Check(status == $"local is {here}, not {other}: set a {other} machine.",
            "Check Connection says a machine is of another platform than its card's", status);
        // One answering with another build, refused.
        shell.SetRemoteMachine(here, "local", $"echo crucible-build 0123456789abcdef {here}");
        status = shell.CheckRemoteMachine(here);
        Check(status.Contains("has another Crucible build (0123456789abcdef", StringComparison.Ordinal), "another build is refused", status);
        PackageResult? otherBuild = shell.BuildRemote(here, Path.Combine(folder, "remote-refused"));
        Check(otherBuild is { Succeeded: false } && otherBuild.Errors[0].Contains("build the same engine there", StringComparison.Ordinal),
            "a build on a machine with another Crucible build is refused", string.Join("; ", otherBuild?.Errors ?? []));
        SetLocal(shell, here, editor, builds);
        // A machine of this platform, asked for the other's.
        PackageResult? wrong = shell.BuildRemote(other);
        Check(wrong is { Succeeded: false } && wrong.Errors[0].Contains($"is {here}, not {other}", StringComparison.Ordinal),
            "a machine of another platform than asked is refused", string.Join("; ", wrong?.Errors ?? []));
        shell.SetRemoteMachine(other, "", "");

        // Built there: sent, built without a GPU, brought back, run.
        string package = Path.Combine(folder, "remote-package");
        int sentBefore = Count(Log(shell), "files changed since the last build");
        PackageResult? remote = shell.BuildRemote(here, package);
        Check(remote is { Succeeded: true } && Directory.Exists(Path.Combine(Project.PackageRoot(package, Project.ThisPlatform), "Data")) &&
              Log(shell).Contains("[local] Crucible.Hosting: Crucible running on", StringComparison.Ordinal) &&
              Log(shell).Contains("without a GPU", StringComparison.Ordinal),
            "the package is built on the other machine without a GPU and brought back", string.Join("; ", remote?.Errors ?? []));
        // Its Cache starts empty, so this imports everything, plugins' shaders among it.
        Check(!Log(shell).Contains("[local] Crucible.Editor: can't import", StringComparison.Ordinal), "every asset imports there",
            Log(shell).Split('\n').FirstOrDefault(line => line.Contains("can't import", StringComparison.Ordinal)) ?? "");
        string sent = Log(shell).Split('\n').Last(line => line.Contains("files changed since the last build", StringComparison.Ordinal));
        Check(!sent.Contains("Sending 0 files", StringComparison.Ordinal) && Count(Log(shell), "files changed since the last build") == sentBefore + 1,
            "the first build sends the project", sent);
        string remoteProject = Directory.GetDirectories(builds).Single();
        Check(!Directory.Exists(Path.Combine(remoteProject, "Build", here.ToString())) && File.Exists(Path.Combine(remoteProject, RemoteBuild.SyncFile)) &&
              !File.Exists(Path.Combine(remoteProject, "Cache", "stamps.json.never")) && Directory.Exists(Path.Combine(remoteProject, "Cache")),
            "there, the project keeps its own Cache and the list of what was sent");

        int ended = Count(Log(shell), "The standalone run ended");
        Check(shell.RunPackage(package, "--headless", "--frames", "30"), "the package brought back starts");
        long started = Environment.TickCount64;
        while (Count(Log(shell), "The standalone run ended") == ended && Environment.TickCount64 - started < 120000)
        {
            yield return 2;
        }
        string[] lines = Log(shell).Split('\n');
        string run = string.Join("\n", lines[Math.Max(Array.FindLastIndex(lines, line => line.StartsWith("Running ", StringComparison.Ordinal)), 0)..]);
        Check(run.Contains(": 12 entities at the top", StringComparison.Ordinal) && run.Contains("ran 30 frames", StringComparison.Ordinal),
            "it plays the Level", string.Join(" | ", run.Split('\n').TakeLast(6)));

        // Again: nothing changed, nothing sent; a file deleted here goes there too.
        shell.BuildRemote(here, package);
        Check(Log(shell).Split('\n').Last(line => line.Contains("files changed since the last build", StringComparison.Ordinal))
                .Contains("Sending 0 files", StringComparison.Ordinal),
            "built again with nothing changed, nothing is sent");
        string joints = Path.Combine("Assets", "Scenes", "Joints.crscene");
        File.Delete(Path.Combine(copy, joints));
        PackageResult? afterDelete = shell.BuildRemote(here, package);
        Check(afterDelete is { Succeeded: true } && !File.Exists(Path.Combine(remoteProject, joints)) &&
              Log(shell).Contains(", 1 deleted", StringComparison.Ordinal),
            "a file deleted here is deleted there", string.Join("; ", afterDelete?.Errors ?? []));
        // A real other machine, when given: the other platform's package built there.
        if (_otherHost is not null && _otherEditor is not null)
        {
            // Its platform is whichever it says, of the two others.
            shell.SetRemoteMachine(other, _otherHost, _otherEditor);
            PackagePlatform target = shell.CheckRemoteMachine(other).Contains($"is {third}, not", StringComparison.Ordinal) ? third : other;
            if (target != other)
            {
                shell.SetRemoteMachine(other, "", "");
                shell.SetRemoteMachine(target, _otherHost, _otherEditor);
            }
            status = shell.CheckRemoteMachine(target);
            Check(status.StartsWith($"Connected: {_otherHost} builds {target} packages", StringComparison.Ordinal),
                $"{_otherHost} is reached and has this same build", status);
            PackageResult? real = shell.BuildRemote(target);
            string root = Project.PackageRoot(project.PackageFolderFor(target), target);
            string executable = Project.PackageExecutable(project.PackageFolderFor(target), target, "Walker");
            Check(real is { Succeeded: true } && File.Exists(executable) &&
                  File.Exists(Path.Combine(root, "Data", Cooker.ArchiveName)),
                $"the {target} package is built on {_otherHost} and brought back", string.Join("; ", real?.Errors ?? []));
            shell.SetRemoteMachine(target, "", "");
        }
        panel.RemoteFor(other).CheckConnectionButton.Focus();
        yield return 2;
        V.Save(shell.Main.Surface, Path.Combine(folder, "remote.png"));
        ForgetMachines(shell);
        yield return 2;
    }

    // "local" as the machine for a platform, its projects in the check's folder.
    private static void SetLocal(Shell shell, PackagePlatform platform, string editor, string builds)
    {
        shell.SetRemoteMachine(platform, "local", editor);
        shell.Settings.RemoteMachines[platform].Folder = builds;
    }

    private static void ForgetMachines(Shell shell)
    {
        foreach (PackagePlatform platform in Enum.GetValues<PackagePlatform>())
        {
            shell.SetRemoteMachine(platform, "", "");
        }
    }

    private static IEnumerable<int> TypeBundleIdentifier(UIRoot root, BuildSettingsPanel panel, string identifier)
    {
        panel.BundleIdentifierField.Focus();
        panel.BundleIdentifierField.SelectAll();
        if (identifier.Length > 0)
        {
            H.Type(root, identifier);
        }
        else
        {
            H.Send(root, H.KeyDown(42, Keycode.Backspace));
        }
        H.Send(root, H.KeyDown(40, Keycode.Return));
        yield return 2;
    }

    private static string Log(Shell shell) => shell.LogPanel is { } log ? string.Join("\n", log.Lines) : "";

    private static int Count(string log, string text) =>
        log.Split('\n').Count(line => line.Contains(text, StringComparison.Ordinal));

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"RemoteChecks: FAILED: {what} {detail}");
        }
    }
}
