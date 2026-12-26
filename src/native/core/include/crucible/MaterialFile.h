#pragma once

// Material records (ADR 0052): a material as the runtime loads it. Which
// shader and material type it is, its pipeline state, its parameter bytes
// laid out as the shader reads them, and its textures by asset ID. The
// runtime writes each texture's resource-heap slot into the parameters at
// its offset when the material loads. Names are in docs/naming.md.
//
// A model's generated materials, one per slot, are its MESH file's MTLS
// section: a MaterialInfo per slot (MeshFileInfo::materialCount), then the
// data their offsets point into (offsets are from the section's start).
// M5 step 6b's .crmat files hold one record the same way.

#include <crucible/BinaryFile.h>
#include <crucible/Expose.h>

#include <cstdint>

namespace crucible::assets {

inline constexpr uint32_t meshMaterialsTag = binary::tag("MTLS");
// A MESH file's slots remapped to authored materials (M5 step 6b): a 16-byte
// asset ID per slot, all zero for a slot that keeps its generated material.
inline constexpr uint32_t meshRemappedMaterialsTag = binary::tag("MRMP");
// A .crmat file: kind MATR, one record in an MTLS section.
inline constexpr uint32_t materialFileKind = binary::tag("MATR");
inline constexpr uint32_t materialFileVersion =
    4; // 2: outlines (ADR 0055); 3: sprite blend modes (ADR 0171); 4: maxOffset (ADR 0183)

enum class CRUCIBLE_EXPOSE AlphaMode : uint32_t
{
    Opaque,
    Mask,  // alpha-tested against alphaCutoff
    Blend, // drawn in the transparent pass, sorted (ADR 0055)
};

// How a sprite material is drawn over what's there (ADR 0171).
enum class CRUCIBLE_EXPOSE SpriteBlendMode : uint32_t
{
    Alpha,    // over it, by the color's alpha
    Additive, // added to it, weighed by alpha: glows, fire, magic
    Multiply, // multiplied with it (white leaves it): shadows, darkening
};

struct CRUCIBLE_EXPOSE MaterialInfo
{
    uint8_t shader[16]; // the material shader's asset ID; all zero for the engine's (default.slang)
    uint32_t type;      // which material type of the shader: for the engine's, 0 DefaultToon, 1 DefaultPbr
    AlphaMode alphaMode;
    uint32_t doubleSided; // 1: both faces drawn
    float alphaCutoff;
    uint32_t parameterOffset; // bytes from the section's start
    uint32_t parameterSize;
    uint32_t textureOffset; // bytes from the section's start: textureCount MaterialTextures
    uint32_t textureCount;
    // Inverted-hull outlines (ADR 0055): width in pixels (0: none), thinning
    // past outlineFadeDistance; color times lerp(1, the surface's color,
    // outlineTint), so 0 is a flat color and 1 tints it by the surface.
    float outlineWidth;
    float outlineColor[3];
    float outlineTint;
    SpriteBlendMode blendMode; // a sprite material's (ADR 0171); Alpha for a 3D one
    float maxOffset;           // the furthest it moves a vertex, in meters (ADR 0183); 0 for one that doesn't
};

struct CRUCIBLE_EXPOSE MaterialTexture
{
    uint32_t offset;     // the TextureSlot's byte offset in the parameters
    uint8_t texture[16]; // the texture's asset ID
};

// A material shader's types (M5 step 6b): the MTYP section of its .crshader,
// which the Shader importer writes from Slang's reflection. The section
// holds a uint32_t type count and parameter count, the MaterialTypeInfos,
// the MaterialParameters, then each type's default parameter bytes and the
// names; offsets are from the section's start. A type's entry points are
// "<name>_forward" and "<name>_mask", beside the shared "materialVertex".
inline constexpr uint32_t shaderMaterialTypesTag = binary::tag("MTYP");

enum class CRUCIBLE_EXPOSE MaterialParameterKind : uint32_t
{
    Float,
    Int,
    Uint,
    Texture, // a TextureSlot: the texture's resource-heap slot
    Bool,    // 4 bytes, 0 or 1
};

// What a material type draws (ADR 0171): meshes (IMaterial) or sprites
// and tilemaps (ISpriteMaterial). A sprite type's entry points are
// "<name>_spriteVertex", "<name>_spritePixel", and "<name>_spritePick".
enum class CRUCIBLE_EXPOSE MaterialKind : uint32_t
{
    Mesh,
    Sprite,
};

struct CRUCIBLE_EXPOSE MaterialTypeInfo
{
    uint32_t nameOffset;
    uint32_t nameLength;
    uint32_t size; // the parameters' bytes
    uint32_t firstParameter;
    uint32_t parameterCount;
    uint32_t defaultsOffset; // `size` bytes: field initializers, zero elsewhere
    MaterialKind kind;
    // 1: it implements IVertexMaterial (ADR 0183), and has entry points
    // "<name>_vertex" (for every pass), "<name>_outlineVertex",
    // "<name>_pickVertex", and "<name>_pick".
    uint32_t movesVertices;
    // 1: it implements IParticleMaterial (ADR 0185), and has an entry point
    // "<name>_particle", drawn with the shader's "particleVertex".
    uint32_t takesParticles;
};

struct CRUCIBLE_EXPOSE MaterialParameter
{
    uint32_t nameOffset;
    uint32_t nameLength;
    uint32_t offset; // in the parameters
    MaterialParameterKind kind;
    uint32_t rows;        // 4 for a float4x4, else 1
    uint32_t columns;     // 1 for a scalar, 2-4 for a vector, 4 for a float4x4
    uint32_t arrayLength; // 0: not an array
    uint32_t arrayStride; // bytes between elements
    // The Inspector's hints (ADR 0170), from the field's attributes: a JSON
    // object ("Color": true, "Range" or "Limits": [min, max], "Tooltip",
    // "Header", "Label": text, "ShownWhen": [field, values...]); 0 long
    // for none.
    uint32_t hintsOffset;
    uint32_t hintsLength;
};

// The engine's material types, MaterialInfo::type when shader is all zero.
enum class CRUCIBLE_EXPOSE DefaultMaterialType : uint32_t
{
    Toon,
    Pbr,
};

} // namespace crucible::assets
