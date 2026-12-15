// Drawing tilemaps (ADR 0108, 0112), as sprite runs (ADR 0138): each map
// read from its TMAP file once, its tiles built as quads in the map's space
// once its textures are ready (layer by layer, chunk by chunk, row by row),
// and each frame every Tilemap's layer added as runs the Sprites step sorts
// with the sprites: the whole layer as one, or each row in a layer that
// y-sorts.

#include "Tilemap.h"
#include "TilemapFile.h"

#include <crucible/AssetLoads.h>
#include <crucible/BinaryFile.h>
#include <crucible/Ecs.h>
#include <crucible/HashMap.h>
#include <crucible/Light2D.h>
#include <crucible/Log.h>
#include <crucible/Memory.h>
#include <crucible/Sprite.h>
#include <crucible/SpriteRuns.h>
#include <crucible/Transform.h>
#include <crucible/Vector.h>

#include <algorithm>
#include <cmath>

namespace crucible::tilemaps {

namespace {

using render2d::SpriteInstance;

constexpr MemoryTag tag = MemoryTag::Render;

struct AssetIdHash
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

// A row of a layer's chunk: its tiles' first and count, and its bottom in
// the map's space.
struct TileRow
{
    uint32_t first;
    uint32_t count;
    float bottom;
};

// A layer's tiles and rows, as ranges of its map's (ADR 0112).
struct TileLayerRange
{
    uint32_t id;
    uint32_t firstCell; // its cells, and once built its tiles, in the map's
    uint32_t cellCount;
    uint32_t firstRow;
    uint32_t rowCount;
};

// A tilemap read from its TMAP file, and its tiles as the GPU draws them in
// the map's space (built once all its textures are ready): layer by layer,
// chunk by chunk of chunkTiles squared, each row by row, so a row is a run
// to sort. A tile carries its own texture, so a layer mixing tilesets is
// drawn as one that doesn't.
struct TilemapCache
{
    uint64_t load = 0; // which load filled it; a reload starts another
    bool loading = true;
    bool built = false;
    TilemapInfo info{};
    Vector<assets::AssetId> textures{tag};
    Vector<TileLayerRange> layers{tag};
    Vector<TilemapCell> cells{tag};
    Vector<SpriteInstance> tiles{tag};
    Vector<TileRow> rows{tag};
};

constexpr int32_t chunkTiles = 16;

struct State
{
    HashMap<assets::AssetId, TilemapCache*, AssetIdHash> maps{tag};
    uint64_t loads = 0;
};

State state;

// A section's records; false if it's missing or isn't whole records.
template <class T>
bool readTable(const binary::File& file, const char (&name)[5], Vector<T>& out)
{
    const int32_t index = binary::findSection(file, binary::tag(name));
    if (index < 0)
    {
        return false;
    }
    const uint64_t size = binary::sectionInfo(file, static_cast<uint32_t>(index)).size;
    if (size % sizeof(T) != 0)
    {
        return false;
    }
    out.resize(static_cast<size_t>(size / sizeof(T)));
    return static_cast<bool>(binary::readSection(
        file, static_cast<uint32_t>(index), std::span(reinterpret_cast<uint8_t*>(out.data()), out.size() * sizeof(T))));
}

// Its textures, layers, and cells from the map file's bytes; false if
// they're wrong. Any thread (a load's job).
bool readTilemap(std::span<const uint8_t> bytes, TilemapCache& into)
{
    Result<binary::File*> opened = binary::parseFile(bytes, tilemapFileKind, tilemapFileVersion);
    if (!opened)
    {
        return false;
    }
    Vector<TilemapInfo> info(tag);
    Vector<TilemapLayer> layers(tag);
    bool good = readTable(*opened.value(), "INFO", info) && info.size() == 1 &&
                readTable(*opened.value(), "TXTR", into.textures) && readTable(*opened.value(), "LAYR", layers) &&
                readTable(*opened.value(), "CELL", into.cells) && into.cells.size() == info[0].cellCount &&
                into.textures.size() == info[0].textureCount && layers.size() == info[0].layerCount;
    binary::closeFile(opened.value());
    into.layers.clear();
    for (size_t i = 0; good && i < layers.size(); ++i)
    {
        const TilemapLayer& layer = layers[i];
        good = uint64_t{layer.firstCell} + layer.cellCount <= into.cells.size();
        into.layers.pushBack({layer.id, layer.firstCell, layer.cellCount, 0, 0});
    }
    for (size_t i = 0; good && i < into.cells.size(); ++i)
    {
        good = into.cells[i].texture < into.textures.size();
    }
    if (good)
    {
        into.info = info[0];
    }
    return good;
}

struct TilemapLoad
{
    assets::AssetId id;
    uint64_t load;
    TilemapCache read;
    bool good = false;
};

// The tilemap, or null: it couldn't be read, or it's loading (a load
// started now if need be).
TilemapCache* tilemapOf(const assets::AssetId& id)
{
    if (isZero(id))
    {
        return nullptr;
    }
    if (TilemapCache** found = state.maps.find(id))
    {
        return (*found)->loading ? nullptr : *found;
    }
    auto* cache = create<TilemapCache>(tag);
    cache->load = ++state.loads;
    state.maps.insertOrAssign(id, cache);
    auto* load = create<TilemapLoad>(tag);
    load->id = id;
    load->load = cache->load;
    assets::startLoad({
        .id = id,
        .context = load,
        .prepare =
            [](void* context, std::span<const uint8_t> bytes, bool found) {
                auto& self = *static_cast<TilemapLoad*>(context);
                self.good = found && readTilemap(bytes, self.read);
            },
        .publish =
            [](void* context) {
                auto* self = static_cast<TilemapLoad*>(context);
                TilemapCache** found = state.maps.find(self->id);
                if (found != nullptr && (*found)->load == self->load) // not reloaded meanwhile
                {
                    TilemapCache& cache = **found;
                    cache.loading = false;
                    cache.info = self->read.info;
                    cache.textures = static_cast<Vector<assets::AssetId>&&>(self->read.textures);
                    cache.layers = static_cast<Vector<TileLayerRange>&&>(self->read.layers);
                    cache.cells = static_cast<Vector<TilemapCell>&&>(self->read.cells);
                    if (!self->good)
                    {
                        cache.cells.clear();
                        cache.layers.clear();
                        cache.textures.clear();
                        log::warning("a tilemap's map can't be read (reimport it)");
                    }
                }
                destroy(tag, self);
            },
    });
    TilemapCache** found = state.maps.find(id);
    return found != nullptr && !(*found)->loading ? *found : nullptr;
}

bool tilemapLoading(const assets::AssetId& id)
{
    TilemapCache** found = isZero(id) ? nullptr : state.maps.find(id);
    return found != nullptr && (*found)->loading;
}

// The layer of an id; null if the map has none.
const TileLayerRange* layerOf(const TilemapCache& map, uint32_t id)
{
    for (const TileLayerRange& layer : map.layers)
    {
        if (layer.id == id)
        {
            return &layer;
        }
    }
    return nullptr;
}

// Whether every texture the map's tiles use is ready to draw (asking keeps
// them from expiring).
bool texturesReady(const TilemapCache& map)
{
    bool ready = true;
    for (const assets::AssetId& id : map.textures)
    {
        ready = render2d::spriteTexture(id).ready && ready;
    }
    return ready;
}

// Its tiles as quads in the map's space, once its textures are ready: each
// layer's chunk by chunk, row by row within each, so rows are runs.
void buildTiles(TilemapCache& map)
{
    struct Texture
    {
        uint32_t descriptor;
        float invWidth;
        float invHeight;
    };
    Vector<Texture> textures(tag);
    for (const assets::AssetId& id : map.textures)
    {
        const render2d::SpriteTexture texture = render2d::spriteTexture(id);
        if (!texture.ready)
        {
            return;
        }
        textures.pushBack(
            {texture.descriptor, 1.0f / static_cast<float>(texture.width), 1.0f / static_cast<float>(texture.height)});
    }
    auto chunkOf = [](int32_t v) {
        return v >= 0 ? v / chunkTiles : (v + 1) / chunkTiles - 1;
    };
    map.tiles.clear();
    map.rows.clear();
    const float w = map.info.cellWidth, h = map.info.cellHeight;
    for (TileLayerRange& layer : map.layers)
    {
        TilemapCell* first = map.cells.data() + layer.firstCell;
        std::sort(first, first + layer.cellCount, [&](const TilemapCell& a, const TilemapCell& b) {
            const int32_t acy = chunkOf(a.y), bcy = chunkOf(b.y), acx = chunkOf(a.x), bcx = chunkOf(b.x);
            if (acy != bcy)
            {
                return acy < bcy;
            }
            if (acx != bcx)
            {
                return acx < bcx;
            }
            return a.y != b.y ? a.y < b.y : a.x < b.x;
        });
        layer.firstRow = static_cast<uint32_t>(map.rows.size());
        for (uint32_t i = layer.firstCell; i < layer.firstCell + layer.cellCount; ++i)
        {
            const TilemapCell& cell = map.cells[i];
            const Texture& texture = textures[cell.texture];
            SpriteInstance tile{};
            tile.localMin = {static_cast<float>(cell.x) * w, static_cast<float>(cell.y) * h};
            tile.localMax = {tile.localMin.x + w, tile.localMin.y + h};
            Vector2 uvMin{static_cast<float>(cell.pixelX) * texture.invWidth,
                          static_cast<float>(cell.pixelY) * texture.invHeight};
            Vector2 uvMax{static_cast<float>(cell.pixelX + map.info.tileWidth) * texture.invWidth,
                          static_cast<float>(cell.pixelY + map.info.tileHeight) * texture.invHeight};
            if ((cell.flags & static_cast<uint32_t>(TileFlip::X)) != 0)
            {
                std::swap(uvMin.x, uvMax.x);
            }
            if ((cell.flags & static_cast<uint32_t>(TileFlip::Y)) != 0)
            {
                std::swap(uvMin.y, uvMax.y);
            }
            tile.uvMin = uvMin;
            tile.uvMax = uvMax;
            tile.texture = texture.descriptor;
            const uint32_t index = static_cast<uint32_t>(map.tiles.size());
            map.tiles.pushBack(tile);
            const bool sameRow = map.rows.size() > layer.firstRow && map.rows.back().bottom == tile.localMin.y &&
                                 chunkOf(map.cells[map.rows.back().first].x) == chunkOf(cell.x) &&
                                 chunkOf(map.cells[map.rows.back().first].y) == chunkOf(cell.y);
            if (sameRow)
            {
                ++map.rows.back().count;
            }
            else
            {
                map.rows.pushBack({index, 1, tile.localMin.y});
            }
        }
        layer.rowCount = static_cast<uint32_t>(map.rows.size()) - layer.firstRow;
    }
    map.built = true;
}

void freeTilemaps()
{
    for (auto& entry : state.maps)
    {
        destroy(tag, entry.value);
    }
    state.maps.clear();
}

// The source's gather: every Tilemap's layer as runs.
void gatherTilemaps(render2d::SpriteGather& gather, void*)
{
    if (ecs::componentIdOf<Tilemap> == ecs::invalidComponent)
    {
        return;
    }
    const uint32_t ySort = render2d::ySortLayers();
    const ecs::ComponentId required[] = {ecs::componentIdOf<Tilemap>, ecs::componentIdOf<scenes::WorldTransform>};
    ecs::Query* query = ecs::createQuery(*gather.world, {.required = required});
    struct Found
    {
        ecs::Entity entity;
        Tilemap tilemap;
        Matrix4x4 matrix;
    };
    Vector<Found> found(tag);
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void* data) {
            const std::span<const Tilemap> maps = ecs::readColumn<Tilemap>(view);
            const std::span<const scenes::WorldTransform> transforms = ecs::readColumn<scenes::WorldTransform>(view);
            const ecs::Entity* entities = ecs::entitiesOf(view);
            for (size_t i = 0; i < maps.size(); ++i)
            {
                static_cast<Vector<Found>*>(data)->pushBack({entities[i], maps[i], transforms[i].matrix});
            }
        },
        &found);
    ecs::destroyQuery(query);
    for (const Found& one : found)
    {
        TilemapCache* map = tilemapOf(one.tilemap.map);
        if (map == nullptr || map->cells.empty() || !texturesReady(*map))
        {
            continue;
        }
        if (!map->built)
        {
            buildTiles(*map);
            if (!map->built)
            {
                continue;
            }
        }
        const TileLayerRange* drawn = layerOf(*map, one.tilemap.layer);
        if (drawn == nullptr || drawn->cellCount == 0)
        {
            continue;
        }
        const uint32_t layer = one.tilemap.sortingLayer;
        render2d::SpriteRun run{.sortingLayer = layer,
                                .orderInLayer = one.tilemap.orderInLayer,
                                .height = one.matrix.rows[3].y,
                                .entity = ecs::indexOf(one.entity),
                                .placing = {},
                                .instances = nullptr,
                                .count = 0,
                                .material = one.tilemap.material};
        SpriteInstance& placing = run.placing;
        placing.axisX = {one.matrix.rows[0].x, one.matrix.rows[0].y};
        placing.axisY = {one.matrix.rows[1].x, one.matrix.rows[1].y};
        placing.origin = {one.matrix.rows[3].x, one.matrix.rows[3].y, one.matrix.rows[3].z};
        placing.tint = one.tilemap.tint;
        placing.lit = render2d::isLit(layer, one.tilemap.unlit) ? 1 : 0;
        placing.data = one.tilemap.materialData;
        if (layer < 32 && (ySort >> layer & 1) != 0)
        {
            for (uint32_t r = drawn->firstRow; r < drawn->firstRow + drawn->rowCount; ++r)
            {
                const TileRow& row = map->rows[r];
                run.height = placing.origin.y + row.bottom * placing.axisY.y;
                run.instances = map->tiles.data() + row.first;
                run.count = row.count;
                render2d::addSpriteRun(gather, run);
            }
        }
        else
        {
            run.instances = map->tiles.data() + drawn->firstCell;
            run.count = drawn->cellCount;
            render2d::addSpriteRun(gather, run);
        }
    }
}

