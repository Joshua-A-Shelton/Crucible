// Crucible's material library (ADR 0025, 0052): what material shaders and
// shading models are written against.
//
// A material is a struct implementing IMaterial: its fields are its
// parameters (read from the material buffer), surface() describes the
// surface at a pixel, and Shading names the model that lights it. A shading
// model implements IShadingModel: the engine's lighting loop calls begin(),
// then light() for each light and ambient() once, then finish() for the
// pixel's color, with the model's own Accumulator carried through. Both are
// specialized at compile time; nothing dispatches at runtime.

import slag;
import crucible.multisample;
import crucible.shared;
import crucible.shadows;

// The frame's view and the draw's constants (ADR 0050, 0051).
public ConstantBuffer<ViewConstants> view : register(b1);
[[vk::push_constant]] public ConstantBuffer<DrawConstants> draw;

// TextureSlot, the Inspector's hints, and the samplers, shared with sprite
// materials (ADR 0171).
__exported import crucible.parameters;

// Specular AA (ADR 0004, 0055; Tokuyoshi and Kaplanyan, as in Filament):
// a perceptual roughness widened by how much the normal varies across the
// pixel, so a highlight smaller than a pixel spreads instead of sparkling.
// Call it where derivatives are valid (not inside per-light loops).
public float specularAntialiasing(float3 normal, float roughness)
{
    const float3 du = ddx(normal);
    const float3 dv = ddy(normal);
    const float variance = 0.15 * (dot(du, du) + dot(dv, dv));
    const float kernel = min(2.0 * variance, 0.2);
    const float alpha = roughness * roughness;
    return sqrt(sqrt(saturate(alpha * alpha + kernel)));
}

// ---------------------------------------------------------------------------
// What a material sees, and what it returns
// ---------------------------------------------------------------------------

// What a particle is, besides its quad (ADR 0185): its color is
// SurfaceInput's, and uv0 is in its flipbook frame.
public struct ParticleInput
{
    public float age;    // 0 to 1, over its life
    public float random; // 0 to 1, its own
    // How far it is into the next frame, which uv1 is in: sample both and
    // blend by this for a smooth flipbook.
    public float frameBlend;
    // Where the pixel is on the quad, -1 to 1 from left to right and from
    // bottom to top, turned with it: along the tangent and the bitangent.
    public float2 across;
}

// The pixel being shaded, in world space.
public struct SurfaceInput
{
    public float3 position;
    public float3 normal;  // the vertex normal, interpolated and normalized
    public float4 tangent; // xyz, and the bitangent's sign in w
    public float2 uv0;
    public float2 uv1;
    public float4 color; // the vertex color, linear
    public float3 view;  // toward the camera, normalized
    public float4 screenPosition; // SV_Position: pixel coordinates and depth
    public float time;            // seconds since the renderer started
    public uint entity;           // the instance's entity index; 0 for a particle
    public ParticleInput particle; // all zero when it's a mesh
    uint sceneDepth; // for softEdge(): the scene depth's slot where it can be read, else 0

    // A tangent-space normal (a normal map's, in -1..1) in world space.
    public float3 toWorld(float3 tangentNormal)
    {
        const float3 bitangent = cross(normal, tangent.xyz) * tangent.w;
        return normalize(tangentNormal.x * tangent.xyz + tangentNormal.y * bitangent + tangentNormal.z * normal);
    }
}

// What the surface is at the pixel, for every shading model.
public struct SurfaceData
{
    public float3 albedo;
    public float3 normal; // world space, normalized
    public float roughness;
    public float metallic;
    public float3 emissive;
    public float alpha;
    public float occlusion;
    // Blended materials: how the surface's color meets what's behind it, from
    // covering it (0: glass, smoke) to adding to it (1: fire, sparks, magic).
    // Alpha scales both.
    public float additive;

    public static SurfaceData defaults(SurfaceInput input)
    {
        SurfaceData s;
        s.albedo = float3(1.0, 1.0, 1.0);
        s.normal = input.normal;
        s.roughness = 0.5;
        s.metallic = 0.0;
        s.emissive = float3(0.0, 0.0, 0.0);
        s.alpha = 1.0;
        s.occlusion = 1.0;
        s.additive = 0.0;
        return s;
    }
}

// One light reaching the pixel: toward it, its color with distance and cone
// applied, and how much of it shadows let through (ADR 0054: 1 lit, 0
// shadowed). Shadow is kept apart from color so a model can treat a cast
// shadow like a surface turned away (toon bands both alike); a model must
// apply it itself.
public struct LightSample
{
    public float3 direction;
    public float3 color;
    public float shadow;
}

// Light that isn't from a light: a constant ambient until step 7.
public struct AmbientSample
{
    public float3 color;
}

// ---------------------------------------------------------------------------
// The interfaces
// ---------------------------------------------------------------------------

public interface IShadingModel
{
    // The model's own inputs, filled by the material.
    associatedtype Data;
    // Whatever the model carries through the lighting loop.
    associatedtype Accumulator;

    static Accumulator begin(SurfaceData s, Data d, SurfaceInput input);
    static void light(inout Accumulator a, LightSample light);
    static void ambient(inout Accumulator a, AmbientSample ambient);
    // The pixel's color and alpha.
    static float4 finish(Accumulator a, SurfaceData s, Data d, SurfaceInput input);
}

public interface IMaterial
{
    associatedtype Shading : IShadingModel;
    SurfaceData surface(SurfaceInput input);
    Shading.Data shading(SurfaceInput input);
}

// A vertex before a material moves it, in world space.
public struct VertexInput
{
    public float3 position; // at rest
    public float3 origin;   // its instance's
    public float height;    // above the origin, along the instance's up, in meters
    public float3 normal;   // normalized
    public float4 tangent;  // along uv0's x, and the bitangent's sign in w; zero without tangents
    public float3 ground;   // the way the ground under a mesh batch's instance faces; an entity's own up
    public float2 uv0;
    public float2 uv1;
    public float4 color;  // the vertex color, linear
    public float2 random; // two numbers from 0 to 1, each instance's own
    public float4 data;   // what a mesh batch's source gave it (ADR 0183); zero for entities
    public float time;    // seconds since the renderer started
    public float3 wind;   // at the origin, gusts included, in meters per second
}

