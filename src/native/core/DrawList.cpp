// The frame's draw list (ADR 0051): mesh instances resolved to loaded models
// (and their material overrides to loaded materials, ADR 0132),
// culled against the view (and those that cast shadows against each shadow
// view, ADR 0054) on the job system, and grouped into instanced batches; and
// the GPU copy of their world matrices, updated only where WorldTransform
// changed.

#include "RenderInternal.h"

#include <crucible/Animation.h>
#include <crucible/Ecs.h>
#include <crucible/HashMap.h>
#include <crucible/Jobs.h>
#include <crucible/Log.h>
#include <crucible/MeshInstance.h>
#include <crucible/Transform.h>

#include <slag/Slag.h>

#include <algorithm>
#include <array>
#include <atomic>
#include <bit>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstring>

namespace crucible::scenes {

void registerMeshInstance()
{
    ecs::registerComponent<MeshInstance>("Crucible.Scenes.MeshInstance");
    ecs::registerComponent<MaterialOverride>("Crucible.Scenes.MaterialOverride");
    ecs::registerComponent<LoadedMesh>("Crucible.Scenes.LoadedMesh");
}

} // namespace crucible::scenes

namespace crucible::render {

namespace {

using assets::AssetId;
using scenes::LoadedMesh;
using scenes::MaterialOverride;
using scenes::MeshInstance;
using scenes::WorldTransform;
using Clock = std::chrono::steady_clock;

// A model no instance has used for this long is released.
constexpr auto unusedModelLifetime = std::chrono::seconds(2);
// The coarsest level whose error stays under this many pixels is drawn.
constexpr float lodPixelError = 1.0f;
constexpr uint32_t initialTransformCapacity = 1024;
constexpr uint32_t initialInstanceCapacity = 1024;

struct AssetIdHash
{
    uint64_t operator()(const AssetId& id) const
    {
        uint64_t low, high;
        std::memcpy(&low, id.bytes, 8);
        std::memcpy(&high, id.bytes + 8, 8);
        return Hash<uint64_t>()(low ^ (high * 0x9e3779b97f4a7c15ull));
    }
};

bool isZero(const uint8_t (&bytes)[16])
{
    for (uint8_t byte : bytes)
    {
        if (byte != 0)
        {
            return false;
        }
    }
    return true;
}

void printId(const AssetId& id, char (&text)[33])
{
    for (int i = 0; i < 16; ++i)
    {
        std::snprintf(text + i * 2, 3, "%02x", id.bytes[i]);
    }
}

// ---------------------------------------------------------------------------
// The model cache
// ---------------------------------------------------------------------------

// A model acquired for mesh instances (its materials come with it).
struct CachedModel
{
    MeshHandle handle{}; // generation 0: it failed to load, retried once expired
    Clock::time_point lastUsed;
};

// A material acquired for overrides (ADR 0132).
struct CachedMaterial
{
    MaterialHandle handle{}; // generation 0: it failed to load, retried once expired
    Clock::time_point lastUsed;
};

struct Cache
{
    HashMap<AssetId, CachedModel*, AssetIdHash> models{MemoryTag::Render};
    HashMap<AssetId, CachedMaterial, AssetIdHash> materials{MemoryTag::Render};
    // By MeshHandle index: the build that last saw an instance of the model
    // (written from culling jobs).
    Vector<uint64_t> lastBuild{MemoryTag::Render};
    uint64_t build = 0;
};

Cache cache;
DrawStats stats{};

void releaseModel(CachedModel* model)
{
    if (model->handle.generation != 0)
    {
        releaseMesh(model->handle);
    }
    destroy(MemoryTag::Render, model);
}

// The model's handle, acquired on first use.
MeshHandle resolve(const AssetId& id)
{
    if (isZero(id.bytes))
    {
        return {};
    }
    if (CachedModel** found = cache.models.find(id))
    {
        return (*found)->handle;
    }
    auto* model = create<CachedModel>(MemoryTag::Render);
    model->lastUsed = Clock::now();
    if (Result<MeshHandle> acquired = acquireMesh(id))
    {
        model->handle = acquired.value();
        const uint32_t index = model->handle.index;
        if (cache.lastBuild.size() <= index)
        {
            cache.lastBuild.resize(index + 1);
        }
    }
    else
    {
        char text[33];
        printId(id, text);
        log::warning("mesh instances use model %s, which couldn't be loaded (status %d)", text,
                     static_cast<int>(acquired.status()));
    }
    cache.models.insertOrAssign(id, model);
    return model->handle;
}

void resolveEntity(ecs::World& world, ecs::Entity entity)
{
    const MeshInstance* instance = ecs::read<MeshInstance>(world, entity);
    if (LoadedMesh* loaded = ecs::get<LoadedMesh>(world, entity); instance != nullptr && loaded != nullptr)
    {
        loaded->handle = resolve(instance->model);
    }
}

// New instances get a LoadedMesh; changed ones are resolved again.
void resolveInstances(ecs::World& world, uint32_t lastRunVersion)
{
    const ecs::ComponentId instanceOnly[] = {ecs::componentIdOf<MeshInstance>};
    const ecs::ComponentId loadedOnly[] = {ecs::componentIdOf<LoadedMesh>};
    ecs::Query* fresh = ecs::createQuery(world, {.required = instanceOnly, .excluded = loadedOnly});
    Vector<ecs::Entity> pending(MemoryTag::Render);
    ecs::forEachChunk(
        *fresh,
        [](const ecs::ChunkView& view, void* data) {
            auto& list = *static_cast<Vector<ecs::Entity>*>(data);
            const ecs::Entity* entities = ecs::entitiesOf(view);
            for (uint32_t i = 0; i < ecs::entityCountOf(view); ++i)
            {
                list.pushBack(entities[i]);
            }
        },
        &pending);
    ecs::destroyQuery(fresh);
    for (ecs::Entity entity : pending)
    {
        ecs::addComponent(world, entity, ecs::componentIdOf<LoadedMesh>);
        resolveEntity(world, entity);
    }

    const ecs::ComponentId both[] = {ecs::componentIdOf<MeshInstance>, ecs::componentIdOf<LoadedMesh>};
    ecs::Query* existing = ecs::createQuery(world, {.required = both});
    struct Changed
    {
        uint32_t since;
    } changed{lastRunVersion};
    ecs::forEachChunk(
        *existing,
        [](const ecs::ChunkView& view, void* data) {
            if (!ecs::changedSince(view, ecs::componentIdOf<MeshInstance>, static_cast<Changed*>(data)->since))
            {
                return;
            }
            const std::span<const MeshInstance> instances = ecs::readColumn<MeshInstance>(view);
            const std::span<LoadedMesh> loaded = ecs::writeColumn<LoadedMesh>(view);
            for (size_t i = 0; i < instances.size(); ++i)
            {
                loaded[i].handle = resolve(instances[i].model);
            }
        },
        &changed);
    ecs::destroyQuery(existing);
}

// An override's material, acquired on first use; used now.
MaterialHandle resolveMaterial(const AssetId& id)
{
    if (isZero(id.bytes))
    {
        return {};
    }
    if (CachedMaterial* found = cache.materials.find(id))
    {
        found->lastUsed = Clock::now();
        return found->handle;
    }
    CachedMaterial material{.lastUsed = Clock::now()};
    if (Result<MaterialHandle> acquired = acquireMaterial(id))
    {
        material.handle = acquired.value();
    }
    else
    {
        char text[33];
        printId(id, text);
        log::warning("material overrides use material %s, which couldn't be loaded (status %d)", text,
                     static_cast<int>(acquired.status()));
    }
    cache.materials.insertOrAssign(id, material);
    return material.handle;
}

// Models no instance used for a while are released, and so are failures,
// which are then tried again. One still loading (ADR 0099) is kept: no
// instance draws it yet.
void expireModels()
{
    const Clock::time_point now = Clock::now();
    Vector<AssetId> expired(MemoryTag::Render);
    for (auto& entry : cache.models)
    {
        CachedModel& model = *entry.value;
        if (model.handle.generation != 0 &&
            (cache.lastBuild[model.handle.index] == cache.build || isMeshLoading(model.handle)))
        {
            model.lastUsed = now;
        }
        else if (now - model.lastUsed > unusedModelLifetime)
        {
            expired.pushBack(entry.key);
        }
    }
    for (const AssetId& id : expired)
    {
        releaseModel(*cache.models.find(id));
        cache.models.erase(id);
    }
    expired.clear();
    for (auto& entry : cache.materials)
    {
        if (now - entry.value.lastUsed > unusedModelLifetime)
        {
            expired.pushBack(entry.key);
        }
    }
    for (const AssetId& id : expired)
    {
        const CachedMaterial* material = cache.materials.find(id);
        if (material->handle.generation != 0)
        {
            releaseMaterial(material->handle);
        }
        cache.materials.erase(id);
    }
}

} // namespace

// The renderer's load starter (ADR 0099): every instance's model acquired,
// so its load runs before the first frame that would draw it. An instance
// waits until its model can draw (its materials' textures loaded too).
uint32_t startMeshLoads(ecs::World& world)
{
    const ecs::ComponentId instanceOnly[] = {ecs::componentIdOf<MeshInstance>};
    ecs::Query* instances = ecs::createQuery(world, {.required = instanceOnly});
    uint32_t waiting = 0;
    ecs::forEachChunk(
        *instances,
        [](const ecs::ChunkView& view, void* data) {
            for (const MeshInstance& instance : ecs::readColumn<MeshInstance>(view))
            {
                const MeshHandle handle = resolve(instance.model);
                *static_cast<uint32_t*>(data) += handle.generation != 0 && isMeshLoading(handle) ? 1 : 0;
            }
        },
        &waiting);
    ecs::destroyQuery(instances);
    // An override waits for its material's textures, as a model does.
    if (ecs::componentIdOf<MaterialOverride> != ecs::invalidComponent)
    {
        const ecs::ComponentId overrideOnly[] = {ecs::componentIdOf<MaterialOverride>};
        ecs::Query* overrides = ecs::createQuery(world, {.required = overrideOnly});
        ecs::forEachChunk(
            *overrides,
            [](const ecs::ChunkView& view, void* data) {
                for (const MaterialOverride& material : ecs::readColumn<MaterialOverride>(view))
                {
                    const MaterialHandle handle = resolveMaterial(material.material);
                    *static_cast<uint32_t*>(data) += handle.generation != 0 && !isMaterialReady(handle) ? 1 : 0;
                }
            },
            &waiting);
        ecs::destroyQuery(overrides);
    }
    return waiting;
}

namespace {

// ---------------------------------------------------------------------------
// Culling and batching
// ---------------------------------------------------------------------------

// One frame slot's GPU data: every instance's world matrix by entity index,
// written each frame (skipping unchanged ones saved nothing measurable on the
// M5 demonstration, ADR 0056); and the visible instances' entity indices.
struct FrameBuffers
{
    slag::Buffer* transforms = nullptr;
    uint32_t transformCapacity = 0;
    slag::Buffer* instances = nullptr;
    uint32_t instanceCapacity = 0;
    slag::Buffer* palettes = nullptr;  // skinning's (ADR 0080), three rows per bone
    uint32_t paletteCapacity = 0;      // in bones
    slag::Buffer* batchData = nullptr; // mesh batches' (ADR 0183)
    uint32_t batchDataCapacity = 0;
};

// What one worker (or the calling thread) found; reused frame to frame.
struct WorkerOutput
{
    Vector<uint64_t> keys{MemoryTag::Render}; // per visible instance: view, model index, mesh, level
    Vector<uint32_t> entities{MemoryTag::Render};
    Vector<float> distances{MemoryTag::Render}; // per visible instance: the camera's view depth (0 for shadows)
    Vector<ecs::Entity> unresolved{MemoryTag::Render};
    Vector<uint64_t> casterHashes{MemoryTag::Render}; // per shadow view

