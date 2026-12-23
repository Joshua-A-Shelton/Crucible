using System.Numerics;
using Crucible.Foliage.Editor;

namespace Crucible.Tests.Foliage;

// The brush over a density map (ADR 0183): strokes on the data alone.
public class DensityBrushTests
{
    // 20 m square, half a meter a texel, its middle at the origin.
    private static DensityData Map(byte value, params string[] layers) => DensityData.Filled(-10, -10, 20, 20, 0.5f, layers, value);

    private static byte At(DensityData map, string layer, float x, float z) =>
        map.Layer(layer)![(int)((z + 10) * 2) * map.Width + (int)((x + 10) * 2)];

    private static DensityStroke Stroke(DensityData map, BrushMode mode, BrushShape brush, params Vector2[] through)
    {
        DensityStroke stroke = new(map, ["Grass"], mode, brush, Vector2.One);
        foreach (Vector2 at in through)
        {
            stroke.MoveTo(at);
        }
        return stroke;
    }

    [Test]
    public async Task TheBrushFadesFromItsHardPartToItsEdge()
    {
        BrushShape brush = new(8, 1, 0.5f);
        await Assert.That((brush.At(0), brush.At(2), brush.At(3), brush.At(4), brush.At(9))).IsEqualTo((1f, 1f, 0.5f, 0f, 0f));
        await Assert.That((new BrushShape(8, 1, 1).At(3.9f), new BrushShape(8, 1, 1).At(4.1f))).IsEqualTo((1f, 0f));
    }

    [Test]
    public async Task AStrokePaintsWithinTheBrushOnly()
    {
        DensityData map = Map(0, "Grass", "Flower");
        DensityStroke stroke = Stroke(map, BrushMode.Paint, new BrushShape(4, 1, 1), Vector2.Zero);
        await Assert.That((At(map, "Grass", 0, 0), At(map, "Grass", 1.5f, 0), At(map, "Grass", 2.5f, 0))).IsEqualTo(((byte)255, (byte)255, (byte)0));
        await Assert.That(map.Layer("Flower")!.All(texel => texel == 0)).IsTrue();
        await Assert.That(stroke.Touched).IsEqualTo(new TexelRect(16, 16, 8, 8));
    }

    [Test]
    public async Task HowManyMovesAStrokeIsMakesNoDifference()
    {
        BrushShape brush = new(4, 0.4f, 0.5f);
        DensityData once = Map(100, "Grass"), slowly = Map(100, "Grass");
        Stroke(once, BrushMode.Paint, brush, new(-6, 0), new(6, 0));
        // There, back, and there again, in small steps.
        Stroke(slowly, BrushMode.Paint, brush, [.. Enumerable.Range(0, 73).Select(i => new Vector2(-6 + MathF.Abs(24 - (i + 24) % 48) / 2f, 0)), new(-6, 0), new(6, 0)]);
        int most = once.Layer("Grass")!.Zip(slowly.Layer("Grass")!).Max(pair => Math.Abs(pair.First - pair.Second));
        await Assert.That(most).IsLessThanOrEqualTo(1);
        await Assert.That(At(once, "Grass", 3, 0)).IsEqualTo((byte)162); // 100 and 40% of the way to 255
    }

    [Test]
    public async Task WeakStrokesGetThereInTheEnd()
    {
        DensityData map = Map(0, "Grass");
        for (int i = 0; i < 600; ++i)
        {
            Stroke(map, BrushMode.Paint, new BrushShape(4, 0.01f, 1), Vector2.Zero);
        }
        await Assert.That(At(map, "Grass", 0, 0)).IsEqualTo((byte)255);
        for (int i = 0; i < 600; ++i)
        {
            Stroke(map, BrushMode.Erase, new BrushShape(4, 0.01f, 1), Vector2.Zero);
        }
        await Assert.That(At(map, "Grass", 0, 0)).IsEqualTo((byte)0);
    }

    [Test]
    public async Task SmoothEvensOutAnEdgeAndLeavesTheEvenAlone()
    {
        DensityData map = Map(0, "Grass");
        byte[] texels = map.Layer("Grass")!;
        for (int i = 0; i < texels.Length; ++i)
        {
            texels[i] = i % map.Width < map.Width / 2 ? (byte)0 : (byte)200;
        }
        Stroke(map, BrushMode.Smooth, new BrushShape(16, 1, 1), Vector2.Zero);
        await Assert.That(At(map, "Grass", -0.25f, 0)).IsBetween((byte)60, (byte)99);
        await Assert.That(At(map, "Grass", 0.25f, 0)).IsBetween((byte)101, (byte)140);
        await Assert.That((At(map, "Grass", -5, 0), At(map, "Grass", 5, 0))).IsEqualTo(((byte)0, (byte)200));
        DensityData full = Map(255, "Grass");
        Stroke(full, BrushMode.Smooth, new BrushShape(40, 1, 1), Vector2.Zero);
        await Assert.That(full.Layer("Grass")!.All(texel => texel == 255)).IsTrue();
    }

    [Test]
    public async Task TheBrushIsRoundOnAScaledGround()
    {
        DensityData map = Map(0, "Grass");
        new DensityStroke(map, ["Grass"], BrushMode.Paint, new BrushShape(4, 1, 1), new Vector2(4, 1)).MoveTo(Vector2.Zero);
        await Assert.That((At(map, "Grass", 1, 0), At(map, "Grass", 0, 1), At(map, "Grass", 0, 2.5f))).IsEqualTo(((byte)0, (byte)255, (byte)0));
    }

    [Test]
    public async Task ALayerTheMapHasntIsAddedByPaintingOnly()
    {
        DensityData map = Map(255, "Flower");
        Stroke(map, BrushMode.Erase, new BrushShape(4, 1, 1), Vector2.Zero);
        await Assert.That(map.Layer("Grass")).IsNull();
        DensityStroke off = Stroke(map, BrushMode.Paint, new BrushShape(4, 1, 1), new Vector2(50, 50));
        await Assert.That(off.Touched.IsEmpty).IsTrue();
        Stroke(map, BrushMode.Paint, new BrushShape(4, 1, 1), Vector2.Zero);
        await Assert.That((At(map, "Grass", 0, 0), At(map, "Grass", 5, 5))).IsEqualTo(((byte)255, (byte)0));
    }

    [Test]
    public async Task ARectangleIsCutAndPutBack()
    {
        byte[] texels = [.. Enumerable.Range(0, 20).Select(i => (byte)i)]; // 5 across
        TexelRect rect = new(1, 1, 2, 3);
        byte[] cut = rect.Cut(texels, 5);
        await Assert.That(cut.SequenceEqual(new byte[] { 6, 7, 11, 12, 16, 17 })).IsTrue();
        byte[] blank = new byte[20];
        rect.Paste(cut, blank, 5);
        await Assert.That((blank[6], blank[17], blank[5], blank[8])).IsEqualTo(((byte)6, (byte)17, (byte)0, (byte)0));
        await Assert.That(rect.Union(new TexelRect(4, 0, 1, 1))).IsEqualTo(new TexelRect(1, 0, 4, 4));
        await Assert.That(default(TexelRect).Union(rect)).IsEqualTo(rect);
    }
}
