// Sprites (ADR 0104, 0106) and sprite materials (ADR 0171): what sprite
// material shaders import, and the engine's own sprite look.
//
// A sprite material is a struct implementing ISpriteMaterial: its fields
// are its parameters (read from the material buffer, as a 3D material's),
// color() gives a pixel's color, offset() may move the quad's corners
// (wobble, wind), and shade() may take the 2D light itself. Each material
// type is compiled into its own entry points, so nothing dispatches at
// runtime.
//
// The Sprites step draws sprites in instanced draws, six vertices each, in
// the order the CPU sorted them, a draw per run of one material type and
// blend mode. Drawn over the finished image, or through a pixel camera into
// low-resolution images that pixelComposite.slang scales up over it. The
// editor's Pick step draws them again, writing their entities where
// color()'s alpha is at least a half.

import slag;
__exported import crucible.parameters;

// Sprites.cpp's SpriteInstance (SpriteRuns.h).
public struct SpriteInstance
{
    public float2 axisX;    // world-space direction and length of a local meter along x
    public float2 axisY;    // and along y
    public float3 origin;   // world position of the entity
    public uint strip;      // 0: a quad; 1: a strip's point, joined to the next; 2: a strip's last (ADR 0189)
    public float2 localMin; // the quad in local meters, pivot applied
    public float2 localMax;
    public float2 uvMin;    // the region's top-left texture coordinate (swapped when flipped)
    public float2 uvMax;    // and its bottom-right
    public float4 tint;
    public uint texture;    // Texture2D's heap slot
    public uint entity;     // entity index + 1, for picking
    public uint lit;        // 1: lit by the 2D light (ADR 0113)
    public uint material;   // its material's parameters: a byte offset in the material buffer
    public float4 data;     // Sprite::materialData (ADR 0171)
};

// Sprites.cpp's SpriteConstants.
public struct SpriteConstants
{
    public uint sprites; // StructuredBuffer<SpriteInstance>
    public uint first;   // the first sprite this draw draws
    public uint light;   // the light buffer, Texture2D<float4> the target's size; 0: `ambient` everywhere
    public uint blend;   // SpriteBlendMode: how color() is written
    public float4 ambient;
    public float4x4 viewProjection; // the main camera's, or the pixel camera's
    public uint materials;          // the material buffer's slot (a ByteAddressBuffer)
    public float time;              // seconds, as the frame's
    public uint pad0;
    public uint pad1;
};
[[vk::push_constant]] public ConstantBuffer<SpriteConstants> spriteConstants;

// MaterialFile.h's SpriteBlendMode.
public static const uint spriteBlendAlpha = 0;
public static const uint spriteBlendAdditive = 1;
public static const uint spriteBlendMultiply = 2;

// What a sprite material's functions are given: a pixel's (in color() and
// shade()) or a corner's (in offset()).
public struct SpriteInput
{
    public float2 uv;             // within the sprite's region: (0, 0) its top-left, (1, 1) its bottom-right, as the picture shows
    public float2 atlasUv;        // the same point in the whole texture
    public float2 texelSize;      // one of the texture's pixels in uv
    public float4 tint;           // Sprite::tint
    public float2 worldPosition;  // in meters
    public float2 screenPosition; // in the target's pixels (a pixel camera's virtual pixels through one); 0 in offset()
    public float time;            // seconds
    public uint entity;           // the entity's index + 1
    public float4 data;           // Sprite::materialData
    uint texture;
    float2 regionMin;
    float2 regionSize;

    // The sprite's own texture at uv (within its region), point-clamped as
    // sprites always are, untinted; clear outside the region, so an
    // outline reaching past its edge doesn't pick up the next frame of a
    // sheet.
    public float4 sampleSprite(float2 at)
    {
        if (any(at < 0) || any(at > 1))
        {
            return float4(0, 0, 0, 0);
        }
        Texture2D<float4> t = heapResource<Texture2D<float4>>(nonUniform(texture));
        SamplerState s = heapSampler<SamplerState>(pointClampSampler);
        return t.SampleLevel(s, regionMin + at * regionSize, 0);
    }
};

public interface ISpriteMaterial
{
    // The pixel's color, straight (not premultiplied) alpha. The engine's
    // own is sampleSprite(uv) * tint.
    float4 color(SpriteInput input);

