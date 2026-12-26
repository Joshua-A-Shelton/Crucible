using Crucible.Assets.Importers;
using Crucible.Ecs;

namespace Crucible.Editor;

/// <summary>
/// UI layouts' tab (ADR 0167): opened from a <c>.crui</c>, made from Create
/// in the Assets panel.
/// </summary>
internal sealed partial class Shell
{
    private void RegisterUILayoutWorkspace()
    {
        AddWorkspace(UILayoutWorkspace.WorkspaceKey, "UI Layout", () => new UILayoutWorkspace(this), null);
        AddAssetOpener(UILayoutWorkspace.WorkspaceKey, "Edit UI Layout", UILayoutImporter.FileExtension,
            asset => OpenWorkspace(UILayoutWorkspace.WorkspaceKey, Entity.Null, asset.Id));
    }

    /// <summary>
    /// A new layout at a path under Assets: an anchor panel filling the screen, written as
    /// one undo step, then opened in its tab. Its path; null if it can't be
    /// made.
    /// </summary>
    internal string? CreateUILayout(string path)
    {
        UI.UILayoutNode empty = new() { Type = "AnchorPanel" };
        if (!WriteExtensionFile(path, System.Text.Encoding.UTF8.GetBytes(empty.Write()), "Create UI Layout"))
        {
            return null;
        }
        if (Database?.Find(path) is { } made)
        {
            OpenWorkspace(UILayoutWorkspace.WorkspaceKey, Entity.Null, made.Id);
        }
        return path;
    }

    /// <summary>The Game panel's size in units, while it's open and laid out (the layout editor's preview).</summary>
    internal System.Numerics.Vector2? GameViewSize =>
        (_open.GetValueOrDefault("Game") as GamePanel)?.View is { } view && view.ActualSize.X >= 1 ? view.ActualSize : null;

    /// <summary>A layout's tab saving its file. False (and logged) if it can't be written.</summary>
    internal bool SaveUILayout(UILayoutDocument document, string text)
    {
        if (!AssetFileEdit.Write(this, document.Path, text))
        {
            return false;
        }
        Status($"Saved {document.Path}");
        return true;
    }
}