    uint32_t instances = 0;
};

// View 0 is the camera, shadow views follow it. Sorting the keys groups the
// batches by view, then model, mesh, and level.
constexpr uint32_t maxViews = 256;
constexpr uint32_t maxModelIndex = 1u << 23;
// A key whose model has this bit names a variant (ADR 0132): a model drawn
// with an override's material in every slot. Models' own indices stay below.
constexpr uint32_t variantModelBit = 1u << 22;
// A skinned instance's key (ADR 0080) has this bit, and its skin in place of
// the mesh, so each gets a batch of its own.
constexpr uint64_t skinnedKeyBit = uint64_t{1} << 55;
constexpr uint32_t maxSkins = 1u << 24;

uint64_t batchKey(uint32_t view, uint32_t model, uint32_t mesh, uint32_t lod)
{
    return (uint64_t{view} << 56) | (uint64_t{model} << 32) | (uint64_t{mesh} << 8) | lod;
}

uint64_t skinnedKey(uint32_t view, uint32_t model, uint32_t skin, uint32_t lod)
{
    return (uint64_t{view} << 56) | skinnedKeyBit | (uint64_t{model} << 32) | (uint64_t{skin} << 8) | lod;
}

// What culling needs of a skinned instance: its bounds in its mesh's space
// as posed, and a hash of its palette, so a shadow it casts redraws when it
// moves.
struct SkinRecord
{
    uint32_t modelIndex;
    Vector3 boundsMin;
    Vector3 boundsMax;
    uint64_t poseHash;
};

// What a skin's palette is made from: its pose's bones, which of them each of
// its model's is, and the pose's entity's space to its mesh's.
struct SkinSource
{
    std::span<const Matrix4x4> bones;
    const Vector<int32_t>* remap;
    Matrix4x4 toMesh;
};

// A model drawn with an override's material in place of every slot's (ADR 0132).
struct Variant
{
    uint32_t model;
    MaterialHandle material;
    float reach = 0; // the material's maxOffset (ADR 0183)
};

// Every override instance, waiting while its material loads.
constexpr uint32_t overrideWaiting = UINT32_MAX;

struct RemapKey
{
    const MeshData* model;
    uint64_t skeleton;
    bool operator==(const RemapKey& other) const
    {
        return model == other.model && skeleton == other.skeleton;
    }
};

struct RemapKeyHash
{
    uint64_t operator()(const RemapKey& key) const
    {
        return Hash<uint64_t>()(static_cast<uint64_t>(reinterpret_cast<uintptr_t>(key.model)) * 0x9e3779b97f4a7c15ull ^
                                key.skeleton);
    }
};

uint64_t mix(uint64_t h)
{
    h ^= h >> 31;
    h *= 0xbf58476d1ce4e5b9ull;
    return h ^ (h >> 29);
}

// A caster's share of its view's hash: added up, so the order culling finds
// casters in doesn't matter. Its world matrix is in it, so a caster that
// moved changes the hash, whatever else its chunk holds.
uint64_t casterHash(uint32_t entity, uint64_t key, const Matrix4x4& world)
{
    uint64_t h = mix((uint64_t{entity} << 32 ^ key) * 0x9e3779b97f4a7c15ull);
    for (int row = 0; row < 4; ++row)
    {
        uint32_t bits[3];
        std::memcpy(bits, &world.rows[row], sizeof(bits));
        h = mix(h ^ (uint64_t{bits[0]} | uint64_t{bits[1]} << 32)) + bits[2];
    }
    return mix(h);
}

} // namespace

struct DrawState
{
    uint32_t descriptorBase = 0;
    std::array<FrameBuffers, framesInFlight> frames{};
    ParticleState* particles = nullptr; // the particle batches' (ADR 0185)
    Vector<WorkerOutput*> workers{MemoryTag::Render};
    HashMap<uint64_t, uint32_t> batchOf{MemoryTag::Render};
    Vector<uint64_t> keys{MemoryTag::Render};
    Vector<DrawBatch> batches{MemoryTag::Render};
    Vector<DrawBatch> merged{MemoryTag::Render}; // with the mesh batches (ADR 0183), then swapped with batches
    Vector<uint32_t> cursors{MemoryTag::Render};
    // Each view's batches: the first, and one past the last.
    Vector<uint32_t> viewStarts{MemoryTag::Render};
    Vector<uint64_t> casterHashes{MemoryTag::Render};
    Vector<float> distances{MemoryTag::Render};   // by instance-list position
    Vector<uint32_t> entities{MemoryTag::Render}; // by instance-list position: the GPU list's CPU copy
    uint32_t instanceSlot = 0;
    uint32_t transformSlot = 0;
    // Skinning (ADR 0080): this frame's skinned instances, by skin; which
    // skin an entity index has; the palettes; and each skin's bones in its
    // pose's skeleton, by model and skeleton (rebuilt after a reload).
    Vector<SkinnedInstance> skinned{MemoryTag::Render};
    Vector<SkinRecord> skinRecords{MemoryTag::Render};
    HashMap<uint32_t, uint32_t> skinOf{MemoryTag::Render};
    Vector<SkinSource> skinSources{MemoryTag::Render}; // by skin, while they're worked out
    uint32_t boneCount = 0;                            // every skin's, in the palettes
    HashMap<RemapKey, Vector<int32_t>*, RemapKeyHash> remaps{MemoryTag::Render};
    uint64_t remapReloads = 0;
    uint32_t skinnedVertexCount = 0;
    // Material overrides (ADR 0132): this frame's variants, which one an
    // entity index draws (or overrideWaiting), and the variants by model
    // and material.
    Vector<Variant> variants{MemoryTag::Render};
    HashMap<uint32_t, uint32_t> overrideOf{MemoryTag::Render};
    HashMap<uint64_t, uint32_t> variantOf{MemoryTag::Render};
    // The furthest any of a model's materials moves a vertex (ADR 0183), by
    // MeshHandle index; empty while no loaded material moves them.
    Vector<float> reaches{MemoryTag::Render};
    uint32_t paletteSlot = 0;
    uint32_t deformedSlot = 0;
};

namespace {

struct CullJob
{
    DrawState* state;
    ecs::World* world;
    FrameBuffers* frame;
    std::array<Plane, 6> planes;
    Vector3 camera;
    Vector3 forward;
    bool orthographic;
    float pixelsPerMeter; // at distance 1 for a perspective view
    std::span<const ShadowCullView> shadows;
    std::atomic<uint32_t> maxIndex{0};
    std::atomic<bool> overflow{false};
};

// The coarsest level whose error, in pixels (or shadow-map texels), stays
// under the limit.
uint32_t levelOf(const MeshData& model, const assets::MeshEntry& mesh, const Matrix4x4& world, Vector3 center,
                 Vector3 extent, bool orthographic, Vector3 eye, float pixelsPerMeter)
{
    uint32_t lod = 0;
    if (mesh.lodCount <= 1)
    {
        return lod;
    }
    float scale = 0;
    for (int axis = 0; axis < 3; ++axis)
    {
        const Vector4 row = world.rows[axis];
        scale = std::max(scale, row.x * row.x + row.y * row.y + row.z * row.z);
    }
    scale = std::sqrt(scale);
    float pixels = pixelsPerMeter * scale;
    if (!orthographic)
    {
        const float radius = length(extent);
        pixels /= std::max(length(center - eye) - radius, 1e-3f);
    }
    while (lod + 1 < mesh.lodCount && model.lods[mesh.lodOffset + lod + 1].error * pixels <= lodPixelError)
    {
        ++lod;
    }
    return lod;
}

void writeTransform(InstanceTransform& out, const Matrix4x4& m)
{
    out.x = {m.rows[0].x, m.rows[1].x, m.rows[2].x, m.rows[3].x};
    out.y = {m.rows[0].y, m.rows[1].y, m.rows[2].y, m.rows[3].y};
    out.z = {m.rows[0].z, m.rows[1].z, m.rows[2].z, m.rows[3].z};
}

void cullChunk(const ecs::ChunkView& view, void* data)
{
    CullJob& job = *static_cast<CullJob*>(data);
    const int32_t worker = jobs::currentWorker();
    WorkerOutput& out = *job.state->workers[worker < 0 ? job.state->workers.size() - 1 : static_cast<size_t>(worker)];
    const std::span<const MeshInstance> instances = ecs::readColumn<MeshInstance>(view);
    const std::span<const LoadedMesh> loaded = ecs::readColumn<LoadedMesh>(view);
    const std::span<const WorldTransform> worlds = ecs::readColumn<WorldTransform>(view);
    const ecs::Entity* entities = ecs::entitiesOf(view);
    auto* transforms = static_cast<InstanceTransform*>(job.frame->transforms->mappedData());

    for (size_t i = 0; i < instances.size(); ++i)
    {
        const uint32_t index = ecs::indexOf(entities[i]);
        if (index >= job.frame->transformCapacity)
        {
            uint32_t seen = job.maxIndex.load(std::memory_order_relaxed);
            while (index > seen && !job.maxIndex.compare_exchange_weak(seen, index, std::memory_order_relaxed))
            {
            }
            job.overflow.store(true, std::memory_order_relaxed);
            continue;
        }
        const Matrix4x4& world = worlds[i].matrix;
        writeTransform(transforms[index], world);
        ++out.instances;

        const MeshHandle handle = loaded[i].handle;
        const MeshData* model = handle.generation != 0 ? meshData(handle) : nullptr;
        if (model == nullptr)
        {
            out.unresolved.pushBack(entities[i]);
            continue;
        }
        if (handle.index < cache.lastBuild.size())
        {
            std::atomic_ref<uint64_t>(cache.lastBuild[handle.index]).store(cache.build, std::memory_order_relaxed);
        }
        const int32_t meshIndex = instances[i].mesh;
        if (meshIndex < 0 || static_cast<size_t>(meshIndex) >= model->meshes.size() || handle.index >= variantModelBit)
        {
            continue;
        }
        // An override's instance draws its variant, once its material can (ADR 0132).
        uint32_t modelKey = handle.index;
        if (const uint32_t* variant = job.state->overrideOf.find(index))
        {
            if (*variant == overrideWaiting)
            {
                continue;
            }
            modelKey = variantModelBit | *variant;
        }
        const assets::MeshEntry& mesh = model->meshes[static_cast<size_t>(meshIndex)];
        // A skinned instance is culled by its posed bounds (ADR 0080).
        const uint32_t* skin = job.state->skinOf.find(index);
        Vector3 boundsMin{mesh.boundsMin[0], mesh.boundsMin[1], mesh.boundsMin[2]};
        Vector3 boundsMax{mesh.boundsMax[0], mesh.boundsMax[1], mesh.boundsMax[2]};
        if (skin != nullptr)
        {
            boundsMin = job.state->skinRecords[*skin].boundsMin;
            boundsMax = job.state->skinRecords[*skin].boundsMax;
        }
        auto keyOf = [&](uint32_t view, uint32_t lod) {
            return skin != nullptr ? skinnedKey(view, modelKey, *skin, lod)
                                   : batchKey(view, modelKey, static_cast<uint32_t>(meshIndex), lod);
        };

        // The bounds in world space (Arvo): the center transformed, the
        // extents through the absolute 3x3.
        const Vector3 localCenter = (boundsMin + boundsMax) * 0.5f;
        const Vector3 localExtent = (boundsMax - boundsMin) * 0.5f;
        const Vector3 center = transformPoint(localCenter, world);
        Vector3 extent{};
        for (int axis = 0; axis < 3; ++axis)
        {
            const Vector4 row = world.rows[axis];
            const float e = localExtent[axis];
            extent = extent + Vector3{std::fabs(row.x) * e, std::fabs(row.y) * e, std::fabs(row.z) * e};
        }
        // A material that moves its vertices takes them past the bounds.
        Vector3 reach = extent;
        if (!job.state->reaches.empty())
        {
            const float r = (modelKey & variantModelBit) != 0
                                ? job.state->variants[modelKey & ~variantModelBit].reach
                                : (handle.index < job.state->reaches.size() ? job.state->reaches[handle.index] : 0.0f);
            reach = extent + Vector3{r, r, r};
        }
        if (overlaps(job.planes, center, reach))
        {
            const uint32_t lod =
                levelOf(*model, mesh, world, center, extent, job.orthographic, job.camera, job.pixelsPerMeter);
            out.keys.pushBack(keyOf(0, lod));
            out.entities.pushBack(index);
            out.distances.pushBack(dot(center - job.camera, job.forward));
        }
        if (instances[i].noShadows)
        {
            continue;
        }
        for (size_t v = 0; v < job.shadows.size(); ++v)
        {
            const ShadowCullView& shadow = job.shadows[v];
            if (!overlaps(std::span(shadow.planes.data(), shadow.planeCount), center, reach))
            {
                continue;
            }
            const uint32_t lod =
                levelOf(*model, mesh, world, center, extent, shadow.orthographic, shadow.eye, shadow.pixelsPerMeter);
            const uint64_t key = keyOf(static_cast<uint32_t>(v) + 1, lod);
            out.keys.pushBack(key);
            out.entities.pushBack(index);
            out.distances.pushBack(0);
            // A skin's key changes with its index from frame to frame: its
            // mesh and pose stand in.
            const uint64_t casterKey = skin != nullptr
                                           ? (uint64_t{handle.index} << 32 | uint32_t(meshIndex) << 8 | lod) ^
                                                 job.state->skinRecords[*skin].poseHash
                                           : key & ~(uint64_t{0xff} << 56);
            out.casterHashes[v] += casterHash(index, casterKey, world);
        }
    }
}

void destroyBuffer(slag::Buffer*& buffer)
{
    if (buffer != nullptr)
    {
        renderDevice()->destroy(buffer);
        buffer = nullptr;
    }
}

// The slot's GPU work is done (beginFrame waited for it), so its buffers can
// be replaced at once.
Result<void> ensureTransforms(DrawState& state, uint32_t frameSlot, uint32_t capacity)
{
    FrameBuffers& frame = state.frames[frameSlot];
    if (frame.transforms != nullptr && frame.transformCapacity >= capacity)
    {
        return {};
    }
    destroyBuffer(frame.transforms);
    slag::GraphicsDevice& device = *renderDevice();
    // Read by every vertex: in GPU memory when the CPU can write it there.
    const slag::MemoryKind kind =
        device.capabilities().gpuUploadMemory ? slag::MemoryKind::GpuUpload : slag::MemoryKind::Upload;
    slag::Result<slag::Buffer*> buffer = device.createBuffer({.size = uint64_t{capacity} * sizeof(InstanceTransform),
                                                              .placement = slag::Placement::automatic(kind),
                                                              .debugName = "crucible instance transforms"});
    if (!buffer)
    {
        frame.transformCapacity = 0;
        return Status::OutOfDeviceMemory;
    }
    frame.transforms = buffer.value();
    frame.transformCapacity = capacity;
    device.writeStructuredBuffer(state.descriptorBase + transformsDescriptor + frameSlot,
                                 {.buffer = frame.transforms, .count = capacity, .stride = sizeof(InstanceTransform)});
    return {};
}

Result<void> ensureInstances(DrawState& state, uint32_t frameSlot, uint32_t capacity)
{
    FrameBuffers& frame = state.frames[frameSlot];
    if (frame.instances != nullptr && frame.instanceCapacity >= capacity)
    {
        return {};
    }
    destroyBuffer(frame.instances);
    slag::GraphicsDevice& device = *renderDevice();
    slag::Result<slag::Buffer*> buffer =
        device.createBuffer({.size = uint64_t{capacity} * sizeof(uint32_t),
                             .placement = slag::Placement::automatic(slag::MemoryKind::Upload),
                             .debugName = "crucible instance list"});
    if (!buffer)
    {
        frame.instanceCapacity = 0;
        return Status::OutOfDeviceMemory;
    }
    frame.instances = buffer.value();
    frame.instanceCapacity = capacity;
    device.writeStructuredBuffer(state.descriptorBase + instancesDescriptor + frameSlot,
                                 {.buffer = frame.instances, .count = capacity, .stride = sizeof(uint32_t)});
    return {};
}

Result<void> ensurePalettes(DrawState& state, uint32_t frameSlot, uint32_t capacity)
{
    FrameBuffers& frame = state.frames[frameSlot];
    if (frame.palettes != nullptr && frame.paletteCapacity >= capacity)
    {
        return {};
    }
    destroyBuffer(frame.palettes);
    slag::GraphicsDevice& device = *renderDevice();
    slag::Result<slag::Buffer*> buffer =
        device.createBuffer({.size = uint64_t{capacity} * sizeof(InstanceTransform),
                             .placement = slag::Placement::automatic(slag::MemoryKind::Upload),
                             .debugName = "crucible skin palettes"});
    if (!buffer)
    {
        frame.paletteCapacity = 0;
        return Status::OutOfDeviceMemory;
    }
    frame.palettes = buffer.value();
    frame.paletteCapacity = capacity;
    device.writeStructuredBuffer(state.descriptorBase + skinPaletteDescriptor + frameSlot,
                                 {.buffer = frame.palettes, .count = capacity * 3, .stride = sizeof(Vector4)});
    return {};
}

// How far each cached model's materials move its vertices (ADR 0183);
// nothing to do, or for culling to add, while none do.
void gatherReaches(DrawState& state)
{
    state.reaches.clear();
    if (!anyMaterialMoves())
    {
        return;
    }
    state.reaches.resize(std::max<size_t>(cache.lastBuild.size(), 1));
    for (const auto& entry : cache.models)
    {
        const MeshHandle handle = entry.value->handle;
        if (handle.generation == 0)
        {
            continue;
        }
        float reach = 0;
        for (const MaterialHandle material : modelMaterials(handle.index))
        {
            reach = std::max(reach, materialMaxOffset(material));
        }
        state.reaches[handle.index] = reach;
    }
}

// The entity's pose (ADR 0079): a PoseHandle on it or its nearest ancestor
// that has one; 0 for none.
uint32_t poseOf(const ecs::World& world, ecs::Entity entity)
{
    for (int depth = 0; entity != ecs::nullEntity && depth < 256; ++depth)
    {
        if (const animation::PoseHandle* handle = ecs::read<animation::PoseHandle>(world, entity);
            handle != nullptr && handle->pose != 0)
        {
            return handle->pose;
        }
        entity = ecs::parentOf(world, entity);
    }
    return 0;
}

// The model's bones in the pose's skeleton, by name (-1 where it has none).
const Vector<int32_t>& remapOf(DrawState& state, const MeshData& model, uint32_t pose)
{
    const RemapKey key{&model, animation::poseSkeletonKey(pose)};
    if (Vector<int32_t>** found = state.remaps.find(key))
    {
        return **found;
    }
    auto* remap = create<Vector<int32_t>>(MemoryTag::Render, MemoryTag::Render);
    for (const assets::BoneEntry& bone : model.bones)
    {
        const bool named = uint64_t{bone.nameOffset} + bone.nameLength <= model.names.size();
        remap->pushBack(named ? animation::poseBoneIndex(pose, {model.names.data() + bone.nameOffset, bone.nameLength})
                              : -1);
    }
    state.remaps.insertOrAssign(key, remap);
    return *remap;
}

void clearRemaps(DrawState& state)
{
    for (auto& entry : state.remaps)
    {
        destroy(MemoryTag::Render, entry.value);
    }
    state.remaps.clear();
}

struct SkinPosing
{
    DrawState* state;
    InstanceTransform* palette;
};

// Works out skins [begin, end): a job each may run, as no skin needs another.
void poseSkins(void* data, uint32_t begin, uint32_t end)
{
    const SkinPosing& posing = *static_cast<const SkinPosing*>(data);
    DrawState& state = *posing.state;
    for (uint32_t skin = begin; skin < end; ++skin)
    {
        const SkinSource& source = state.skinSources[skin];
        const MeshData& model = *state.skinned[skin].model;
        const Vector<int32_t>& remap = *source.remap;
        InstanceTransform* rows = posing.palette + state.skinned[skin].paletteOffset;
        Vector3 lo{1e30f, 1e30f, 1e30f}, hi{-1e30f, -1e30f, -1e30f};
        uint64_t hash = 0xcbf29ce484222325ull;
        for (size_t j = 0; j < model.bones.size(); ++j)
        {
            Matrix4x4 skinning = Matrix4x4::identity(); // a bone the pose lacks stays as bound
            if (remap[j] >= 0 && static_cast<size_t>(remap[j]) < source.bones.size())
            {
                Matrix4x4 inverseBind;
                std::memcpy(&inverseBind, model.bones[j].inverseBind, sizeof(inverseBind));
                skinning = inverseBind * source.bones[static_cast<size_t>(remap[j])] * source.toMesh;
            }
            // The palette is the GPU's: written once, never read back.
            InstanceTransform row;
            writeTransform(row, skinning);
            rows[j] = row;
            uint32_t bits[12];
            std::memcpy(bits, &row, sizeof(bits));
            for (const uint32_t b : bits)
            {
                hash = (hash ^ b) * 0x100000001b3ull;
            }
            if (model.boneReach[j] < 0)
            {
                continue;
            }
            // The bone's vertices are within its reach of it, scaled
            // as it is; blended ones within the union of those spheres.
            float scale = 0;
            for (int axis = 0; axis < 3; ++axis)
            {
                const Vector4 r = skinning.rows[axis];
                scale = std::max(scale, r.x * r.x + r.y * r.y + r.z * r.z);
            }
            const float reach = model.boneReach[j] * std::sqrt(scale);
            const Vector3 at = transformPoint(model.boneOrigins[j], skinning);
            lo = {std::min(lo.x, at.x - reach), std::min(lo.y, at.y - reach), std::min(lo.z, at.z - reach)};
            hi = {std::max(hi.x, at.x + reach), std::max(hi.y, at.y + reach), std::max(hi.z, at.z + reach)};
        }
        if (lo.x > hi.x)
        {
            lo = hi = {};
        }
        SkinRecord& record = state.skinRecords[skin];
        record.boundsMin = lo;
        record.boundsMax = hi;
        record.poseHash = hash;
    }
}

// The world's skinned instances that have a pose (ADR 0080): each skin's
// palette (inverse bind, then the posed bone, then the pose's entity to the
// mesh's, so skinned vertices are in the mesh's own space and draw with its
// transform), its posed bounds, and its place in the skinned vertices.
Result<void> gatherSkins(DrawState& state, ecs::World& world, uint32_t frameSlot)
{
    state.skinned.clear();
    state.skinRecords.clear();
    state.skinOf.clear();
    state.skinSources.clear();
    state.boneCount = 0;
    state.skinnedVertexCount = 0;
    if (ecs::componentIdOf<animation::PoseHandle> == ecs::invalidComponent)
    {
        return {};
    }
    if (renderAssetReloads() != state.remapReloads)
    {
        clearRemaps(state);
        state.remapReloads = renderAssetReloads();
    }
    struct Gather
    {
        DrawState* state;
        ecs::World* world;
    };
    Gather gather{&state, &world};
    const ecs::ComponentId required[] = {ecs::componentIdOf<MeshInstance>, ecs::componentIdOf<LoadedMesh>,
                                         ecs::componentIdOf<WorldTransform>};
    ecs::Query* query = ecs::createQuery(world, {.required = required});
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void* data) {
            DrawState& state = *static_cast<Gather*>(data)->state;
            const ecs::World& world = *static_cast<Gather*>(data)->world;
            const std::span<const MeshInstance> instances = ecs::readColumn<MeshInstance>(view);
            const std::span<const LoadedMesh> loaded = ecs::readColumn<LoadedMesh>(view);
            const std::span<const WorldTransform> worlds = ecs::readColumn<WorldTransform>(view);
            const ecs::Entity* entities = ecs::entitiesOf(view);
            for (size_t i = 0; i < instances.size(); ++i)
            {
                const MeshHandle handle = loaded[i].handle;
                const MeshData* model = handle.generation != 0 ? meshData(handle) : nullptr;
                const int32_t meshIndex = instances[i].mesh;
                if (model == nullptr || model->skinInfluences == 0 || meshIndex < 0 ||
                    static_cast<size_t>(meshIndex) >= model->meshes.size() || handle.index >= variantModelBit ||
                    state.skinned.size() >= maxSkins)
                {
                    continue;
                }
                const assets::MeshEntry& mesh = model->meshes[static_cast<size_t>(meshIndex)];
                if ((mesh.attributes & static_cast<uint32_t>(assets::MeshAttribute::Skinned)) == 0)
                {
                    continue;
                }
                const uint32_t pose = poseOf(world, entities[i]);
                const std::span<const Matrix4x4> bones = animation::poseBones(pose);
                if (bones.empty())
                {
                    continue; // drawn as it was bound
                }
                // From the pose's entity (whose space the bones are in) to the mesh's.
                Matrix4x4 meshInverse;
                ecs::Entity owner = entities[i];
                while (owner != ecs::nullEntity)
                {
                    const animation::PoseHandle* found = ecs::read<animation::PoseHandle>(world, owner);
                    if (found != nullptr && found->pose == pose)
                    {
                        break;
                    }
                    owner = ecs::parentOf(world, owner);
                }
                const WorldTransform* ownerWorld = ecs::read<WorldTransform>(world, owner);
                if (!invert(worlds[i].matrix, meshInverse))
                {
                    continue;
                }
                const Matrix4x4 toMesh =
                    (ownerWorld != nullptr ? ownerWorld->matrix : Matrix4x4::identity()) * meshInverse;
                const Vector<int32_t>& remap = remapOf(state, *model, pose);
                const uint32_t skin = static_cast<uint32_t>(state.skinned.size());
                state.skinned.pushBack({.model = model,
                                        .mesh = static_cast<uint32_t>(meshIndex),
                                        .paletteOffset = state.boneCount,
                                        .boneCount = static_cast<uint32_t>(model->bones.size()),
                                        .deformedOffset = state.skinnedVertexCount,
                                        .vertexCount = mesh.vertexCount});
                state.skinRecords.pushBack(
                    {.modelIndex = handle.index, .boundsMin = {}, .boundsMax = {}, .poseHash = 0});
                state.skinSources.pushBack({bones, &remap, toMesh});
                state.boneCount += static_cast<uint32_t>(model->bones.size());
                state.skinOf.insertOrAssign(ecs::indexOf(entities[i]), skin);
                state.skinnedVertexCount += mesh.vertexCount;
            }
        },
        &gather);
    ecs::destroyQuery(query);
    if (state.boneCount == 0)
    {
        return {};
    }
    const uint32_t bones = state.boneCount;
    if (Result<void> made = ensurePalettes(state, frameSlot, std::max(bones + bones / 2, 256u)); !made)
    {
        state.skinned.clear();
        state.skinOf.clear();
        state.skinnedVertexCount = 0;
        return made;
    }
    SkinPosing posing{&state, static_cast<InstanceTransform*>(state.frames[frameSlot].palettes->mappedData())};
    jobs::parallelFor(static_cast<uint32_t>(state.skinned.size()), 0, poseSkins, &posing);
    return {};
}

