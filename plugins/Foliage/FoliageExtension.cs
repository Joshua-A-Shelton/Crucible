using Crucible.Editor;
using Crucible.Platform;
using Crucible.UI;

namespace Crucible.Foliage.Editor;

/// <summary>
/// The official plugin Foliage's part of the editor (ADR 0183): the Paint
/// Foliage tool, the Foliage panel with its brush and layers, opened from a
/// GroundCover or a <c>.crfoliage</c>; and what grows and where read again
/// once they, or the ground's model, are reimported.
/// </summary>
public sealed class FoliageExtension : EditorExtension
{
    internal const string PanelId = "Foliage";
    internal const string ToolId = "Foliage.Paint";

    /// <summary>The running plugin's editing (the checks drive it); null while it isn't running.</summary>
    internal static FoliageEditing? Current { get; private set; }

    public override void Start(EditorContext editor)
    {
        FoliageEditing editing = new(editor);
        Current = editing;
        FoliagePanel? panel = null;
        editor.Panels.Add(PanelId, "Foliage", () => panel = new FoliagePanel(editing));
        editor.Tools.Add(new PaintFoliageTool(editing, Show), new Shortcut(KeyModifiers.None, Keycode.B));
        editor.Scene.AddOpener<GroundCover>(PanelId, "Foliage", ground =>
        {
            editing.Choose(ground);
            Show();
        });
        editor.Assets.AddOpener(PanelId, "Foliage", [FoliageImporter.FileExtension], asset =>
        {
            editing.Open(asset.Id);
            Show();
        });
        editor.Assets.AddCreate("Foliage", (folder, _) => editing.CreateFoliageIn(folder));
        editor.Assets.Reimported += editing.Reimported;
        editor.Assets.Changed += editing.AssetsChanged;

        void Show()
        {
            bool open = panel?.Group is not null;
            editor.Panels.Open(PanelId);
            if (!open && panel is { Group: { Space: { } space } group } opened &&
                space.Groups.FirstOrDefault(other => other != group && other.Panels.Any(beside => beside.Id == "Inspector")) is { } inspector)
            {
                // Opened over the Viewport it paints in: beside the Inspector instead.
                space.Dock(opened, inspector, DockTarget.Center);
                editor.Panels.Open("Viewport"); // in front again
            }
        }
    }

    public override void Stop()
    {
        Current?.End();
        Current = null;
    }
}
