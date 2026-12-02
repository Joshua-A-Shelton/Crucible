using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Scenes;
using Crucible.UI;
using H = Crucible.Editor.HierarchyChecks;
using V = Crucible.Editor.ViewportChecks;

namespace Crucible.Editor;

/// <summary>
/// Autosave and recovery checking themselves (ADR 0148), for CTest's
/// launcher.jit.recovery: run with the Walker's project and
/// <c>--game-arg check-recovery=&lt;folder&gt;</c>. On a copy of the project:
/// nothing offered with no copy; an entity added and Play started, the
/// scene kept for recovery first, never over its file; the editor's
/// restart after a crash imitated (a new scene, the project opened again):
/// the copy offered, and Restore brings the entity back as unsaved changes;
/// an edit kept once edits settle; the Level opened again and its copy
/// discarded; a copy older than its scene removed; Don't Save removing it.
/// </summary>
[System(Phases.RenderPrepare)]
internal sealed class RecoveryChecks : GameSystem
{
    private IEnumerator<int>? _script;
    private int _wait;
    private int _checks;
    private int _failures;
    private string _folder = "";

    public override void Start(FrameContext context)
    {
        if (!context.GameArguments.TryGetValue("check-recovery", out string? folder))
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
            ? $"RecoveryChecks: all {_checks} checks passed"
            : $"RecoveryChecks: {_failures} of {_checks} checks failed");
        context.QuitRequested = true;
    }

    private IEnumerable<int> Script()
    {
        Shell shell = Shell.Current ?? throw new InvalidOperationException("No editor shell");
        string source = Path.GetDirectoryName(AssetChecks.SourceProjectFile(shell)) ?? "";
        string copy = Path.Combine(Path.GetFullPath(_folder), "recovery-project");
        if (Directory.Exists(copy))
        {
            Directory.Delete(copy, recursive: true);
        }
        AssetChecks.CopyProject(source, copy, AssetChecks.IsWarm(shell));
        string projectFile = Path.Combine(copy, Path.GetFileName(AssetChecks.SourceProjectFile(shell)));
        string level = Path.Combine(copy, "Assets", "Scenes", "Level.crscene");
        byte[] levelBefore = File.ReadAllBytes(level);
        shell.OpenProject(projectFile);
        shell.OpenScene(level);
        yield return 3;
        Project project = shell.Project!;
        UIRoot root = shell.Main.Root;
        int top = Top(shell);
        Check(shell.RecoveryDialog is null && SceneRecovery.All(project).Count == 0, "with no copy, nothing is offered");

        // An entity added, then Play: the scene kept first, its file untouched.
        shell.CreateEmpty(Entity.Null);
        shell.Play();
        yield return 3;
        shell.Stop();
        yield return 2;
        RecoveryCopy? kept = SceneRecovery.Find(project, shell.SceneId);
        Check(kept is not null && kept.ScenePath == level && Log(shell).Contains("Kept unsaved changes to Level.crscene for recovery", StringComparison.Ordinal),
            "starting Play keeps the unsaved scene for recovery, and says so");
        Check(File.ReadAllBytes(level).AsSpan().SequenceEqual(levelBefore), "the scene's own file isn't touched");

        // A crash, then the editor again: a new scene, the project opened again.
        shell.NewScene();
        shell.OpenProject(projectFile);
        yield return 3;
        Dialog? offer = shell.RecoveryDialog;
        Check(offer is not null && offer.Message.StartsWith("Restore unsaved changes to Level.crscene from ", StringComparison.Ordinal),
            "after a crash, opening the project offers the copy", offer?.Message ?? Log(shell));
        foreach (int wait in Choose(root, offer, "Restore"))
        {
            yield return wait;
        }
        Check(shell.ScenePath == level && shell.IsDirty && Top(shell) == top + 1,
            "Restore opens the Level with the added entity, as unsaved changes", $"{shell.ScenePath} {shell.IsDirty} {Top(shell)}");

        // Autosave once edits settle (the interval shortened for the check).
        SceneRecovery.Discard(project, shell.SceneId);
        shell.RecoveryMinimumInterval = 0;
        shell.CreateEmpty(Entity.Null);
        long started = Environment.TickCount64;
        while (SceneRecovery.Find(project, shell.SceneId) is null && Environment.TickCount64 - started < 10000)
        {
            yield return 5;
        }
        long settled = Environment.TickCount64 - started;
        Check(SceneRecovery.Find(project, shell.SceneId) is not null && settled >= SceneRecovery.SettleSeconds * 1000 - 100,
            "an edit is kept once editing has stopped a couple of seconds", $"{settled} ms");

        // Opened again: offered, and Discard removes it, the Level as its file has it.
        shell.NewScene();
        shell.OpenScene(level);
        yield return 3;
        Check(shell.RecoveryDialog is not null, "opening the scene offers its copy");
        foreach (int wait in Choose(root, shell.RecoveryDialog, "Discard"))
        {
            yield return wait;
        }
        Check(SceneRecovery.Find(project, shell.SceneId) is null && Top(shell) == top && !shell.IsDirty,
            "Discard removes the copy and leaves the scene as saved");

        // A copy older than its scene: removed, not offered.
        SceneRecovery.Write(project, shell.SceneId, level, "Level.crscene", File.ReadAllBytes(level),
            File.GetLastWriteTimeUtc(level).AddMinutes(-1));
        shell.NewScene();
        shell.OpenScene(level);
        yield return 3;
        Check(shell.RecoveryDialog is null && SceneRecovery.Find(project, shell.SceneId) is null &&
              Log(shell).Contains("Removed the recovery copy of Level.crscene: the scene was saved after it", StringComparison.Ordinal),
            "a copy older than its scene is removed, saying so");

        // Don't Save removes it.
        shell.CreateEmpty(Entity.Null);
        shell.WriteRecovery(Scene.Save(shell.World, shell.SceneId, shell.Prefabs));
        Check(SceneRecovery.Find(project, shell.SceneId) is not null, "a copy is kept");
        shell.ConfirmDiscard("checking", () => { });
        yield return 2;
        Dialog? confirm = shell.ConfirmDialog;
        foreach (int wait in Choose(root, confirm, "Don't Save"))
        {
            yield return wait;
        }
        Check(SceneRecovery.Find(project, shell.SceneId) is null, "Don't Save removes the copy");
        shell.RecoveryMinimumInterval = SceneRecovery.MinimumInterval;
        V.Save(shell.Main.Surface, Path.Combine(Path.GetFullPath(_folder), "recovery.png"));
        yield return 2;
    }

    // A dialog's button clicked.
    private static IEnumerable<int> Choose(UIRoot root, Dialog? dialog, string text)
    {
        if (dialog is not null && H.Descendants(dialog).OfType<Button>().FirstOrDefault(button => button.Text == text) is { } button)
        {
            V.Click(root, V.Center(button));
        }
        yield return 3;
    }

    // Entities at the scene's top.
    private static int Top(Shell shell)
    {
        World world = shell.World;
        return world.Contents().Count(item => world.ParentOf(item.Entity).IsNull && SceneIds.IdOf(world, item.Entity) != 0);
    }

    private static string Log(Shell shell) => shell.LogPanel is { } log ? string.Join("\n", log.Lines) : "";

    private void Check(bool passed, string what, string detail = "")
    {
        ++_checks;
        if (!passed)
        {
            ++_failures;
            Console.WriteLine($"RecoveryChecks: FAILED: {what} {detail}");
        }
    }
}