// A material that moves its vertices, implemented beside IMaterial (ADR
// 0183): swaying grass, flags, water. Every pass that draws the surface
// moves it alike. Its .crmaterial says the furthest it moves one (MaxOffset),
// which widens the bounds instances are culled by.
public interface IVertexMaterial
{
    // How far this vertex moves from where it rests, in world space, in
    // meters. Texture samples need an explicit level (SampleLevel) here.
    float3 offset(VertexInput input);

    // The vertex's normal in world space, normalized: the mesh's own unless
    // the type says otherwise (`override`).
    float3 normal(VertexInput input)
    {
        return input.normal;
    }
}

// A material particles can be drawn with, named beside IMaterial (ADR 0185);
// its .crmaterial must be blended. surface() finds the particle in its input:
// `color` (multiply by it), `uv0`, and `particle`. It has nothing of its own
// to implement. Meshes can be drawn with it too.
public interface IParticleMaterial
{
}

// A lattice point's value from 0 to 1, repeating every 256.
float windLattice(int2 cell)
{
    uint h = uint(cell.x & 255) * 0x8da6b343 + uint(cell.y & 255) * 0xd8163841;
    h = (h ^ (h >> 15)) * 0x2c1b3c6d;
    h = (h ^ (h >> 12)) * 0x297a2d39;
    return float((h ^ (h >> 15)) & 0xffff) / 65535.0;
}

float windNoise(float2 at)
{
    const float2 cell = floor(at);
    const float2 f = at - cell;
    const float2 s = f * f * (3.0 - 2.0 * f);
    const int2 c = int2(cell);
    return lerp(lerp(windLattice(c), windLattice(c + int2(1, 0)), s.x),
                lerp(windLattice(c + int2(0, 1)), windLattice(c + int2(1, 1)), s.x), s.y);
}

// The wind at a world position, in meters per second: gusts travel with it.
// For things whose parts feel different gusts, like a flag or a wide tree;
// VertexInput's wind is this at the instance's origin.
public float3 windAt(float3 position)
{
    const float2 at = position.xz / view.windGustLength - view.windTravel;
    const float gust = windNoise(at) * 0.7 + windNoise(at * 2.0 + 17.0) * 0.3;
    return view.wind * (1.0 + view.windGusts * (gust * 2.0 - 1.0));
}

// One of the numbers a mesh batch's source added to the frame
// (addBatchData, ADR 0183), by its index. The source tells the material which
// are its own through VertexInput's data; anything it didn't add isn't there
// to read. asfloat() for those that are floats.
public uint batchData(uint index)
{
    return heapResource<StructuredBuffer<uint>>(view.batchData)[index];
}

// ---------------------------------------------------------------------------
// Vertices: pulled from the model's buffer (ADR 0051)
// ---------------------------------------------------------------------------

static const uint normalsAttribute = 1;
static const uint tangentsAttribute = 2;
static const uint uv0Attribute = 4;
static const uint uv1Attribute = 8;
static const uint colorsAttribute = 16;
static const uint outlineNormalsAttribute = 32;

// Whether the mesh has tangents (its import's GenerateTangents, and UVs);
// without them a SurfaceInput's is only (1, 0, 0).
public bool hasTangents()
{
    return (draw.attributes & tangentsAttribute) != 0;
}

// The importer's octahedral encoding (ADR 0043), two 16-bit numbers.
float3 octahedral(uint packed)
{
    return unfolded(float2(int(packed << 16) >> 16, int(packed) >> 16) / 32767.0);
}

float3 unfolded(float2 e)
{
    float3 v = float3(e, 1.0 - abs(e.x) - abs(e.y));
    if (v.z < 0.0)
    {
        const float2 signs = select(v.xy >= 0.0, float2(1.0, 1.0), float2(-1.0, -1.0));
        v.xy = (1.0 - abs(v.yx)) * signs;
    }
    return normalize(v);
}

// f16tof32 by hand: Slang's SPIR-V for it needs the Int16 and Float16
// capabilities, which Slag doesn't enable.
float halfToFloat(uint h)
{
    const uint sign = (h & 0x8000) << 16;
    const uint exponent = (h >> 10) & 0x1f;
    const uint mantissa = h & 0x3ff;
    if (exponent == 0)
    {
        const float subnormal = float(mantissa) * 5.9604645e-8; // 2^-24
        return sign != 0 ? -subnormal : subnormal;
    }
    if (exponent == 31)
    {
        return asfloat(sign | 0x7f800000 | (mantissa << 13));
    }
    return asfloat(sign | ((exponent + 112) << 23) | (mantissa << 13));
}

float2 loadUv(ByteAddressBuffer model, uint offset, uint vertex, bool floats)
{
    if (floats)
    {
        return asfloat(model.Load2(offset + vertex * 8));
    }
    const uint packed = model.Load(offset + vertex * 4);
    return float2(halfToFloat(packed & 0xffff), halfToFloat(packed >> 16));
}

float3 srgbToLinear(float3 c)
{
    return select(c <= 0.04045, c / 12.92, pow((c + 0.055) / 1.055, 2.4));
}

// One copy in a mesh batch (ADR 0183): crucible/MeshBatches.h's MeshPlacing.
struct MeshPlacing
{
    float3 position;
    uint up; // the mesh's +Y in world space, octahedral
    uint turnGround; // a unorm16 of a circle; above it, `ground`'s low bits
    float scale;
    uint random; // two unorm16s
    uint color;  // sRGB; the top byte is `ground`'s high bits

    // The way the ground under it faces: octahedral, 12 bits each.
    float3 ground()
    {
        const uint packed = (turnGround >> 16) | (color >> 24) << 16;
        return unfolded((float2(packed & 0xfff, packed >> 12) - 2047.0) / 2047.0);
    }
}