// Each override instance's variant: its model with the override's material in
// every slot, one variant per model and material (ADR 0132). One whose
// material is still loading waits; one with no material, or one that failed,
// draws its slots' own.
void gatherOverrides(DrawState& state, ecs::World& world)
{
    state.variants.clear();
    state.overrideOf.clear();
    state.variantOf.clear();
    if (ecs::componentIdOf<MaterialOverride> == ecs::invalidComponent)
    {
        return;
    }
    const ecs::ComponentId required[] = {ecs::componentIdOf<MaterialOverride>, ecs::componentIdOf<LoadedMesh>};
    ecs::Query* query = ecs::createQuery(world, {.required = required});
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void* data) {
            DrawState& state = *static_cast<DrawState*>(data);
            const std::span<const MaterialOverride> overrides = ecs::readColumn<MaterialOverride>(view);
            const std::span<const LoadedMesh> loaded = ecs::readColumn<LoadedMesh>(view);
            const ecs::Entity* entities = ecs::entitiesOf(view);
            for (size_t i = 0; i < overrides.size(); ++i)
            {
                const MaterialHandle material = resolveMaterial(overrides[i].material);
                const MeshHandle handle = loaded[i].handle;
                const MeshData* model = handle.generation != 0 ? meshData(handle) : nullptr;
                if (material.generation == 0 || model == nullptr || handle.index >= variantModelBit)
                {
                    continue;
                }
                const uint32_t entity = ecs::indexOf(entities[i]);
                if (!isMaterialReady(material))
                {
                    state.overrideOf.insertOrAssign(entity, overrideWaiting);
                    continue;
                }
                const uint64_t key = uint64_t{handle.index} << 32 | material.index;
                auto [variant, added] = state.variantOf.tryEmplace(key, static_cast<uint32_t>(state.variants.size()));
                if (added)
                {
                    state.variants.pushBack({handle.index, material, materialMaxOffset(material)});
                }
                state.overrideOf.insertOrAssign(entity, *variant);
            }
        },
        &state);
    ecs::destroyQuery(query);
}

