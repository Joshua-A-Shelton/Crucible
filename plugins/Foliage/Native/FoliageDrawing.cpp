// Ground cover around the camera (ADR 0183): each GroundCover's assets read
// once, its tiles within the furthest layer's distance placed on background
// jobs, nearest first, uploaded a few a frame, and dropped once left behind;
// and each frame, every layer of every tile near enough added as a batch,
// fewer of its plants the further it is.

#include "Foliage.h"
#include "Plants.h"
#include "Trampling.h"

#include <crucible/AssetLoads.h>
#include <crucible/Ecs.h>
#include <crucible/HashMap.h>
#include <crucible/Jobs.h>
#include <crucible/Log.h>
#include <crucible/Memory.h>
#include <crucible/MeshBatches.h>
#include <crucible/MeshInstance.h>
#include <crucible/Transform.h>
#include <crucible/WorldTime.h>

#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstring>

namespace crucible::foliage {

namespace {

constexpr MemoryTag tag = MemoryTag::Render;
// A tile's plants are one buffer and one upload: this many a frame, so
// moving fast costs a little for longer and no frame much.
constexpr uint32_t uploadsPerGather = 6;
constexpr uint32_t mostBuilding = 24;
// A tile is kept until no camera has been near it for this many gathers (a
// gather is a surface's frame), so two views don't undo each other's.
constexpr uint64_t gathersKept = 120;

struct IdHash
{
    size_t operator()(const assets::AssetId& id) const
    {
        uint64_t hash = 14695981039346656037ull;
        for (const uint8_t byte : id.bytes)
        {
            hash = (hash ^ byte) * 1099511628211ull;
        }
        return static_cast<size_t>(hash);
    }
};

bool isZero(const assets::AssetId& id)
{
    return id == assets::AssetId{};
}

// What a file was read into, or that it's loading, or that it failed.
template <class T>
struct Loaded
{
    uint64_t load = 0; // which load fills it; a reload starts another
    bool loading = true;
    bool good = false;
    T value{tag};
};

struct FoliageAsset
{
    explicit FoliageAsset(MemoryTag memory)
        : set(memory)
        , models(memory)
        , materials(memory)
    {}
    bool read(std::span<const uint8_t> bytes)
    {
        return set.read(bytes);
    }
    LayerSet set;
    Vector<render::MeshHandle> models; // one per layer, once it's published
    Vector<render::MaterialHandle> materials;
};

template <class T>
using Cache = HashMap<assets::AssetId, Loaded<T>*, IdHash>;

// Grounds are few: a list, found by model and mesh.
struct GroundMesh
{
    assets::AssetId model;
    uint32_t mesh;
    Loaded<MeshGround>* loaded;
};

struct Tile
{
    int32_t x = 0;
    int32_t z = 0;
    std::atomic<bool> placed{false}; // by its job
    bool ready = false;              // uploaded (or empty)
    bool stale = false;              // painted since it was placed
    Tile* next = nullptr;            // placed again, to take its place
    uint64_t lastNear = 0;
    uint64_t order = 0; // of all tiles ever placed
    render::InstanceBlock block{};
    uint32_t plants = 0;
    Vector<render::MeshPlacing> placings{tag}; // until it's uploaded
    Vector<LayerRun> runs{tag};
};

struct Ground
{
    ecs::World* world;
    ecs::Entity entity;
    GroundCover cover;
    assets::AssetId model;
    uint32_t mesh;
    uint64_t loads[3]; // of what its tiles were placed from
    GroundFrame frame;
    const LayerSet* set = nullptr;
    const DensityMap* density = nullptr;
    const MeshGround* surface = nullptr;
    HashMap<uint64_t, Tile*> tiles{tag};
    jobs::JobCounter building;
    uint32_t unready = 0; // tiles being placed or waiting for their upload
    bool fresh = true;    // nothing placed yet
    uint64_t lastGathered = 0;
};

// What's pressed down in a world, and when it last sprang back.
struct WorldTrampling
{
    const ecs::World* world;
    double stepped = 0;                     // worldTime() then
    uint64_t teleports = 0;                 // teleportCount() then
    HashMap<uint64_t, Vector3> places{tag}; // each trampler's then
    Trampling trampling{tag};
};

// What the materials read this gather: the index of its numbers and one, 0
// for none.
struct TrampledView
{
    float data = 0;
    Vector<TrampledArea> areas{tag};
};

struct State
{
    Cache<FoliageAsset> foliage{tag};
    Cache<DensityMap> density{tag};
    Vector<GroundMesh> meshes{tag};
    Vector<Ground*> grounds{tag};
    Vector<WorldTrampling*> trampled{tag};
    float trampleDistance = 32;
    uint32_t tramplePatches = 64;
    uint64_t loads = 0;
    uint64_t placings = 0;
    uint64_t gathers = 0;
    FoliageStats stats{};
};

State state;

// ---------------------------------------------------------------------------
// Assets
// ---------------------------------------------------------------------------

void publishFoliage(FoliageAsset& asset)
{
    for (const Layer& layer : asset.set.layers)
    {
        const Result<render::MeshHandle> model = render::acquireMesh(layer.values.model);
        asset.models.pushBack(model ? model.value() : render::MeshHandle{});
        render::MaterialHandle material{};
        if (!isZero(layer.values.material))
        {
            const Result<render::MaterialHandle> acquired = render::acquireMaterial(layer.values.material);
            material = acquired ? acquired.value() : material;
        }
        asset.materials.pushBack(material);
    }
}

void releaseFoliage(FoliageAsset& asset)
{
    for (const render::MeshHandle model : asset.models)
    {
        if (model.generation != 0)
        {
            render::releaseMesh(model);
        }
    }
    for (const render::MaterialHandle material : asset.materials)
    {
        if (material.generation != 0)
        {
            render::releaseMaterial(material);
        }
    }
}

template <class T>
Loaded<T>** entryOf(const assets::AssetId& id, uint32_t mesh);

template <>
Loaded<FoliageAsset>** entryOf<FoliageAsset>(const assets::AssetId& id, uint32_t)
{
    return state.foliage.find(id);
}

template <>
Loaded<DensityMap>** entryOf<DensityMap>(const assets::AssetId& id, uint32_t)
{
    return state.density.find(id);
}

template <>
Loaded<MeshGround>** entryOf<MeshGround>(const assets::AssetId& id, uint32_t mesh)
{
    for (GroundMesh& entry : state.meshes)
    {
        if (entry.mesh == mesh && entry.model == id)
        {
            return &entry.loaded;
        }
    }
    return nullptr;
}

void keep(const assets::AssetId& id, uint32_t, Loaded<FoliageAsset>* loaded)
{
    state.foliage.insertOrAssign(id, loaded);
}

void keep(const assets::AssetId& id, uint32_t, Loaded<DensityMap>* loaded)
{
    state.density.insertOrAssign(id, loaded);
}

void keep(const assets::AssetId& id, uint32_t mesh, Loaded<MeshGround>* loaded)
{
    state.meshes.pushBack({id, mesh, loaded});
}

bool readInto(FoliageAsset& value, std::span<const uint8_t> bytes, uint32_t)
{
    return value.read(bytes);
}

bool readInto(DensityMap& value, std::span<const uint8_t> bytes, uint32_t)
{
    return value.read(bytes);
}

bool readInto(MeshGround& value, std::span<const uint8_t> bytes, uint32_t mesh)
{
    return value.read(bytes, mesh);
}

template <class T>
void published(T&)
{}

template <>
void published<FoliageAsset>(FoliageAsset& value)
{
    publishFoliage(value);
}

// The asset, a load of it started now if need be; it may still be loading.
template <class T>
Loaded<T>& loadedOf(const assets::AssetId& id, uint32_t mesh, const char* what)
{
    if (Loaded<T>** found = entryOf<T>(id, mesh))
    {
        return **found;
    }
    struct Load
    {
        assets::AssetId id;
        uint32_t mesh;
        uint64_t load;
        const char* what;
        bool good;
        T value{tag};
    };
    auto* loaded = create<Loaded<T>>(tag);
    loaded->load = ++state.loads;
    keep(id, mesh, loaded);
    auto* load = create<Load>(tag);
    load->id = id;
    load->mesh = mesh;
    load->load = loaded->load;
    load->what = what;
    load->good = false;
    assets::startLoad({
        .id = id,
        .context = load,
        .prepare =
            [](void* context, std::span<const uint8_t> bytes, bool found) {
                auto& self = *static_cast<Load*>(context);
                self.good = found && readInto(self.value, bytes, self.mesh);
            },
        .publish =
            [](void* context) {
                auto* self = static_cast<Load*>(context);
                Loaded<T>** entry = entryOf<T>(self->id, self->mesh);
                if (entry != nullptr && (*entry)->load == self->load) // not reloaded meanwhile
                {
                    Loaded<T>& into = **entry;
                    into.loading = false;
                    into.good = self->good;
                    into.value = static_cast<T&&>(self->value);
                    if (self->good)
                    {
                        published(into.value);
                    }
                    else
                    {
                        log::warning("ground cover: %s can't be read (reimport it)", self->what);
                    }
                }
                destroy(tag, self);
            },
    });
    return **entryOf<T>(id, mesh); // published already, without job workers
}

// ---------------------------------------------------------------------------
// Tiles
// ---------------------------------------------------------------------------

uint64_t tileKey(int32_t x, int32_t z)
{
    return uint64_t{static_cast<uint32_t>(x)} << 32 | static_cast<uint32_t>(z);
}

void dropTile(Tile* tile)
{
    if (tile->next != nullptr)
    {
        dropTile(tile->next);
    }
    if (tile->block.generation != 0)
    {
        render::destroyInstanceBlock(tile->block);
    }
    destroy(tag, tile);
}

void dropTiles(Ground& ground)
{
    jobs::wait(ground.building); // they read what it's placed from
    for (auto& entry : ground.tiles)
    {
        dropTile(entry.value);
    }
    ground.tiles.clear();
    ground.unready = 0;
    ground.fresh = true;
}

template <class Condition>
void dropGrounds(Condition&& condition)
{
    size_t kept = 0;
    for (size_t i = 0; i < state.grounds.size(); ++i)
    {
        Ground* ground = state.grounds[i];
        if (condition(*ground))
        {
            dropTiles(*ground);
            destroy(tag, ground);
        }
        else
        {
            state.grounds[kept++] = ground;
        }
    }
    state.grounds.resize(kept);
}

struct TileJob
{
    const Ground* ground;
    Tile* tile;
};

void place(const Ground& ground, Tile& tile)
{
    placeTile(*ground.set, ground.density, *ground.surface, ground.frame, tile.x, tile.z, tile.placings, tile.runs);
    tile.placed.store(true, std::memory_order_release);
}

void upload(Ground& ground, Tile& tile)
{
    tile.plants = static_cast<uint32_t>(tile.placings.size());
    if (tile.plants > 0)
    {
        const Result<render::InstanceBlock> block = render::createInstanceBlock(tile.placings.span());
        tile.block = block ? block.value() : render::InstanceBlock{};
        tile.placings = Vector<render::MeshPlacing>(tag); // its memory, too
    }
    tile.ready = true;
    --ground.unready;
}

// What was placed again since it was painted, in place of what's drawn.
void takeNext(Ground& ground, Tile& tile)
{
    Tile* next = tile.next;
    upload(ground, *next);
    if (tile.block.generation != 0)
    {
        render::destroyInstanceBlock(tile.block);
    }
    tile.block = next->block;
    tile.plants = next->plants;
    tile.order = next->order;
    tile.runs = static_cast<Vector<LayerRun>&&>(next->runs);
    tile.next = nullptr;
    destroy(tag, next);
}

// How far a point is from a tile, on the ground's plan.
float distanceTo(int32_t x, int32_t z, float cameraX, float cameraZ)
{
    const float left = static_cast<float>(x) * tileSize - cameraX, near = static_cast<float>(z) * tileSize - cameraZ;
    const float dx = std::max({left, -left - tileSize, 0.0f}), dz = std::max({near, -near - tileSize, 0.0f});
    return std::sqrt(dx * dx + dz * dz);
}

// Places what the camera needs and hasn't: all of it, now, for a ground not
// seen before (a scene just loaded), else the nearest on background jobs.
void updateTiles(Ground& ground, Vector3 camera)
{
    float furthest = 0;
    for (const Layer& layer : ground.set->layers)
    {
        furthest = std::max(furthest, layer.values.viewDistance);
    }
    float x = 0, z = 0;
    if (!onPlan(ground.frame, camera, x, z))
    {
        return;
    }
    auto tileOf = [](float at) {
        return static_cast<int32_t>(std::floor(std::clamp(at, -1e9f, 1e9f) / tileSize));
    };
    const Vector3 low = ground.surface->min, high = ground.surface->max;
    const int32_t x0 = std::max(tileOf(x - furthest), tileOf(low.x * ground.frame.scaleX)),
                  x1 = std::min(tileOf(x + furthest), tileOf(high.x * ground.frame.scaleX)),
                  z0 = std::max(tileOf(z - furthest), tileOf(low.z * ground.frame.scaleZ)),
                  z1 = std::min(tileOf(z + furthest), tileOf(high.z * ground.frame.scaleZ));
    struct Wanted
    {
        float distance;
        int32_t x;
        int32_t z;
        Tile* instead; // of this one, painted since
    };
    Vector<Wanted> wanted(tag);
    for (int32_t j = z0; j <= z1; ++j)
    {
        for (int32_t i = x0; i <= x1; ++i)
        {
            const float distance = distanceTo(i, j, x, z);
            if (distance > furthest)
            {
                continue;
            }
            if (Tile** found = ground.tiles.find(tileKey(i, j)))
            {
                Tile& tile = **found;
                tile.lastNear = state.gathers;
                if (tile.stale && tile.ready && tile.next == nullptr)
                {
                    wanted.pushBack({distance, i, j, &tile});
                }
            }
            else
            {
                wanted.pushBack({distance, i, j, nullptr});
            }
        }
    }
    auto add = [&](const Wanted& one) {
        Tile* tile = create<Tile>(tag);
        tile->x = one.x;
        tile->z = one.z;
        tile->lastNear = state.gathers;
        tile->order = ++state.placings;
        if (one.instead != nullptr)
        {
            one.instead->stale = false;
            one.instead->next = tile;
        }
        else
        {
            ground.tiles.insertOrAssign(tileKey(one.x, one.z), tile);
        }
        ++ground.unready;
        return tile;
    };
    if (ground.fresh)
    {
        ground.fresh = false;
        Vector<TileJob> all(tag);
        for (const Wanted& one : wanted)
        {
            all.pushBack({&ground, add(one)});
        }
        jobs::parallelFor(
            static_cast<uint32_t>(all.size()), 1,
            [](void* data, uint32_t begin, uint32_t end) {
                for (uint32_t i = begin; i < end; ++i)
                {
                    const TileJob& job = static_cast<const TileJob*>(data)[i];
                    place(*job.ground, *job.tile);
                }
            },
            all.data());
        for (const TileJob& job : all)
        {
            upload(ground, *job.tile);
        }
        return;
    }
    if (ground.unready < mostBuilding && !wanted.empty())
    {
        const size_t room = std::min<size_t>(mostBuilding - ground.unready, wanted.size());
        // Painted ones first, the longest unchanged of them first: a stroke
        // painting many every frame would otherwise only show the nearest.
        std::partial_sort(
            wanted.data(), wanted.data() + room, wanted.data() + wanted.size(), [](const Wanted& a, const Wanted& b) {
                if (a.instead != nullptr && b.instead != nullptr)
                {
                    return a.instead->order < b.instead->order;
                }
                return a.instead == nullptr && b.instead == nullptr ? a.distance < b.distance : a.instead != nullptr;
            });
        for (size_t i = 0; i < room; ++i)
        {
            auto* job = create<TileJob>(tag);
            *job = {&ground, add(wanted[i])};
            const jobs::Job one{[](void* data) {
                                    auto* self = static_cast<TileJob*>(data);
                                    place(*self->ground, *self->tile);
                                    destroy(tag, self);
                                },
                                job};
            jobs::run({&one, 1}, jobs::JobPriority::Background, ground.building);
        }
    }
}

// The tiles placed since are uploaded, a few at a time; the ones no camera
// is near any more go.
void settleTiles(Ground& ground, uint32_t& uploads)
{
    if (ground.unready > 0 && uploads > 0)
    {
        // In the order they were asked for.
        Vector<Tile*> placed(tag);
        for (auto& entry : ground.tiles)
        {
            Tile* tile = entry.value;
            const Tile* fresh = tile->ready ? tile->next : tile;
            if (fresh != nullptr && fresh->placed.load(std::memory_order_acquire))
            {
                placed.pushBack(tile);
            }
        }
        auto orderOf = [](const Tile* tile) {
            return tile->ready ? tile->next->order : tile->order;
        };
        std::sort(placed.data(), placed.data() + placed.size(),
                  [&](const Tile* a, const Tile* b) { return orderOf(a) < orderOf(b); });
        for (size_t i = 0; i < placed.size() && uploads > 0; ++i, --uploads)
        {
            if (placed[i]->ready)
            {
                takeNext(ground, *placed[i]);
            }
            else
            {
                upload(ground, *placed[i]);
            }
        }
    }
    if (state.gathers % 16 != 0)
    {
        return;
    }
    Vector<uint64_t> left(tag);
    for (auto& entry : ground.tiles)
    {
        if (entry.value->ready && entry.value->next == nullptr && entry.value->lastNear + gathersKept < state.gathers)
        {
            left.pushBack(entry.key);
        }
    }
    for (const uint64_t key : left)
    {
        dropTile(*ground.tiles.find(key));
        ground.tiles.erase(key);
    }
}

// Whether any plant between these corners may be pressed.
bool isTrampled(const TrampledView& view, Vector3 low, Vector3 high)
{
    for (const TrampledArea& area : view.areas)
    {
        if (low.x <= area.maxX && high.x >= area.minX && low.z <= area.maxZ && high.z >= area.minZ)
        {
            return true;
        }
    }
    return false;
}

void drawTiles(render::MeshBatchGather& gather, const Ground& ground, const FoliageAsset& asset,
               const TrampledView& trampled)
{
    // How far each layer's plants reach from where they stand, at scale 1.
    Vector<float> reaches(tag);
    for (const render::MeshHandle handle : asset.models)
    {
        const render::MeshData* model = render::meshData(handle);
        float reach = -1; // not drawable yet
        if (model != nullptr && !model->meshes.empty())
        {
            const float* low = model->meshes[0].boundsMin;
            const float* high = model->meshes[0].boundsMax;
            reach = length(Vector3{std::max(std::fabs(low[0]), std::fabs(high[0])),
                                   std::max(std::fabs(low[1]), std::fabs(high[1])),
                                   std::max(std::fabs(low[2]), std::fabs(high[2]))});
        }
        reaches.pushBack(reach);
    }
    for (size_t l = 0; l < reaches.size(); ++l)
    {
        if (reaches[l] < 0)
        {
            continue;
        }
        const FoliageLayer& layer = asset.set.layers[l].values;
        for (const auto& entry : ground.tiles)
        {
            const Tile& tile = *entry.value;
            if (!tile.ready || tile.plants == 0 || tile.runs[l].count == 0)
            {
                continue;
            }
            const LayerRun& run = tile.runs[l];
            const Vector3 away{std::max({run.boundsMin.x - gather.camera.x, gather.camera.x - run.boundsMax.x, 0.0f}),
                               std::max({run.boundsMin.y - gather.camera.y, gather.camera.y - run.boundsMax.y, 0.0f}),
                               std::max({run.boundsMin.z - gather.camera.z, gather.camera.z - run.boundsMax.z, 0.0f})};
            const float kept = keptAt(length(away), layer.viewDistance);
            if (kept <= 0)
            {
                continue;
            }
            const auto count = static_cast<float>(run.count);
            // Shrinking takes in an eighth of them at once, so a plant has a
            // few meters to go in. Past the end, so all are whole up close.
            const float over = kept < 1 ? std::max(count / 8, 1.0f) : 0;
            const float drawn = kept * (count + over);
            const float r = reaches[l] * run.largestScale;
            render::addMeshBatch(
                gather, {.model = asset.models[l],
                         .material = asset.materials[l],
                         .block = tile.block,
                         .first = run.first,
                         .count = std::min(run.count, static_cast<uint32_t>(std::ceil(drawn))),
                         .boundsMin = run.boundsMin - Vector3{r, r, r},
                         .boundsMax = run.boundsMax + Vector3{r, r, r},
                         .largestScale = run.largestScale,
                         .castsShadows = layer.castShadows != 0,
                         .entity = ecs::indexOf(ground.entity),
                         .data = {isTrampled(trampled, run.boundsMin, run.boundsMax) ? trampled.data : 0.0f, 0, 0, 0},
                         .drawn = drawn,
                         .shrinkOver = over});
            ++state.stats.batches;
        }
    }
}

// ---------------------------------------------------------------------------
// Grounds
// ---------------------------------------------------------------------------

struct Found
{
    ecs::Entity entity;
    GroundCover cover;
    scenes::MeshInstance instance;
    Matrix4x4 matrix;
};

void findGrounds(ecs::World& world, Vector<Found>& found)
{
    if (ecs::componentIdOf<GroundCover> == ecs::invalidComponent ||
        ecs::componentIdOf<scenes::MeshInstance> == ecs::invalidComponent)
    {
        return;
    }
    const ecs::ComponentId required[] = {ecs::componentIdOf<GroundCover>, ecs::componentIdOf<scenes::MeshInstance>,
                                         ecs::componentIdOf<scenes::WorldTransform>};
    ecs::Query* query = ecs::createQuery(world, {.required = required});
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void* data) {
            const std::span<const GroundCover> covers = ecs::readColumn<GroundCover>(view);
            const std::span<const scenes::MeshInstance> instances = ecs::readColumn<scenes::MeshInstance>(view);
            const std::span<const scenes::WorldTransform> transforms = ecs::readColumn<scenes::WorldTransform>(view);
            const ecs::Entity* entities = ecs::entitiesOf(view);
            for (size_t i = 0; i < covers.size(); ++i)
            {
                static_cast<Vector<Found>*>(data)->pushBack(
                    {entities[i], covers[i], instances[i], transforms[i].matrix});
            }
        },
        &found);
    ecs::destroyQuery(query);
}

