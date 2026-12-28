#pragma once

// Mesh import (ADR 0043, 0044): glTF through cgltf and FBX through ufbx,
// mirrored into Crucible's left-handed space on X (ADR 0024's amendment),
// with missing normals and tangents generated (tangents by MikkTSpace),
// welded, optimized and given LODs by meshoptimizer, and packed into one
// stream per attribute. The C# mesh and FBX importers write the result as
// a MESH binary file (ADR 0039), laid out as MeshFile.h describes.
// Editor-only. Names are placeholders (docs/naming.md).
//

#include <crucible/ClipFile.h>
#include <crucible/Expose.h>
#include <crucible/MeshFile.h>
#include <crucible/Result.h>

#include <cstdint>
#include <span>
#include <string_view>

namespace crucible::importers {

// The file's layout is the core's (MeshFile.h): the runtime reads it too.
using assets::MaterialEntry;
using assets::MeshAttribute;
using assets::MeshEntry;
using assets::MeshFileInfo;
using assets::MeshLod;
using assets::MeshNode;
using assets::MeshRange;
using assets::TextureRole;

// How a mesh's levels of detail are made.
enum class CRUCIBLE_EXPOSE LodMethod : uint32_t
{
    Simplify, // collapses edges: for surfaces
    // Drops some of the mesh's separate pieces and widens the rest to cover
    // as much (ADR 0183): for tufts of blades and cards, which simplifying
    // takes apart.
    Thin,
};

struct CRUCIBLE_EXPOSE MeshSettings
{
    bool optimize;         // vertex cache, overdraw, and fetch order
    bool generateTangents; // with MikkTSpace, where the source has none and has UVs
    bool generateLods;
    uint32_t maxLods;  // levels after LOD 0
    float lodRatio;    // each level keeps about this share of the last's triangles (Thin: of its pieces)
    float lodMaxError; // Simplify: stop when shape and shading stray more than this share of the mesh's size
    // Skins and clips (ADR 0078):
    uint32_t maxInfluences; // bones per vertex, 4 or 8; the strongest are kept, renormalized
    float clipSampleRate;   // samples per second clips are resampled at
    LodMethod lodMethod;
};

struct CRUCIBLE_EXPOSE MeshSectionInfo
{
    uint32_t tag;
    uint32_t version;
    uint64_t size;
};

struct CRUCIBLE_EXPOSE GltfSource;
struct CRUCIBLE_EXPOSE MeshImport;

// Parses a .gltf (JSON) or .glb file. Buffers in other files are listed by
// gltfBufferCount/gltfBufferUri and handed over with setGltfBuffer before
// importing; embedded ones (.glb, data: URIs) are decoded here. InvalidData
// with a reason in lastImportError() if it can't.
CRUCIBLE_EXPOSE Result<GltfSource*> parseGltf(std::span<const uint8_t> bytes);
CRUCIBLE_EXPOSE void destroyGltfSource(GltfSource* source);
CRUCIBLE_EXPOSE uint32_t gltfBufferCount(const GltfSource& source);
// The buffer's file, relative to the glTF's folder, URI escapes decoded.
CRUCIBLE_EXPOSE std::string_view gltfBufferUri(const GltfSource& source, uint32_t index);
CRUCIBLE_EXPOSE Result<void> setGltfBuffer(GltfSource& source, uint32_t index, std::span<const uint8_t> bytes);

CRUCIBLE_EXPOSE Result<MeshImport*> importGltf(GltfSource& source, MeshSettings settings);
// Reads a binary or ASCII .fbx (ADR 0044), converted to the same space as
// glTF: meters, Y up, with its geometry transforms baked into the vertices.
// Textures are left for C# to find, as for glTF.
CRUCIBLE_EXPOSE Result<MeshImport*> importFbx(std::span<const uint8_t> bytes, MeshSettings settings);
CRUCIBLE_EXPOSE void destroyMeshImport(MeshImport* mesh);

// The file's sections, MATL aside.
CRUCIBLE_EXPOSE uint32_t meshSectionCount(const MeshImport& mesh);
CRUCIBLE_EXPOSE MeshSectionInfo meshSection(const MeshImport& mesh, uint32_t index);
CRUCIBLE_EXPOSE void copyMeshSection(const MeshImport& mesh, uint32_t index, std::span<uint8_t> destination);

// Each mesh's triangles, for import extensions (ADR 0156): its positions
// (x, y, z each), and level 0's indices into them, every submesh's.
CRUCIBLE_EXPOSE uint32_t meshTriangleSetCount(const MeshImport& mesh);
CRUCIBLE_EXPOSE uint32_t meshPositionCount(const MeshImport& mesh, uint32_t index);
CRUCIBLE_EXPOSE void copyMeshPositions(const MeshImport& mesh, uint32_t index, std::span<float> destination);
CRUCIBLE_EXPOSE uint32_t meshIndexCount(const MeshImport& mesh, uint32_t index);
CRUCIBLE_EXPOSE void copyMeshIndices(const MeshImport& mesh, uint32_t index, std::span<uint32_t> destination);

// Materials, with texture IDs left zero for C# to fill: each texture's file
// (relative to the source's folder; for FBX, possibly absolute) or empty.
// Textures embedded in the source aren't supported yet: they are reported as
// warnings.
CRUCIBLE_EXPOSE uint32_t meshMaterialCount(const MeshImport& mesh);
CRUCIBLE_EXPOSE MaterialEntry meshMaterial(const MeshImport& mesh, uint32_t index);
CRUCIBLE_EXPOSE std::string_view meshMaterialTexture(const MeshImport& mesh, uint32_t material, TextureRole role);

// The animation clips (ADR 0078): each a CLIP file's sections (ClipFile.h),
// written by C# as a sub-asset of the model, by its name.
CRUCIBLE_EXPOSE uint32_t meshClipCount(const MeshImport& mesh);
CRUCIBLE_EXPOSE std::string_view meshClipName(const MeshImport& mesh, uint32_t clip);
CRUCIBLE_EXPOSE uint32_t meshClipSectionCount(const MeshImport& mesh, uint32_t clip);
CRUCIBLE_EXPOSE MeshSectionInfo meshClipSection(const MeshImport& mesh, uint32_t clip, uint32_t index);
CRUCIBLE_EXPOSE void copyMeshClipSection(const MeshImport& mesh, uint32_t clip, uint32_t index,
                                         std::span<uint8_t> destination);

// What the import left out or worked around (lines, morph targets, embedded
// textures...), for the editor to show.
CRUCIBLE_EXPOSE uint32_t meshWarningCount(const MeshImport& mesh);
CRUCIBLE_EXPOSE std::string_view meshWarning(const MeshImport& mesh, uint32_t index);

} // namespace crucible::importers