Result<void> cull(DrawState& state, ecs::World& world, const ViewConstants& view, uint32_t height, uint32_t frameSlot,
                  std::span<const ShadowCullView> shadows)
{
    FrameBuffers& frame = state.frames[frameSlot];
    if (Result<void> made = ensureTransforms(state, frameSlot, initialTransformCapacity); !made)
    {
        return made;
    }
    const ecs::ComponentId required[] = {ecs::componentIdOf<MeshInstance>, ecs::componentIdOf<LoadedMesh>,
                                         ecs::componentIdOf<WorldTransform>};
    ecs::Query* query = ecs::createQuery(world, {.required = required});
    const bool orthographic = view.projection.rows[3].w == 1.0f;
    for (;;)
    {
        for (WorkerOutput* out : state.workers)
        {
            out->keys.clear();
            out->entities.clear();
            out->distances.clear();
            out->unresolved.clear();
            out->casterHashes.clear();
            out->casterHashes.resize(shadows.size());
            out->instances = 0;
        }
        CullJob job{.state = &state,
                    .world = &world,
                    .frame = &frame,
                    .planes = frustumPlanes(view.viewProjection),
                    .camera = view.cameraPosition,
                    .forward = {view.inverseView.rows[2].x, view.inverseView.rows[2].y, view.inverseView.rows[2].z},
                    .orthographic = orthographic,
                    .pixelsPerMeter = view.projection.rows[1].y * static_cast<float>(height) * 0.5f,
                    .shadows = shadows};
        ecs::parallelForEachChunk(*query, cullChunk, &job);
        if (!job.overflow.load())
        {
            break;
        }
        // An entity index past the buffer: grow it and do the frame again.
        const uint32_t needed = job.maxIndex.load() + 1;
        if (Result<void> grown = ensureTransforms(state, frameSlot, needed + needed / 2); !grown)
        {
            ecs::destroyQuery(query);
            return grown;
        }
    }
    ecs::destroyQuery(query);
    state.casterHashes.clear();
    state.casterHashes.resize(shadows.size());
    for (const WorkerOutput* out : state.workers)
    {
        for (size_t v = 0; v < shadows.size(); ++v)
        {
            state.casterHashes[v] += out->casterHashes[v];
        }
    }
    return {};
}

