using Crucible.Assets;
using Crucible.Loop;
using Crucible.Platform;
using Crucible.UI;
using H = Crucible.Editor.HierarchyChecks;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Editor;

/// <summary>
/// Store integration checking itself (ADR 0145), for CTest's
/// launcher.jit.store: run with the Walker's project and
/// <c>--game-arg check-store=&lt;folder&gt;</c>. On a copy of the project (in
/// the folder), which uses the official Steam plugin: Build Settings' Steam
/// card shown; an app ID that isn't one refused, 480 typed and saved; a
/// build refused without the Steamworks SDK; a stand-in SDK set (a folder
/// shaped like Valve's, its library not a real one); a JIT Development
/// package built with the library beside the game and steam_appid.txt; and
/// the package run, Steam not starting (the library isn't one), the game
/// running on without it.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class StoreChecks : GameSystem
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
        if (!context.GameArguments.TryGetValue("check-store", out string? folder))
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
            ? $"StoreChecks: all {_checks} checks passed"
            : $"StoreChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        string source = Path.GetDirectoryName(AssetChecks.SourceProjectFile(shell)) ?? "";
        string folder = Path.GetFullPath(_folder);
        string copy = Path.Combine(folder, "store-project");
        if (Directory.Exists(copy))
        {
            Directory.Delete(copy, recursive: true);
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
        shell.SetSteamworksSdk("");
        shell.OpenProject(projectFile);
        shell.RestoreLayout(null);
        shell.TogglePanel("BuildSettings");
        yield return 3;
        BuildSettingsPanel panel = shell.Main.DockSpace.Panels.OfType<BuildSettingsPanel>().Single();
        UIRoot root = shell.Main.Root;
        Project project = shell.Project!;
        Check(panel.SteamCard.Visibility == Visibility.Visible && panel.SteamStatus.Text.StartsWith("Not on Steam", StringComparison.Ordinal),
            "a project using the Steam plugin has the Steam card, not on Steam yet", panel.SteamStatus.Text);

        // The app ID: refused if it isn't a number, saved if it is.
        foreach (int wait in Type(root, panel.SteamAppIdField, "Spacewar"))
        {
            yield return wait;
        }
        Check(project.Build.SteamAppId == 0 && panel.SteamStatus.Text.Contains("isn't an app ID", StringComparison.Ordinal),
            "an app ID that isn't one is refused, and why", panel.SteamStatus.Text);
        foreach (int wait in Type(root, panel.SteamAppIdField, "480"))
        {
            yield return wait;
        }
        Check(project.Build.SteamAppId == 480 && Project.Open(projectFile).Build.SteamAppId == 480, "the app ID typed is saved");
        Check(panel.SteamStatus.Text.StartsWith("Set the Steamworks SDK's folder", StringComparison.Ordinal),
            "without the SDK, the card says to set it", panel.SteamStatus.Text);

        // Without the SDK, a build is refused before it starts.
        string package = Path.Combine(folder, "store-package");
        PackageResult? refused = shell.Build(package);
        Check(refused is { Succeeded: false } && refused.Errors.Any(error => error.Contains("the game is on Steam (app ID 480)", StringComparison.Ordinal)),
            "a game on Steam doesn't build without the Steamworks SDK", string.Join("; ", refused?.Errors ?? []));

        // A stand-in SDK: shaped like Valve's, its libraries not real ones.
        string sdk = Path.Combine(folder, "store-sdk");
        foreach (string library in (string[])[Path.Combine("redistributable_bin", "linux64", "libsteam_api.so"),
                     Path.Combine("redistributable_bin", "win64", "steam_api64.dll"),
                     Path.Combine("redistributable_bin", "osx", "libsteam_api.dylib")])
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(sdk, library))!);
            File.WriteAllText(Path.Combine(sdk, library), "not a library: a stand-in for the check");
        }
        shell.SetSteamworksSdk(sdk);
        yield return 2;
        string libraryName = Path.GetFileName(Packager.SteamLibrary(sdk));
        Check(shell.Settings.SteamworksSdk == sdk && panel.SteamSdkField.Text == sdk &&
              panel.SteamStatus.Text.StartsWith($"Packages get {libraryName}", StringComparison.Ordinal),
            "the SDK set is kept in the editor's settings and shown", panel.SteamStatus.Text);

        PackageResult? built = shell.Build(package);
        Check(built is { Succeeded: true }, "with the SDK, the game builds", string.Join("; ", built?.Errors ?? []));
        string beside = Project.PackageRoot(package, Project.ThisPlatform);
        Check(File.Exists(Path.Combine(beside, libraryName)) &&
              File.ReadAllText(Path.Combine(beside, "steam_appid.txt")) == "480",
            "its package has steam_api beside the game, and (Development) steam_appid.txt");

        // Run: the library isn't one, so Steam doesn't start; the game runs on.
        int ended = Count(Log(shell), "The standalone run ended");
        Check(shell.RunPackage(package, "--headless", "--frames", "30"), "the package starts");
        long started = Environment.TickCount64;
        while (Count(Log(shell), "The standalone run ended") == ended && Environment.TickCount64 - started < 120000)
        {
            yield return 2;
        }
        string[] lines = Log(shell).Split('\n');
        string run = string.Join("\n", lines[Math.Max(Array.FindLastIndex(lines, line => line.StartsWith("Running ", StringComparison.Ordinal)), 0)..]);
        Check(run.Contains($"Crucible.Steam: running without Steam: {Path.Combine(beside, libraryName)} can't be loaded", StringComparison.Ordinal) &&
              run.Contains("ran 30 frames", StringComparison.Ordinal),
            "without Steam, the game says why and runs on", string.Join(" | ", run.Split('\n').TakeLast(8)));
        panel.SteamSdkButton.Focus();
        yield return 2;
        V.Save(shell.Main.Surface, Path.Combine(folder, "store.png"));
        shell.SetSteamworksSdk("");
        yield return 2;
    }

    private static IEnumerable<int> Type(UIRoot root, TextField field, string text)
    {
        field.Focus();
        field.SelectAll();
        H.Type(root, text);
        H.Send(root, H.KeyDown(ScancodeReturn, Keycode.Return));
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
            Console.WriteLine($"StoreChecks: FAILED: {what} {detail}");
        }
    }
}
