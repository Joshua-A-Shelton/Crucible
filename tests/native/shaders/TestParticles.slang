// Materials for particle batches (ADR 0185), for ParticleBatchTests.cpp.
import crucible.material;

// The surface's own color, whatever the light.
public struct UnlitShading : IShadingModel
{
    public struct Data
    {
        public uint unused;
    }

    public struct Accumulator
    {
        public uint unused;
    }

    public static Accumulator begin(SurfaceData s, Data d, SurfaceInput input)
    {
        Accumulator a;
        a.unused = 0;
        return a;
    }

    public static void light(inout Accumulator a, LightSample light)
    {
    }

    public static void ambient(inout Accumulator a, AmbientSample ambient)
    {
    }

    public static float4 finish(Accumulator a, SurfaceData s, Data d, SurfaceInput input)
    {
        return float4(s.albedo, s.alpha);
    }
}

// Its color; or, by `show`, something of its input's as a color.
public struct Puff : IMaterial, IParticleMaterial
{
    public float4 color = float4(1, 1, 1, 1);
    public float additive = 0;
    public float soft = 0; // softEdge's distance; 0 for none
    public uint show = 0;  // 1: uv0; 2: uv1; 3: age, random, frameBlend; 4: the normal; 5: up, from the tangent
    public typealias Shading = UnlitShading;

    public SurfaceData surface(SurfaceInput input)
    {
        SurfaceData s = SurfaceData.defaults(input);
        s.albedo = color.rgb * input.color.rgb;
        s.alpha = color.a * input.color.a;
        s.additive = additive;
        if (soft > 0)
        {
            s.alpha *= softEdge(input, soft);
        }
        switch (show)
        {
        case 1:
            s.albedo = float3(input.uv0, 0) * 0.5;
            break;
        case 2:
            s.albedo = float3(input.uv1, 0) * 0.5;
            break;
        case 3:
            s.albedo = float3(input.particle.age, input.particle.random, input.particle.frameBlend) * 0.5;
            break;
        case 4:
            s.albedo = input.normal * 0.25 + 0.35;
            break;
        case 5:
            s.albedo = input.toWorld(float3(0, 1, 0)) * 0.25 + 0.35;
            break;
        }
        return s;
    }

    public UnlitShading.Data shading(SurfaceInput input)
    {
        UnlitShading.Data d;
        d.unused = 0;
        return d;
    }
}

// The same for meshes only.
public struct MeshOnly : IMaterial
{
    public float4 color = float4(1, 1, 1, 1);
    public typealias Shading = UnlitShading;

    public SurfaceData surface(SurfaceInput input)
    {
        SurfaceData s = SurfaceData.defaults(input);
        s.albedo = color.rgb;
        s.alpha = color.a;
        return s;
    }

    public UnlitShading.Data shading(SurfaceInput input)
    {
        UnlitShading.Data d;
        d.unused = 0;
        return d;
    }
}