Result<void> batch(DrawState& state, uint32_t frameSlot, uint32_t viewCount)
{
    // The distinct keys, in order: batches by view, model, mesh, then level.
    state.batchOf.clear();
    state.keys.clear();
    uint32_t total = 0;
    uint32_t visible = 0; // the camera's
    for (const WorkerOutput* out : state.workers)
    {
        for (uint64_t key : out->keys)
        {
            if (state.batchOf.tryEmplace(key, 0u).second)
            {
                state.keys.pushBack(key);
            }
            visible += (key >> 56) == 0 ? 1 : 0;
        }
        total += static_cast<uint32_t>(out->keys.size());
    }
    std::sort(state.keys.data(), state.keys.data() + state.keys.size());
    state.batches.clear();
    state.cursors.clear();
    state.viewStarts.clear();
    state.viewStarts.resize(viewCount + 1);
    for (uint64_t key : state.keys)
    {
        *state.batchOf.find(key) = static_cast<uint32_t>(state.batches.size());
        ++state.viewStarts[(key >> 56) + 1];
        const uint32_t modelKey = static_cast<uint32_t>((key >> 32) & (maxModelIndex - 1));
        const uint32_t meshOrSkin = static_cast<uint32_t>((key >> 8) & 0xffffff);
        const bool skinned = (key & skinnedKeyBit) != 0;
        const Variant* variant =
            (modelKey & variantModelBit) != 0 ? &state.variants[modelKey & ~variantModelBit] : nullptr;
        const uint32_t modelIndex = variant != nullptr ? variant->model : modelKey;
        state.batches.pushBack({.model = meshDataAt(modelIndex),
                                .mesh = skinned ? state.skinned[meshOrSkin].mesh : meshOrSkin,
                                .lod = static_cast<uint32_t>(key & 0xff),
                                .materials = modelMaterials(modelIndex),
                                .materialOverride = variant != nullptr ? variant->material : MaterialHandle{},
                                .deformedOffset = skinned ? state.skinned[meshOrSkin].deformedOffset : UINT32_MAX});
        state.cursors.pushBack(0);
    }
    for (const WorkerOutput* out : state.workers)
    {
        for (uint64_t key : out->keys)
        {
            ++state.batches[*state.batchOf.find(key)].instanceCount;
        }
    }
    for (uint32_t v = 0; v < viewCount; ++v)
    {
        state.viewStarts[v + 1] += state.viewStarts[v];
    }
    uint32_t first = 0;
    for (size_t b = 0; b < state.batches.size(); ++b)
    {
        state.batches[b].firstInstance = first;
        state.cursors[b] = first;
        first += state.batches[b].instanceCount;
    }

    if (Result<void> made = ensureInstances(state, frameSlot, std::max(total, initialInstanceCapacity)); !made)
    {
        return made;
    }
    auto* list = static_cast<uint32_t*>(state.frames[frameSlot].instances->mappedData());
    state.distances.resize(total);
    state.entities.resize(total);
    for (const WorkerOutput* out : state.workers)
    {
        for (size_t i = 0; i < out->keys.size(); ++i)
        {
            const uint32_t at = state.cursors[*state.batchOf.find(out->keys[i])]++;
            list[at] = out->entities[i];
            state.distances[at] = out->distances[i];
            state.entities[at] = out->entities[i];
        }
    }
    stats.visible = visible;
    return {};
}

