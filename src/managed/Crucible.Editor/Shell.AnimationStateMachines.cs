using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Assets.Importers;
using Crucible.Ecs;

namespace Crucible.Editor;

/// <summary>
/// Animation state machines' tab (ADR 0165): opened from a
/// <c>.cranimstates</c>, made from Create in the Assets panel, saved with
/// the layout in its sidecar.
/// </summary>
internal sealed partial class Shell
{
    private void RegisterAnimationStateMachineWorkspace()
    {
        AddWorkspace(AnimationStateMachineWorkspace.WorkspaceKey, "Animation State Machine", () => new AnimationStateMachineWorkspace(this), null);
        AddAssetOpener(AnimationStateMachineWorkspace.WorkspaceKey, "Edit Animation State Machine", AnimationStateMachineImporter.FileExtension,
            asset => OpenWorkspace(AnimationStateMachineWorkspace.WorkspaceKey, Entity.Null, asset.Id));
    }

    /// <summary>
    /// A new state machine in a folder of the Assets folder, "New Animation
    /// State Machine.cranimstates" (numbered if taken), with nothing in it
    /// yet, written as one undo step, then opened in its tab. Its path; null
    /// if it can't be made.
    /// </summary>
    internal string? CreateAnimationStateMachine(string folder)
    {
        if (Project is not { } project)
        {
            return null;
        }
        string path = FreePath(project, folder, "New Animation State Machine" + AnimationStateMachineImporter.FileExtension);
        if (!WriteExtensionFile(path, System.Text.Encoding.UTF8.GetBytes(new AnimationStateMachineDefinition().ToJson()), "Create Animation State Machine"))
        {
            return null;
        }
        if (Database?.Find(path) is { } made)
        {
            OpenWorkspace(AnimationStateMachineWorkspace.WorkspaceKey, Entity.Null, made.Id);
        }
        return path;
    }

    /// <summary>A state machine's tab saving: its file, then where its states sit in its sidecar. False (and logged) if either can't be written.</summary>
    internal bool SaveAnimationStateMachine(AnimationStateMachineDocument document, string text, JsonObject layout)
    {
        if (!AssetFileEdit.Write(this, document.Path, text))
        {
            return false;
        }
        if (Database is not { } database || database.EditorData(document.Asset) is not { } editor)
        {
            Log($"Can't save where the states of {document.Path} sit: it has no sidecar");
            return false;
        }
        editor["Layout"] = layout;
        try
        {
            database.SetEditorData(document.Asset, editor);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log($"Can't save where the states of {document.Path} sit: {exception.Message}");
            return false;
        }
        Status($"Saved {document.Path}");
        return true;
    }
}
