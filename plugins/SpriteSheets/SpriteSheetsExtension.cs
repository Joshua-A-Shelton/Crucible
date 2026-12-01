using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Editor;

namespace Crucible.SpriteSheets.Editor;

/// <summary>
/// The official plugin SpriteSheets (ADR 0139): the Sprite Sheet Editor
/// (ADR 0107) as a panel, opening textures (double-click, Open With, the
/// Inspector's "Open in Sprite Sheet Editor"), and opening by itself on a
/// texture becoming a sprite, as Apply or a dropped pixel-art image makes
/// one. Only the editor's public API.
/// </summary>
public sealed class SpriteSheetsExtension : EditorExtension
{
    internal const string PanelId = "SpriteSheet";

    /// <summary>The running plugin (the checks drive it); null while it isn't running.</summary>
    internal static SpriteSheetsExtension? Current { get; private set; }

    private EditorContext? _editor;

    /// <summary>The panel, while one is made.</summary>
    internal SpriteSheetPanel? Panel { get; private set; }

    public override void Start(EditorContext editor)
    {
        _editor = editor;
        Current = this;
        editor.Panels.Add(PanelId, "Sprite Sheet Editor", () => Panel = new SpriteSheetPanel(editor));
        editor.Assets.AddOpener(PanelId, "Sprite Sheet Editor", ["Texture"], asset => Show(asset.Id));
        // A texture becoming a sprite opens its sheet, to slice (ADR 0107).
        editor.Assets.SettingsApplied += (asset, before) =>
        {
            if (asset.Importer == "Texture" && IsSprite(editor.Assets.Database?.SettingsOf(asset.Id)) && !IsSprite(before))
            {
                Show(asset.Id);
            }
        };
    }

    public override void Stop()
    {
        if (Current == this)
        {
            Current = null;
        }
        _editor = null;
        Panel = null;
    }

    /// <summary>The Sprite Sheet Editor on a texture, opened or brought to the front.</summary>
    internal void Show(AssetId texture)
    {
        if (_editor is not { } editor || !editor.Panels.Open(PanelId))
        {
            return;
        }
        Panel?.Show(texture);
    }

    private static bool IsSprite(JsonObject? settings) =>
        settings?["Usage"]?.ToString() == nameof(Crucible.Importers.TextureUsage.Sprite);
}
