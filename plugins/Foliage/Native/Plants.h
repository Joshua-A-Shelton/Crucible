#pragma once

// Placing a tile's plants (ADR 0183): from the layers, the density map, the
// ground, and nothing else, so a field is the same on every machine and
// every visit. Any thread.

#include "FoliageFile.h"
#include "Ground.h"

#include <crucible/Math.h>
#include <crucible/MeshBatches.h>
#include <crucible/Vector.h>

#include <cstdint>
#include <span>
#include <string_view>

namespace crucible::foliage {

inline constexpr float tileSize = 8; // meters

struct Layer
{
    FoliageLayer values;
    uint64_t key; // its name's hash: which density layer is its, and its plants' seed
};

struct LayerSet
{
    explicit LayerSet(MemoryTag tag)
        : layers(tag)
    {}
    bool read(std::span<const uint8_t> file);
    Vector<Layer> layers;
};

uint64_t layerKey(std::string_view name);

struct DensityMap
{
    explicit DensityMap(MemoryTag tag)
        : keys(tag)
        , texels(tag)
    {}
    bool read(std::span<const uint8_t> file);
    // The layer of a key, or -1.
    int32_t layerOf(uint64_t key) const;
    // 0 to 1, between the four texels around; 0 outside.
    float at(int32_t layer, float x, float z) const;
    // A rectangle of a layer's texels replaced, the layer added if need be;
    // false if it isn't inside the map or there aren't as many texels.
    bool write(uint64_t key, uint32_t left, uint32_t top, uint32_t across, uint32_t down,
               std::span<const uint8_t> from);

    DensityInfo info{};
    Vector<uint64_t> keys;
    Vector<uint8_t> texels;
};

// The ground's own plan: its X and Z in meters, whatever its scale. Tiles,
// plants, and clumps are laid out in it, so they move with the ground.
struct GroundFrame
{
    Matrix4x4 world;
    float scaleX;
    float scaleZ;
};
GroundFrame groundFrame(const Matrix4x4& world);
// A point of the world on the ground's plan (its Y left out); false for a
// ground flattened to nothing.
bool onPlan(const GroundFrame& frame, Vector3 point, float& x, float& z);

// A tile's plants of one layer, in the order they thin out: the first n are
// spread over the tile whatever n is.
struct LayerRun
{
    uint32_t first;
    uint32_t count;
    float largestScale;
    Vector3 boundsMin; // of where they stand
    Vector3 boundsMax;
};

// Adds the tile's plants, layer by layer, a run each (empty ones too).
void placeTile(const LayerSet& set, const DensityMap* density, const MeshGround& ground, const GroundFrame& frame,
               int32_t tileX, int32_t tileZ, Vector<render::MeshPlacing>& placings, Vector<LayerRun>& runs);

// How much of a layer is drawn this far away, 1 to 0.
float keptAt(float distance, float viewDistance);

} // namespace crucible::foliage
