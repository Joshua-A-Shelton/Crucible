#pragma once

// Sprite runs (ADR 0138): what a plugin adds to the 2D drawing. Each frame
// the Sprites step gathers the world's sprites, asks every registered
// source for runs, sorts both together (behind the 3D, sorting layer, order
// in layer, then height where the layer y-sorts), and draws them all with
// the sprite shader. A run is a block of quads placed as one: a tilemap's
// layer, or one row of it in a layer that y-sorts. So a run sorts between
// sprites and gets 2D lights, pixel cameras, and the layers behind the 3D
// as a sprite does.

#include <crucible/AssetSource.h>
#include <crucible/Export.h>
#include <crucible/Math.h>

#include <cstdint>

namespace crucible::ecs {
struct World;
}

namespace crucible::render2d {

// The GPU's view of a sprite: sprite.slang's SpriteInstance. A quad from
// localMin to localMax, in its own space, placed by its axes and origin.
struct SpriteInstance
{
    Vector2 axisX;
    Vector2 axisY;
    Vector3 origin;
    uint32_t strip; // set by the Sprites step: 0 a quad, 1 a strip's point joined to the next, 2 its last
    Vector2 localMin;
    Vector2 localMax;
    Vector2 uvMin;
    Vector2 uvMax;
    Vector4 tint;
    uint32_t texture;  // its descriptor (SpriteTexture::descriptor)
    uint32_t entity;   // index + 1, for picking
    uint32_t lit;      // 1: lit by the light buffer (ADR 0113)
    uint32_t material; // set by the Sprites step: its material's parameters, a byte offset (ADR 0171)
    Vector4 data;      // the material's per-instance value (Sprite::materialData)
};
static_assert(sizeof(SpriteInstance) == 112);

// A point of a strip (SpriteRun::strip), such as a 2D ribbon (ADR 0189).
struct SpriteStripDesc
{
    Vector3 position{};        // the middle of its width, in world space
    Vector2 along{1, 0};       // normalized: which way the strip runs, toward the next point
    Vector2 across{0, 1};      // normalized: which way its width lies; the texture's top is on this side
    float width = 1;           // in meters
    float texture = 0;         // where across the texture, 0 to 1 from its left edge, and on for repeats
    bool repeats = false;      // past 1 the texture begins again; else its edge goes on
    Vector4 color{1, 1, 1, 1}; // as a sprite's tint
    Vector4 data{};            // the material's value (Sprite::materialData)
    uint32_t descriptor = 0;   // the texture's (SpriteTexture::descriptor); the same at every point
};

inline SpriteInstance spriteStripPoint(const SpriteStripDesc& desc)
{
    return {.axisX = desc.along,
            .axisY = desc.across,
            .origin = desc.position,
            .strip = 0,
            .localMin = {0, desc.width * -0.5f},
            .localMax = {0, desc.width * 0.5f},
            .uvMin = {desc.texture, 0},
            .uvMax = {desc.repeats ? 1.0f : 0.0f, 1},
            .tint = desc.color,
            .texture = desc.descriptor,
            .entity = 0,
            .lit = 0,
            .material = 0,
            .data = desc.data};
}

// One sortable item of quads. `placing` gives every quad its axes, origin,
// tint, lit, and material data; each instance keeps only its local
// corners, UVs, and texture. Every quad draws with `material`, a sprite
// material (ADR 0171), or the engine's look when it's zero. The Sprites step snaps the origin to a pixel camera's grid,
// sets the entity, and puts the run behind the 3D where its layer is.
struct SpriteRun
{
    uint32_t sortingLayer;
    int32_t orderInLayer;
    float height;    // its bottom's y, in layers that y-sort
    uint32_t entity; // its entity's index (ecs::indexOf), breaking ties
    SpriteInstance placing;
    const SpriteInstance* instances; // valid until the frame's sprites are uploaded
    uint32_t count;
    assets::AssetId material;
    // Every quad has its own axes, origin, tint, and data, and `placing` only
    // says whether it's lit: particles (ADR 0185). Each is snapped to a pixel
    // camera's grid as a sprite is, and the editor doesn't pick them.
    bool ownPlacing = false;
    // `instances` are the points of one strip, in order: spriteStripPoint()'s,
    // two or more. `placing` only says whether it's lit. It keeps its exact
    // path through a pixel camera, and the editor doesn't pick it.
    bool strip = false;
    // Where it would tie with its entity's own sprite, behind it, not over it.
    bool behindSprite = false;
};

// The frame being gathered, as a source sees it.
struct SpriteGather
{
    ecs::World* world;
    bool pixel;          // drawn through a pixel camera
    float pixelsPerUnit; // the pixel camera's
};

// Adds a run to the frame being gathered, from a source's gather.
CRUCIBLE_EXPORT void addSpriteRun(SpriteGather& gather, const SpriteRun& run);

// A plugin's runs. `gather` is called once per surface each frame, on the
// main thread; `release` when the Sprites step lets go of its textures (the
// device going), so built quads holding their descriptors are dropped.
struct SpriteRunSource
{
    void (*gather)(SpriteGather& gather, void* user);
    void (*release)(void* user); // may be null
    void* user;
};

// Adds a source, or removes one (by its gather and user).
CRUCIBLE_EXPORT void addSpriteRunSource(const SpriteRunSource& source);
CRUCIBLE_EXPORT void removeSpriteRunSource(const SpriteRunSource& source);

// A texture as sprites draw it: acquired on first use and kept while it's
// asked for (each frame it's drawn), as a sprite's is.
struct SpriteTexture
{
    uint32_t descriptor;
    uint32_t width; // pixels; 0 until it's loaded
    uint32_t height;
    float pixelsPerUnit; // its import setting
    bool ready;          // drawable now
    bool loading;        // still to come
};

CRUCIBLE_EXPORT SpriteTexture spriteTexture(assets::AssetId texture);

// Whether something in a sorting layer is lit by 2D lights: not if it's
// unlit itself, or its layer is (ADR 0113).
CRUCIBLE_EXPORT bool isLit(uint32_t sortingLayer, bool unlit);

} // namespace crucible::render2d
