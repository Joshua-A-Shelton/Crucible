using System.Numerics;

namespace Crucible.Foliage.Editor;

/// <summary>What the Foliage panel's brush does to the ticked layers.</summary>
internal enum BrushMode
{
    Paint,
    Erase,
    Smooth,

    /// <summary>The whole ground at once, not a stroke.</summary>
    Fill,
}

/// <summary>A rectangle of a density map's texels.</summary>
internal readonly record struct TexelRect(int X, int Z, int Width, int Height)
{
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public TexelRect Union(TexelRect other)
    {
        if (IsEmpty || other.IsEmpty)
        {
            return IsEmpty ? other : this;
        }
        int x = Math.Min(X, other.X), z = Math.Min(Z, other.Z);
        return new TexelRect(x, z, Math.Max(X + Width, other.X + other.Width) - x, Math.Max(Z + Height, other.Z + other.Height) - z);
    }

    /// <summary>Its texels of a layer, row after row.</summary>
    public byte[] Cut(byte[] texels, int width)
    {
        byte[] cut = new byte[Width * Height];
        for (int row = 0; row < Height; ++row)
        {
            texels.AsSpan((Z + row) * width + X, Width).CopyTo(cut.AsSpan(row * Width));
        }
        return cut;
    }

    /// <summary><see cref="Cut"/>'s texels put back.</summary>
    public void Paste(byte[] cut, byte[] texels, int width)
    {
        for (int row = 0; row < Height; ++row)
        {
            cut.AsSpan(row * Width, Width).CopyTo(texels.AsSpan((Z + row) * width + X));
        }
    }
}

/// <summary>The brush: how wide in meters, how much of the way one stroke goes, and how much of it is at full strength (0 to 1).</summary>
internal readonly record struct BrushShape(float Size, float Strength, float Hardness)
{
    /// <summary>How strong it is this far from its middle: whole within Hardness of its radius, then smoothly to nothing.</summary>
    public float At(float distance)
    {
        float radius = Size / 2, hard = radius * Math.Clamp(Hardness, 0, 1);
        if (distance <= hard)
        {
            return 1;
        }
        if (distance >= radius)
        {
            return 0;
        }
        float t = (radius - distance) / (radius - hard);
        return t * t * (3 - 2 * t);
    }
}

/// <summary>
/// One stroke of the brush over a density map (ADR 0183), on the data alone.
/// What it does is worked out from the map as it was when the stroke began
/// and the strongest the brush has been over each texel, so going back and
/// forth, or slowly, makes no difference: a stroke goes Strength of the way,
/// and another goes that much of what's left.
/// </summary>
internal sealed class DensityStroke
{
    private readonly DensityData _map;
    private readonly BrushMode _mode;
    private readonly BrushShape _brush;
    private readonly Vector2 _scale; // the ground's: meters to one of the map's units
    private readonly byte[] _strongest;
    private readonly List<(string Name, byte[] Texels, byte[] Before, uint[]? Sums)> _layers = [];
    private Vector2? _last;

    public DensityStroke(DensityData map, IEnumerable<string> layers, BrushMode mode, BrushShape brush, Vector2 scale)
    {
        _map = map;
        _mode = mode;
        _brush = brush;
        _scale = scale;
        _strongest = new byte[map.Width * map.Height];
        foreach (string name in layers)
        {
            // Nothing to erase or smooth of a layer the map hasn't.
            if ((mode == BrushMode.Paint ? map.LayerAdded(name) : map.Layer(name)) is { } texels)
            {
                byte[] before = [.. texels];
                _layers.Add((name, texels, before, mode == BrushMode.Smooth ? Sums(before, map.Width, map.Height) : null));
            }
        }
    }

    public BrushMode Mode => _mode;

    /// <summary>All it has changed so far.</summary>
    public TexelRect Touched { get; private set; }

    /// <summary>The layers it paints, as they were and are.</summary>
    public IEnumerable<(string Name, byte[] Texels, byte[] Before)> Layers => _layers.Select(layer => (layer.Name, layer.Texels, layer.Before));

