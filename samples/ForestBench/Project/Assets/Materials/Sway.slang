// Trees and bushes swaying in the wind (ADR 0183). A tree's trunk and crown
// are drawn with the same bend, so they stay together.
import crucible.material;

public struct Sway : IMaterial, IVertexMaterial
{
    [Color] public float4 color = float4(1, 1, 1, 1);
    public TextureSlot baseColor;
    [Tooltip("How far it leans: meters, at 1 m up, per meter per second of wind; it grows with the height squared")]
    public float bend = 0.0015;
    [Tooltip("How far its leaves shake, in meters")]
    public float flutter = 0;
    public typealias Shading = ToonShading;

    public float3 offset(VertexInput input)
    {
        // It leans with the gusts and rocks back and forth about that, each
        // at a time of its own.
        const float height = max(input.height, 0.0);
        const float rock = 1.0 + 0.35 * sin(input.time * 1.7 + input.random.x * 6.283);
        float3 lean = input.wind * (min(bend * height * height, 0.1) * rock);
        // A gale bends it ever less: never past the materials' MaxOffset,
        // 1 m, with the shaking's share left over.
        const float furthest = 0.85;
        lean *= furthest / sqrt(furthest * furthest + dot(lean, lean));
        const float shake = min(length(input.wind) * 0.25, 1.5) * flutter;
        const float3 phase = input.position * float3(2.1, 1.7, 2.6) + input.random.y * 6.283;
        return lean + sin(input.time * float3(6.1, 7.3, 5.3) + phase.yzx) * shake;
    }

    public SurfaceData surface(SurfaceInput input)
    {
        SurfaceData s = SurfaceData.defaults(input);
        const float4 base = color * baseColor.sample(input.uv0, float4(1, 1, 1, 1));
        s.albedo = base.rgb;
        s.alpha = base.a;
        s.roughness = 0.85;
        return s;
    }

    public ToonData shading(SurfaceInput input)
    {
        return ToonData.defaults();
    }
}
