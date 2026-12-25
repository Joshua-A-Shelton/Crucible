using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Crucible.Serialization;

namespace Crucible.Animation;

/// <summary>
/// A <see cref="Curve"/> of up to <see cref="MostPoints"/> points, held in
/// place so that a component can have one (ADR 0185). Without points
/// (<c>default</c>) it's 1 throughout. Saved as <c>[[time, value], …]</c>.
/// </summary>
// The layout of C++'s crucible::animation::SmallCurve (crucible/SmallCurve.h).
public readonly struct SmallCurve : IEquatable<SmallCurve>, IJsonSerialized<SmallCurve>
{
    public const int MostPoints = 8;

    [InlineArray(MostPoints)]
    private struct Storage
    {
        private CurvePoint _first;
    }

    private readonly Storage _points;
    private readonly int _count;

    /// <summary>A curve through some points, each later than the one before.</summary>
    /// <exception cref="ArgumentException">There are more than <see cref="MostPoints"/>, they aren't in order, or they aren't numbers.</exception>
    public SmallCurve(params ReadOnlySpan<CurvePoint> points)
    {
        if (points.Length > MostPoints)
        {
            throw new ArgumentException($"a SmallCurve has at most {MostPoints} points, not {points.Length}", nameof(points));
        }
        Curve.Check(points);
        points.CopyTo(_points);
        _count = points.Length;
    }

    [UnscopedRef]
    public ReadOnlySpan<CurvePoint> Points => ((ReadOnlySpan<CurvePoint>)_points)[.._count];

    /// <summary>The value at a time.</summary>
    public float Evaluate(float time)
    {
        Span<float> slopes = stackalloc float[MostPoints];
        ReadOnlySpan<CurvePoint> points = Points;
        Curve.Slopes(points, slopes);
        return Curve.Evaluate(points, slopes, time);
    }

    /// <exception cref="ArgumentException">It has more than <see cref="MostPoints"/> points.</exception>
    public static explicit operator SmallCurve(Curve curve) => new(curve.Points);

    public static implicit operator Curve(in SmallCurve curve) => new(curve.Points);

    public bool Equals(SmallCurve other) => Points.SequenceEqual(other.Points);

    public override bool Equals(object? obj) => obj is SmallCurve other && Equals(other);

    public override int GetHashCode()
    {
        HashCode hash = default;
        foreach (CurvePoint point in Points)
        {
            hash.Add(point);
        }
        return hash.ToHashCode();
    }

    public static bool operator ==(SmallCurve left, SmallCurve right) => left.Equals(right);

    public static bool operator !=(SmallCurve left, SmallCurve right) => !left.Equals(right);

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static IReadOnlyList<SerializedField> SerializedFields { get; } = new ReadOnlyCollection<SerializedField>([]); // its own, which the editor knows it by

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void WriteJson(Utf8JsonWriter writer, in SmallCurve value)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStartArray();
        foreach (CurvePoint point in value.Points)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(point.Time);
            writer.WriteNumberValue(point.Value);
            writer.WriteEndArray();
        }
        writer.WriteEndArray();
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static SmallCurve ReadJson(ref Utf8JsonReader reader)
    {
        const string what = "a curve's points, [[time, value], ...]";
        Span<CurvePoint> points = stackalloc CurvePoint[MostPoints];
        int count = 0;
        JsonValues.Expect(reader, JsonTokenType.StartArray, what);
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (count == MostPoints)
            {
                throw JsonValues.Error(reader, $"a curve has at most {MostPoints} points");
            }
            JsonValues.Expect(reader, JsonTokenType.StartArray, what);
            reader.Read();
            float time = JsonValues.ReadSingle(ref reader);
            reader.Read();
            float value = JsonValues.ReadSingle(ref reader);
            reader.Read();
            JsonValues.Expect(reader, JsonTokenType.EndArray, "the end of a point, [time, value]");
            points[count++] = new CurvePoint(time, value);
        }
        try
        {
            return new SmallCurve(points[..count]);
        }
        catch (ArgumentException)
        {
            throw JsonValues.Error(reader, "a curve's points are numbers, each later than the one before");
        }
    }
}