    // How far to move this corner, in the sprite's local meters (x right,
    // y up); picking and sorting still use the quad where it was.
    float2 offset(SpriteInput input)
    {
        return float2(0, 0);
    }

    // A lit sprite's color under `light`, the 2D light at its pixel
    // (ambient plus lights; colour only, no direction). Called only for lit
    // sprites, so Sprite::unlit and unlit layers still opt out.
    float4 shade(SpriteInput input, float4 color, float3 light)
    {
        return float4(color.rgb * min(light, 2.0), color.a);
    }
};

// The engine's look (ADR 0104): the texture times the tint.
public struct DefaultSprite : ISpriteMaterial
{
    public float4 color(SpriteInput input)
    {
        return input.sampleSprite(input.uv) * input.tint;
    }
};

public SpriteInstance spriteInstance(uint index)
{
    StructuredBuffer<SpriteInstance> sprites = heapResource<StructuredBuffer<SpriteInstance>>(spriteConstants.sprites);
    return sprites[index];
}

public M loadSpriteMaterial<M : ISpriteMaterial>(SpriteInstance sprite)
{
    ByteAddressBuffer materials = heapResource<ByteAddressBuffer>(spriteConstants.materials);
    return materials.Load<M>(sprite.material);
}

public struct SpriteVaryings
{
    public float4 position : SV_Position;
    public float2 atlasUv : TEXCOORD0;
    public float2 world : TEXCOORD1;
    public nointerpolation uint instance : INSTANCE;
};

public SpriteInput spriteInput(SpriteInstance sprite, float2 atlasUv, float2 world, float2 screen)
{
    SpriteInput input;
    const float2 low = min(sprite.uvMin, sprite.uvMax);
    const float2 size = abs(sprite.uvMax - sprite.uvMin);
    uint width, height;
    Texture2D<float4> t = heapResource<Texture2D<float4>>(nonUniform(sprite.texture));
    t.GetDimensions(width, height);
    input.uv = size.x > 0 && size.y > 0 ? (atlasUv - low) / size : float2(0, 0);
    input.atlasUv = atlasUv;
    input.texelSize = size.x > 0 && size.y > 0 ? 1.0 / (float2(width, height) * size) : float2(0, 0);
    input.tint = sprite.tint;
    input.worldPosition = world;
    input.screenPosition = screen;
    input.time = spriteConstants.time;
    input.entity = sprite.entity;
    input.data = sprite.data;
    input.texture = sprite.texture;
    input.regionMin = low;
    input.regionSize = size;
    return input;
}

// Makes a point of a strip a sprite to a material, one of the whole texture,
// which begins again at each repeat. `along` in it: the texture coordinate.
float2 stripTexture(inout SpriteInstance point, float2 along)
{
    const float2 uv = float2(point.uvMax.x > 0 ? frac(along.x) : saturate(along.x), along.y);
    point.uvMin = float2(0, 0);
    point.uvMax = float2(1, 1);
    return uv;
}

// A corner of the piece of a strip between one point and the next: its left
// and right are the points, and its height their widths.
SpriteVaryings stripVertex<M : ISpriteMaterial>(uint index, float2 corner)
{
    SpriteVaryings output;
    output.instance = index;
    SpriteInstance point = spriteInstance(index + uint(corner.x));
    float2 local = float2(0, lerp(point.localMin.y, point.localMax.y, corner.y));
    const float2 along = float2(point.uvMin.x, 1 - corner.y);
    float2 world = point.origin.xy + local.y * point.axisY;
    const M material = loadSpriteMaterial<M>(point);
    // Asked of the point, so the pieces on both sides of it stay joined.
    const float2 uv = stripTexture(point, along);
    local += material.offset(spriteInput(point, uv, world, float2(0, 0)));
    world = point.origin.xy + local.x * point.axisX + local.y * point.axisY;
    output.position = mul(float4(world, point.origin.z, 1.0), spriteConstants.viewProjection);
    output.atlasUv = along;
    output.world = world;
    return output;
}

