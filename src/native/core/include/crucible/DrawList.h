#pragma once

// What render steps draw (ADR 0051): the frame's visible mesh instances,
// culled against the camera on the job system and grouped into instanced
// batches, before the steps run. Shaders find each instance's world matrix
// through two resource-heap slots: the instance list maps an instance to its
// entity's index, and the transform buffer holds world matrices by entity
// index (kept on the GPU, updated only where WorldTransform changed).

#include <crucible/ParticleBatches.h>
#include <crucible/RenderAssets.h>

#include <cstdint>
#include <span>

namespace slag {
class Pipeline;
}

namespace crucible::render {

struct MeshData;

// The visible instances of one mesh at one level of detail: one instanced
// drawIndexed per submesh, all with the same instances.
struct DrawBatch
{
    const MeshData* model;
    uint32_t mesh;          // into model->meshes
    uint32_t lod;           // that mesh's level, 0 the finest
    uint32_t firstInstance; // into the instance list: the draw's firstInstance
    uint32_t instanceCount;
    // The model's material for each of its slots (ADR 0052); a submesh's
    // MeshRange::material picks one. Empty for a model without generated
    // materials, whose submeshes draw the fallback.
    std::span<const MaterialHandle> materials;
    // A MaterialOverride's material (ADR 0132), drawn in place of every
    // submesh's own; generation 0 for none.
    MaterialHandle materialOverride{};
    // A skinned instance's batch (ADR 0080, always one instance): its first
    // vertex in the frame's skinned vertices; UINT32_MAX for a batch drawn
    // from the model's own.
    uint32_t deformedOffset = UINT32_MAX;
    // A mesh batch's (ADR 0183): its block's slot, which firstInstance counts
    // into instead of the instance list, and the entity picking it selects.
    // 0 for mesh instances.
    uint32_t placings = 0;
    uint32_t entity = 0;
    Vector4 data{};      // for the material (VertexInput's data)
    float shrinkEnd = 0; // DrawConstants::shrinkEnd, shrinkScale
    float shrinkScale = 0;
};

// A skinned instance the Skinning step deforms this frame (ADR 0080): its
// mesh's vertices, blended by `boneCount` palette bones from
// `paletteOffset`, into the skinned vertices from `deformedOffset`.
struct SkinnedInstance
{
    const MeshData* model;
    uint32_t mesh;
    uint32_t paletteOffset; // in bones, three float4 rows each
    uint32_t boneCount;
    uint32_t deformedOffset; // in vertices
    uint32_t vertexCount;
};

// A particle batch in view (ADR 0185): a draw of six vertices a quad, or a
// piece between two of a strip's points, with
// its material's particle pipeline.
struct ParticleDraw
{
    slag::Pipeline* pipeline;
    uint32_t material; // byte offset in the material buffer
    uint32_t first;    // its first quad in the frame's
    uint32_t count;    // of quads, or pieces
    ParticleFacing facing;
    bool strip;
    uint32_t columns; // the flipbook's
    uint32_t rows;
    float depth; // what the Transparent step sorts it by
};

struct DrawList
{
    std::span<const DrawBatch> batches; // ordered by model, mesh, then level
    // Resource-heap slots, valid for this frame: StructuredBuffer<uint>, the
    // visible instances' entity indices, batch after batch; and
    // StructuredBuffer<InstanceTransform> (shaders/crucible/shared.slang),
    // world matrices by entity index.
    uint32_t instances;
    uint32_t transforms;
    // The instance list as the CPU wrote it (entity indices, by firstInstance
    // plus offset), for steps that leave some out (the editor's pick, ADR 0071).
    std::span<const uint32_t> entities{};
    // Skinning (ADR 0080): the instances to deform, the palettes' slot
    // (StructuredBuffer<float4>), the skinned vertices' slot as draws read
    // them (ByteAddressBuffer), and how many vertices it holds. The skinned
    // vertices are stream by stream: positions (12 bytes each), then
    // normals (4), tangents (8), and outline normals (4).
    std::span<const SkinnedInstance> skinned{};
    uint32_t palettes = 0;
    uint32_t deformed = 0;
    uint32_t skinnedVertexCount = 0;
    // The particle batches in view, in the order added, and their quads' slot
    // (StructuredBuffer<ParticleQuad>, material.slang); the camera's only.
    std::span<const ParticleDraw> particles{};
    uint32_t particleQuads = 0;
};

// Byte offsets of the skinned vertices' streams, for `count` vertices.
inline constexpr uint64_t skinnedNormalsOffset(uint32_t count)
{
    return uint64_t{count} * 12;
}
inline constexpr uint64_t skinnedTangentsOffset(uint32_t count)
{
    return uint64_t{count} * 16;
}
inline constexpr uint64_t skinnedOutlineNormalsOffset(uint32_t count)
{
    return uint64_t{count} * 24;
}
inline constexpr uint64_t skinnedVerticesSize(uint32_t count)
{
    return uint64_t{count} * 28;
}

} // namespace crucible::render
