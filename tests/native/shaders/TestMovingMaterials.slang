// Materials that move their vertices (ADR 0183), for MovingMaterialTests.cpp.
import crucible.material;

// Its color, darkened where the sun and lights are shadowed: enough to see
// where a surface and its shadow land.
public struct ShadowedShading : IShadingModel
{
    public struct Data
    {
        public uint unused;
    }

    public struct Accumulator
    {
        public float3 color;
    }

    public static Accumulator begin(SurfaceData s, Data d, SurfaceInput input)
    {
        Accumulator a;
        a.color = float3(0, 0, 0);
        return a;
    }

    public static void light(inout Accumulator a, LightSample light)
    {
        a.color += light.color * light.shadow;
    }

    public static void ambient(inout Accumulator a, AmbientSample ambient)
    {
    }

    public static float4 finish(Accumulator a, SurfaceData s, Data d, SurfaceInput input)
    {
        return float4(s.albedo * (0.2 + 0.6 * saturate(a.color)), s.alpha);
    }
}

// Moved by `shift`, by the wind times `sway`, by the batch's data, and by
// the height above the origin times `lean`.
public struct Moved : IMaterial, IVertexMaterial
{
    public float4 color = float4(1, 1, 1, 1);
    public float3 shift = float3(0, 0, 0);
    public float sway = 0;
    public float3 lean = float3(0, 0, 0);
    public float spread = 0;
    public bool dark = false;
    public float brightness = 1;
    public typealias Shading = ShadowedShading;

    public float3 offset(VertexInput input)
    {
        return shift + input.wind * sway + input.data.xyz * input.data.w + lean * input.height +
               float3((input.random.x - 0.5) * spread, 0, 0);
    }

    public SurfaceData surface(SurfaceInput input)
    {
        SurfaceData s = SurfaceData.defaults(input);
        s.albedo = dark ? color.rgb * 0.25 : color.rgb * brightness;
        // Faces turned up have its alpha: a masked one's are cut away.
        s.alpha = abs(input.normal.y) > 0.5 ? color.a : 1.0;
        return s;
    }

    public ShadowedShading.Data shading(SurfaceInput input)
    {
        ShadowedShading.Data d;
        d.unused = 0;
        return d;
    }
}
