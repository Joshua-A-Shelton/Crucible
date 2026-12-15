#pragma once

// Tilemaps (ADR 0108, 0112), the official Tilemaps plugin's (ADR 0138):
// one layer of tiles from a .crtilemap, drawn at an entity's Transform2D as
// runs the Sprites step sorts with the sprites (the whole layer as one, or
// row by row in a layer that y-sorts). A TilemapCollider2D on the same
// entity collides with that layer's tiles' shapes. In the editor,
// a map is an entity with a child per layer (ADR 0112). Shared with C# as
// Crucible.Tilemaps.Tilemap.

#include <crucible/AssetSource.h>
#include <crucible/Expose.h>
#include <crucible/Math.h>

#include <cstdint>

namespace crucible::tilemaps {

// C# gives a new one a white tint.
struct CRUCIBLE_EXPOSE Tilemap
{
    CRUCIBLE_HINT_ASSET(".crtmap") assets::AssetId map;
    CRUCIBLE_HINT_COLOR Vector4 tint; // multiplied in; white leaves it as it is
    // A sprite material for every tile of the layer (ADR 0171): water,
    // swaying grass; none draws as before. sampleSprite reads each tile.
    CRUCIBLE_HINT_ASSET(".crmaterial") assets::AssetId material;
    // The material's per-layer value, read as input.data.
    Vector4 materialData;
    CRUCIBLE_HINT_SORTING_LAYER uint32_t sortingLayer;
    int32_t orderInLayer; // within the layer, higher draws on top
    uint32_t layer;       // the map's layer, by its id (a map's first is 0)
    bool unlit;           // left as drawn by 2D lights (ADR 0113)
};

// Collides with the layer's tiles' shapes (ADR 0108, 0159): a collider on
// the Physics2D plugin, for static and kinematic bodies.
struct CRUCIBLE_EXPOSE CRUCIBLE_HINT_REQUIRES(Tilemap) TilemapCollider2D
{
    CRUCIBLE_HINT_RANGE(0, 2) float friction;
    CRUCIBLE_HINT_RANGE(0, 1) float restitution; // bounciness
};

// A map whose layers are the entity's children (ADR 0112): each child's
// Tilemap draws one layer of the same map. The editor's map mode edits them
// as one; nothing at run time reads it. Aligned as C# aligns an AssetId
// (to 4), which a component of nothing else would otherwise not be.
struct CRUCIBLE_EXPOSE alignas(4) TilemapLayers
{
    CRUCIBLE_HINT_ASSET(".crtmap") assets::AssetId map;
};

// Forgets a tilemap read before (the editor after painting): drawn from the
// new one next frame. True if it was loaded.
CRUCIBLE_EXPOSE bool reloadTilemap(assets::AssetId map);

// The plugin's parts, registered by its module's start and removed by its
// stop: the components, the sprite run source and its loads, and the
// loop collider (TilemapDrawing.cpp, TilemapCollision.cpp).
void startDrawing();
void stopDrawing();
void startCollision();
void stopCollision();

} // namespace crucible::tilemaps
