// The SpriteEffects plugin's sprite materials (ADR 0171): ready to use, and
// examples to copy. Each reads its sprite's materialData (input.data):
//   SpriteFlash: data.x, how far toward its color, 0 to 1 (a hit's flash).
//   SpriteOutline: none; its color around the picture's edge.
//   SpriteDissolve: data.x, how much has dissolved, 0 to 1.
import crucible.sprite;

// A small integer hash of a texel, 0 to 1: the same on every GPU.
float texelNoise(float2 texel)
{
    uint h = uint(int(texel.x)) * 0x8da6b343u ^ uint(int(texel.y)) * 0xd8163841u;
    h ^= h >> 13;
    h *= 0x85ebca6bu;
    h ^= h >> 16;
    return float(h & 0xffffu) / 65536.0;
}

// The picture turned toward a color, even in the dark: data.x is how far.
public struct SpriteFlash : ISpriteMaterial
{
    [Color] [Tooltip("What it flashes to")] public float4 flashColor = float4(1, 1, 1, 1);

    public float4 color(SpriteInput input)
    {
        const float4 base = input.sampleSprite(input.uv) * input.tint;
        return float4(lerp(base.rgb, flashColor.rgb, saturate(input.data.x) * flashColor.a), base.a);
    }

    // Lit, the flash is mixed in after the light, so it shows in the dark.
    public override float4 shade(SpriteInput input, float4 color, float3 light)
    {
        const float4 base = input.sampleSprite(input.uv) * input.tint;
        const float3 lit = base.rgb * min(light, 2.0);
        return float4(lerp(lit, flashColor.rgb, saturate(input.data.x) * flashColor.a), base.a);
    }
};

// A line of color around the picture, `width` texels wide, drawn in its
// clear texels: give the picture a clear border at least that wide.
public struct SpriteOutline : ISpriteMaterial
{
    [Color] [Tooltip("The outline's color")] public float4 outlineColor = float4(1, 1, 1, 1);
    [Limits(1, 8)] [Tooltip("How wide, in the texture's pixels")] public uint width = 1;

    public float4 color(SpriteInput input)
    {
        const float4 texel = input.sampleSprite(input.uv);
        if (texel.a >= 0.5)
        {
            return texel * input.tint;
        }
        const int reach = int(clamp(width, 1u, 8u));
        for (int y = -reach; y <= reach; ++y)
        {
            for (int x = -reach; x <= reach; ++x)
            {
                if (abs(x) + abs(y) <= reach &&
                    input.sampleSprite(input.uv + float2(x, y) * input.texelSize).a >= 0.5)
                {
                    return outlineColor;
                }
            }
        }
        return texel * input.tint;
    }
};

// The picture eaten away texel by texel as data.x goes from 0 to 1, a
// glowing edge ahead of it.
public struct SpriteDissolve : ISpriteMaterial
{
    [Color] [Tooltip("The edge's color")] public float4 edgeColor = float4(1, 0.55, 0.15, 1);
    [Range(0, 0.3)] [Tooltip("How much of the way the edge spans")] public float edgeWidth = 0.08;

    public float4 color(SpriteInput input)
    {
        const float4 base = input.sampleSprite(input.uv) * input.tint;
        const float progress = saturate(input.data.x);
        if (progress <= 0)
        {
            return base;
        }
        const float noise = texelNoise(floor(input.uv / max(input.texelSize, float2(1e-6, 1e-6))));
        // Scaled so 1 leaves nothing, edge included.
        const float cut = progress * (1 + edgeWidth);
        if (noise < cut - edgeWidth)
        {
            return float4(0, 0, 0, 0);
        }
        return noise < cut ? float4(edgeColor.rgb, base.a * edgeColor.a) : base;
    }

    // The edge glows: it isn't darkened by the light.
    public override float4 shade(SpriteInput input, float4 color, float3 light)
    {
        const float4 base = input.sampleSprite(input.uv) * input.tint;
        return all(color.rgb == base.rgb) ? float4(color.rgb * min(light, 2.0), color.a) : color;
    }
};