// Where a placing stands, as a world matrix: turned about +Y, +Y tilted the
// shortest way onto `up`, scaled, and moved.
InstanceTransform placedTransform(MeshPlacing placing)
{
    const float3 up = octahedral(placing.up);
    float s, c;
    sincos(float(placing.turnGround & 0xffff) * (6.28318531 / 65536.0), s, c);
    // The tilt of a vector a: a * up.y + cross(v, a) + v * dot(v, a) / (1 + up.y).
    const float3 v = float3(up.z, 0.0, -up.x);
    const float k = 1.0 / max(1.0 + up.y, 1e-4);
    const float3 turnedX = float3(c, 0.0, -s);
    const float3 turnedZ = float3(s, 0.0, c);
    float3 x = turnedX * up.y + cross(v, turnedX) + v * (dot(v, turnedX) * k);
    float3 z = turnedZ * up.y + cross(v, turnedZ) + v * (dot(v, turnedZ) * k);
    if (up.y < -0.9999)
    {
        // Straight down has no shortest way: half a turn about X.
        x = float3(turnedX.x, 0.0, -turnedX.z);
        z = float3(turnedZ.x, 0.0, -turnedZ.z);
    }
    x *= placing.scale;
    const float3 y = up * placing.scale;
    z *= placing.scale;
    InstanceTransform transform;
    transform.x = float4(x.x, y.x, z.x, placing.position.x);
    transform.y = float4(x.y, y.y, z.y, placing.position.y);
    transform.z = float4(x.z, y.z, z.z, placing.position.z);
    return transform;
}

bool isPlaced()
{
    return draw.transforms == 0;
}

MeshPlacing loadPlacing(uint instance)
{
    StructuredBuffer<MeshPlacing> placings = heapResource<StructuredBuffer<MeshPlacing>>(draw.instances);
    return placings[instance];
}

public InstanceTransform instanceTransform(uint instance)
{
    if (isPlaced())
    {
        MeshPlacing placing = loadPlacing(instance);
        if (draw.shrinkScale > 0.0)
        {
            placing.scale *= saturate((draw.shrinkEnd - float(instance)) * draw.shrinkScale);
        }
        return placedTransform(placing);
    }
    StructuredBuffer<uint> instances = heapResource<StructuredBuffer<uint>>(draw.instances);
    StructuredBuffer<InstanceTransform> transforms = heapResource<StructuredBuffer<InstanceTransform>>(draw.transforms);
    return transforms[instances[instance]];
}

public uint instanceEntity(uint instance)
{
    if (isPlaced())
    {
        return draw.entity;
    }
    StructuredBuffer<uint> instances = heapResource<StructuredBuffer<uint>>(draw.instances);
    return instances[instance];
}

// Where positions, normals, tangents, and outline normals come from: the
// frame's skinned vertices for a skinned instance (ADR 0080), else the model.
public ByteAddressBuffer geometryBuffer()
{
    return heapResource<ByteAddressBuffer>(draw.deformed != 0 ? draw.deformed : draw.model);
}

public float3 worldPosition(uint vertex, InstanceTransform transform)
{
    ByteAddressBuffer model = geometryBuffer();
    const float4 position = float4(asfloat(model.Load3(draw.positions + vertex * 12)), 1.0);
    return float3(dot(position, transform.x), dot(position, transform.y), dot(position, transform.z));
}

// A normal in world space: through the cofactor of the world matrix's 3x3,
// which keeps it perpendicular under non-uniform scale.
public float3 worldNormal(float3 normal, InstanceTransform transform)
{
    const float3 row0 = float3(transform.x.x, transform.y.x, transform.z.x);
    const float3 row1 = float3(transform.x.y, transform.y.y, transform.z.y);
    const float3 row2 = float3(transform.x.z, transform.y.z, transform.z.z);
    return normalize(normal.x * cross(row1, row2) + normal.y * cross(row2, row0) + normal.z * cross(row0, row1));
}

// What the material vertex shader hands the pixel shader.
public struct MaterialVertex
{
    public float4 position : SV_Position;
    public float3 world : WORLD;
    public float3 normal : NORMAL;
    public float4 tangent : TANGENT;
    public float2 uv0 : TEXCOORD0;
    public float2 uv1 : TEXCOORD1;
    public float4 color : COLOR;
    public nointerpolation uint entity : ENTITY;
}

// Every stream of a vertex, in world space.
public MaterialVertex materialVertexMain(uint vertex, uint instance)
{
    ByteAddressBuffer model = heapResource<ByteAddressBuffer>(draw.model);
    ByteAddressBuffer geometry = geometryBuffer();
    const InstanceTransform transform = instanceTransform(instance);
    MaterialVertex output;
    output.world = worldPosition(vertex, transform);
    output.position = mul(float4(output.world, 1.0), view.viewProjection);
    output.entity = instanceEntity(instance);

    const float3 row0 = float3(transform.x.x, transform.y.x, transform.z.x);
    const float3 row1 = float3(transform.x.y, transform.y.y, transform.z.y);
    const float3 row2 = float3(transform.x.z, transform.y.z, transform.z.z);
    float3 normal = float3(0.0, 1.0, 0.0);
    if ((draw.attributes & normalsAttribute) != 0)
    {
        normal = octahedral(geometry.Load(draw.normals + vertex * 4));
    }
    output.normal = worldNormal(normal, transform);
    output.tangent = float4(1.0, 0.0, 0.0, 1.0);
    if ((draw.attributes & tangentsAttribute) != 0)
    {
        const uint2 packed = geometry.Load2(draw.tangents + vertex * 8);
        const float3 tangent = octahedral(packed.x);
        const float sign = (int(packed.y << 16) >> 16) < 0 ? -1.0 : 1.0;
        output.tangent = float4(normalize(tangent.x * row0 + tangent.y * row1 + tangent.z * row2), sign);
    }
    output.uv0 = (draw.attributes & uv0Attribute) != 0 ? loadUv(model, draw.uv0, vertex, (draw.floatUvs & 1) != 0)
                                                       : float2(0.0, 0.0);
    output.uv1 = (draw.attributes & uv1Attribute) != 0 ? loadUv(model, draw.uv1, vertex, (draw.floatUvs & 2) != 0)
                                                       : float2(0.0, 0.0);
    output.color = float4(1.0, 1.0, 1.0, 1.0);
    if ((draw.attributes & colorsAttribute) != 0)
    {
        const uint packed = model.Load(draw.colors + vertex * 4);
        const float4 color = float4(packed & 0xff, (packed >> 8) & 0xff, (packed >> 16) & 0xff, packed >> 24) / 255.0;
        output.color = float4(srgbToLinear(color.rgb), color.a);
    }
    if (isPlaced())
    {
        const uint packed = loadPlacing(instance).color;
        output.color.rgb *= srgbToLinear(float3(packed & 0xff, (packed >> 8) & 0xff, (packed >> 16) & 0xff) / 255.0);
    }
    return output;
}

