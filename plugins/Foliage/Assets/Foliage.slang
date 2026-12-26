// The Foliage plugin's materials for grass and small plants (ADR 0183):
// FoliageToon and FoliagePbr. What they're made of is public, for a game's
// own shaders: `import Foliage;`.
//
// A blade's or leaf's UVs run across it from 0 to 1 in x, 0.5 along its
// middle. Its tangents (made on import) then say which way is across, and
// widening and rounding need both.
import crucible.material;

// How far a plant leans and shakes in the wind, for IVertexMaterial's
// offset(). `bend`: meters, at 1 m up, per meter per second of wind; it
// grows with the height squared. `flutter`: meters. A plant keeps its
// length, so the further it leans, the lower it gets.
public float3 foliageSway(VertexInput input, float bend, float flutter)
{
    const float height = max(input.height, 0.0);
    if (height <= 0.0)
    {
        return float3(0.0, 0.0, 0.0); // rooted
    }
    const float rock = 1.0 + 0.35 * sin(input.time * 2.3 + input.random.x * 6.283);
    float3 lean = input.wind * (bend * height * height * rock);
    lean.y = 0.0;
    // Ever less the harder it blows: never flat on the ground.
    const float furthest = 0.75 * height;
    lean *= furthest / sqrt(furthest * furthest + dot(lean, lean));
    lean.y = sqrt(max(height * height - dot(lean.xz, lean.xz), 0.0)) - height;
    const float shake = min(length(input.wind) * 0.25, 1.5) * flutter * saturate(height * 4.0);
    const float3 phase = input.position * float3(9.1, 7.7, 8.6) + input.random.y * 6.283;
    return lean + sin(input.time * float3(6.1, 7.3, 5.3) + phase.yzx) * shake;
}

// Moves the sides of a blade seen edge-on apart across the view, `width`
// meters in all, so it doesn't vanish; for offset(). One seen from its face,
// or from above, stays. Every pass uses the camera's view, so a blade and
// its shadow from the sun agree.
public float3 foliageWiden(VertexInput input, float width)
{
    const float3 toCamera = normalize(view.cameraPosition - input.position);
    const float3 right = cross(float3(0.0, 1.0, 0.0), toCamera);
    const float level = length(right);
    if (level < 1e-3 || dot(input.tangent.xyz, input.tangent.xyz) == 0.0)
    {
        return float3(0.0, 0.0, 0.0);
    }
    const float facing = dot(input.tangent.xyz, right / level); // 1 or -1 seen from its face
    const float edge = 1.0 - abs(facing);
    // Which side goes left changes as it turns past edge-on, where the two
    // mirror each other, so nothing jumps.
    const float side = (input.uv0.x - 0.5) * (facing < 0.0 ? -1.0 : 1.0);
    return right * (side * width * edge * edge);
}

// The map of pressed plants the plugin adds to the frame (Trampling.cpp's
// write()): cells of a quarter meter in patches of 16 by 16, and a table of
// the patches around the camera, as many a side as its fourth number says; 0 for one nobody walked through.
static const float trampledCellSize = 0.25;
static const int trampledPatchCells = 16;
static const uint trampledHeader = 4;

float signed8(uint bits)
{
    return float(int(bits << 24) >> 24) / 127.0;
}

float signed16(uint bits)
{
    return float(int(bits << 16) >> 16) / 32767.0;
}

// How far down a plant is pressed at a cell of the window (z), and which way
// (xy, as long as z): nothing if what pressed it passed above or below it.
float3 trampledCell(uint map, int window, int2 cell, float base, float height)
{
    if (any(cell < 0) || any(cell >= window * trampledPatchCells))
    {
        return float3(0.0, 0.0, 0.0);
    }
    const int2 patch = cell / trampledPatchCells;
    const uint start = batchData(map + trampledHeader + patch.y * window + patch.x);
    if (start == 0)
    {
        return float3(0.0, 0.0, 0.0);
    }
    const int2 inside = cell - patch * trampledPatchCells;
    const uint at = map + start + (inside.y * trampledPatchCells + inside.x) * 2;
    const uint first = batchData(at);
    float pressed = float(first & 0xffff) / 65535.0;
    if (pressed <= 0.0)
    {
        return float3(0.0, 0.0, 0.0);
    }
    // A tall plant is brushed by what's too high for a short one.
    const uint span = batchData(at + 1);
    const float bottom = signed16(span) * 64.0 - base, top = signed16(span >> 16) * 64.0 - base;
    pressed *= saturate(1.0 - bottom / max(height, 0.3)) * saturate(1.0 + top * 5.0);
    return float3(signed8(first >> 16), signed8(first >> 24), 1.0) * pressed;
}