// Its three assets, once all are read; false until then.
struct Sources
{
    Loaded<FoliageAsset>* foliage;
    Loaded<DensityMap>* density; // null for everywhere
    Loaded<MeshGround>* surface;
};

bool sourcesOf(const GroundCover& cover, const scenes::MeshInstance& instance, Sources& sources, bool& loading)
{
    loading = false;
    sources = {};
    if (isZero(cover.foliage) || isZero(instance.model))
    {
        return false;
    }
    const auto mesh = static_cast<uint32_t>(std::max(instance.mesh, 0));
    // All asked for before any is looked at, so they load together. The
    // entries don't move: the tables hold pointers to them.
    sources.foliage = &loadedOf<FoliageAsset>(cover.foliage, 0, "what grows");
    sources.density = isZero(cover.density) ? nullptr : &loadedOf<DensityMap>(cover.density, 0, "a density map");
    sources.surface = &loadedOf<MeshGround>(instance.model, mesh, "the ground's model");
    loading = sources.foliage->loading || (sources.density != nullptr && sources.density->loading) ||
              sources.surface->loading;
    return sources.foliage->good && (sources.density == nullptr || sources.density->good) && sources.surface->good;
}

Ground& groundOf(ecs::World* world, const Found& found, const Sources& sources)
{
    const uint64_t loads[3] = {sources.foliage->load, sources.density != nullptr ? sources.density->load : 0,
                               sources.surface->load};
    Ground* ground = nullptr;
    for (Ground* one : state.grounds)
    {
        if (one->world == world && one->entity == found.entity)
        {
            ground = one;
            break;
        }
    }
    if (ground != nullptr && std::memcmp(ground->loads, loads, sizeof(loads)) == 0 &&
        std::memcmp(&ground->frame.world, &found.matrix, sizeof(Matrix4x4)) == 0)
    {
        return *ground;
    }
    if (ground != nullptr)
    {
        dropTiles(*ground); // placed again
    }
    else
    {
        ground = create<Ground>(tag);
        ground->world = world;
        ground->entity = found.entity;
        state.grounds.pushBack(ground);
    }
    std::memcpy(ground->loads, loads, sizeof(loads));
    ground->frame = groundFrame(found.matrix);
    ground->set = &sources.foliage->value.set;
    ground->density = sources.density != nullptr ? &sources.density->value : nullptr;
    ground->surface = &sources.surface->value;
    return *ground;
}