// Two numbers from 0 to 1 of the instance's own: a placing's, or made from
// the entity's index.
float2 instanceRandom(uint instance)
{
    uint packed;
    if (isPlaced())
    {
        packed = loadPlacing(instance).random;
    }
    else
    {
        packed = instanceEntity(instance) * 0x9e3779b9 + 0x7f4a7c15;
        packed = (packed ^ (packed >> 16)) * 0x85ebca6b;
        packed = (packed ^ (packed >> 13)) * 0xc2b2ae35;
        packed ^= packed >> 16;
    }
    return float2(packed & 0xffff, packed >> 16) / 65535.0;
}

// materialVertexMain, moved by the material. The one vertex shader of all
// its passes (the depth prepass and shadows ignore what they don't need), so
// they can't disagree about where a vertex is.
public MaterialVertex movedVertexMain<M : IMaterial & IVertexMaterial>(uint vertex, uint instance)
{
    MaterialVertex output = materialVertexMain(vertex, instance);
    const InstanceTransform transform = instanceTransform(instance);
    const float3 up = float3(transform.x.y, transform.y.y, transform.z.y);
    VertexInput input;
    input.position = output.world;
    input.origin = float3(transform.x.w, transform.y.w, transform.z.w);
    input.height = dot(output.world - input.origin, up / max(length(up), 1e-6));
    input.normal = output.normal;
    input.tangent = hasTangents() ? output.tangent : float4(0.0, 0.0, 0.0, 0.0);
    input.ground = isPlaced() ? loadPlacing(instance).ground() : up / max(length(up), 1e-6);
    input.uv0 = output.uv0;
    input.uv1 = output.uv1;
    input.color = output.color;
    input.random = instanceRandom(instance);
    input.data = draw.data;
    input.time = view.time;
    input.wind = windAt(input.origin);
    const M material = loadMaterial<M>();
    output.world += material.offset(input);
    output.normal = material.normal(input);
    output.position = mul(float4(output.world, 1.0), view.viewProjection);
    return output;
}

// Outlines (ADR 0055): this far from the camera, an outline is its full
// width in pixels; past it, it thins in proportion, so distant crowds and
// scenery don't turn into dark blobs.
public static const float outlineFadeDistance = 10.0;

// A vertex of an inverted hull: pushed out along its outline normal (its
// normal without that stream) by the material's width, measured on screen.
public MaterialVertex outlineVertexMain(uint vertex, uint instance)
{
    return outlinedVertex(materialVertexMain(vertex, instance), vertex, instance);
}

public MaterialVertex movedOutlineVertexMain<M : IMaterial & IVertexMaterial>(uint vertex, uint instance)
{
    return outlinedVertex(movedVertexMain<M>(vertex, instance), vertex, instance);
}

MaterialVertex outlinedVertex(MaterialVertex v, uint vertex, uint instance)
{
    MaterialVertex output = v;
    float3 direction = output.normal;
    if ((draw.attributes & outlineNormalsAttribute) != 0)
    {
        ByteAddressBuffer geometry = geometryBuffer();
        direction = worldNormal(octahedral(geometry.Load(draw.outlineNormals + vertex * 4)), instanceTransform(instance));
    }
    const float depth = max(mul(float4(output.world, 1.0), view.view).z, 1e-3);
    const float width = draw.outlineWidth * min(1.0, outlineFadeDistance / depth);
    const float2 screen = mul(float4(direction, 0.0), view.viewProjection).xy;
    output.position.xy += screen / max(length(screen), 1e-6) * width * 2.0 / view.viewportSize * output.position.w;
    return output;
}

// The Pick step's (ADR 0067): an entity's index plus one (0 is nothing), and
// the depth there (ADR 0071: where a dragged model lands). Here for
// materials that move their vertices, which bring their own pick shaders.
public struct PickVaryings
{
    public float4 position : SV_Position;
    public nointerpolation uint entity : ENTITY;
};

public struct PickOutput
{
    public uint entity : SV_Target0;
    public float depth : SV_Target1;
};

public PickVaryings movedPickVertexMain<M : IMaterial & IVertexMaterial>(uint vertex, uint instance)
{
    const MaterialVertex moved = movedVertexMain<M>(vertex, instance);
    PickVaryings output;
    output.position = moved.position;
    output.entity = moved.entity + 1;
    return output;
}

public PickOutput pickPixelMain(PickVaryings input)
{
    PickOutput output;
    output.entity = input.entity;
    output.depth = input.position.z;
    return output;
}

// A hull's pixel: the outline color, times the surface's color as far as
// the material's tint says; alpha-tested materials clip their hull too.
public float4 materialOutline<M : IMaterial>(MaterialVertex v, bool frontFace)
{
    float3 color = draw.outlineColor;
    if (draw.outlineTint > 0.0 || draw.alphaCutoff > 0.0)
    {
        const M material = loadMaterial<M>();
        const SurfaceData surface = material.surface(surfaceInput(v, frontFace));
        if (surface.alpha < draw.alphaCutoff)
        {
            discard;
        }
        color *= lerp(float3(1.0, 1.0, 1.0), surface.albedo, draw.outlineTint);
    }
    return float4(color, 1.0);
}

