using System.Numerics;
using Crucible.Animation;
using Crucible.Serialization;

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

    [Test]
    public async Task ASmallCurveIsTheCurveThroughItsPoints()
    {
        CurvePoint[] points = [new(0, 0), new(0.1f, 1), new(0.5f, 0.9f), new(0.6f, 0.9f), new(1, 0.2f)];
        Curve curve = new(points);
        SmallCurve small = (SmallCurve)curve;
        for (int i = -5; i <= 105; ++i)
        {
            await Assert.That(small.Evaluate(i / 100f)).IsEqualTo(curve.Evaluate(i / 100f));
        }
        await Assert.That((Curve)small == curve).IsTrue();
        await Assert.That(small == new SmallCurve(points)).IsTrue();
        await Assert.That(small == default).IsFalse();
        await Assert.That(default(SmallCurve).Evaluate(0.4f)).IsEqualTo(1f);
        await Assert.That(default(SmallCurve).Points.Length).IsEqualTo(0);

        ColorRamp ramp = new(new(0.25f, Vector3.UnitX), new(0.75f, Vector3.UnitZ));
        SmallColorRamp smallRamp = (SmallColorRamp)ramp;
        await Assert.That(smallRamp.Evaluate(0.5f)).IsEqualTo(ramp.Evaluate(0.5f));
        await Assert.That((ColorRamp)smallRamp == ramp).IsTrue();
        await Assert.That(default(SmallColorRamp).Evaluate(0.5f)).IsEqualTo(Vector3.One);
    }

    [Test]
    public async Task ASmallCurveHoldsEightPointsInOrder()
    {
        CurvePoint[] points = [.. Enumerable.Range(0, 9).Select(i => new CurvePoint(i, i))];
        await Assert.That(new SmallCurve(points.AsSpan(0, 8)).Points.Length).IsEqualTo(8);
        await Assert.That(() => new SmallCurve(points)).Throws<ArgumentException>();
        await Assert.That(() => (SmallCurve)new Curve(points)).Throws<ArgumentException>();
        await Assert.That(() => new SmallCurve(new(1, 0), new(0, 0))).Throws<ArgumentException>();
        ColorStop[] stops = [.. Enumerable.Range(0, 9).Select(i => new ColorStop(i, Vector3.One))];
        await Assert.That(new SmallColorRamp(stops.AsSpan(0, 8)).Stops.Length).IsEqualTo(8);
        await Assert.That(() => new SmallColorRamp(stops)).Throws<ArgumentException>();
    }

    // Without the writer's line breaks.
    private static string Saved<T>(in T value) where T : IJsonSerialized<T> => string.Concat(Json.SerializeToString(value).Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public async Task SmallCurvesAreSavedAsEffectsCurvesAre()
    {
        SmallCurve curve = new(new(0, 1), new(0.5f, 0.25f), new(1, 0));
        await Assert.That(Saved(curve)).IsEqualTo("[[0,1],[0.5,0.25],[1,0]]");
        await Assert.That(Json.Deserialize<SmallCurve>("[[0,1],[0.5,0.25],[1,0]]") == curve).IsTrue();
        await Assert.That(Saved(default(SmallCurve))).IsEqualTo("[]");
        await Assert.That(Json.Deserialize<SmallCurve>("[]") == default).IsTrue();
        SmallColorRamp ramp = new(new(0, Vector3.One), new(1, new Vector3(0.5f, 0.25f, 0)));
        await Assert.That(Saved(ramp)).IsEqualTo("[[0,[1,1,1]],[1,[0.5,0.25,0]]]");
        await Assert.That(Json.Deserialize<SmallColorRamp>("[[0,[1,1,1]],[1,[0.5,0.25,0]]]") == ramp).IsTrue();

        string nine = $"[{string.Join(",", Enumerable.Range(0, 9).Select(i => $"[{i},1]"))}]";
        await Assert.That(() => Json.Deserialize<SmallCurve>(nine)).Throws<System.Text.Json.JsonException>().WithMessageContaining("at most 8 points");
        foreach (string wrong in (string[])["[[1,0],[0,0]]", "[[0]]", "[[0,1,2]]", "[0,1]", "{}", "[[\"NaN\",1]]"])
        {
            await Assert.That(() => Json.Deserialize<SmallCurve>(wrong)).Throws<System.Text.Json.JsonException>();
        }
        foreach (string wrong in (string[])["[[1,[0,0,0]],[0,[0,0,0]]]", "[[0,[1,1]]]", "[[0,1]]", "[[0,[1,1,1,1]]]"])
        {
            await Assert.That(() => Json.Deserialize<SmallColorRamp>(wrong)).Throws<System.Text.Json.JsonException>();
        }
    }
}