// ---------------------------------------------------------------------------
// Tramplers
// ---------------------------------------------------------------------------

// In meters a second.
constexpr float fastestTrampler = 300;

struct Pressing
{
    ecs::Entity entity;
    Vector3 at;
    Trampler trampler;
};

void findTramplers(ecs::World& world, Vector<Pressing>& found)
{
    if (ecs::componentIdOf<Trampler> == ecs::invalidComponent)
    {
        return;
    }
    const ecs::ComponentId required[] = {ecs::componentIdOf<Trampler>, ecs::componentIdOf<scenes::WorldTransform>};
    ecs::Query* query = ecs::createQuery(world, {.required = required});
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void* data) {
            const std::span<const Trampler> tramplers = ecs::readColumn<Trampler>(view);
            const std::span<const scenes::WorldTransform> transforms = ecs::readColumn<scenes::WorldTransform>(view);
            const ecs::Entity* entities = ecs::entitiesOf(view);
            for (size_t i = 0; i < tramplers.size(); ++i)
            {
                static_cast<Vector<Pressing>*>(data)->pushBack(
                    {entities[i], transformPoint({0, 0, 0}, transforms[i].matrix), tramplers[i]});
            }
        },
        &found);
    ecs::destroyQuery(query);
}

// Presses this world's plants, and adds what's near the camera for the
// materials. By the world's time, as the wind is: the editor's plants bend
// too, and a paused game's stay as they are. Several views of a world share it.
void trample(render::MeshBatchGather& gather, TrampledView& view)
{
    Vector<Pressing> found(tag);
    findTramplers(*gather.world, found);
    WorldTrampling* here = nullptr;
    for (WorldTrampling* one : state.trampled)
    {
        here = one->world == gather.world ? one : here;
    }
    const double now = render::worldTime(*gather.world);
    if (here == nullptr)
    {
        if (found.empty())
        {
            return;
        }
        here = create<WorldTrampling>(tag);
        here->world = gather.world;
        here->stepped = now;
        state.trampled.pushBack(here);
    }
    here->trampling.limit(state.trampleDistance, state.tramplePatches);
    const auto passed = static_cast<float>(now - here->stepped);
    here->trampling.step(passed);
    here->stepped = now;
    HashMap<uint64_t, Vector3> places(tag);
    for (const Pressing& one : found)
    {
        // The whole way from where it was, unless it was put here: said so
        // (ADR 0187), or too fast for anything that moved.
        const Vector3* last = here->places.find(one.entity.value);
        const bool moved = last != nullptr && length(one.at - *last) <= fastestTrampler * passed &&
                           !scenes::teleportedSince(*gather.world, one.entity, here->teleports);
        here->trampling.press(moved ? *last : one.at, one.at, one.trampler.radius, one.trampler.recovery,
                              gather.camera);
        places.insertOrAssign(one.entity.value, one.at);
    }
    here->places = std::move(places);
    here->teleports = scenes::teleportCount(*gather.world);
    Vector<uint32_t> words(tag);
    here->trampling.write(gather.camera, words, view.areas);
    if (!words.empty())
    {
        view.data = static_cast<float>(render::addBatchData(gather, words.span()) + 1);
        state.stats.trampled = static_cast<uint32_t>(view.areas.size());
    }
}