public SurfaceInput surfaceInput(MaterialVertex v, bool frontFace)
{
    SurfaceInput input;
    input.position = v.world;
    // Back faces of double-sided materials face the other way.
    input.normal = normalize(v.normal) * (frontFace ? 1.0 : -1.0);
    input.tangent = float4(normalize(v.tangent.xyz), v.tangent.w);
    input.uv0 = v.uv0;
    input.uv1 = v.uv1;
    input.color = v.color;
    input.view = normalize(view.cameraPosition - v.world);
    input.screenPosition = v.position;
    input.time = view.time;
    input.entity = v.entity;
    input.particle.age = 0.0;
    input.particle.random = 0.0;
    input.particle.frameBlend = 0.0;
    input.particle.across = float2(0.0, 0.0);
    input.sceneDepth = 0;
    return input;
}

// ---------------------------------------------------------------------------
// The lighting loop
// ---------------------------------------------------------------------------

public M loadMaterial<M : IMaterial>()
{
    ByteAddressBuffer materials = heapResource<ByteAddressBuffer>(draw.materials);
    return materials.Load<M>(draw.material);
}

// The cluster grid (ADR 0053): LightClustering's 16 x 9 x 24.
static const uint clusterCountX = 16;
static const uint clusterCountY = 9;
static const uint clusterCountZ = 24;
static const uint maxLightsPerCluster = 64;

// The cluster a pixel falls in: its screen tile, and the slice of its view
// depth.
public uint clusterOf(float4 screenPosition, float3 world)
{
    const uint2 tile = min(uint2(screenPosition.xy / view.clusterTileSize), uint2(clusterCountX - 1, clusterCountY - 1));
    const float depth = max(mul(float4(world, 1.0), view.view).z, 1e-4);
    const int slice = clamp(int(floor(log(depth) * view.clusterSliceScale + view.clusterSliceBias)), 0,
                            int(clusterCountZ) - 1);
    return tile.x + tile.y * clusterCountX + uint(slice) * clusterCountX * clusterCountY;
}

// A point or spot light at a position: inverse square, smoothly windowed to
// zero at its range; for a spot, its cone.
public LightSample pointSample(LightData light, float3 position)
{
    const float3 toLight = light.position - position;
    const float distanceSquared = max(dot(toLight, toLight), 1e-4);
    const float distance = sqrt(distanceSquared);
    const float ratio = distance / max(light.range, 1e-4);
    const float window = saturate(1.0 - ratio * ratio * ratio * ratio);
    LightSample sample;
    sample.direction = toLight / distance;
    const float cone = saturate(dot(light.direction, sample.direction) * light.spotScale + light.spotOffset);
    sample.color = light.color * (window * window / distanceSquared) * (cone * cone);
    sample.shadow = 1.0;
    return sample;
}

// The lighting loop: every directional light, then the point and spot
// lights in the pixel's cluster, then the ambient light for its normal.
public float4 shadeMaterial<M : IMaterial>(MaterialVertex v, bool frontFace)
{
    float additive;
    return shadeInput<M>(surfaceInput(v, frontFace), additive);
}

float4 shadeInput<M : IMaterial>(SurfaceInput input, out float additive)
{
    const M material = loadMaterial<M>();
    const SurfaceData surface = material.surface(input);
    additive = surface.additive;
    const M.Shading.Data data = material.shading(input);
    M.Shading.Accumulator accumulator = M.Shading.begin(surface, data, input);

    StructuredBuffer<LightData> lights = heapResource<StructuredBuffer<LightData>>(view.lights);
    const float viewDepth = mul(float4(input.position, 1.0), view.view).z;
    for (uint i = 0; i < view.directionalLightCount; ++i)
    {
        LightSample sun;
        sun.direction = lights[i].direction;
        sun.color = lights[i].color;
        // The cascades are the first directional light's.
        sun.shadow = i == 0 ? sunShadow(input.position, input.normal, sun.direction, viewDepth, view.cascadeSplits,
                                        view.shadowViews, view.cascadeMap)
                            : 1.0;
        M.Shading.light(accumulator, sun);
    }
    if (view.lightCount > 0)
    {
        StructuredBuffer<uint> counts = heapResource<StructuredBuffer<uint>>(view.clusterRanges);
        StructuredBuffer<uint> lists = heapResource<StructuredBuffer<uint>>(view.clusterLights);
        const uint cluster = clusterOf(input.screenPosition, input.position);
        const uint count = counts[cluster];
        for (uint j = 0; j < count; ++j)
        {
            const LightData light = lights[lists[cluster * maxLightsPerCluster + j]];
            const float3 toLight = light.position - input.position;
            if (dot(toLight, toLight) >= light.range * light.range)
            {
                continue; // it would add nothing
            }
            LightSample sample = pointSample(light, input.position);
            sample.shadow = localShadow(light, input.position, input.normal, view.shadowViews, view.shadowAtlas);
            M.Shading.light(accumulator, sample);
        }
    }

    // Hemisphere ambient (ADR 0053): the sky's color above, the ground's
    // below.
    AmbientSample ambient;
    ambient.color = lerp(view.ambientGround, view.ambientSky, surface.normal.y * 0.5 + 0.5);
    M.Shading.ambient(accumulator, ambient);
    return M.Shading.finish(accumulator, surface, data, input);
}

// A material's pixel in Opaque. For alpha-tested materials, the prepass's
// coverage already decided which samples it colors (Opaque tests Equal).
public float4 materialForward<M : IMaterial>(MaterialVertex v, bool frontFace)
{
    const float4 color = shadeMaterial<M>(v, frontFace);
    return float4(color.rgb, 1.0);
}

// A material's pixel in Shadows, for alpha-tested materials: clipped at the
// cutoff.
public void materialMask<M : IMaterial>(MaterialVertex v, bool frontFace)
{
    clipMaterial<M>(v, frontFace, draw.alphaCutoff);
}

