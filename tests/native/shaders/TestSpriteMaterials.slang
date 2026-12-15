// A game's sprite material shader, as the native GPU tests see one (ADR
// 0171): per-sprite data, a vertex offset, and a material taking the light
// itself, compiled like the Shader importer compiles (shaderfax --materials).
import crucible.sprite;

// Its paint times the sprite's texture, scaled by the sprite's data.x.
public struct Paint : ISpriteMaterial
{
    [Color] public float4 paint = float4(0, 1, 0, 1);

    public float4 color(SpriteInput input)
    {
        const float4 texel = input.sampleSprite(input.uv);
        return float4(paint.rgb * texel.rgb * input.data.x, paint.a * texel.a);
    }
};

// The engine's look, moved `distance` meters right.
public struct Shift : ISpriteMaterial
{
    public float distance = 1;

    public float4 color(SpriteInput input)
    {
        return input.sampleSprite(input.uv) * input.tint;
    }

    public override float2 offset(SpriteInput input)
    {
        return float2(distance, 0);
    }
};

// The engine's look, ignoring the light.
public struct Glow : ISpriteMaterial
{
    public float4 color(SpriteInput input)
    {
        return input.sampleSprite(input.uv) * input.tint;
    }

    public override float4 shade(SpriteInput input, float4 color, float3 light)
    {
        return color;
    }
};
