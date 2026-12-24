// What the particles look like (ADR 0185): a soft disc that glows, or one
// that's lit. An entity can't have a color of its own, so as entities they
// can't fade with age: they shrink away instead. The plugin's have colors.
import crucible.material;

public struct GlowingParticle : IMaterial, IParticleMaterial
{
    [Color] public float4 color = float4(1, 1, 1, 1);
    [Tooltip("Times the color: above 1 is brighter than white")]
    public float brightness = 1;
    [Tooltip("1 adds light to what's behind it, 0 covers it")]
    public float additive = 0;
    public TextureSlot shape;
    public typealias Shading = ToonShading;

    public SurfaceData surface(SurfaceInput input)
    {
        SurfaceData s = SurfaceData.defaults(input);
        s.albedo = float3(0, 0, 0);
        s.emissive = color.rgb * input.color.rgb * brightness;
        s.additive = additive;
        s.alpha = color.a * input.color.a * shape.sample(input.uv0, float4(1, 1, 1, 1)).a;
        return s;
    }

    public ToonData shading(SurfaceInput input)
    {
        return ToonData.defaults();
    }
}

public struct LitParticle : IMaterial, IParticleMaterial
{
    [Color] public float4 color = float4(1, 1, 1, 1);
    [Tooltip("Fades this many meters before it meets something solid; 0 for not at all")]
    public float soft = 0;
    public TextureSlot shape;
    public typealias Shading = ToonShading;

    public SurfaceData surface(SurfaceInput input)
    {
        SurfaceData s = SurfaceData.defaults(input);
        const float4 sampled = shape.sample(input.uv0, float4(1, 1, 1, 1));
        s.albedo = color.rgb * input.color.rgb * sampled.rgb;
        s.alpha = color.a * input.color.a * sampled.a;
        if (soft > 0)
        {
            s.alpha *= softEdge(input, soft);
        }
        return s;
    }

    public ToonData shading(SurfaceInput input)
    {
        return ToonData.defaults();
    }
}