// A material's pixel in DepthPrepass, for alpha-tested materials, drawn
// with alpha-to-coverage (ADR 0004, 0055): alpha sharpened around the
// cutoff to about a pixel's width, so each MSAA sample is in or out and
// edges are antialiased instead of stair-stepped (Golus's "anti-aliased
// alpha test"). With one sample it's the plain alpha test.
public float4 materialCoverage<M : IMaterial>(MaterialVertex v, bool frontFace)
{
    const M material = loadMaterial<M>();
    const float alpha = material.surface(surfaceInput(v, frontFace)).alpha;
    const float coverage = (alpha - draw.alphaCutoff) / max(fwidth(alpha), 1e-4) + 0.5;
    return float4(0.0, 0.0, 0.0, saturate(coverage));
}

// A blended material's pixel in Transparent (ADR 0055): premultiplied, so
// the same blend also covers light added to what's there (color with less
// alpha, ADR 0185).
public float4 materialTransparent<M : IMaterial>(MaterialVertex v, bool frontFace)
{
    return blendedInput<M>(surfaceInput(v, frontFace));
}

float4 blendedInput<M : IMaterial>(SurfaceInput surface)
{
    SurfaceInput input = surface;
    input.sceneDepth = view.sceneDepth;
    float additive;
    const float4 color = shadeInput<M>(input, additive);
    return float4(color.rgb * color.a, color.a * (1.0 - saturate(additive)));
}

// A depth-buffer depth as meters in front of the camera, through either kind
// of projection.
float viewDepthOf(float depth)
{
    return (view.projection[3][2] - depth * view.projection[3][3]) /
           (depth * view.projection[2][3] - view.projection[2][2]);
}

// Fades a blended surface out where it meets something solid (ADR 0185): 0
// touching what's behind it, 1 once that is `distance` meters or more
// farther away. Multiply alpha by it, so smoke doesn't end in a hard line at
// the ground. 1 in a material that isn't blended.
public float softEdge(SurfaceInput input, float distance)
{
    if (input.sceneDepth == 0)
    {
        return 1.0;
    }
    const float here = viewDepthOf(input.screenPosition.z);
    const int2 pixel = int2(input.screenPosition.xy);
    // Only the samples the surface is in front of, which are those it's drawn
    // in: along the outline of something nearer, the others would darken it.
    float sum = 0.0;
    float count = 0.0;
    for (uint i = 0; i < view.sceneDepthSamples; ++i)
    {
        float depth;
        if (view.sceneDepthSamples > 1)
        {
            depth = loadSample(heapResource<Texture2DMS<float>>(input.sceneDepth), pixel, i);
        }
        else
        {
            depth = heapResource<Texture2D<float>>(input.sceneDepth).Load(int3(pixel, 0));
        }
        if (depth <= input.screenPosition.z)
        {
            // Reverse-Z: 0 is where nothing was drawn.
            sum += depth <= 0.0 ? 1.0 : saturate((viewDepthOf(depth) - here) / max(distance, 1e-4));
            count += 1.0;
        }
    }
    return count > 0.0 ? sum / count : 0.0;
}

// ---------------------------------------------------------------------------
// Particles (ADR 0185)
// ---------------------------------------------------------------------------

// One quad of a particle batch: crucible/ParticleBatches.h's ParticleQuad.
struct ParticleQuad
{
    float3 position;
    uint size;      // two halves
    uint axis;      // octahedral
    uint turnFrame; // a unorm16 of a circle; above it, the frame in 256ths
    uint ageRandom; // two unorm16s
    uint color;     // sRGB and alpha
};

// ParticleFacing.
static const uint facingAlong = 1;
static const uint facingFlat = 2;

public struct ParticleVertex
{
    public MaterialVertex surface;
    public nointerpolation float2 particle : PARTICLE; // random, frameBlend
    public float3 across : ACROSS;                     // and the age, which changes along a strip
}

// A corner of a quad, six to each. `draw.instances` is the quads' slot,
// `positions` the batch's first, and `data` the flipbook's columns and rows,
// the facing, and whether they're a strip's points instead.
public ParticleVertex particleVertexMain(uint vertex)
{
    StructuredBuffer<ParticleQuad> quads = heapResource<StructuredBuffer<ParticleQuad>>(draw.instances);
    if (draw.data.w != 0.0)
    {
        return stripVertex(quads, vertex);
    }
    const ParticleQuad quad = quads[draw.positions + vertex / 6];
    const uint corner = vertex % 6;
    // Two triangles, clockwise from the camera: 0 1 2, 0 2 3, from the bottom
    // left around.
    const uint which = corner < 3 ? corner : (corner == 3 ? 0 : corner - 2);
    const float2 at = float2(which >= 2 ? 0.5 : -0.5, which == 1 || which == 2 ? 0.5 : -0.5);

    const float3 forward = view.inverseView[2].xyz;
    // From an orthographic camera, every pixel looks along `forward`.
    const float3 toCamera =
        view.projection[3][3] == 1.0 ? -forward : normalize(view.cameraPosition - quad.position + 1e-6);
    const uint facing = uint(draw.data.z);
    float3 x = view.inverseView[0].xyz;
    float3 y = view.inverseView[1].xyz;
    float3 normal = -forward;
    float bitangentSign = -1.0;
    if (facing == facingAlong)
    {
        y = octahedral(quad.axis);
        const float3 across = cross(toCamera, y);
        // Seen end on, it has no side to turn: any will do.
        x = dot(across, across) > 1e-8 ? normalize(across) : x;
        normal = normalize(toCamera - y * dot(toCamera, y) + 1e-6);
    }
    else
    {
        if (facing == facingFlat)
        {
            // +X and +Z tilted the shortest way from +Y onto the axis, as
            // placedTransform's.
            normal = octahedral(quad.axis);
            const float k = 1.0 / max(1.0 + normal.y, 1e-4);
            x = float3(1.0 - normal.x * normal.x * k, -normal.x, -normal.x * normal.z * k);
            y = float3(-normal.x * normal.z * k, -normal.z, 1.0 - normal.z * normal.z * k);
            if (normal.y < -0.9999)
            {
                x = float3(1.0, 0.0, 0.0);
                y = float3(0.0, 0.0, -1.0);
            }
            if (dot(normal, toCamera) < 0.0)
            {
                normal = -normal; // lit as the side that's seen
                bitangentSign = 1.0;
            }
        }
        float s, c;
        sincos(float(quad.turnFrame & 0xffff) * (6.28318531 / 65536.0), s, c);
        const float3 right = x * c - y * s;
        y = y * c + x * s;
        x = right;
    }

    ParticleVertex output;
    MaterialVertex v;
    v.world = quad.position + x * (at.x * halfToFloat(quad.size & 0xffff)) + y * (at.y * halfToFloat(quad.size >> 16));
    v.position = mul(float4(v.world, 1.0), view.viewProjection);
    v.normal = normal;
    v.tangent = float4(x, bitangentSign);
    const uint2 cells = uint2(draw.data.xy);
    const uint frame = quad.turnFrame >> 24;
    const float2 uv = float2(at.x + 0.5, 0.5 - at.y);
    v.uv0 = frameUv(uv, frame, cells);
    v.uv1 = frameUv(uv, frame + 1, cells);
    const float4 color = float4(quad.color & 0xff, (quad.color >> 8) & 0xff, (quad.color >> 16) & 0xff,
                                quad.color >> 24) / 255.0;
    v.color = float4(srgbToLinear(color.rgb), color.a);
    v.entity = 0;
    output.surface = v;
    output.across = float3(at * 2.0, float(quad.ageRandom & 0xffff) / 65535.0);
    output.particle = float2(float(quad.ageRandom >> 16) / 65535.0, float((quad.turnFrame >> 16) & 0xff) / 256.0);
    return output;
}

