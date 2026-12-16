using Crucible.Assets.Importers;
using Crucible.Ecs;

namespace Crucible.Editor;

/// <summary>
/// UI themes' tab (ADR 0173): opened from a <c>.crstyle</c>, made from
/// Create in the Assets panel.
/// </summary>
internal sealed partial class Shell
{
    private void RegisterUIThemeWorkspace()
    {
        AddWorkspace(UIThemeWorkspace.WorkspaceKey, "UI Theme", () => new UIThemeWorkspace(this), null);
        AddAssetOpener(UIThemeWorkspace.WorkspaceKey, "Edit UI Theme", StyleImporter.FileExtension,
            asset => OpenWorkspace(UIThemeWorkspace.WorkspaceKey, Entity.Null, asset.Id));
    }

    /// <summary>
    /// A new theme in a folder of the Assets folder, "New UI Theme.crstyle"
    /// (numbered if taken): one <c>*</c> style setting nothing, written as one
    /// undo step, then opened in its tab. It isn't chosen as the project's UI
    /// theme; Build Settings does that. Its path; null if it can't be made.
    /// </summary>
    internal string? CreateUITheme(string folder)
    {
        if (Project is not { } project)
        {
            return null;
        }
        string path = FreePath(project, folder, "New UI Theme" + StyleImporter.FileExtension);
        string empty = $$"""
            {
              "$guid": "{{Assets.AssetId.New()}}",
              "Tokens": {},
              "Styles": [
                { "Selector": "*", "Set": {} }
              ]
            }

            """;
        if (!WriteExtensionFile(path, System.Text.Encoding.UTF8.GetBytes(empty), "Create UI Theme"))
        {
            return null;
        }
        if (Database?.Find(path) is { } made)
        {
            OpenWorkspace(UIThemeWorkspace.WorkspaceKey, Entity.Null, made.Id);
        }
        return path;
    }

    /// <summary>A theme's tab saving its text, as typed, to its file. False (and logged) if it can't be written.</summary>
    internal bool SaveUITheme(string path, string text)
    {
        if (!AssetFileEdit.Write(this, path, text))
        {
            return false;
        }
        Status($"Saved {path}");
        return true;
    }
}
