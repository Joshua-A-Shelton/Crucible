// The Particles plugin's materials (ADR 0185): ParticleUnlit, for what gives
// off light of its own, and ParticleToon, for what's lit by the scene. What
// they're made of is public, for a game's own shaders: `import Particles;`.
import crucible.material;

// A texture at the particle's flipbook frame, blended into the next with
// `smooth`; without one, a white dot, soft toward its rim.
public float4 particleTexture(SurfaceInput input, TextureSlot texture, bool smooth)
{
    if (texture.index == 0)
    {
        const float inside = saturate(1.0 - dot(input.particle.across, input.particle.across));
        return float4(1.0, 1.0, 1.0, inside * inside);
    }
    float4 sampled = texture.sample(input.uv0, float4(1, 1, 1, 1));
    if (smooth)
    {
        sampled = lerp(sampled, texture.sample(input.uv1, float4(1, 1, 1, 1)), input.particle.frameBlend);
    }
    return sampled;
}

// The alpha of a texture's `shape` alpha on a particle of `opacity`.
// `amount` 0: the whole of it turns see-through. 1: it's eaten away, its
// thinnest parts first, and its densest stay solid to the last.
public float particleDissolve(float shape, float opacity, float amount)
{
    const float left = saturate((shape - 1.0 + opacity) / max(opacity, 1e-4));
    return lerp(shape * opacity, left, amount);
}

// Fades out by the time it reaches the camera, from `distance` meters in
// front of it; 1 with a distance of 0. Multiply alpha by it.
public float particleNearFade(SurfaceInput input, float distance)
{
    return distance > 0.0 ? smoothstep(0.0, distance, mul(float4(input.position, 1.0), view.view).z) : 1.0;
}

// The particle's normal, tilted outward from its middle as if it were a
// ball: `amount` 0 for flat, 1 for round.
public float3 particleRounding(SurfaceInput input, float amount)
{
    float2 tilt = input.particle.across * amount;
    tilt /= max(length(tilt), 1.0); // the square's corners are past the ball's rim
    return input.toWorld(float3(tilt, sqrt(max(1.0 - dot(tilt, tilt), 0.0))));
}

// What both materials share: how much of the pixel there is.
float particleAlpha(SurfaceInput input, float shape, float tint, float dissolve, float softDistance, float nearDistance)
{
    float alpha = tint * particleDissolve(shape, input.color.a, dissolve) * particleNearFade(input, nearDistance);
    if (softDistance > 0.0)
    {
        alpha *= softEdge(input, softDistance);
    }
    return alpha;
}

// The surface's own color, whatever light falls on it.
public struct ParticleUnlitShading : IShadingModel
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
        return float4(s.albedo + s.emissive, s.alpha);
    }
}

// ToonShading, with light behind the particle glowing through it.
public struct ParticleToonShading : IShadingModel
{
    public struct Data
    {
        public ToonData toon;
        public float translucency; // 0 to 1
    }

    public struct Accumulator
    {
        public ToonShading.Accumulator toon;
        public float3 through;
        public float translucency;
    }

    public static Accumulator begin(SurfaceData s, Data d, SurfaceInput input)
    {
        Accumulator a;
        a.toon = ToonShading.begin(s, d.toon, input);
        a.through = float3(0.0, 0.0, 0.0);
        a.translucency = d.translucency;
        return a;
    }

    public static void light(inout Accumulator a, LightSample light)
    {
        ToonShading.light(a.toon, light);
        const float behind = saturate(dot(a.toon.view, -light.direction));
        a.through += light.color * (light.shadow * behind * behind * a.translucency);
    }

    public static void ambient(inout Accumulator a, AmbientSample ambient)
    {
        ToonShading.ambient(a.toon, ambient);
    }

    public static float4 finish(Accumulator a, SurfaceData s, Data d, SurfaceInput input)
    {
        return ToonShading.finish(a.toon, s, d.toon, input) + float4(s.albedo * a.through, 0.0);
    }
}