// A corner of the piece of a strip between one point and the next:
// particleStripPoint()'s, tail first. Seen running to the right, its sides
// are the texture's top and bottom.
ParticleVertex stripVertex(StructuredBuffer<ParticleQuad> points, uint vertex)
{
    const uint corner = vertex % 6;
    const uint which = corner < 3 ? corner : (corner == 3 ? 0 : corner - 2); // as a quad's
    const ParticleQuad here = points[draw.positions + vertex / 6 + (which >= 2 ? 1 : 0)];
    const float side = which == 1 || which == 2 ? 0.5 : -0.5;

    const float3 forward = view.inverseView[2].xyz;
    const float3 toCamera =
        view.projection[3][3] == 1.0 ? -forward : normalize(view.cameraPosition - here.position + 1e-6);
    float3 along, across, normal;
    float bitangentSign = -1.0;
    if (uint(draw.data.z) == facingFlat)
    {
        across = octahedral(here.axis);
        along = unfolded(float2(int(here.size << 8) >> 24, int(here.size) >> 24) / 127.0);
        normal = cross(across, along);
        // Moved along its own width, it has no face: any will do.
        normal = dot(normal, normal) > 1e-8 ? normalize(normal) : toCamera;
        if (dot(normal, toCamera) < 0.0)
        {
            normal = -normal; // lit as the side that's seen
            bitangentSign = 1.0;
        }
    }
    else
    {
        along = octahedral(here.axis);
        across = cross(along, toCamera);
        // Seen end on, it has no side to turn: any will do.
        across = dot(across, across) > 1e-8 ? normalize(across) : view.inverseView[1].xyz;
        normal = normalize(toCamera - along * dot(toCamera, along) + 1e-6);
    }

    ParticleVertex output;
    MaterialVertex v;
    v.world = here.position + across * (side * halfToFloat(here.size & 0xffff));
    v.position = mul(float4(v.world, 1.0), view.viewProjection);
    v.normal = normal;
    v.tangent = float4(along, bitangentSign);
    v.uv0 = float2(asfloat(here.turnFrame), 0.5 - side);
    v.uv1 = v.uv0;
    const float4 color = float4(here.color & 0xff, (here.color >> 8) & 0xff, (here.color >> 16) & 0xff,
                                here.color >> 24) / 255.0;
    v.color = float4(srgbToLinear(color.rgb), color.a);
    v.entity = 0;
    output.surface = v;
    output.across = float3(0.0, side * 2.0, float(here.ageRandom & 0xffff) / 65535.0);
    output.particle = float2(float(here.ageRandom >> 16) / 65535.0, 0.0);
    return output;
}

// A UV within one frame of a flipbook of columns and rows.
float2 frameUv(float2 uv, uint frame, uint2 cells)
{
    const uint wrapped = frame % (cells.x * cells.y);
    return (float2(wrapped % cells.x, wrapped / cells.x) + uv) / float2(cells);
}

// A particle's pixel in Transparent.
public float4 materialParticle<M : IMaterial & IParticleMaterial>(ParticleVertex v)
{
    SurfaceInput input = surfaceInput(v.surface, true);
    input.particle.age = v.across.z;
    input.particle.random = v.particle.x;
    input.particle.frameBlend = v.particle.y;
    input.particle.across = v.across.xy;
    return blendedInput<M>(input);
}

// Alpha-tested depth: the surface's alpha against the cutoff.
public void clipMaterial<M : IMaterial>(MaterialVertex v, bool frontFace, float cutoff)
{
    const M material = loadMaterial<M>();
    const SurfaceData surface = material.surface(surfaceInput(v, frontFace));
    if (surface.alpha < cutoff)
    {
        discard;
    }
}

// ---------------------------------------------------------------------------
// Shading models
// ---------------------------------------------------------------------------

// Soft-banded toon (ADR 0010): N·L in `bands` steps whose edges are
// smoothed over `softness`, shadowed toward shadowTint, plus a rim light on
// lit edges.
public struct ToonData
{
    public uint bands;
    public float softness; // 0 hard edges, up to 0.5
    public float3 shadowTint;
    public float rimWidth; // 0 for no rim
    public float3 rimColor;

