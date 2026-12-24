#pragma once

// Mesh batches (ADR 0183): many copies of one mesh drawn together, added by
// a plugin, with no entity for each. The plugin uploads where the copies
// stand once, as an instance block, then each frame adds batches: runs of a
// block's placings, drawn with a model. From there they're drawn as mesh
// instances are: depth prepass, sun shadows, lights, shading, outlines, and
// the editor's picking.
//
// A batch is culled, and its level of detail chosen, as a whole, never a
// copy at a time: a batch costs about the same whether it holds ten or ten
// thousand. So keep each one to a small area.
//
// Not in batches: blended materials (they're sorted one instance at a time;
// refused with a warning; particles have ParticleBatches.h), and shadows from point and spot lights (theirs
// are kept until a caster changes). Placings are in world space.

#include <crucible/Export.h>
#include <crucible/Math.h>
#include <crucible/RenderAssets.h>
#include <crucible/Result.h>

#include <cstdint>
#include <span>

namespace crucible::ecs {
struct World;
}

namespace crucible::render {

// Where one copy stands: material.slang's MeshPlacing. Made by placing().
struct MeshPlacing
{
    Vector3 position;
    uint32_t up;         // the mesh's +Y in world space, octahedral, two int16s
    uint32_t turnGround; // turned about it, as a unorm16 of a circle; above that, `ground`'s low 16 bits
    float scale;
    uint32_t random; // two numbers of its own from 0 to 1, as unorm16s, for materials
    uint32_t color;  // sRGB, 8 bits each, red lowest, times the surface's color; the top byte is `ground`'s high 8 bits
};
static_assert(sizeof(MeshPlacing) == 32);

struct MeshPlacingDesc
{
    Vector3 position{};
    Vector3 up{0, 1, 0}; // normalized
    Vector3 ground{};    // the way the ground under it faces, normalized, for materials; zero for `up`'s
    float turn = 0;      // in radians
    float scale = 1;
    Vector2 random{};       // 0 to 1
    Vector3 color{1, 1, 1}; // sRGB, 0 to 1
};
CRUCIBLE_EXPORT MeshPlacing placing(const MeshPlacingDesc& desc);

// Placings in GPU memory, never changed once made. Index 0 with generation 0
// is none.
struct InstanceBlock
{
    uint32_t index = 0;
    uint32_t generation = 0;
};

// Uploads placings into a block of their own, ready for this frame's
// batches. Each is a buffer and an upload, so put everything that comes and
// goes together (all of a tile's plants) in one. Main thread.
CRUCIBLE_EXPORT Result<InstanceBlock> createInstanceBlock(std::span<const MeshPlacing> placings);
// Freed once no frame in flight reads it. A block that's gone is ignored.
// Main thread.
CRUCIBLE_EXPORT void destroyInstanceBlock(InstanceBlock block);

struct MeshBatch
{
    MeshHandle model;          // an acquired model (acquireMesh); skipped until it can draw
    uint32_t mesh = 0;         // which of its meshes
    MaterialHandle material{}; // in place of every slot's own; generation 0 for the model's
    InstanceBlock block;
    uint32_t first = 0; // the run of the block's placings to draw
    uint32_t count = 0;
    Vector3 boundsMin{}; // of every copy drawn at rest, in world space; the material's MaxOffset is added
    Vector3 boundsMax{};
    float largestScale = 1;    // of the copies: sizes the level of detail's error
    bool castsShadows = false; // into the sun's shadows
    uint32_t entity = 0;       // the index of the entity picking it selects (ecs::indexOf)
    Vector4 data{};            // for materials that move their vertices: VertexInput's data
    // Thinning without popping: with `shrinkOver` above 0, copy i of the run
    // is drawn at (drawn - i) / shrinkOver of its size, up to all of it. As
    // `drawn` falls smoothly with distance, the last copies shrink away one
    // after another; `count` need only reach it.
    float drawn = 0;
    float shrinkOver = 0;
};

// The view being gathered for, as a source sees it.
struct MeshBatchGather
{
    ecs::World* world;
    Vector3 camera;
    Vector3 forward;
    bool orthographic;
    float pixelsPerMeter; // at 1 m away for a perspective view
};

// Adds a batch to the frame being gathered, from a source's gather.
CRUCIBLE_EXPORT void addMeshBatch(MeshBatchGather& gather, const MeshBatch& batch);

// Adds numbers for the batches' materials to read this frame, for what
// doesn't fit a batch's `data`: a table, a map of what's near. Returns the
// first one's index; tell the material through `data` (as a float: they're
// exact this far) and read them there with batchData(index). Copied into
// memory the GPU reads each vertex from, so keep it small; add nothing in a
// frame that needs nothing. From a source's gather.
CRUCIBLE_EXPORT uint32_t addBatchData(MeshBatchGather& gather, std::span<const uint32_t> data);

// A plugin's batches. `gather` is called once per surface each frame, on the
// main thread; `release` when the renderer stops, its blocks and models
// going with it: forget their handles.
struct MeshBatchSource
{
    void (*gather)(MeshBatchGather& gather, void* user);
    void (*release)(void* user); // may be null
    void* user;
};

// Adds a source, or removes one (by its gather and user).
CRUCIBLE_EXPORT void addMeshBatchSource(const MeshBatchSource& source);
CRUCIBLE_EXPORT void removeMeshBatchSource(const MeshBatchSource& source);

} // namespace crucible::render
