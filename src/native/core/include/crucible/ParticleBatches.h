#pragma once

// Particle batches (ADR 0185): many blended quads drawn together, added by a
// plugin each frame, with no entity for each. The core uploads the quads for
// that frame, and the Transparent step draws each batch in one draw, among
// the blended meshes, farthest first.
//
// A batch is culled and sorted as a whole. Within one, quads are drawn in the
// order given: a source whose material covers what's behind it sorts them
// farthest first itself; light added to what's there needs no order.
//
// The material must be blended, and its type must implement
// IParticleMaterial (crucible.material); others are skipped with a warning.
// Particles receive shadows and cast none.

#include <crucible/Export.h>
#include <crucible/Math.h>
#include <crucible/RenderAssets.h>

#include <algorithm>
#include <bit>
#include <cmath>
#include <cstdint>
#include <span>

namespace crucible::ecs {
struct World;
}

namespace crucible::render {

// How a batch's quads are turned. (material.slang's facing constants.)
enum class ParticleFacing : uint32_t
{
    Camera, // flat on the screen
    Along,  // its height along `axis`, turned about it toward the camera: sparks, rain
    Flat,   // lying with `axis` as its normal, seen from both sides: rings on the ground
};

// One quad: material.slang's ParticleQuad. Made by particleQuad().
struct ParticleQuad
{
    Vector3 position;
    uint32_t size;      // width, then height, in meters, as halves
    uint32_t axis;      // octahedral, two int16s
    uint32_t turnFrame; // a unorm16 of a circle; above it, the frame in 256ths
    uint32_t ageRandom; // two unorm16s
    uint32_t color;     // sRGB, 8 bits each, red lowest, and alpha
};
static_assert(sizeof(ParticleQuad) == 32);

struct ParticleQuadDesc
{
    Vector3 position{}; // its center, in world space
    Vector2 size{1, 1}; // width and height, in meters
    Vector3 axis{};     // normalized: what ParticleFacing says; unused facing the camera
    float turn = 0;     // clockwise on the screen (about the axis when Flat), in radians; unused by Along
    // Which of the material's flipbook frames, across then down from the top
    // left; a fraction blends into the next, the last into the first.
    // Below 256.
    float frame = 0;
    float age = 0;             // 0 to 1, over its life
    float random = 0;          // 0 to 1, its own
    Vector4 color{1, 1, 1, 1}; // sRGB and alpha, 0 to 1
};

namespace detail {

// To the nearest half, for numbers from 0 to 65504; smaller than a half can
// hold normally (0.00006) is 0. No branches, so loops over it vectorize.
inline uint32_t positiveHalf(float value)
{
    const int32_t bits = std::bit_cast<int32_t>(std::max(value, 0.0f)) - (112 << 23) + (1 << 12);
    return static_cast<uint32_t>(std::clamp(bits >> 13, 0, 0x7bff)) & (bits < (1 << 23) ? 0u : 0xffffu);
}

inline uint32_t unorm(float value, float scale)
{
    return static_cast<uint32_t>(std::clamp(value, 0.0f, 1.0f) * scale + 0.5f);
}

inline uint32_t snorm16(float value)
{
    return static_cast<uint16_t>(static_cast<int16_t>(value * 32767.0f + (value < 0 ? -0.5f : 0.5f)));
}

inline uint32_t snorm8(float value)
{
    return static_cast<uint8_t>(static_cast<int8_t>(value * 127.0f + (value < 0 ? -0.5f : 0.5f)));
}

// The two numbers material.slang's octahedral() reads a direction from.
inline Vector2 octahedral(Vector3 a)
{
    const float scale = 1.0f / std::max(std::fabs(a.x) + std::fabs(a.y) + std::fabs(a.z), 1e-20f);
    const float x = a.x * scale, y = a.y * scale;
    const float foldedX = (1.0f - std::fabs(y)) * (x >= 0 ? 1.0f : -1.0f);
    const float foldedY = (1.0f - std::fabs(x)) * (y >= 0 ? 1.0f : -1.0f);
    return {a.z < 0 ? foldedX : x, a.z < 0 ? foldedY : y};
}

} // namespace detail

// Inline, for making thousands a frame.
inline ParticleQuad particleQuad(const ParticleQuadDesc& desc)
{
    const Vector2 axis = detail::octahedral(desc.axis);
    const float circles = desc.turn * (1.0f / 6.28318531f);
    const uint32_t turn = static_cast<uint32_t>((circles - std::floor(circles)) * 65536.0f + 0.5f) & 0xffffu;
    const auto frame = static_cast<uint32_t>(std::clamp(desc.frame, 0.0f, 255.99f) * 256.0f + 0.5f);
    return {.position = desc.position,
            .size = detail::positiveHalf(desc.size.x) | detail::positiveHalf(desc.size.y) << 16,
            .axis = detail::snorm16(axis.x) | detail::snorm16(axis.y) << 16,
            .turnFrame = turn | frame << 16,
            .ageRandom = detail::unorm(desc.age, 65535.0f) | detail::unorm(desc.random, 65535.0f) << 16,
            .color = detail::unorm(desc.color.x, 255.0f) | detail::unorm(desc.color.y, 255.0f) << 8 |
                     detail::unorm(desc.color.z, 255.0f) << 16 | detail::unorm(desc.color.w, 255.0f) << 24};
}

// A point of a strip (ParticleBatch::strip), such as a ribbon.
struct ParticleStripDesc
{
    Vector3 position{};        // the middle of its width, in world space
    Vector3 along{};           // normalized: which way the strip runs, toward the next point
    Vector3 across{};          // normalized: which way its width lies, for Flat; unused facing the camera
    float width = 1;           // in meters
    float texture = 0;         // where across the texture, 0 to 1 from its left edge, and on for repeats
    float age = 0;             // 0 to 1
    float random = 0;          // 0 to 1; a strip's own, the same at every point
    Vector4 color{1, 1, 1, 1}; // sRGB and alpha, 0 to 1
};

// `facing` is the batch's: Camera, or Flat for a width along `across`.
inline ParticleQuad particleStripPoint(const ParticleStripDesc& desc, ParticleFacing facing)
{
    const bool flat = facing == ParticleFacing::Flat;
    const Vector2 axis = detail::octahedral(flat ? desc.across : desc.along);
    const Vector2 along = detail::octahedral(desc.along); // coarse: only light needs it
    return {.position = desc.position,
            .size = detail::positiveHalf(desc.width) | detail::snorm8(along.x) << 16 | detail::snorm8(along.y) << 24,
            .axis = detail::snorm16(axis.x) | detail::snorm16(axis.y) << 16,
            .turnFrame = std::bit_cast<uint32_t>(desc.texture),
            .ageRandom = detail::unorm(desc.age, 65535.0f) | detail::unorm(desc.random, 65535.0f) << 16,
            .color = detail::unorm(desc.color.x, 255.0f) | detail::unorm(desc.color.y, 255.0f) << 8 |
                     detail::unorm(desc.color.z, 255.0f) << 16 | detail::unorm(desc.color.w, 255.0f) << 24};
}

struct ParticleBatch
{
    // Copied once every source has gathered, and only if the batch is in
    // view: keep them until the next gather.
    std::span<const ParticleQuad> quads;
    MaterialHandle material; // skipped until it's ready
    ParticleFacing facing = ParticleFacing::Camera;
    // `quads` are the points of one strip, in order, from its tail to where
    // it grows: particleStripPoint()'s, two or more. Faces the camera, or is
    // Flat; has no flipbook.
    bool strip = false;
    uint32_t columns = 1; // the flipbook's, in the material's textures
    uint32_t rows = 1;
    Vector3 boundsMin{}; // of every quad, its size included, in world space
    Vector3 boundsMax{};
    // How far in front of the camera to sort it, with viewDepth(): of a
    // point that stays put, like the effect's, or batches of one effect
    // change places as they move. Equal ones are drawn in the order added.
    float depth = 0;
};

// The view being gathered for, as a source sees it.
struct ParticleBatchGather
{
    ecs::World* world;
    Vector3 camera;
    Vector3 forward;
    bool orthographic;
    float pixelsPerMeter; // at 1 m away for a perspective view
};

inline float viewDepth(const ParticleBatchGather& gather, Vector3 point)
{
    return dot(point - gather.camera, gather.forward);
}

// Adds a batch to the frame being gathered, from a source's gather.
CRUCIBLE_EXPORT void addParticleBatch(ParticleBatchGather& gather, const ParticleBatch& batch);

// A plugin's batches. `gather` is called once per surface each frame, on the
// main thread; `release` when the renderer stops, its materials going with
// it: forget their handles.
struct ParticleBatchSource
{
    void (*gather)(ParticleBatchGather& gather, void* user);
    void (*release)(void* user); // may be null
    void* user;
};

// Adds a source, or removes one (by its gather and user).
CRUCIBLE_EXPORT void addParticleBatchSource(const ParticleBatchSource& source);
CRUCIBLE_EXPORT void removeParticleBatchSource(const ParticleBatchSource& source);

} // namespace crucible::render