/// <summary>
/// A <see cref="ColorRamp"/> of up to <see cref="MostStops"/> stops, held in
/// place so that a component can have one (ADR 0185). Without stops
/// (<c>default</c>) it's white. Saved as <c>[[time, [red, green, blue]], …]</c>.
/// </summary>
// The layout of C++'s crucible::animation::SmallColorRamp (crucible/SmallCurve.h).
public readonly struct SmallColorRamp : IEquatable<SmallColorRamp>, IJsonSerialized<SmallColorRamp>
{
    public const int MostStops = 8;

    [InlineArray(MostStops)]
    private struct Storage
    {
        private ColorStop _first;
    }

    private readonly Storage _stops;
    private readonly int _count;

    /// <summary>A ramp through some stops, each later than the one before.</summary>
    /// <exception cref="ArgumentException">There are more than <see cref="MostStops"/>, they aren't in order, or they aren't numbers.</exception>
    public SmallColorRamp(params ReadOnlySpan<ColorStop> stops)
    {
        if (stops.Length > MostStops)
        {
            throw new ArgumentException($"a SmallColorRamp has at most {MostStops} stops, not {stops.Length}", nameof(stops));
        }
        ColorRamp.Check(stops);
        stops.CopyTo(_stops);
        _count = stops.Length;
    }

    [UnscopedRef]
    public ReadOnlySpan<ColorStop> Stops => ((ReadOnlySpan<ColorStop>)_stops)[.._count];

    /// <summary>The color at a time, in sRGB.</summary>
    public Vector3 Evaluate(float time) => ColorRamp.Evaluate(Stops, time);

    /// <exception cref="ArgumentException">It has more than <see cref="MostStops"/> stops.</exception>
    public static explicit operator SmallColorRamp(ColorRamp ramp) => new(ramp.Stops);

    public static implicit operator ColorRamp(in SmallColorRamp ramp) => new(ramp.Stops);

    public bool Equals(SmallColorRamp other) => Stops.SequenceEqual(other.Stops);

    public override bool Equals(object? obj) => obj is SmallColorRamp other && Equals(other);

    public override int GetHashCode()
    {
        HashCode hash = default;
        foreach (ColorStop stop in Stops)
        {
            hash.Add(stop);
        }
        return hash.ToHashCode();
    }

    public static bool operator ==(SmallColorRamp left, SmallColorRamp right) => left.Equals(right);

    public static bool operator !=(SmallColorRamp left, SmallColorRamp right) => !left.Equals(right);

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static IReadOnlyList<SerializedField> SerializedFields { get; } = new ReadOnlyCollection<SerializedField>([]); // its own, which the editor knows it by

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void WriteJson(Utf8JsonWriter writer, in SmallColorRamp value)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStartArray();
        foreach (ColorStop stop in value.Stops)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(stop.Time);
            writer.WriteStartArray();
            writer.WriteNumberValue(stop.Color.X);
            writer.WriteNumberValue(stop.Color.Y);
            writer.WriteNumberValue(stop.Color.Z);
            writer.WriteEndArray();
            writer.WriteEndArray();
        }
        writer.WriteEndArray();
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static SmallColorRamp ReadJson(ref Utf8JsonReader reader)
    {
        const string what = "a color ramp's stops, [[time, [red, green, blue]], ...]";
        Span<ColorStop> stops = stackalloc ColorStop[MostStops];
        Span<float> color = stackalloc float[3];
        int count = 0;
        JsonValues.Expect(reader, JsonTokenType.StartArray, what);
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (count == MostStops)
            {
                throw JsonValues.Error(reader, $"a color ramp has at most {MostStops} stops");
            }
            JsonValues.Expect(reader, JsonTokenType.StartArray, what);
            reader.Read();
            float time = JsonValues.ReadSingle(ref reader);
            reader.Read();
            JsonValues.Expect(reader, JsonTokenType.StartArray, "a color, [red, green, blue]");
            for (int i = 0; i < 3; ++i)
            {
                reader.Read();
                color[i] = JsonValues.ReadSingle(ref reader);
            }
            reader.Read();
            JsonValues.Expect(reader, JsonTokenType.EndArray, "the end of a color, [red, green, blue]");
            reader.Read();
            JsonValues.Expect(reader, JsonTokenType.EndArray, "the end of a stop, [time, [red, green, blue]]");
            stops[count++] = new ColorStop(time, new Vector3(color));
        }
        try
        {
            return new SmallColorRamp(stops[..count]);
        }
        catch (ArgumentException)
        {
            throw JsonValues.Error(reader, "a color ramp's stops are numbers, each later than the one before");
        }
    }
}