template <class Condition>
void forgetTrampled(Condition&& condition)
{
    size_t kept = 0;
    for (WorldTrampling* one : state.trampled)
    {
        if (condition(*one))
        {
            destroy(tag, one);
        }
        else
        {
            state.trampled[kept++] = one;
        }
    }
    state.trampled.resize(kept);
}

void gatherFoliage(render::MeshBatchGather& gather, void*)
{
    const auto started = std::chrono::steady_clock::now();
    ++state.gathers;
    state.stats = {};
    Vector<Found> found(tag);
    findGrounds(*gather.world, found);
    TrampledView trampled;
    if (!found.empty())
    {
        trample(gather, trampled);
    }
    uint32_t uploads = uploadsPerGather;
    for (const Found& one : found)
    {
        Sources sources;
        bool loading = false;
        if (!sourcesOf(one.cover, one.instance, sources, loading))
        {
            continue;
        }
        Ground& ground = groundOf(gather.world, one, sources);
        ground.lastGathered = state.gathers;
        updateTiles(ground, gather.camera);
        settleTiles(ground, uploads);
        drawTiles(gather, ground, sources.foliage->value, trampled);
        for (const auto& entry : ground.tiles)
        {
            state.stats.tiles += entry.value->ready ? 1 : 0;
            state.stats.building += entry.value->ready && entry.value->next == nullptr && !entry.value->stale ? 0 : 1;
            state.stats.plants += entry.value->plants;
        }
    }
    // Gone from this world, or from a world nothing draws any more.
    dropGrounds([&](const Ground& ground) {
        return ground.world == gather.world ? ground.lastGathered != state.gathers
                                            : ground.lastGathered + gathersKept < state.gathers;
    });
    state.stats.gatherNs = static_cast<uint64_t>(
        std::chrono::duration_cast<std::chrono::nanoseconds>(std::chrono::steady_clock::now() - started).count());
}