// trampledCell() smoothly between cells, for a plant that gives way as far
// as `amount`.
float3 trampledAt(VertexInput input, float amount)
{
    if (input.data.x <= 0.0 || amount <= 0.0)
    {
        return float3(0.0, 0.0, 0.0); // nobody near
    }
    const uint map = uint(input.data.x) - 1;
    const float2 origin = float2(asfloat(batchData(map)), asfloat(batchData(map + 1)));
    const float base = input.origin.y - asfloat(batchData(map + 2));
    const int window = int(batchData(map + 3));
    // By where the plant stands, so it bends as a whole.
    const float2 at = (input.origin.xz - origin) / trampledCellSize - 0.5;
    const int2 cell = int2(floor(at));
    const float2 f = at - floor(at);
    float3 pressed = trampledCell(map, window, cell, base, input.height) * ((1.0 - f.x) * (1.0 - f.y));
    pressed += trampledCell(map, window, cell + int2(1, 0), base, input.height) * (f.x * (1.0 - f.y));
    pressed += trampledCell(map, window, cell + int2(0, 1), base, input.height) * ((1.0 - f.x) * f.y);
    pressed += trampledCell(map, window, cell + int2(1, 1), base, input.height) * (f.x * f.y);
    // It starts to stand gently, and comes gently to rest.
    const float eased = pressed.z * pressed.z * (3.0 - 2.0 * pressed.z);
    // Those at the window's edge go in and out of it smoothly.
    const float2 fromEdge = min(at, float(window * trampledPatchCells) - at) * trampledCellSize;
    const float down = eased * saturate(amount) * saturate(min(fromEdge.x, fromEdge.y) * 0.5);
    return float3(pressed.xy / max(pressed.z, 1e-5) * down, down);
}

// How far a plant bends outward and down from under what walks through it
// (Trampler), for offset(); add it to foliageSway's. `amount`: how far it
// gives way, 0 for not at all, 1 for almost flat.
public float3 foliageTrample(VertexInput input, float amount)
{
    const float3 pressed = trampledAt(input, amount);
    const float height = max(input.height, 0.0);
    if (pressed.z <= 0.0 || height <= 0.0)
    {
        return float3(0.0, 0.0, 0.0);
    }
    // Leaning over from its foot, along the ground, some further than others.
    const float angle = pressed.z * lerp(1.15, 1.4, input.random.x);
    const float3 away = float3(pressed.x, 0.0, pressed.y) / pressed.z;
    const float3 along = away - input.ground * dot(away, input.ground);
    return (along * sin(angle) - float3(0.0, 1.0 - cos(angle), 0.0)) * height;
}

// Both materials' movement. What's pressed down hardly sways.
float3 foliageOffset(VertexInput input, float bend, float flutter, float widen, float trample)
{
    const float swaying = 1.0 - 0.85 * trampledAt(input, trample).z;
    return foliageSway(input, bend, flutter) * swaying + foliageWiden(input, widen) + foliageTrample(input, trample);
}

// The pixel's normal, tilted outward toward either side of the blade as if
// it were round: `amount` 0 for flat, 1 for 45 degrees at its edges. It
// always faces up, whichever side of the blade is seen, unless
// `lightBySide`: then toward the side that is.
public float3 foliageRounding(SurfaceInput input, float amount, bool lightBySide = false)
{
    const float3 normal = input.normal.y < 0.0 && !lightBySide ? -input.normal : input.normal;
    if (!hasTangents())
    {
        return normal;
    }
    return normalize(normal + input.tangent.xyz * ((input.uv0.x * 2.0 - 1.0) * amount));
}

