#pragma once

// What grows and where, as imported (ADR 0183), by the Foliage plugin's
// importers.
//
// A set of layers, .crfol: written by the Foliage importer from an authored
// .crfoliage (JSON). A FOLI file (kind tag("FOLI"), version 1):
//   LAYR  FoliageLayer, one per layer
//   NAME  the layers' names, UTF-8, one after another
//
// A density map, .crden: a DENS file (kind tag("DENS"), version 1). The
// authored .crdensity is one too, so the importer only checks it:
//   INFO  DensityInfo
//   LAYR  DensityLayer, one per layer
//   NAME  the layers' names, UTF-8
//   TEXL  one byte per texel, layer after layer, row after row from the
//         lowest Z, each row from the lowest X: 0 for none, 255 for all
//
// A map's layers go with a set's by name: reordering a set's layers keeps
// what was painted.

#include <crucible/AssetSource.h>
#include <crucible/BinaryFile.h>
#include <crucible/Expose.h>

#include <cstdint>

namespace crucible::foliage {

inline constexpr uint32_t foliageFileKind = binary::tag("FOLI");
inline constexpr uint32_t foliageFileVersion = 1;
inline constexpr uint32_t densityFileKind = binary::tag("DENS");
inline constexpr uint32_t densityFileVersion = 1;

struct CRUCIBLE_EXPOSE FoliageLayer
{
    assets::AssetId model;
    assets::AssetId material; // zero for the model's own
    float density;            // the most plants per square meter
    float minScale;
    float maxScale;
    float maxSlope;       // degrees
    uint32_t followSlope; // 0: stands upright
    float colorA[3];      // sRGB, 0 to 1
    float colorB[3];
    float viewDistance; // meters
    uint32_t castShadows;
    // Clumps: how wide they are, and how much a plant takes from its own
    // clump, 0 to 1.
    float clumpSize;
    float clumpHeight;
    float clumpColor;
    float clumpTurn;
    float clumpLean;
    uint32_t nameOffset; // into NAME
    uint32_t nameLength;
};

// Seen from above, in the ground model's own space.
struct CRUCIBLE_EXPOSE DensityInfo
{
    float originX; // the first texel's lowest corner
    float originZ;
    float texelSize; // meters, before the ground's scale
    uint32_t width;  // texels along X
    uint32_t height; // and Z
    uint32_t layerCount;
};

struct CRUCIBLE_EXPOSE DensityLayer
{
    uint32_t nameOffset; // into NAME
    uint32_t nameLength;
};

} // namespace crucible::foliage