// `renderer`: it's still there to hand things back to.
void forgetAll(bool renderer)
{
    for (Ground* ground : state.grounds)
    {
        jobs::wait(ground->building);
        if (!renderer)
        {
            for (auto& entry : ground->tiles)
            {
                entry.value->block = {};
            }
        }
    }
    dropGrounds([](const Ground&) { return true; });
    forgetTrampled([](const WorldTrampling&) { return true; });
    for (auto& entry : state.foliage)
    {
        if (renderer)
        {
            releaseFoliage(entry.value->value);
        }
        destroy(tag, entry.value);
    }
    state.foliage.clear();
    for (auto& entry : state.density)
    {
        destroy(tag, entry.value);
    }
    state.density.clear();
    for (GroundMesh& entry : state.meshes)
    {
        destroy(tag, entry.loaded);
    }
    state.meshes.clear();
}

void releaseAll(void*)
{
    forgetAll(false);
}

void worldReleased(const ecs::World& world)
{
    dropGrounds([&](const Ground& ground) { return ground.world == &world; });
    forgetTrampled([&](const WorldTrampling& one) { return one.world == &world; });
}

// The load starter (ADR 0099): every ground's assets, then its layers'
// models and materials, counting the grounds still waiting.
uint32_t startFoliageLoads(ecs::World& world)
{
    Vector<Found> found(tag);
    findGrounds(world, found);
    uint32_t waiting = 0;
    for (const Found& one : found)
    {
        Sources sources;
        bool loading = false;
        sourcesOf(one.cover, one.instance, sources, loading);
        if (!loading && sources.foliage != nullptr && assets::pendingLoads() > 0)
        {
            for (const render::MeshHandle model : sources.foliage->value.models)
            {
                loading |= model.generation != 0 && !render::isMeshReady(model);
            }
            for (const render::MaterialHandle material : sources.foliage->value.materials)
            {
                loading |= material.generation != 0 && !render::isMaterialReady(material);
            }
        }
        waiting += loading ? 1 : 0;
    }
    return waiting;
}