public SpriteVaryings spriteVertexMain<M : ISpriteMaterial>(uint vertex, uint instance)
{
    const uint index = spriteConstants.first + instance;
    const SpriteInstance sprite = spriteInstance(index);
    // Two triangles: bottom-left, bottom-right, top-left, top-left,
    // bottom-right, top-right.
    const uint corners[6] = { 0, 1, 2, 2, 1, 3 };
    const float2 corner = float2(corners[vertex] & 1, corners[vertex] >> 1);
    if (sprite.strip != 0)
    {
        if (sprite.strip == 1)
        {
            return stripVertex<M>(index, corner);
        }
        SpriteVaryings none; // the last point joins to nothing: no area
        none.position = float4(0, 0, 0, 1);
        none.atlasUv = float2(0, 0);
        none.world = float2(0, 0);
        none.instance = index;
        return none;
    }
    float2 local = lerp(sprite.localMin, sprite.localMax, corner);
    // Texture rows run down, local y up.
    const float2 atlasUv =
        float2(lerp(sprite.uvMin.x, sprite.uvMax.x, corner.x), lerp(sprite.uvMax.y, sprite.uvMin.y, corner.y));
    float2 world = sprite.origin.xy + local.x * sprite.axisX + local.y * sprite.axisY;
    const M material = loadSpriteMaterial<M>(sprite);
    local += material.offset(spriteInput(sprite, atlasUv, world, float2(0, 0)));
    world = sprite.origin.xy + local.x * sprite.axisX + local.y * sprite.axisY;
    SpriteVaryings output;
    output.position = mul(float4(world, sprite.origin.z, 1.0), spriteConstants.viewProjection);
    output.atlasUv = atlasUv;
    output.world = world;
    output.instance = index;
    return output;
}

public float4 spriteColor<M : ISpriteMaterial>(SpriteVaryings v, out SpriteInput input)
{
    SpriteInstance sprite = spriteInstance(v.instance);
    float2 uv = v.atlasUv;
    if (sprite.strip != 0)
    {
        // Between its two points, by how far across the texture it is. The
        // rest is shared: a second copy here slowed every sprite's pixels.
        const SpriteInstance next = spriteInstance(v.instance + 1);
        const float width = next.uvMin.x - sprite.uvMin.x;
        const float share = width > 0 ? saturate((uv.x - sprite.uvMin.x) / width) : 0;
        sprite.tint = lerp(sprite.tint, next.tint, share);
        sprite.data = lerp(sprite.data, next.data, share);
        uv = stripTexture(sprite, uv);
    }
    input = spriteInput(sprite, uv, v.world, v.position.xy);
    return loadSpriteMaterial<M>(sprite).color(input);
}

// The color written, by the blend mode: straight alpha for Alpha and
// Additive (their pipelines weigh it by alpha); for Multiply, what the
// target is multiplied by, white where the sprite is clear.
public float4 spritePixelMain<M : ISpriteMaterial>(SpriteVaryings v)
{
    SpriteInput input;
    float4 color = spriteColor<M>(v, input);
    const SpriteInstance sprite = spriteInstance(v.instance);
    if (sprite.lit != 0)
    {
        float3 light = spriteConstants.ambient.rgb;
        if (spriteConstants.light != 0)
        {
            Texture2D<float4> buffer = heapResource<Texture2D<float4>>(spriteConstants.light);
            light = buffer.Load(int3(int2(v.position.xy), 0)).rgb;
        }
        color = loadSpriteMaterial<M>(sprite).shade(input, color, light);
    }
    if (spriteConstants.blend == spriteBlendMultiply)
    {
        return float4(lerp(float3(1, 1, 1), color.rgb, saturate(color.a)), color.a);
    }
    return color;
}

// The editor's picks: the entity where the sprite shows (not where it's
// clear), and the depth there.
public struct SpritePickOutput
{
    public uint entity : SV_Target0;
    public float depth : SV_Target1;
};

public SpritePickOutput spritePickMain<M : ISpriteMaterial>(SpriteVaryings v)
{
    SpriteInput input;
    if (spriteColor<M>(v, input).a < 0.5)
    {
        discard;
    }
    SpritePickOutput output;
    output.entity = spriteInstance(v.instance).entity;
    output.depth = v.position.z;
    return output;
}

// The engine's own entry points, for DefaultSprite; the shader compiler
// writes the same three for each sprite material type.
[shader("vertex")]
SpriteVaryings spriteVertex(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    return spriteVertexMain<DefaultSprite>(vertex, instance);
}

[shader("fragment")]
float4 spritePixel(SpriteVaryings v) : SV_Target
{
    return spritePixelMain<DefaultSprite>(v);
}

[shader("fragment")]
SpritePickOutput spritePickPixel(SpriteVaryings v)
{
    return spritePickMain<DefaultSprite>(v);
}