// The coarsest level for a mesh batch (ADR 0183), as levelOf's, judged from
// the batch's nearest point.
uint32_t placedLevel(const MeshData& model, const assets::MeshEntry& mesh, const MeshBatch& batch, Vector3 center,
                     Vector3 extent, bool orthographic, Vector3 eye, float pixelsPerMeter)
{
    float pixels = pixelsPerMeter * batch.largestScale;
    if (!orthographic)
    {
        const Vector3 away{std::max(std::fabs(eye.x - center.x) - extent.x, 0.0f),
                           std::max(std::fabs(eye.y - center.y) - extent.y, 0.0f),
                           std::max(std::fabs(eye.z - center.z) - extent.z, 0.0f)};
        pixels /= std::max(length(away), 1e-3f);
    }
    uint32_t lod = 0;
    while (lod + 1 < mesh.lodCount && model.lods[mesh.lodOffset + lod + 1].error * pixels <= lodPixelError)
    {
        ++lod;
    }
    return lod;
}

// Blended submeshes are sorted one instance at a time, which a batch has no
// distances for: said once, and they aren't drawn.
void warnBlended(const MeshData& model, const assets::MeshEntry& mesh, const DrawBatch& batch)
{
    static bool warned = false;
    if (warned)
    {
        return;
    }
    for (uint32_t submesh = 0; submesh < mesh.submeshCount; ++submesh)
    {
        const int32_t slot = model.ranges[model.lods[mesh.lodOffset].rangeOffset + submesh].material;
        const MaterialHandle material = batch.materialOverride.generation != 0 ? batch.materialOverride
                                        : slot >= 0 && static_cast<size_t>(slot) < batch.materials.size()
                                            ? batch.materials[static_cast<size_t>(slot)]
                                            : MaterialHandle{};
        if (materialDraw(material).pipelines->transparent != nullptr)
        {
            log::warning("a mesh batch has a blended material, which batches can't draw; use an alpha-tested one");
            warned = true;
            return;
        }
    }
}