constexpr render::MeshBatchSource source{.gather = gatherFoliage, .release = releaseAll, .user = nullptr};

} // namespace

void startFoliage()
{
    ecs::registerComponent<GroundCover>("Crucible.Foliage.GroundCover");
    ecs::registerComponent<Trampler>("Crucible.Foliage.Trampler");
    render::addMeshBatchSource(source);
    assets::registerLoadStarter(startFoliageLoads);
    ecs::addWorldReleased(worldReleased);
}

void stopFoliage()
{
    ecs::removeWorldReleased(worldReleased);
    render::removeMeshBatchSource(source);
    forgetAll(true);
}

bool reloadFoliage(assets::AssetId asset)
{
    Loaded<FoliageAsset>** foliage = state.foliage.find(asset);
    Loaded<DensityMap>** density = state.density.find(asset);
    bool mesh = false;
    for (const GroundMesh& entry : state.meshes)
    {
        mesh |= entry.model == asset;
    }
    if (foliage == nullptr && density == nullptr && !mesh)
    {
        return false;
    }
    dropGrounds([&](const Ground& ground) {
        auto used = [&](const void* part, const void* whole, size_t size) {
            const auto* at = static_cast<const uint8_t*>(part);
            const auto* from = static_cast<const uint8_t*>(whole);
            return at >= from && at < from + size;
        };
        if (foliage != nullptr && used(ground.set, *foliage, sizeof(**foliage)))
        {
            return true;
        }
        if (density != nullptr && ground.density != nullptr && used(ground.density, *density, sizeof(**density)))
        {
            return true;
        }
        for (const GroundMesh& entry : state.meshes)
        {
            if (entry.model == asset && ground.surface == &entry.loaded->value)
            {
                return true;
            }
        }
        return false;
    });
    if (foliage != nullptr)
    {
        releaseFoliage((*foliage)->value);
        destroy(tag, *foliage);
        state.foliage.erase(asset);
    }
    if (density != nullptr)
    {
        destroy(tag, *density);
        state.density.erase(asset);
    }
    size_t kept = 0;
    for (const GroundMesh& entry : state.meshes)
    {
        if (entry.model == asset)
        {
            destroy(tag, entry.loaded);
        }
        else
        {
            state.meshes[kept++] = entry;
        }
    }
    state.meshes.resize(kept);
    return true;
}

