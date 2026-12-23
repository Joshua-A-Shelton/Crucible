// Mesh batches' sources (ADR 0183): who adds them, and this frame's. Their
// blocks are RenderAssets.cpp's; DrawList.cpp culls and draws them.

#include "RenderInternal.h"

#include <crucible/Log.h>
#include <crucible/MeshBatches.h>

#include <algorithm>
#include <cmath>

namespace crucible::render {

namespace {

struct BatchState
{
    Vector<MeshBatchSource> sources{MemoryTag::Render};
    Vector<MeshBatch> batches{MemoryTag::Render};
    bool warnedRange = false;
};

BatchState state;

uint32_t unorm(float value, float scale)
{
    return static_cast<uint32_t>(std::clamp(value, 0.0f, 1.0f) * scale + 0.5f);
}

uint32_t snorm16(float value)
{
    return static_cast<uint16_t>(static_cast<int16_t>(std::lround(std::clamp(value, -1.0f, 1.0f) * 32767.0f)));
}

// As material.slang's octahedral() reads it.
uint32_t octahedral(Vector3 v)
{
    const float sum = std::fabs(v.x) + std::fabs(v.y) + std::fabs(v.z);
    if (sum <= 0)
    {
        v = {0, 1, 0};
    }
    else
    {
        v = v * (1.0f / sum);
    }
    if (v.z < 0)
    {
        v = {(1.0f - std::fabs(v.y)) * (v.x >= 0 ? 1.0f : -1.0f), (1.0f - std::fabs(v.x)) * (v.y >= 0 ? 1.0f : -1.0f),
             v.z};
    }
    return snorm16(v.x) | snorm16(v.y) << 16;
}

} // namespace

MeshPlacing placing(const MeshPlacingDesc& desc)
{
    return {.position = desc.position,
            .up = octahedral(desc.up),
            .turn = desc.turn,
            .scale = desc.scale,
            .random = unorm(desc.random.x, 65535.0f) | unorm(desc.random.y, 65535.0f) << 16,
            .color = unorm(desc.color.x, 255.0f) | unorm(desc.color.y, 255.0f) << 8 |
                     unorm(desc.color.z, 255.0f) << 16 | 0xff000000u};
}

void addMeshBatch(MeshBatchGather&, const MeshBatch& batch)
{
    if (batch.count == 0)
    {
        return;
    }
    const uint32_t size = instanceBlockSize(batch.block);
    if (size == 0)
    {
        return; // its block is gone
    }
    if (batch.first >= size || batch.count > size - batch.first)
    {
        if (!state.warnedRange)
        {
            state.warnedRange = true;
            log::warning("a mesh batch draws placings %u to %llu of a block of %u; it, and others like it, are skipped",
                         batch.first, static_cast<unsigned long long>(uint64_t{batch.first} + batch.count), size);
        }
        return;
    }
    state.batches.pushBack(batch);
}

void addMeshBatchSource(const MeshBatchSource& source)
{
    removeMeshBatchSource(source);
    state.sources.pushBack(source);
}

void removeMeshBatchSource(const MeshBatchSource& source)
{
    size_t kept = 0;
    for (const MeshBatchSource& other : state.sources)
    {
        if (other.gather != source.gather || other.user != source.user)
        {
            state.sources[kept++] = other;
        }
    }
    state.sources.resize(kept);
}

std::span<const MeshBatch> gatherMeshBatches(MeshBatchGather& gather)
{
    state.batches.clear();
    for (const MeshBatchSource& source : state.sources)
    {
        source.gather(gather, source.user);
    }
    return state.batches.span();
}

void stopMeshBatches()
{
    for (const MeshBatchSource& source : state.sources)
    {
        if (source.release != nullptr)
        {
            source.release(source.user);
        }
    }
    state.batches.clear();
    state.warnedRange = false;
}

} // namespace crucible::render