// What the sources added for their materials, where the frame reads it.
Result<void> uploadBatchData(DrawState& state, uint32_t frameSlot, std::span<const uint32_t> data)
{
    if (data.empty())
    {
        return {};
    }
    FrameBuffers& frame = state.frames[frameSlot];
    if (frame.batchData == nullptr || frame.batchDataCapacity < data.size())
    {
        destroyBuffer(frame.batchData);
        frame.batchDataCapacity = 0;
        slag::GraphicsDevice& device = *renderDevice();
        const slag::MemoryKind kind =
            device.capabilities().gpuUploadMemory ? slag::MemoryKind::GpuUpload : slag::MemoryKind::Upload;
        const uint32_t capacity = std::bit_ceil(std::max(static_cast<uint32_t>(data.size()), 1024u));
        slag::Result<slag::Buffer*> buffer = device.createBuffer({.size = uint64_t{capacity} * sizeof(uint32_t),
                                                                  .placement = slag::Placement::automatic(kind),
                                                                  .debugName = "crucible batch data"});
        if (!buffer)
        {
            return Status::OutOfDeviceMemory;
        }
        frame.batchData = buffer.value();
        frame.batchDataCapacity = capacity;
        device.writeStructuredBuffer(state.descriptorBase + batchDataDescriptor + frameSlot,
                                     {.buffer = frame.batchData, .count = capacity, .stride = sizeof(uint32_t)});
    }
    std::memcpy(frame.batchData->mappedData(), data.data(), data.size_bytes());
    return {};
}

// The sources' mesh batches (ADR 0183), each culled whole against every
// view, added after that view's instances.
Result<void> addPlaced(DrawState& state, ecs::World& world, const ViewConstants& view, uint32_t height,
                       uint32_t frameSlot, std::span<const ShadowCullView> shadows)
{
    const Vector3 forward{view.inverseView.rows[2].x, view.inverseView.rows[2].y, view.inverseView.rows[2].z};
    MeshBatchGather gather{.world = &world,
                           .camera = view.cameraPosition,
                           .forward = forward,
                           .orthographic = view.projection.rows[3].w == 1.0f,
                           .pixelsPerMeter = view.projection.rows[1].y * static_cast<float>(height) * 0.5f};
    const std::span<const MeshBatch> placed = gatherMeshBatches(gather);
    if (placed.empty())
    {
        return {};
    }
    if (Result<void> uploaded = uploadBatchData(state, frameSlot, gatheredBatchData()); !uploaded)
    {
        return uploaded;
    }
    const std::array<Plane, 6> planes = frustumPlanes(view.viewProjection);
    state.merged.clear();
    uint32_t start = 0; // of the view's instances, in the batches so far
    for (size_t v = 0; v + 1 < state.viewStarts.size(); ++v)
    {
        const uint32_t end = state.viewStarts[v + 1];
        for (uint32_t b = start; b < end; ++b)
        {
            state.merged.pushBack(state.batches[b]);
        }
        start = end;
        const ShadowCullView* shadow = v == 0 ? nullptr : &shadows[v - 1];
        // Only the sun's cascades (the orthographic ones): an atlas tile is
        // kept until its casters change, which a field of plants would undo.
        const bool drawn = shadow == nullptr || shadow->orthographic;
        for (size_t p = 0; drawn && p < placed.size(); ++p)
        {
            const MeshBatch& batch = placed[p];
            const MeshData* model = meshData(batch.model);
            // Its block may be gone since the batch was added.
            const uint32_t placings = instanceBlockDescriptor(batch.block);
            if ((shadow != nullptr && !batch.castsShadows) || model == nullptr || placings == 0 ||
                batch.mesh >= model->meshes.size() ||
                (batch.material.generation != 0 && !isMaterialReady(batch.material)))
            {
                continue;
            }
            const Vector3 center = (batch.boundsMin + batch.boundsMax) * 0.5f;
            const Vector3 extent = (batch.boundsMax - batch.boundsMin) * 0.5f;
            float r = materialMaxOffset(batch.material);
            for (size_t m = 0; batch.material.generation == 0 && m < modelMaterials(batch.model.index).size(); ++m)
            {
                r = std::max(r, materialMaxOffset(modelMaterials(batch.model.index)[m]));
            }
            const Vector3 reach = extent + Vector3{r, r, r};
            if (!overlaps(shadow == nullptr ? std::span<const Plane>(planes)
                                            : std::span(shadow->planes.data(), shadow->planeCount),
                          center, reach))
            {
                continue;
            }
            const assets::MeshEntry& mesh = model->meshes[batch.mesh];
            state.merged.pushBack(
                {.model = model,
                 .mesh = batch.mesh,
                 .lod = shadow == nullptr
                            ? placedLevel(*model, mesh, batch, center, extent, gather.orthographic, gather.camera,
                                          gather.pixelsPerMeter)
                            : placedLevel(*model, mesh, batch, center, extent, true, {}, shadow->pixelsPerMeter),
                 .firstInstance = batch.first,
                 .instanceCount = batch.count,
                 .materials = modelMaterials(batch.model.index),
                 .materialOverride = batch.material,
                 .placings = placings,
                 .entity = batch.entity,
                 .data = batch.data,
                 .shrinkEnd = static_cast<float>(batch.first) + batch.drawn,
                 .shrinkScale = batch.shrinkOver > 0 ? 1.0f / batch.shrinkOver : 0});
            if (shadow == nullptr)
            {
                stats.placed += batch.count;
                warnBlended(*model, mesh, state.merged[state.merged.size() - 1]);
            }
        }
        state.viewStarts[v + 1] = static_cast<uint32_t>(state.merged.size());
    }
    std::swap(state.batches, state.merged);
    return {};
}

} // namespace

