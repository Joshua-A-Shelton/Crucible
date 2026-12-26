using System.Numerics;
using Crucible.Ecs;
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
        // How far and how much is trampled (ADR 0186), as it's changed too.
        FoliageSettings.Apply();
        editor.SettingsChanged += FoliageSettings.Apply;
        FoliagePanel? panel = null;
        editor.Panels.Add(PanelId, "Foliage", () => panel = new FoliagePanel(editing));
        editor.Tools.Add(new PaintFoliageTool(editing, Show), new Shortcut(KeyModifiers.None, Keycode.B));
        editor.Scene.AddOpener<GroundCover>(PanelId, "Foliage", ground =>
        {
            editing.Choose(ground);
            Show();
        });
        editor.Scene.AddGizmo<Trampler>((entity, view, canvas) =>
        {
            if (editor.Scene.World is { } world)
            {
                DrawReach(world, entity, view, canvas);
            }
        });
        editor.Assets.AddOpener(PanelId, "Foliage", [FoliageImporter.FileExtension], asset =>
        {
            editing.Open(asset.Id);
            Show();
        });
        editor.Assets.AddCreate("Foliage", "New Foliage" + FoliageImporter.FileExtension, editing.CreateFoliageAt);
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

    // The selected trampler's radius, as a ring around its feet.
    private static void DrawReach(World world, Entity entity, ToolView view, ToolCanvas canvas)
    {
        float radius = world.Read<Trampler>(entity).Radius;
        if (radius <= 0)
        {
            return;
        }
        Vector3 center = world.ComputeWorldTransform(entity).Translation;
        const int segments = 48;
        Vector2[] ring = [.. Enumerable.Range(0, segments + 1)
            .Select(i => view.Project(center + new Vector3(MathF.Cos(MathF.Tau * i / segments), 0, MathF.Sin(MathF.Tau * i / segments)) * radius))
            .OfType<Vector2>()];
        if (ring.Length > 1)
        {
            canvas.Canvas.DrawPolyline(ring, 3.5f, new Vector4(0.08f, 0.08f, 0.1f, 0.8f));
            canvas.Canvas.DrawPolyline(ring, 1.5f, new Vector4(0.55f, 0.9f, 0.4f, 0.9f));
        }
    }

    public override void Stop()
    {
        Current?.End();
        Current = null;
    }
}
