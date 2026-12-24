// What the baseline's particles look like (ADR 0185): a soft disc that glows,
// or one that's lit. An entity can't have a color of its own, so these can't
// fade with age: they shrink away instead.
import crucible.material;

public struct GlowingParticle : IMaterial
{
    [Color] public float4 color = float4(1, 1, 1, 1);
    [Tooltip("Times the color: above 1 is brighter than white")]
    public float brightness = 1;
    public TextureSlot shape;
    public typealias Shading = ToonShading;

    public SurfaceData surface(SurfaceInput input)
    {
        SurfaceData s = SurfaceData.defaults(input);
        s.albedo = float3(0, 0, 0);
        s.emissive = color.rgb * brightness;
        s.alpha = color.a * shape.sample(input.uv0, float4(1, 1, 1, 1)).a;
        return s;
    }

    public ToonData shading(SurfaceInput input)
    {
        return ToonData.defaults();
    }
}

public struct LitParticle : IMaterial
{
    [Color] public float4 color = float4(1, 1, 1, 1);
    public TextureSlot shape;
    public typealias Shading = ToonShading;

    public SurfaceData surface(SurfaceInput input)
    {
        SurfaceData s = SurfaceData.defaults(input);
        const float4 sampled = shape.sample(input.uv0, float4(1, 1, 1, 1));
        s.albedo = color.rgb * sampled.rgb;
        s.alpha = color.a * sampled.a;
        return s;
    }

    public ToonData shading(SurfaceInput input)
    {
        return ToonData.defaults();
    }
}
