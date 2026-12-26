#pragma once

// Ground cover (ADR 0183), the official Foliage plugin's: grass, flowers,
// and small plants grown over a mesh, never an entity each. A GroundCover on
// a MeshInstance's entity names what grows and where; the plants are placed
// tile by tile around the camera and drawn as mesh batches. Shared with C#
// as Crucible.Foliage.GroundCover.

#include <crucible/AssetSource.h>
#include <crucible/Expose.h>
#include <crucible/Math.h>

#include <cstdint>
#include <span>
#include <string_view>

namespace crucible::foliage {

// Aligned as C# aligns an AssetId (to 4).
struct CRUCIBLE_EXPOSE CRUCIBLE_HINT_REQUIRES(MeshInstance) alignas(4) GroundCover
{
    CRUCIBLE_HINT_ASSET(".crfol") assets::AssetId foliage; // what grows
    CRUCIBLE_HINT_ASSET(".crden") assets::AssetId density; // where; zero for everywhere
};

// Pushes plants outward and down as its entity moves through them.
struct CRUCIBLE_EXPOSE Trampler
{
    float radius;   // in meters
    float recovery; // how long they take to stand again, in seconds
};

// The project's settings (ADR 0186): how far from the camera plants are
// pressed, in meters, and the most trampled patches drawn at once.
CRUCIBLE_EXPOSE_INTERNAL void setTrampling(float distance, uint32_t patches);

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
    uint32_t trampled; // patches of pressed plants near the camera
    uint64_t gatherNs; // the last gather's time
};
CRUCIBLE_EXPOSE FoliageStats foliageStats();

// For the editor's brush. A mesh's surface is read when first asked about:
// until it has been, nothing is found and `ready` is 0.
struct CRUCIBLE_EXPOSE GroundSurface
{
    uint32_t ready;
    Vector3 min; // in the model's space
    Vector3 max;
};
CRUCIBLE_EXPOSE_INTERNAL GroundSurface groundSurface(assets::AssetId model, uint32_t mesh);

struct CRUCIBLE_EXPOSE GroundHit
{
    uint32_t hit;
    float distance; // in lengths of the ray's direction; 0 for groundAt
    Vector3 point;  // in the model's space
};
// The nearest surface along a ray, and the topmost one over a point.
CRUCIBLE_EXPOSE_INTERNAL GroundHit groundUnder(assets::AssetId model, uint32_t mesh, Vector3 origin, Vector3 direction);
CRUCIBLE_EXPOSE_INTERNAL GroundHit groundAt(assets::AssetId model, uint32_t mesh, float x, float z);

// Texels of a density map's layer (added, empty, if it has none of that
// name) replaced where it's loaded, not in its file: the tiles they reach are
// placed again, their old plants shown until then. False for a map nothing
// has loaded, or a rectangle outside it.
struct CRUCIBLE_EXPOSE DensityRect
{
    uint32_t x;
    uint32_t z;
    uint32_t width;
    uint32_t height;
};
CRUCIBLE_EXPOSE_INTERNAL bool paintDensity(assets::AssetId map, std::string_view layer, DensityRect rect,
                                           std::span<const uint8_t> texels);

void startFoliage();
void stopFoliage();

} // namespace crucible::foliage
