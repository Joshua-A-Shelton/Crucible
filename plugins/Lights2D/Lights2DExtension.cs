using System.Numerics;
using Crucible.Ecs;
using Crucible.Editor;
using Crucible.Render2D;

namespace Crucible.Lights2D.Editor;

/// <summary>
/// The official plugin Lights2D (ADR 0139): the selected 2D light's range,
/// and a spot's cone, drawn over the viewports as gizmos (ADR 0113),
/// whatever tool is on. Making the lights (Create > 2D > Lights) stays the
/// editor's. Only the editor's public API.
/// </summary>
public sealed class Lights2DExtension : EditorExtension
{
    private static readonly Vector4 _line = new(1f, 0.85f, 0.35f, 0.9f), _edge = new(0.08f, 0.08f, 0.1f, 0.8f);

    /// <summary>Gizmos drawn since it started (for the checks).</summary>
    internal static int Drawn { get; private set; }

    public override void Start(EditorContext editor)
    {
        editor.Scene.AddGizmo<PointLight2D>((entity, view, canvas) =>
        {
            if (editor.Scene.World is { } world)
            {
                Draw(world, entity, view, canvas, world.Read<PointLight2D>(entity).Range, 0, 0);
            }
        });
        editor.Scene.AddGizmo<SpotLight2D>((entity, view, canvas) =>
        {
            if (editor.Scene.World is { } world && world.Read<SpotLight2D>(entity) is var spot)
            {
                Draw(world, entity, view, canvas, spot.Range, spot.OuterConeAngle, spot.InnerConeAngle);
            }
        });
    }

    // A light's range as a circle, or a spot's cone (outer, with the inner's
    // edges), in the world's XY plane, unscaled: a light's range is in meters.
    private static void Draw(World world, Entity entity, ToolView view, ToolCanvas canvas, float range, float outer, float inner)
    {
        if (range <= 0)
        {
            return;
        }
        ++Drawn;
        Matrix4x4 matrix = world.ComputeWorldTransform(entity);
        Vector3 center = matrix.Translation;
        Vector2 down = Vector2.Normalize(new Vector2(-matrix.M21, -matrix.M22) is { } d && d != Vector2.Zero ? d : -Vector2.UnitY);
        Vector2? At(Vector2 offset) => view.Project(center + new Vector3(offset, 0));
        void Line(List<Vector2> points)
        {
            if (points.Count > 1)
            {
                canvas.Canvas.DrawPolyline([.. points], 3.5f, _edge);
                canvas.Canvas.DrawPolyline([.. points], 1.5f, _line);
            }
        }
        Vector2 Turned(float angle) =>
            new(down.X * MathF.Cos(angle) - down.Y * MathF.Sin(angle), down.X * MathF.Sin(angle) + down.Y * MathF.Cos(angle));
        const int segments = 48;
        if (outer <= 0)
        {
            Line([.. Enumerable.Range(0, segments + 1).Select(i => At(Turned(MathF.Tau * i / segments) * range)).OfType<Vector2>()]);
            return;
        }
        float half = MathF.Min(outer, MathF.Tau) * 0.5f;
        List<Vector2> cone = [.. new[] { At(Vector2.Zero) }.OfType<Vector2>()];
        cone.AddRange(Enumerable.Range(0, segments + 1).Select(i => At(Turned(-half + 2 * half * i / segments) * range)).OfType<Vector2>());
        if (At(Vector2.Zero) is { } origin)
        {
            cone.Add(origin);
        }
        Line(cone);
        if (inner > 0 && inner < outer)
        {
            foreach (float side in new[] { -inner * 0.5f, inner * 0.5f })
            {
                Line([.. new[] { At(Vector2.Zero), At(Turned(side) * range) }.OfType<Vector2>()]);
            }
        }
    }
}