// How far a place has settled into the distance, from 0 (to a third of
// `distance` from the camera) to 1 (from `distance` on). Fade out by it what
// shimmers when it's smaller than a pixel.
public float foliageSettle(float3 position, float distance)
{
    return smoothstep(distance / 3.0, max(distance, 1e-3), length(position - view.cameraPosition));
}

// How much of a light behind a thin leaf comes through it toward the camera.
float lightThrough(float3 normal, float3 toCamera, float3 toLight)
{
    const float behind = saturate(dot(toCamera, -normalize(toLight + normal * 0.3)));
    return behind * behind * behind;
}

// ToonShading, with light coming through.
public struct FoliageToonShading : IShadingModel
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
        // One soft step, as the bands are.
        const float through = smoothstep(0.2, 0.45, lightThrough(a.toon.normal, a.toon.view, light.direction));
        a.through += light.color * (light.shadow * through * a.translucency);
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

// PbrShading, with light coming through.
public struct FoliagePbrShading : IShadingModel
{
    public struct Data
    {
        public PbrData pbr;
        public float translucency; // 0 to 1
        public float glare; // 0 to 1
    }

    public struct Accumulator
    {
        public PbrShading.Accumulator pbr;
        public float3 view;
        public float3 through;
        public float translucency;
    }

    public static Accumulator begin(SurfaceData s, Data d, SurfaceInput input)
    {
        Accumulator a;
        a.pbr = PbrShading.begin(s, d.pbr, input);
        // Its normal faces up though the blade stands: seen level that's the
        // glancing angle where anything is a mirror, and a field toward a low
        // sun would be white. Its gloss is worked out as if seen from higher,
        // but for as much of that as `glare` lets through.
        a.view = input.view;
        a.pbr.view = normalize(input.view + s.normal * (0.6 * (1.0 - saturate(d.glare))));
        a.through = float3(0.0, 0.0, 0.0);
        a.translucency = d.translucency;
        return a;
    }

    public static void light(inout Accumulator a, LightSample light)
    {
        PbrShading.light(a.pbr, light);
        a.through += light.color *
                     (light.shadow * lightThrough(a.pbr.normal, a.view, light.direction) * a.translucency);
    }

    public static void ambient(inout Accumulator a, AmbientSample ambient)
    {
        PbrShading.ambient(a.pbr, ambient);
    }

    public static float4 finish(Accumulator a, SurfaceData s, Data d, SurfaceInput input)
    {
        return PbrShading.finish(a.pbr, s, d.pbr, input) + float4(s.albedo * a.through, 0.0);
    }
}

// Both materials' normal: partly its ground's, so a field on a hillside is
// lit as the hill is, and all of it once settled.
float3 groundedNormal(VertexInput input, float farDistance)
{
    const float settled = foliageSettle(input.position, farDistance);
    return normalize(lerp(input.normal, input.ground, lerp(0.6, 1.0, settled)) + input.ground * 1e-3);
}

// Both materials' surface. The settled part loses what's smaller than a
// pixel there: the rounding, and its own color as far as farColor's alpha.
SurfaceData foliageSurface(SurfaceInput input, float4 base, float rounding, float4 farColor, float farDistance,
                           bool lightBySide)
{
    const float settled = foliageSettle(input.position, farDistance);
    SurfaceData s = SurfaceData.defaults(input);
    s.albedo = lerp(base.rgb, farColor.rgb, farColor.a * settled);
    s.alpha = base.a;
    s.normal = foliageRounding(input, rounding * (1.0 - settled), lightBySide);
    return s;
}

