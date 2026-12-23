namespace ForestBench;

/// <summary>
/// The ground's height, as make_forest.py builds it: the hills' formula at
/// the corners of 2.5 m squares, each split along one diagonal, so tufts
/// stand on the triangles and not on the curve they approximate.
/// </summary>
internal static class Ground
{
    /// <summary>Half the ground's side, in meters.</summary>
    public const float Half = 100;
    private const float Cell = 2.5f;

    public static float Height(float x, float z)
    {
        float i = MathF.Floor(x / Cell), j = MathF.Floor(z / Cell);
        float u = x / Cell - i, v = z / Cell - j;
        float x0 = i * Cell, z0 = j * Cell;
        float near = Hills(x0, z0), far = Hills(x0 + Cell, z0 + Cell);
        // The diagonal from (x0, z0) to (x1, z1).
        return u > v
            ? near + (Hills(x0 + Cell, z0) - near) * (u - v) + (far - near) * v
            : near + (Hills(x0, z0 + Cell) - near) * (v - u) + (far - near) * u;
    }

    private static float Hills(float x, float z) =>
        2.2f * MathF.Sin(x * 0.045f) * MathF.Cos(z * 0.038f) +
        1.1f * MathF.Sin(x * 0.11f + 1.3f) * MathF.Sin(z * 0.09f) + 0.8f * MathF.Cos(z * 0.021f + 0.5f);
}