    /// <summary>The brush moved to a place in the ground model's X and Z, from where it was; what that changed.</summary>
    public TexelRect MoveTo(Vector2 at)
    {
        Vector2 from = (_last ?? at) * _scale, to = at * _scale;
        _last = at;
        float radius = _brush.Size / 2;
        Vector2 texel = new Vector2(_map.TexelSize) * _scale, origin = new Vector2(_map.OriginX, _map.OriginZ) * _scale;
        Vector2 low = (Vector2.Min(from, to) - new Vector2(radius) - origin) / texel;
        Vector2 high = (Vector2.Max(from, to) + new Vector2(radius) - origin) / texel;
        int x0 = (int)Math.Clamp(MathF.Floor(low.X), 0, _map.Width), x1 = (int)Math.Clamp(MathF.Ceiling(high.X), 0, _map.Width);
        int z0 = (int)Math.Clamp(MathF.Floor(low.Y), 0, _map.Height), z1 = (int)Math.Clamp(MathF.Ceiling(high.Y), 0, _map.Height);
        TexelRect rect = new(x0, z0, x1 - x0, z1 - z0);
        if (rect.IsEmpty || _layers.Count == 0)
        {
            return default;
        }
        Vector2 along = to - from;
        float length = along.LengthSquared();
        int blur = Math.Clamp((int)(radius / 4 / MathF.Max(texel.X, 1e-6f)), 1, 64);
        for (int z = z0; z < z1; ++z)
        {
            for (int x = x0; x < x1; ++x)
            {
                Vector2 middle = origin + new Vector2(x + 0.5f, z + 0.5f) * texel;
                float t = length > 0 ? Math.Clamp(Vector2.Dot(middle - from, along) / length, 0, 1) : 0;
                byte strong = (byte)MathF.Round(_brush.At(Vector2.Distance(middle, from + along * t)) * 255);
                int index = z * _map.Width + x;
                if (strong <= _strongest[index])
                {
                    continue;
                }
                _strongest[index] = strong;
                float much = Math.Clamp(_brush.Strength, 0, 1) * strong / 255;
                foreach ((_, byte[] texels, byte[] before, uint[]? sums) in _layers)
                {
                    float was = before[index];
                    // Rounded the way it's going, so weak strokes still get to the end.
                    texels[index] = _mode switch
                    {
                        BrushMode.Erase => (byte)MathF.Floor(was * (1 - much)),
                        BrushMode.Smooth => (byte)MathF.Round(was + (Average(sums!, x, z, blur) - was) * much),
                        _ => (byte)MathF.Min(MathF.Ceiling(was + (255 - was) * much), 255),
                    };
                }
            }
        }
        Touched = Touched.Union(rect);
        return rect;
    }

    // Everything above and left of each corner added up: any rectangle's sum
    // is then four of them (wrapping around doesn't matter to the difference).
    private static uint[] Sums(byte[] texels, int width, int height)
    {
        uint[] sums = new uint[(width + 1) * (height + 1)];
        for (int z = 0; z < height; ++z)
        {
            uint row = 0;
            for (int x = 0; x < width; ++x)
            {
                row = unchecked(row + texels[z * width + x]);
                sums[(z + 1) * (width + 1) + x + 1] = unchecked(sums[z * (width + 1) + x + 1] + row);
            }
        }
        return sums;
    }

    private float Average(uint[] sums, int x, int z, int reach)
    {
        int left = Math.Max(x - reach, 0), right = Math.Min(x + reach + 1, _map.Width);
        int top = Math.Max(z - reach, 0), bottom = Math.Min(z + reach + 1, _map.Height), stride = _map.Width + 1;
        uint sum = unchecked(sums[bottom * stride + right] - sums[top * stride + right] - sums[bottom * stride + left] + sums[top * stride + left]);
        return (float)sum / ((right - left) * (bottom - top));
    }
}
