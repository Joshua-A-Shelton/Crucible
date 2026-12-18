// What material parameters are written with (ADR 0052, 0170, 0171),
// shared by 3D materials (crucible.material) and sprite materials
// (crucible.sprite), which both re-export it. It declares no resources or
// push constants, so either kind can import it.

import slag;

// A texture parameter (ADR 0052): its slot in the resource heap, 0 for
// none. The importer tells textures from numbers by this type.
public struct TextureSlot
{
    public uint index;

    // The texture at uv with linear filtering and wrapping, or fallback
    // without a texture.
    public float4 sample(float2 uv, float4 fallback)
    {
        return sampleTexture(index, uv, fallback);
    }
}

// The Inspector's hints on a material's parameters (ADR 0170), as
// components' are: [Color] on a float3 or float4; [Range(min, max)], a
// slider; [Limits(min, max)], clamped; [Tooltip("...")], [Header("...")],
// [Label("...")]; [ShownWhen("field", "values")], shown only while that
// parameter is one of the comma-separated values.
[__AttributeUsage(_AttributeTargets.Var)]
public struct ColorAttribute
{
};

[__AttributeUsage(_AttributeTargets.Var)]
public struct RangeAttribute
{
    float min;
    float max;
};

[__AttributeUsage(_AttributeTargets.Var)]
public struct LimitsAttribute
{
    float min;
    float max;
};

[__AttributeUsage(_AttributeTargets.Var)]
public struct TooltipAttribute
{
    string text;
};

[__AttributeUsage(_AttributeTargets.Var)]
public struct HeaderAttribute
{
    string text;
};

[__AttributeUsage(_AttributeTargets.Var)]
public struct LabelAttribute
{
    string text;
};

[__AttributeUsage(_AttributeTargets.Var)]
public struct ShownWhenAttribute
{
    string field;
    string values;
};

// The samplers the renderer makes at start-up (ADR 0049).
public static const uint linearRepeatSampler = 1;
public static const uint linearClampSampler = 2;
public static const uint pointClampSampler = 3;

public float4 sampleTexture(uint texture, float2 uv, float4 fallback)
{
    if (texture == 0)
    {
        return fallback;
    }
    Texture2D<float4> t = heapResource<Texture2D<float4>>(nonUniform(texture));
    SamplerState s = heapSampler<SamplerState>(linearRepeatSampler);
    return t.Sample(s, uv);
}