namespace {

// The frame's skinning, which every view's list carries (ADR 0080).
DrawList withSkins(const DrawState& state, DrawList list)
{
    list.skinned = state.skinned.span();
    list.palettes = state.paletteSlot;
    list.deformed = state.deformedSlot;
    list.skinnedVertexCount = state.skinnedVertexCount;
    return list;
}

} // namespace

DrawState* createDrawState(uint32_t descriptorBase)
{
    auto* state = create<DrawState>(MemoryTag::Render);
    state->descriptorBase = descriptorBase;
    state->particles = createParticleState();
    for (uint32_t i = 0; i <= jobs::workerCount(); ++i)
    {
        state->workers.pushBack(create<WorkerOutput>(MemoryTag::Render));
    }
    return state;
}

uint32_t drawDescriptorBase(const DrawState& state)
{
    return state.descriptorBase;
}

void destroyDrawState(DrawState* state)
{
    if (state == nullptr)
    {
        return;
    }
    for (FrameBuffers& frame : state->frames)
    {
        destroyBuffer(frame.transforms);
        destroyBuffer(frame.instances);
        destroyBuffer(frame.palettes);
        destroyBuffer(frame.batchData);
    }
    destroyParticleState(state->particles);
    clearRemaps(*state);
    for (WorkerOutput* out : state->workers)
    {
        destroy(MemoryTag::Render, out);
    }
    destroy(MemoryTag::Render, state);
}

Result<DrawList> buildDrawList(DrawState& state, ecs::World* world, const ViewConstants& view, uint32_t height,
                               uint32_t frameSlot, uint32_t lastRunVersion, std::span<const ShadowCullView> shadowViews)
{
    const Clock::time_point started = Clock::now();
    stats = {};
    state.batches.clear();
    state.viewStarts.clear();
    state.casterHashes.clear();
    state.distances.clear();
    state.entities.clear();
    state.skinned.clear();
    state.skinOf.clear();
    state.skinnedVertexCount = 0;
    state.paletteSlot = state.descriptorBase + skinPaletteDescriptor + frameSlot;
    state.deformedSlot = state.descriptorBase + skinnedVerticesDescriptor + frameSlot;
    const uint32_t slots[2] = {state.descriptorBase + instancesDescriptor + frameSlot,
                               state.descriptorBase + transformsDescriptor + frameSlot};
    state.instanceSlot = slots[0];
    state.transformSlot = slots[1];
    if (shadowViews.size() >= maxViews)
    {
        shadowViews = shadowViews.first(maxViews - 1);
    }
    const bool registered = ecs::componentIdOf<MeshInstance> != ecs::invalidComponent &&
                            ecs::componentIdOf<WorldTransform> != ecs::invalidComponent;
    if (world == nullptr || !registered)
    {
        return DrawList{{}, slots[0], slots[1]};
    }
    // Workers may have been added since (the job system restarted).
    while (state.workers.size() <= jobs::workerCount())
    {
        state.workers.pushBack(create<WorkerOutput>(MemoryTag::Render));
    }

    resolveInstances(*world, lastRunVersion);
    ++cache.build;
    if (Result<void> skins = gatherSkins(state, *world, frameSlot); !skins)
    {
        return skins.status();
    }
    gatherOverrides(state, *world);
    gatherReaches(state);
    if (Result<void> culled = cull(state, *world, view, height, frameSlot, shadowViews); !culled)
    {
        return culled.status();
    }
    if (Result<void> batched = batch(state, frameSlot, static_cast<uint32_t>(shadowViews.size()) + 1); !batched)
    {
        return batched.status();
    }
    if (Result<void> placed = addPlaced(state, *world, view, height, frameSlot, shadowViews); !placed)
    {
        return placed.status();
    }
    const uint32_t quads = state.descriptorBase + particlesDescriptor + frameSlot;
    Result<std::span<const ParticleDraw>> particles =
        buildParticles(*state.particles, *world, view, height, frameSlot, quads);
    if (!particles)
    {
        return particles.status();
    }
    for (const ParticleDraw& draw : particles.value())
    {
        stats.particles += draw.count;
    }
    for (WorkerOutput* out : state.workers)
    {
        stats.instances += out->instances;
        // Stale or new handles: resolved now, drawn next frame.
        for (ecs::Entity entity : out->unresolved)
        {
            resolveEntity(*world, entity);
        }
    }
    expireModels();
    stats.cachedModels = static_cast<uint32_t>(cache.models.size());
    stats.batches = state.viewStarts.empty() ? 0 : state.viewStarts[1];
    stats.cpuNs =
        static_cast<uint64_t>(std::chrono::duration_cast<std::chrono::nanoseconds>(Clock::now() - started).count());
    DrawList list = withSkins(
        state, DrawList{state.batches.span().first(state.viewStarts[1]), slots[0], slots[1], state.entities.span()});
    list.particles = particles.value();
    list.particleQuads = quads;
    return list;
}

DrawList shadowDrawList(const DrawState& state, uint32_t index)
{
    if (size_t{index} + 2 >= state.viewStarts.size())
    {
        return DrawList{{}, state.instanceSlot, state.transformSlot};
    }
    const uint32_t begin = state.viewStarts[index + 1];
    const uint32_t end = state.viewStarts[index + 2];
    return withSkins(state, DrawList{state.batches.span().subspan(begin, end - begin), state.instanceSlot,
                                     state.transformSlot, state.entities.span()});
}

std::span<const float> instanceDistances(const DrawState& state)
{
    return state.distances.span();
}

uint64_t shadowCasterHash(const DrawState& state, uint32_t index)
{
    // A reloaded model or material changes what casts without moving
    // anything (ADR 0072): cached tiles are drawn again.
    const uint64_t hash = index < state.casterHashes.size() ? state.casterHashes[index] : 0;
    return hash ^ mix(renderAssetReloads() * 0x9e3779b97f4a7c15ull);
}

void stopDrawing()
{
    for (auto& entry : cache.models)
    {
        releaseModel(entry.value);
    }
    cache.models.clear();
    for (auto& entry : cache.materials)
    {
        if (entry.value.handle.generation != 0)
        {
            releaseMaterial(entry.value.handle);
        }
    }
    cache.materials.clear();
    cache.lastBuild.clear();
}

DrawStats drawStats()
{
    return stats;
}

} // namespace crucible::render
