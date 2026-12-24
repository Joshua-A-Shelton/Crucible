// Particle batches (ADR 0185): who adds them, and a surface's for the frame,
// culled and uploaded. The Transparent step (RenderSteps.cpp) draws them.

#include "RenderInternal.h"

#include <crucible/Log.h>
#include <crucible/ParticleBatches.h>

#include <slag/Slag.h>

#include <algorithm>
#include <bit>
#include <cstring>

namespace crucible::render {

namespace {

struct Sources
{
    Vector<ParticleBatchSource> all{MemoryTag::Render};
    Vector<ParticleBatch> batches{MemoryTag::Render}; // the surface's being gathered
    bool warnedMaterial = false;
};

Sources sources;

} // namespace

struct ParticleState
{
    struct Quads
    {
        slag::Buffer* buffer = nullptr;
        uint32_t capacity = 0;
    };
    std::array<Quads, framesInFlight> frames{};
    Vector<ParticleDraw> draws{MemoryTag::Render};
};

namespace {

Result<void> ensureQuads(ParticleState::Quads& quads, uint32_t count, uint32_t descriptor)
{
    if (quads.buffer != nullptr && quads.capacity >= count)
    {
        return {};
    }
    slag::GraphicsDevice& device = *renderDevice();
    if (quads.buffer != nullptr)
    {
        device.destroy(quads.buffer); // the frame slot is free, so the GPU is done with it
        quads = {};
    }
    const slag::MemoryKind kind =
        device.capabilities().gpuUploadMemory ? slag::MemoryKind::GpuUpload : slag::MemoryKind::Upload;
    const uint32_t capacity = std::bit_ceil(std::max(count, 1024u));
    slag::Result<slag::Buffer*> buffer = device.createBuffer({.size = uint64_t{capacity} * sizeof(ParticleQuad),
                                                              .placement = slag::Placement::automatic(kind),
                                                              .debugName = "crucible particles"});
    if (!buffer)
    {
        return Status::OutOfDeviceMemory;
    }
    quads = {buffer.value(), capacity};
    device.writeStructuredBuffer(descriptor,
                                 {.buffer = quads.buffer, .count = capacity, .stride = sizeof(ParticleQuad)});
    return {};
}

} // namespace

void addParticleBatch(ParticleBatchGather&, const ParticleBatch& batch)
{
    if (batch.quads.size() > (batch.strip ? 1u : 0u))
    {
        sources.batches.pushBack(batch);
    }
}

void addParticleBatchSource(const ParticleBatchSource& source)
{
    removeParticleBatchSource(source);
    sources.all.pushBack(source);
}

void removeParticleBatchSource(const ParticleBatchSource& source)
{
    size_t kept = 0;
    for (const ParticleBatchSource& other : sources.all)
    {
        if (other.gather != source.gather || other.user != source.user)
        {
            sources.all[kept++] = other;
        }
    }
    sources.all.resize(kept);
}

ParticleState* createParticleState()
{
    return create<ParticleState>(MemoryTag::Render);
}

void destroyParticleState(ParticleState* state)
{
    for (ParticleState::Quads& quads : state->frames)
    {
        if (quads.buffer != nullptr)
        {
            renderDevice()->destroy(quads.buffer);
        }
    }
    destroy(MemoryTag::Render, state);
}

Result<std::span<const ParticleDraw>> buildParticles(ParticleState& state, ecs::World& world, const ViewConstants& view,
                                                     uint32_t height, uint32_t frameSlot, uint32_t descriptor)
{
    state.draws.clear();
    sources.batches.clear();
    if (sources.all.empty())
    {
        return std::span<const ParticleDraw>{};
    }
    ParticleBatchGather gather{
        .world = &world,
        .camera = view.cameraPosition,
        .forward = {view.inverseView.rows[2].x, view.inverseView.rows[2].y, view.inverseView.rows[2].z},
        .orthographic = view.projection.rows[3].w == 1.0f,
        .pixelsPerMeter = view.projection.rows[1].y * static_cast<float>(height) * 0.5f};
    for (const ParticleBatchSource& source : sources.all)
    {
        source.gather(gather, source.user);
    }

    const std::array<Plane, 6> planes = frustumPlanes(view.viewProjection);
    uint32_t total = 0;
    size_t kept = 0;
    for (const ParticleBatch& batch : sources.batches)
    {
        const Vector3 center = (batch.boundsMin + batch.boundsMax) * 0.5f;
        if (!isMaterialReady(batch.material) || !overlaps(planes, center, batch.boundsMax - center) ||
            batch.quads.size() > maxParticles - total)
        {
            continue;
        }
        const MaterialDraw material = materialDraw(batch.material);
        if (material.pipelines->particle == nullptr)
        {
            if (!sources.warnedMaterial)
            {
                sources.warnedMaterial = true;
                log::warning("a particle batch's material can't draw particles: it must be blended, and its type must "
                             "implement IParticleMaterial; it, and others like it, are skipped");
            }
            continue;
        }
        state.draws.pushBack({.pipeline = material.pipelines->particle,
                              .material = material.offset,
                              .first = total,
                              .count = static_cast<uint32_t>(batch.quads.size()) - (batch.strip ? 1 : 0),
                              .facing = batch.facing,
                              .strip = batch.strip,
                              .columns = std::max(batch.columns, 1u),
                              .rows = std::max(batch.rows, 1u),
                              .depth = batch.depth});
        total += static_cast<uint32_t>(batch.quads.size());
        sources.batches[kept++] = batch;
    }
    if (total == 0)
    {
        return std::span<const ParticleDraw>{};
    }
    ParticleState::Quads& quads = state.frames[frameSlot];
    if (Result<void> made = ensureQuads(quads, total, descriptor); !made)
    {
        state.draws.clear();
        return made.status();
    }
    auto* out = static_cast<ParticleQuad*>(quads.buffer->mappedData());
    for (size_t i = 0; i < kept; ++i)
    {
        const std::span<const ParticleQuad> from = sources.batches[i].quads;
        std::memcpy(out + state.draws[i].first, from.data(), from.size_bytes());
    }
    return std::span<const ParticleDraw>(state.draws.span());
}

void stopParticleBatches()
{
    for (const ParticleBatchSource& source : sources.all)
    {
        if (source.release != nullptr)
        {
            source.release(source.user);
        }
    }
    sources.batches.clear();
    sources.warnedMaterial = false;
}

} // namespace crucible::render
