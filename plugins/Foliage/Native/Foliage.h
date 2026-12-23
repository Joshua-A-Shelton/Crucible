#pragma once

// Ground cover (ADR 0183), the official Foliage plugin's: grass, flowers,
// and small plants grown over a mesh, never an entity each. A GroundCover on
// a MeshInstance's entity names what grows and where; the plants are placed
// tile by tile around the camera and drawn as mesh batches. Shared with C#
// as Crucible.Foliage.GroundCover.

#include <crucible/AssetSource.h>
#include <crucible/Expose.h>

#include <cstdint>

namespace crucible::foliage {

// Aligned as C# aligns an AssetId (to 4).
struct CRUCIBLE_EXPOSE CRUCIBLE_HINT_REQUIRES(MeshInstance) alignas(4) GroundCover
{
    CRUCIBLE_HINT_ASSET(".crfol") assets::AssetId foliage; // what grows
    CRUCIBLE_HINT_ASSET(".crden") assets::AssetId density; // where; zero for everywhere
};

// Reads an asset again (what grows, a density map, or a ground's model): the
// editor's, once it's reimported. True if anything here used it.
CRUCIBLE_EXPOSE bool reloadFoliage(assets::AssetId asset);

// The last frame's, all grounds together.
struct CRUCIBLE_EXPOSE FoliageStats
{
    uint32_t tiles;    // placed and kept
    uint32_t building; // being placed
    uint32_t plants;   // placed, in every tile kept
    uint32_t batches;  // added in the last gather, before culling
    uint64_t gatherNs; // the last gather's time
};
CRUCIBLE_EXPOSE FoliageStats foliageStats();

void startFoliage();
void stopFoliage();

} // namespace crucible::foliage