    public static ToonData defaults()
    {
        ToonData d;
        d.bands = 2;
        d.softness = 0.08;
        d.shadowTint = float3(0.55, 0.5, 0.65);
        d.rimWidth = 0.25;
        d.rimColor = float3(0.35, 0.35, 0.35);
        return d;
    }
}

public struct ToonShading : IShadingModel
{
    public typealias Data = ToonData;

    public struct Accumulator
    {
        public float3 albedo;
        public float3 normal;
        public float3 view;
        public float occlusion;
        public float3 lit;     // banded diffuse from lights
        public float3 ambient;
        public float rimLight; // how lit the pixel is, for the rim
        public float edgeWidth; // how far N·L can change across the pixel
        public ToonData data;
    }

    public static Accumulator begin(SurfaceData s, Data d, SurfaceInput input)
    {
        Accumulator a;
        a.albedo = s.albedo;
        a.normal = s.normal;
        a.view = input.view;
        a.occlusion = s.occlusion;
        a.lit = float3(0.0, 0.0, 0.0);
        a.ambient = float3(0.0, 0.0, 0.0);
        a.rimLight = 0.0;
        // N·L changes across the pixel by at most the normal's change
        // (derivatives here, where they're valid, not per light).
        a.edgeWidth = length(ddx(s.normal)) + length(ddy(s.normal));
        a.data = d;
        return a;
    }

    // The banded response to one light: 0 to 1, in bands steps with soft
    // edges, each at least as wide as N·L's change across the pixel, so
    // distant band edges don't stair-step (ADR 0055).
    static float band(float x, uint bands, float softness, float edgeWidth)
    {
        const float scaled = saturate(x) * bands;
        const float step = floor(scaled);
        const float width = max(softness, edgeWidth * bands * 0.5);
        const float edge = smoothstep(0.5 - width, 0.5 + width, scaled - step);
        return min((step + edge) / bands, 1.0);
    }

    public static void light(inout Accumulator a, LightSample light)
    {
        // A cast shadow darkens like turning away: into the same bands, and
        // so the same shadow tint.
        const float response =
            band(saturate(dot(a.normal, light.direction)) * light.shadow, max(a.data.bands, 1u), a.data.softness,
                 a.edgeWidth);
        a.lit += light.color * response;
        a.rimLight = max(a.rimLight, response);
    }

    public static void ambient(inout Accumulator a, AmbientSample ambient)
    {
        a.ambient += ambient.color;
    }

    public static float4 finish(Accumulator a, SurfaceData s, Data d, SurfaceInput input)
    {
        // Shadowed areas are tinted, not black.
        const float3 diffuse = a.albedo * (a.lit + a.ambient * a.occlusion + d.shadowTint * a.ambient);
        const float rim = d.rimWidth > 0.0
                              ? smoothstep(1.0 - d.rimWidth, 1.0, 1.0 - saturate(dot(a.normal, a.view))) * a.rimLight
                              : 0.0;
        return float4(diffuse + d.rimColor * rim + s.emissive, s.alpha);
    }
}

// Physically based: GGX distribution, height-correlated Smith visibility,
// Schlick Fresnel, and Lambert diffuse, metallic-roughness as in glTF.
public struct PbrData
{
    public static PbrData defaults()
    {
        PbrData d;
        d.unused = 0;
        return d;
    }
    public uint unused; // PBR has no inputs of its own yet
}

public struct PbrShading : IShadingModel
{
    public typealias Data = PbrData;

    public struct Accumulator
    {
        public float3 diffuseColor;
        public float3 f0;
        public float alpha; // roughness squared
        public float3 normal;
        public float3 view;
        public float occlusion;
        public float3 color;
    }

    public static Accumulator begin(SurfaceData s, Data d, SurfaceInput input)
    {
        Accumulator a;
        a.diffuseColor = s.albedo * (1.0 - s.metallic);
        a.f0 = lerp(float3(0.04, 0.04, 0.04), s.albedo, s.metallic);
        const float roughness = clamp(specularAntialiasing(s.normal, s.roughness), 0.045, 1.0);
        a.alpha = roughness * roughness;
        a.normal = s.normal;
        a.view = input.view;
        a.occlusion = s.occlusion;
        a.color = float3(0.0, 0.0, 0.0);
        return a;
    }

    public static void light(inout Accumulator a, LightSample light)
    {
        const float3 h = normalize(light.direction + a.view);
        const float nl = saturate(dot(a.normal, light.direction));
        const float nv = max(dot(a.normal, a.view), 1e-4);
        const float nh = saturate(dot(a.normal, h));
        const float vh = saturate(dot(a.view, h));
        const float a2 = a.alpha * a.alpha;
        const float denominator = nh * nh * (a2 - 1.0) + 1.0;
        const float distribution = a2 / (3.14159265 * denominator * denominator);
        const float visibility =
            0.5 / (nl * sqrt(nv * nv * (1.0 - a2) + a2) + nv * sqrt(nl * nl * (1.0 - a2) + a2) + 1e-5);
        const float3 fresnel = a.f0 + (1.0 - a.f0) * pow(1.0 - vh, 5.0);
        const float3 specular = distribution * visibility * fresnel;
        const float3 diffuse = (1.0 - fresnel) * a.diffuseColor / 3.14159265;
        // Lights are in "pi-normalized" units: a white light at normal
        // incidence lights a white Lambert surface to 1.
        a.color += (diffuse + specular) * light.color * (nl * light.shadow * 3.14159265);
    }

    public static void ambient(inout Accumulator a, AmbientSample ambient)
    {
        // Until image-based lighting: diffuse ambient, and F0 standing in
        // for the specular part.
        a.color += (a.diffuseColor + a.f0 * 0.5) * ambient.color * a.occlusion;
    }

    public static float4 finish(Accumulator a, SurfaceData s, Data d, SurfaceInput input)
    {
        return float4(a.color + s.emissive, s.alpha);
    }
}