void setTrampling(float distance, uint32_t patches)
{
    state.trampleDistance = distance;
    state.tramplePatches = patches;
}

FoliageStats foliageStats()
{
    return state.stats;
}

GroundSurface groundSurface(assets::AssetId model, uint32_t mesh)
{
    if (isZero(model))
    {
        return {};
    }
    const Loaded<MeshGround>& surface = loadedOf<MeshGround>(model, mesh, "the ground's model");
    return surface.good ? GroundSurface{1, surface.value.min, surface.value.max} : GroundSurface{};
}

GroundHit groundUnder(assets::AssetId model, uint32_t mesh, Vector3 origin, Vector3 direction)
{
    float distance = 0;
    if (groundSurface(model, mesh).ready == 0 ||
        !loadedOf<MeshGround>(model, mesh, "").value.raycast(origin, direction, distance))
    {
        return {};
    }
    return {1, distance, origin + direction * distance};
}

GroundHit groundAt(assets::AssetId model, uint32_t mesh, float x, float z)
{
    SurfacePoint point{};
    if (groundSurface(model, mesh).ready == 0 || !loadedOf<MeshGround>(model, mesh, "").value.surfaceAt(x, z, point))
    {
        return {};
    }
    return {1, 0, {x, point.height, z}};
}

bool paintDensity(assets::AssetId map, std::string_view layer, DensityRect rect, std::span<const uint8_t> texels)
{
    Loaded<DensityMap>** found = state.density.find(map);
    if (found == nullptr || !(*found)->good)
    {
        return false;
    }
    DensityMap& density = (*found)->value;
    for (Ground* ground : state.grounds)
    {
        if (ground->density == &density)
        {
            jobs::wait(ground->building); // they read it
        }
    }
    if (!density.write(layerKey(layer), rect.x, rect.z, rect.width, rect.height, texels))
    {
        return false;
    }
    // A texel reaches half of one past its edges, being blended.
    const DensityInfo& info = density.info;
    auto along = [&](float origin, float texel) {
        return origin + texel * info.texelSize;
    };
    const float left = along(info.originX, static_cast<float>(rect.x) - 1),
                right = along(info.originX, static_cast<float>(rect.x + rect.width) + 1),
                low = along(info.originZ, static_cast<float>(rect.z) - 1),
                high = along(info.originZ, static_cast<float>(rect.z + rect.height) + 1);
    for (Ground* ground : state.grounds)
    {
        if (ground->density != &density)
        {
            continue;
        }
        for (auto& entry : ground->tiles)
        {
            Tile& tile = *entry.value;
            const float x = static_cast<float>(tile.x) * tileSize, z = static_cast<float>(tile.z) * tileSize;
            tile.stale |= x < right * ground->frame.scaleX && x + tileSize > left * ground->frame.scaleX &&
                          z < high * ground->frame.scaleZ && z + tileSize > low * ground->frame.scaleZ;
        }
    }
    return true;
}

} // namespace crucible::foliage
