using System.Numerics;

namespace Crucible.Animation;

/// <summary>A point of a <see cref="Curve"/>.</summary>
public readonly record struct CurvePoint(float Time, float Value);

/// <summary>
/// A number that changes over time, or over a life from 0 to 1 (ADR 0185):
/// points joined smoothly, never going past them, so what's between two
/// points is between their values. Before the first and after the last it
/// holds theirs. Without points (<c>default</c>) it's 1 throughout.
/// </summary>
public readonly struct Curve : IEquatable<Curve>
{
    private readonly CurvePoint[]? _points;
    private readonly float[]? _slopes; // at each point

    /// <summary>A curve through some points, each later than the one before.</summary>
    /// <exception cref="ArgumentException">They aren't in order, or aren't numbers.</exception>
    public Curve(params ReadOnlySpan<CurvePoint> points)
    {
        Check(points);
        _points = points.ToArray();
        _slopes = new float[points.Length];
        Slopes(points, _slopes);
    }

    internal static void Check(ReadOnlySpan<CurvePoint> points)
    {
        for (int i = 0; i < points.Length; ++i)
        {
            if (!float.IsFinite(points[i].Time) || !float.IsFinite(points[i].Value) ||
                (i > 0 && points[i].Time <= points[i - 1].Time))
            {
                throw new ArgumentException("a curve's points are numbers, each later than the one before", nameof(points));
            }
        }
    }

    public ReadOnlySpan<CurvePoint> Points => _points;

    /// <summary>The value at a time.</summary>
    public float Evaluate(float time) => Evaluate(_points, _slopes, time);

    internal static float Evaluate(ReadOnlySpan<CurvePoint> points, ReadOnlySpan<float> slopes, float time)
    {
        if (points.IsEmpty)
        {
            return 1;
        }
        if (!(time > points[0].Time))
        {
            return points[0].Value;
        }
        if (time >= points[^1].Time)
        {
            return points[^1].Value;
        }
        int after = 1;
        while (points[after].Time <= time)
        {
            ++after;
        }
        CurvePoint a = points[after - 1], b = points[after];
        float width = b.Time - a.Time, t = (time - a.Time) / width, left = 1 - t;
        // A cubic Hermite curve.
        return a.Value * (1 + 2 * t) * left * left + b.Value * (3 - 2 * t) * t * t +
            width * (slopes[after - 1] * t * left * left - slopes[after] * t * t * left);
    }

    // Fritsch and Butland's slopes: flat at a peak, and gentle enough between
    // that no part rises where its points don't.
    internal static void Slopes(ReadOnlySpan<CurvePoint> points, Span<float> slopes)
    {
        if (points.Length < 2)
        {
            slopes.Clear();
            return;
        }
        static float Width(ReadOnlySpan<CurvePoint> points, int i) => points[i + 1].Time - points[i].Time;
        static float Rise(ReadOnlySpan<CurvePoint> points, int i) => (points[i + 1].Value - points[i].Value) / Width(points, i);
        // An end goes straight to its neighbor.
        slopes[0] = Rise(points, 0);
        slopes[points.Length - 1] = Rise(points, points.Length - 2);
        for (int i = 1; i < points.Length - 1; ++i)
        {
            float before = Rise(points, i - 1), after = Rise(points, i);
            if (before * after > 0)
            {
                float a = Width(points, i) * 2 + Width(points, i - 1), b = Width(points, i) + Width(points, i - 1) * 2;
                slopes[i] = (a + b) / (a / before + b / after);
            }
            else
            {
                slopes[i] = 0;
            }
        }
    }

    public bool Equals(Curve other) => Points.SequenceEqual(other.Points);

    public override bool Equals(object? obj) => obj is Curve other && Equals(other);

    public override int GetHashCode()
    {
        HashCode hash = default;
        foreach (CurvePoint point in Points)
        {
            hash.Add(point);
        }
        return hash.ToHashCode();
    }

    public static bool operator ==(Curve left, Curve right) => left.Equals(right);

    public static bool operator !=(Curve left, Curve right) => !left.Equals(right);
}

/// <summary>A color of a <see cref="ColorRamp"/>, in sRGB from 0 to 1.</summary>
public readonly record struct ColorStop(float Time, Vector3 Color);

/// <summary>
/// A color that changes over time, or over a life from 0 to 1 (ADR 0185):
/// stops, blended straight from each to the next. Before the first and after
/// the last it holds theirs. Without stops (<c>default</c>) it's white.
/// </summary>
public readonly struct ColorRamp : IEquatable<ColorRamp>
{
    private readonly ColorStop[]? _stops;

    /// <summary>A ramp through some stops, each later than the one before.</summary>
    /// <exception cref="ArgumentException">They aren't in order, or aren't numbers.</exception>
    public ColorRamp(params ReadOnlySpan<ColorStop> stops)
    {
        Check(stops);
        _stops = stops.ToArray();
    }

    internal static void Check(ReadOnlySpan<ColorStop> stops)
    {
        for (int i = 0; i < stops.Length; ++i)
        {
            Vector3 color = stops[i].Color;
            if (!float.IsFinite(stops[i].Time) || !float.IsFinite(color.X + color.Y + color.Z) ||
                (i > 0 && stops[i].Time <= stops[i - 1].Time))
            {
                throw new ArgumentException("a color ramp's stops are numbers, each later than the one before", nameof(stops));
            }
        }
    }

    public ReadOnlySpan<ColorStop> Stops => _stops;

    /// <summary>The color at a time, in sRGB.</summary>
    public Vector3 Evaluate(float time) => Evaluate(_stops, time);

    internal static Vector3 Evaluate(ReadOnlySpan<ColorStop> stops, float time)
    {
        if (stops.IsEmpty)
        {
            return Vector3.One;
        }
        if (!(time > stops[0].Time))
        {
            return stops[0].Color;
        }
        if (time >= stops[^1].Time)
        {
            return stops[^1].Color;
        }
        int after = 1;
        while (stops[after].Time <= time)
        {
            ++after;
        }
        ColorStop a = stops[after - 1], b = stops[after];
        return Vector3.Lerp(a.Color, b.Color, (time - a.Time) / (b.Time - a.Time));
    }

    public bool Equals(ColorRamp other) => Stops.SequenceEqual(other.Stops);

    public override bool Equals(object? obj) => obj is ColorRamp other && Equals(other);

    public override int GetHashCode()
    {
        HashCode hash = default;
        foreach (ColorStop stop in Stops)
        {
            hash.Add(stop);
        }
        return hash.ToHashCode();
    }

    public static bool operator ==(ColorRamp left, ColorRamp right) => left.Equals(right);

    public static bool operator !=(ColorRamp left, ColorRamp right) => !left.Equals(right);
}
