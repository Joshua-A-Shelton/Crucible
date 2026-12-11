// Tilemap collision (ADR 0108, 0112), as the Physics2D plugin's loop
// collider (ADR 0138, 0159): a TilemapCollider2D on an entity with a
// Tilemap collides with the outlines baked into that layer of its map (the
// TMAP file's LOOP and PNTS), which the physics loads, waits for, and
// reloads as a chain's.

#include "Physics2D.h"
#include "Tilemap.h"
#include "TilemapFile.h"

#include <crucible/BinaryFile.h>
#include <crucible/Ecs.h>

#include <type_traits>

namespace crucible::tilemaps {

namespace {

constexpr MemoryTag tag = MemoryTag::Physics;

// The entity's map and layer, and its collider's friction and restitution.
bool resolveTilemap(const ecs::World& world, ecs::Entity entity, assets::AssetId& asset, uint32_t& key, float& friction,
                    float& restitution)
{
    const Tilemap* tilemap = ecs::read<Tilemap>(world, entity);
    const TilemapCollider2D* collider = ecs::read<TilemapCollider2D>(world, entity);
    if (tilemap == nullptr || collider == nullptr)
    {
        return false;
    }
    asset = tilemap->map;
    key = tilemap->layer;
    friction = collider->friction;
    restitution = collider->restitution;
    return true;
}

// A layer's outlines from its map file's bytes, every loop closed; none for
// a layer the map hasn't, or a map without collision; false if they're
// wrong. Any thread.
bool readOutlines(std::span<const uint8_t> bytes, uint32_t layer, Vector<Vector2>& points, Vector<uint32_t>& loops)
{
    Result<binary::File*> opened = binary::parseFile(bytes, tilemapFileKind, tilemapFileVersion);
    if (!opened)
    {
        return false;
    }
    binary::File* file = opened.value();
    auto read = [&](const char (&name)[5], auto& out) {
        using T = std::remove_reference_t<decltype(out[0])>;
        const int32_t index = binary::findSection(*file, binary::tag(name));
        if (index < 0)
        {
            out.clear();
            return true; // a map without collision
        }
        out.resize(binary::sectionInfo(*file, static_cast<uint32_t>(index)).size / sizeof(T));
        return static_cast<bool>(
            binary::readSection(*file, static_cast<uint32_t>(index),
                                std::span(reinterpret_cast<uint8_t*>(out.data()), out.size() * sizeof(T))));
    };
    Vector<TilemapLoop> ranges(tag);
    Vector<TilemapLayer> layers(tag);
    Vector<Vector2> all(tag);
    bool good = read("LAYR", layers) && read("LOOP", ranges) && read("PNTS", all);
    binary::closeFile(file);
    points.clear();
    loops.clear();
    for (const TilemapLayer& found : layers)
    {
        if (found.id != layer)
        {
            continue;
        }
        good = good && uint64_t{found.firstLoop} + found.loopCount <= ranges.size();
        for (uint32_t i = found.firstLoop; good && i < found.firstLoop + found.loopCount; ++i)
        {
            const TilemapLoop& range = ranges[i];
            good = range.count >= 3 && uint64_t{range.first} + range.count <= all.size();
            for (uint32_t p = 0; good && p < range.count; ++p)
            {
                points.pushBack(all[range.first + p]);
            }
            loops.pushBack(range.count);
        }
        break;
    }
    return good;
}

} // namespace

void startCollision()
{
    ecs::registerComponent<TilemapCollider2D>("Crucible.Tilemaps.TilemapCollider2D");
    physics2d::addLoopCollider(
        {.component = ecs::componentIdOf<TilemapCollider2D>, .resolve = resolveTilemap, .read = readOutlines});
}

void stopCollision()
{
    physics2d::removeLoopCollider(ecs::componentIdOf<TilemapCollider2D>);
}

} // namespace crucible::tilemaps