public struct ParticleUnlit : IMaterial, IParticleMaterial
{
    [Color] [Tooltip("Times the texture and the particle's own color")]
    public float4 color = float4(1, 1, 1, 1);
    [Tooltip("Its picture, or a flipbook of them; a soft round dot without one")]
    public TextureSlot baseColor;
    [Tooltip("Times the color: above 1 is brighter than white, and glows with Bloom")]
    public float brightness = 1;
    [Limits(0, 1)] [Tooltip("1 adds its light to what's behind it, as fire does; 0 covers it")]
    public float additive = 1;
    [Limits(0, 1)] [Tooltip("1 blends a flipbook from frame to frame; 0 shows one after the other")]
    public uint smoothFrames = 0;
    [Limits(0, 1)] [Tooltip("How it goes as its opacity falls: 0 turns see-through, 1 is eaten away from its thin parts")]
    public float dissolve = 0;
    [Tooltip("Meters over which it fades where it meets something solid; 0 for a hard edge")]
    public float softDistance = 0.25;
    [Tooltip("Meters from the camera within which it fades out; 0 for not at all")]
    public float nearDistance = 0.5;
    public typealias Shading = ParticleUnlitShading;

    public SurfaceData surface(SurfaceInput input)
    {
        SurfaceData s = SurfaceData.defaults(input);
        const float4 sampled = particleTexture(input, baseColor, smoothFrames != 0);
        s.albedo = color.rgb * input.color.rgb * sampled.rgb * brightness;
        s.alpha = particleAlpha(input, sampled.a, color.a, dissolve, softDistance, nearDistance);
        s.additive = additive;
        return s;
    }

    public ParticleUnlitShading.Data shading(SurfaceInput input)
    {
        ParticleUnlitShading.Data d;
        d.unused = 0;
        return d;
    }
}

public struct ParticleToon : IMaterial, IParticleMaterial
{
    [Color] [Tooltip("Times the texture and the particle's own color")]
    public float4 color = float4(1, 1, 1, 1);
    [Tooltip("Its picture, or a flipbook of them; a soft round dot without one")]
    public TextureSlot baseColor;
    [Limits(0, 1)] [Tooltip("How round it's shaded: 0 flat, as a leaf or paper; 1 a ball, as a puff of smoke")]
    public float rounding = 0.6;
    [Limits(0, 1)] [Tooltip("How much light glows through from behind")]
    public float translucency = 0.4;
    [Limits(0, 1)] [Tooltip("1 blends a flipbook from frame to frame; 0 shows one after the other")]
    public uint smoothFrames = 0;
    [Limits(0, 1)] [Tooltip("How it goes as its opacity falls: 0 turns see-through, 1 is eaten away from its thin parts")]
    public float dissolve = 0;
    [Tooltip("Meters over which it fades where it meets something solid; 0 for a hard edge")]
    public float softDistance = 0.5;
    [Tooltip("Meters from the camera within which it fades out; 0 for not at all")]
    public float nearDistance = 0.5;
    public typealias Shading = ParticleToonShading;

    public SurfaceData surface(SurfaceInput input)
    {
        SurfaceData s = SurfaceData.defaults(input);
        const float4 sampled = particleTexture(input, baseColor, smoothFrames != 0);
        s.albedo = color.rgb * input.color.rgb * sampled.rgb;
        s.alpha = particleAlpha(input, sampled.a, color.a, dissolve, softDistance, nearDistance);
        s.normal = particleRounding(input, rounding);
        return s;
    }

    public ParticleToonShading.Data shading(SurfaceInput input)
    {
        ParticleToonShading.Data d;
        d.toon = ToonData.defaults();
        d.toon.softness = 0.3;  // one puff's edge between light and dark shows through the next
        d.toon.rimWidth = 0.0; // a rim would outline every puff
        d.translucency = translucency;
        return d;
    }
}
