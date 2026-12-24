using System.Numerics;
using Crucible.Animation;

namespace Crucible.Tests;

// Values that change over time (ADR 0185).
public class CurveTests
{
    [Test]
    public async Task ACurveGoesThroughItsPointsAndNeverPastThem()
    {
        Curve curve = new(new(0, 0), new(0.1f, 1), new(0.5f, 0.9f), new(0.6f, 0.9f), new(1, 0.2f));
        foreach (CurvePoint point in curve.Points.ToArray())
        {
            await Assert.That(curve.Evaluate(point.Time)).IsEqualTo(point.Value).Within(1e-5f);
        }
        CurvePoint[] points = curve.Points.ToArray();
        for (int i = 1; i < points.Length; ++i)
        {
            (float low, float high) = (MathF.Min(points[i - 1].Value, points[i].Value), MathF.Max(points[i - 1].Value, points[i].Value));
            float last = points[i - 1].Value;
            for (int step = 0; step <= 50; ++step)
            {
                float value = curve.Evaluate(float.Lerp(points[i - 1].Time, points[i].Time, step / 50f));
                await Assert.That(value).IsBetween(low - 1e-5f, high + 1e-5f);
                // Only ever toward the next point.
                await Assert.That((value - last) * (points[i].Value - points[i - 1].Value)).IsGreaterThanOrEqualTo(-1e-5f);
                last = value;
            }
        }
        await Assert.That(curve.Evaluate(-1)).IsEqualTo(0f);
        await Assert.That(curve.Evaluate(2)).IsEqualTo(0.2f);
        await Assert.That(curve.Evaluate(float.NaN)).IsEqualTo(0f);
    }

    [Test]
    public async Task TwoPointsAreAStraightLine()
    {
        Curve line = new(new(0, 1), new(2, 5));
        await Assert.That(line.Evaluate(0.5f)).IsEqualTo(2f).Within(1e-5f);
        await Assert.That(line.Evaluate(1.5f)).IsEqualTo(4f).Within(1e-5f);
        await Assert.That(new Curve(new CurvePoint(0.5f, 3)).Evaluate(0.9f)).IsEqualTo(3f);
        await Assert.That(default(Curve).Evaluate(0.9f)).IsEqualTo(1f);
    }

    [Test]
    public async Task ARampBlendsStraightBetweenItsColors()
    {
        ColorRamp ramp = new(new(0.25f, Vector3.UnitX), new(0.75f, Vector3.UnitZ));
        await Assert.That(ramp.Evaluate(0)).IsEqualTo(Vector3.UnitX);
        await Assert.That(ramp.Evaluate(0.5f)).IsEqualTo(new Vector3(0.5f, 0, 0.5f));
        await Assert.That(ramp.Evaluate(1)).IsEqualTo(Vector3.UnitZ);
        await Assert.That(default(ColorRamp).Evaluate(0.5f)).IsEqualTo(Vector3.One);
    }

    [Test]
    public async Task TheyAreValues()
    {
        await Assert.That(new Curve(new(0, 1), new(1, 2)) == new Curve(new(0, 1), new(1, 2))).IsTrue();
        await Assert.That(new Curve(new(0, 1), new(1, 2)) == default).IsFalse();
        await Assert.That(new ColorRamp(new ColorStop(0, Vector3.One)) == new ColorRamp(new ColorStop(0, Vector3.One))).IsTrue();
        Assert.Throws<ArgumentException>(() => _ = new Curve(new(0, 1), new(0, 2)));
        Assert.Throws<ArgumentException>(() => _ = new ColorRamp(new ColorStop(float.NaN, Vector3.One)));
    }
}