public struct FoliageToon : IMaterial, IVertexMaterial
{
    [Color] [Tooltip("Times the texture, the vertex colors, and the layer's Color A to B")]
    public float4 color = float4(1, 1, 1, 1);
    public TextureSlot baseColor;
    [Tooltip("How far it leans: meters, at 1 m up, per meter per second of wind; it grows with the height squared")]
    public float bend = 0.08;
    [Tooltip("How far its leaves shake, in meters")]
    public float flutter = 0.004;
    [Tooltip("Meters added across a blade seen edge-on, so it doesn't vanish; its UVs must run across it")]
    public float widen = 0.01;
    [Limits(0, 1)] [Tooltip("How far it gives way to a Trampler: 0 stands, 1 lies almost flat")]
    public float trample = 1;
    [Limits(0, 1)] [Tooltip("How round a flat blade looks; its UVs must run across it")]
    public float rounding = 0.4;
    [Limits(0, 1)] [Tooltip("How much light comes through from behind")]
    public float translucency = 0.4;
    [Tooltip("Lit by the side you see, so undersides are darker; otherwise both sides are lit as if facing up")]
    public bool lightBySide = false;
    [Color] [Tooltip("What far plants' color settles to, usually the ground's; its alpha is how much")]
    public float4 farColor = float4(1, 1, 1, 0);
    [Tooltip("Meters by which it has settled: color to Far Color, and shaded as its ground")]
    public float farDistance = 40;
    public typealias Shading = FoliageToonShading;

    public float3 offset(VertexInput input)
    {
        return foliageOffset(input, bend, flutter, widen, trample);
    }

    public override float3 normal(VertexInput input)
    {
        return groundedNormal(input, farDistance);
    }

    public SurfaceData surface(SurfaceInput input)
    {
        const float4 base = color * input.color * baseColor.sample(input.uv0, float4(1, 1, 1, 1));
        SurfaceData s = foliageSurface(input, base, rounding, farColor, farDistance, lightBySide);
        s.roughness = 0.85;
        return s;
    }

    public FoliageToonShading.Data shading(SurfaceInput input)
    {
        FoliageToonShading.Data d;
        d.toon = ToonData.defaults();
        d.toon.rimWidth = 0.0; // normals face up: a field seen level would be all rim
        d.translucency = translucency;
        return d;
    }
}

public struct FoliagePbr : IMaterial, IVertexMaterial
{
    [Color] [Tooltip("Times the texture, the vertex colors, and the layer's Color A to B")]
    public float4 color = float4(1, 1, 1, 1);
    public TextureSlot baseColor;
    [Limits(0, 1)] public float roughness = 0.7;
    [Range(0, 1)] [Tooltip("How strongly it mirrors a low sun: at 1 a field can turn white toward it")]
    public float glare = 0;
    [Tooltip("How far it leans: meters, at 1 m up, per meter per second of wind; it grows with the height squared")]
    public float bend = 0.08;
    [Tooltip("How far its leaves shake, in meters")]
    public float flutter = 0.004;
    [Tooltip("Meters added across a blade seen edge-on, so it doesn't vanish; its UVs must run across it")]
    public float widen = 0.01;
    [Limits(0, 1)] [Tooltip("How far it gives way to a Trampler: 0 stands, 1 lies almost flat")]
    public float trample = 1;
    [Limits(0, 1)] [Tooltip("How round a flat blade looks; its UVs must run across it")]
    public float rounding = 0.4;
    [Limits(0, 1)] [Tooltip("How much light comes through from behind")]
    public float translucency = 0.4;
    [Tooltip("Lit by the side you see, so undersides are darker; otherwise both sides are lit as if facing up")]
    public bool lightBySide = false;
    [Color] [Tooltip("What far plants' color settles to, usually the ground's; its alpha is how much")]
    public float4 farColor = float4(1, 1, 1, 0);
    [Tooltip("Meters by which it has settled: color to Far Color, no gloss, and shaded as its ground")]
    public float farDistance = 40;
    public typealias Shading = FoliagePbrShading;

    public float3 offset(VertexInput input)
    {
        return foliageOffset(input, bend, flutter, widen, trample);
    }

    public override float3 normal(VertexInput input)
    {
        return groundedNormal(input, farDistance);
    }

    public SurfaceData surface(SurfaceInput input)
    {
        const float4 base = color * input.color * baseColor.sample(input.uv0, float4(1, 1, 1, 1));
        SurfaceData s = foliageSurface(input, base, rounding, farColor, farDistance, lightBySide);
        s.roughness = lerp(roughness, 1.0, foliageSettle(input.position, farDistance));
        return s;
    }

    public FoliagePbrShading.Data shading(SurfaceInput input)
    {
        FoliagePbrShading.Data d;
        d.pbr = PbrData.defaults();
        d.glare = glare;
        d.translucency = translucency;
        return d;
    }
}
