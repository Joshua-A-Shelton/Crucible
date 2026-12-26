using System.Numerics;
using Crucible.UI;

namespace Crucible.Particles.Editor;

/// <summary>Where an emitter's particles start, drawn as lines (ADR 0185).</summary>
internal static class EmitterShapes
{
    private static readonly Vector4 _back = new(0.05f, 0.05f, 0.06f, 0.7f);

    public static readonly Vector4 Color = new(1, 0.72f, 0.35f, 0.95f);
    public static readonly Vector4 Quiet = new(1, 0.72f, 0.35f, 0.4f);
    public static readonly Vector4 BoundsColor = new(0.75f, 0.75f, 0.75f, 0.5f);

    /// <summary>An emitter's shape, its effect placed by <paramref name="effect"/>.</summary>
    public static void Draw(EmitterData emitter, in Matrix4x4 effect, Func<Vector3, Vector2?> project, Canvas canvas, Vector4 color)
    {
        Matrix4x4 place = effect;
        void Line(params ReadOnlySpan<Vector3> points) => Lines(points, place, project, canvas, color);
        float angle = float.DegreesToRadians(emitter.Angle);
        switch (emitter.Shape)
        {
            case EmitterShape.Point:
                Line(new Vector3(-0.1f, 0, 0), new Vector3(0.1f, 0, 0));
                Line(new Vector3(0, 0, -0.1f), new Vector3(0, 0, 0.1f));
                Line(Vector3.Zero, new Vector3(0, 0.4f, 0));
                break;
            case EmitterShape.Sphere:
                Line(Circle(emitter.Radius, Vector3.UnitX, Vector3.UnitZ));
                Line(Circle(emitter.Radius, Vector3.UnitX, Vector3.UnitY));
                Line(Circle(emitter.Radius, Vector3.UnitZ, Vector3.UnitY));
                break;
            case EmitterShape.Cone:
                {
                    float reach = MathF.Max(emitter.Radius, 0.5f);
                    Line(Circle(emitter.Radius, Vector3.UnitX, Vector3.UnitZ));
                    Line([.. Circle(emitter.Radius + reach * MathF.Sin(angle), Vector3.UnitX, Vector3.UnitZ)
                    .Select(point => point + new Vector3(0, reach * MathF.Cos(angle), 0))]);
                    foreach (Vector3 side in _sides)
                    {
                        Vector3 from = side * emitter.Radius;
                        Line(from, from + (side * MathF.Sin(angle) + Vector3.UnitY * MathF.Cos(angle)) * reach);
                    }
                    break;
                }
            case EmitterShape.Box:
                Box(-emitter.BoxSize * 0.5f, emitter.BoxSize * 0.5f, place, project, canvas, color);
                break;
            case EmitterShape.Ring:
                Line(Circle(emitter.Radius, Vector3.UnitX, Vector3.UnitZ));
                foreach (Vector3 side in _sides)
                {
                    Vector3 from = side * emitter.Radius;
                    Line(from, from + (side * MathF.Cos(angle) + Vector3.UnitY * MathF.Sin(angle)) * 0.3f);
                }
                break;
        }
    }

    /// <summary>A 2D emitter's.</summary>
    public static void Draw2D(EmitterData emitter, in Matrix4x4 effect, Func<Vector3, Vector2?> project, Canvas canvas, Vector4 color)
    {
        Matrix4x4 place = effect;
        void Line(params ReadOnlySpan<Vector3> points) => Lines(points, place, project, canvas, color);
        switch (emitter.Shape2D)
        {
            case EmitterShape2D.Point:
                Line(new Vector3(-0.1f, 0, 0), new Vector3(0.1f, 0, 0));
                Line(Vector3.Zero, new Vector3(0, 0.4f, 0));
                break;
            case EmitterShape2D.Circle:
                Line(Circle(emitter.Radius, Vector3.UnitX, Vector3.UnitY));
                break;
            case EmitterShape2D.Fan:
                {
                    float reach = MathF.Max(emitter.Radius, 0.5f), angle = float.DegreesToRadians(emitter.Angle);
                    Vector3[] far = [.. Enumerable.Range(-12, 25).Select(i => i / 12f).Select(side =>
                        new Vector3(emitter.Radius * side + reach * MathF.Sin(angle * side), reach * MathF.Cos(angle * side), 0))];
                    Line([new Vector3(-emitter.Radius, 0, 0), .. far, new Vector3(emitter.Radius, 0, 0), new Vector3(-emitter.Radius, 0, 0)]);
                    break;
                }
            case EmitterShape2D.Rectangle:
                Rectangle(-emitter.BoxSize * 0.5f, emitter.BoxSize * 0.5f, place, project, canvas, color);
                break;
        }
    }

    /// <summary>In the plane, at the lower corner's depth.</summary>
    public static void Rectangle(Vector3 low, Vector3 high, in Matrix4x4 place, Func<Vector3, Vector2?> project, Canvas canvas, Vector4 color)
    {
        float z = place.IsIdentity ? low.Z : 0;
        Lines([new Vector3(low.X, low.Y, z), new Vector3(high.X, low.Y, z), new Vector3(high.X, high.Y, z), new Vector3(low.X, high.Y, z), new Vector3(low.X, low.Y, z)],
            place, project, canvas, color);
    }

    private static readonly Vector3[] _sides = [Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitX, -Vector3.UnitZ];

    public static void Box(Vector3 low, Vector3 high, in Matrix4x4 place, Func<Vector3, Vector2?> project, Canvas canvas, Vector4 color)
    {
        for (int i = 0; i < 4; ++i)
        {
            float a = (i & 1) != 0 ? 1 : 0, b = (i & 2) != 0 ? 1 : 0;
            foreach ((Vector3 from, Vector3 to) in new[]
                     {
                         (new Vector3(0, a, b), new Vector3(1, a, b)), (new Vector3(a, 0, b), new Vector3(a, 1, b)),
                         (new Vector3(a, b, 0), new Vector3(a, b, 1)),
                     })
            {
                Lines([low + (high - low) * from, low + (high - low) * to], place, project, canvas, color);
            }
        }
    }

    private static Vector3[] Circle(float radius, Vector3 right, Vector3 up) =>
        [.. Enumerable.Range(0, 49).Select(i => (right * MathF.Cos(MathF.Tau * i / 48) + up * MathF.Sin(MathF.Tau * i / 48)) * radius)];

    // A dark line under each, to show on anything.
    private static void Lines(ReadOnlySpan<Vector3> points, in Matrix4x4 place, Func<Vector3, Vector2?> project, Canvas canvas, Vector4 color)
    {
        Vector2?[] at = new Vector2?[points.Length];
        for (int i = 0; i < points.Length; ++i)
        {
            at[i] = project(Vector3.Transform(points[i], place));
        }
        for (int layer = 0; layer < 2; ++layer)
        {
            for (int i = 1; i < at.Length; ++i)
            {
                if (at[i - 1] is { } from && at[i] is { } to)
                {
                    canvas.DrawLine(from, to, layer == 0 ? 3 : 1.25f, layer == 0 ? _back with { W = _back.W * color.W } : color);
                }
            }
        }
    }
}