// The device going: the built quads hold its textures' descriptors.
void releaseTilemaps(void*)
{
    freeTilemaps();
}

// The load starter (ADR 0099): every Tilemap's map, then its tilesets'
// textures, counting those still loading.
uint32_t startTilemapLoads(ecs::World& world)
{
    if (ecs::componentIdOf<Tilemap> == ecs::invalidComponent)
    {
        return 0;
    }
    uint32_t waiting = 0;
    const ecs::ComponentId mapOnly[] = {ecs::componentIdOf<Tilemap>};
    ecs::Query* query = ecs::createQuery(world, {.required = mapOnly});
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void* data) {
            for (const Tilemap& tilemap : ecs::readColumn<Tilemap>(view))
            {
                const TilemapCache* map = tilemapOf(tilemap.map);
                bool loads = tilemapLoading(tilemap.map);
                for (size_t i = 0; map != nullptr && i < map->textures.size(); ++i)
                {
                    loads = render2d::spriteTexture(map->textures[i]).loading || loads;
                }
                *static_cast<uint32_t*>(data) += loads ? 1 : 0;
            }
        },
        &waiting);
    ecs::destroyQuery(query);
    return waiting;
}

constexpr render2d::SpriteRunSource source{.gather = gatherTilemaps, .release = releaseTilemaps, .user = nullptr};

} // namespace

void startDrawing()
{
    ecs::registerComponent<Tilemap>("Crucible.Tilemaps.Tilemap");
    ecs::registerComponent<TilemapLayers>("Crucible.Tilemaps.TilemapLayers");
    render2d::addSpriteRunSource(source);
    assets::registerLoadStarter(startTilemapLoads);
}

void stopDrawing()
{
    render2d::removeSpriteRunSource(source);
    freeTilemaps();
}

bool reloadTilemap(assets::AssetId map)
{
    TilemapCache** found = state.maps.find(map);
    if (found == nullptr)
    {
        return false;
    }
    const bool loaded = !(*found)->loading;
    destroy(tag, *found);
    state.maps.erase(map);
    return loaded;
}

} // namespace crucible::tilemaps
