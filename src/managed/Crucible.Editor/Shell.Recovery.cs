using Crucible.Assets;
using Crucible.Scenes;
using Crucible.UI;

namespace Crucible.Editor;

// Autosave and recovery (ADR 0148): the open scene's unsaved state kept in
// the project's Cache (SceneRecovery), never over its file, before Play and
// a couple of seconds after editing stops (at most every 30 s); offered
// back when the scene, or the project, opens after a crash.
internal sealed partial class Shell
{
    private double _lastEditAt;
    private double _lastRecoveryAt = double.NegativeInfinity;
    private bool _unrecovered;     // edits since the last copy
    private bool _recoveryLogged;  // the Log said so for this run of edits
    private bool _restoring;       // a restore is opening the scene: don't offer it again
    private Dialog? _recoveryDialog;

    /// <summary>The least time between autosaves (SceneRecovery.MinimumInterval); the checks shorten it.</summary>
    internal double RecoveryMinimumInterval { get; set; } = SceneRecovery.MinimumInterval;

    private static double Seconds => Environment.TickCount64 / 1000.0;

    // Every change to the history: an edit (or an undo) to keep, from now.
    private void HistoryChangedForRecovery()
    {
        _lastEditAt = Seconds;
        _unrecovered = true;
    }

    // Each frame: a copy once edits have settled, no more often than the minimum.
    private void PollRecovery()
    {
        if (!_unrecovered || IsPlaying || !IsDirty || Project is null || !_context.HasWorld)
        {
            return;
        }
        double now = Seconds;
        if (now - _lastEditAt >= SceneRecovery.SettleSeconds && now - _lastRecoveryAt >= RecoveryMinimumInterval)
        {
            WriteRecovery(Scene.Save(SceneWorld, SceneId, Prefabs));
        }
    }

    /// <summary>Keeps the open scene's unsaved state for recovery now (ADR 0148); before Play, with the scene as it was.</summary>
    internal void WriteRecovery(byte[] scene)
    {
        if (Project is not { } project || !IsDirty)
        {
            return;
        }
        try
        {
            SceneRecovery.Write(project, SceneId, ScenePath, SceneName, scene, DateTime.UtcNow);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogWarning($"Can't keep unsaved changes to {SceneName} for recovery: {exception.Message}");
            return;
        }
        _lastRecoveryAt = Seconds;
        _unrecovered = false;
        if (!_recoveryLogged)
        {
            _recoveryLogged = true;
            Log($"Kept unsaved changes to {SceneName} for recovery");
        }
    }

    // The open scene's copy gone: saved, or its changes let go (Don't Save, a clean quit).
    private void DiscardRecovery()
    {
        _unrecovered = false;
        _recoveryLogged = false;
        if (Project is { } project)
        {
            SceneRecovery.Discard(project, SceneId);
        }
    }

    // A project opened: its newest copy offered, if there's one to recover.
    private void OfferRecoveryForProject()
    {
        if (Project is { } project && SceneRecovery.All(project).FirstOrDefault() is { } copy)
        {
            OfferRecovery(copy);
        }
    }

    // A scene opened: its copy offered, if one is kept.
    private void OfferRecoveryForScene()
    {
        if (!_restoring && Project is { } project && SceneRecovery.Find(project, SceneId) is { } copy)
        {
            OfferRecovery(copy);
        }
    }

    /// <summary>
    /// Asks about a recovery copy (ADR 0148): Restore (the scene opened with
    /// it, as unsaved changes), Discard, or Not Now (kept, asked again). One
    /// older than its scene's file is removed, saying so.
    /// </summary>
    internal void OfferRecovery(RecoveryCopy copy)
    {
        if (Project is not { } project || _recoveryDialog?.IsOpen == true)
        {
            return;
        }
        if (copy.IsStale)
        {
            SceneRecovery.Discard(project, copy.Scene);
            Log($"Removed the recovery copy of {copy.Name}: the scene was saved after it");
            return;
        }
        _recoveryDialog = new Dialog($"Restore unsaved changes to {copy.Name} from {copy.Written.ToLocalTime():HH:mm}?",
            "Restore", "Discard", "Not Now");
        _recoveryDialog.Chosen += (_, choice) =>
        {
            _recoveryDialog = null;
            if (choice == 0)
            {
                RestoreRecovery(copy);
            }
            else if (choice == 1)
            {
                SceneRecovery.Discard(project, copy.Scene);
                Log($"Discarded the recovery copy of {copy.Name}");
            }
        };
        _recoveryDialog.Open(Main.Root);
    }

    /// <summary>The recovery dialog while it's open, for the checks.</summary>
    internal Dialog? RecoveryDialog => _recoveryDialog?.IsOpen == true ? _recoveryDialog : null;

    // Its scene opened (unless it's open, or never saved), then its content
    // in place of the file's, as unsaved changes: saving is still the person's choice.
    private void RestoreRecovery(RecoveryCopy copy)
    {
        if (!_context.HasWorld)
        {
            return;
        }
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(copy.File);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogError($"Can't restore {copy.Name}: {exception.Message}");
            return;
        }
        if (copy.ScenePath is { } path && !string.Equals(ScenePath, path, StringComparison.Ordinal) && File.Exists(path))
        {
            _restoring = true;
            OpenScene(path);
            _restoring = false;
        }
        ActivateSceneDocument();
        Selection.Selected = Ecs.Entity.Null;
        ClearScene(SceneWorld);
        try
        {
            SceneLoad load = Scene.Load(SceneWorld, bytes, prefabs: Prefabs);
            Crucible.Assets.Api.StartLoads(SceneWorld.Live);
            Crucible.Assets.Api.WaitForLoads();
            SceneId = load.Id.IsNone ? copy.Scene : load.Id;
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or InvalidDataException)
        {
            LogError($"Can't restore {copy.Name}: {exception.Message}");
            return;
        }
        ScenePath = copy.ScenePath is { } file && File.Exists(file) ? file : null;
        SceneReplaced();
        History.MarkUnsaved();
        UpdateTitle();
        Log($"Restored unsaved changes to {copy.Name} from {copy.Written.ToLocalTime():HH:mm}: save to keep them");
    }
}
