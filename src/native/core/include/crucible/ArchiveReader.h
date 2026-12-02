#pragma once

// Reading a game's cooked assets (ADR 0099): an archive written by the
// editor's cooker (crucible/PackFile.h, ADR 0098), opened once, its index
// and scene lists kept in memory, each asset read from the file when asked.
// Installed as the asset source (ADR 0076), it serves the renderer, prefabs,
// and everything else by ID. Reads are positional, so any thread may read
// at once (the source is threadSafe). Archives can be layered (ADR 0143): a
// patch and DLC mounted over the game's, the newest layer's asset winning.

#include <crucible/AssetSource.h>
#include <crucible/Export.h>
#include <crucible/Expose.h>
#include <crucible/PackFile.h>
#include <crucible/Result.h>
#include <crucible/Vector.h>

#include <cstdint>
#include <span>
#include <string_view>

namespace crucible::assets {

class CRUCIBLE_EXPORT ArchiveReader
{
public:
    // Opens the archive and reads its header, index, and scene lists: NotFound
    // or IoError for the file, InvalidData if it is damaged, Unsupported if
    // it is another version (cook again).
    static Result<ArchiveReader*> open(std::string_view utf8Path);
    // Closes it; it must not be the installed source any more. Null is ignored.
    static void close(ArchiveReader* reader);

    // The asset's bytes, as the Cache holds them (an imported file, or a
    // scene's or prefab's text): NotFound if the archive hasn't it.
    // Thread-safe.
    Result<void> read(const AssetId& id, Vector<uint8_t>& out) const;
    // Whether it holds the asset.
    bool contains(const AssetId& id) const;
    // The scene the game starts with; all zeros if none.
    AssetId startScene() const;
    // What the scene needs, to load it ahead (ADR 0099); empty if the
    // archive has no such scene.
    std::span<const AssetId> sceneAssets(const AssetId& scene) const;
    // How many assets it holds.
    uint32_t count() const;
    // Its index-th asset, in ID order (index < count()).
    AssetId assetAt(uint32_t index) const;
    // What it is to its game (ADR 0143).
    PackRole role() const;
    // This archive's build ID, new each cook.
    AssetId buildId() const;
    // A patch's: the game archive it was built against; all zeros otherwise.
    AssetId baseBuildId() const;
    // The game's version: a game's or patch's own, or the one a DLC needs at
    // least. part is 0 (major), 1 (minor), or 2 (patch).
    uint32_t gameVersion(uint32_t part) const;

    ArchiveReader(const ArchiveReader&) = delete;
    ArchiveReader& operator=(const ArchiveReader&) = delete;

private:
    ArchiveReader();
    ~ArchiveReader();
    const PackEntry* find(const AssetId& id) const;

    void* file = nullptr;
    PackHeader header{};
    Vector<PackEntry> entries{MemoryTag::Assets};
    Vector<PackScene> scenes{MemoryTag::Assets};
    Vector<AssetId> sceneIds{MemoryTag::Assets};
};

// Installs the archive as the asset source (threadSafe), the only layer,
// unmounting any others. It must stay open while installed.
CRUCIBLE_EXPORT void installArchiveSource(const ArchiveReader& reader);

// Layers (ADR 0143): mounts the archive over those mounted, so its assets
// win, and installs the layers as the asset source if they aren't already.
// Main thread only; reads under way on jobs see the layers as they were.
// Unsupported if 32 are mounted already. It must stay open while mounted.
CRUCIBLE_EXPORT Result<void> mountArchive(const ArchiveReader& reader);
// Takes it off, if it is mounted. Main thread only, and only while nothing
// is loading from it (between levels, say).
CRUCIBLE_EXPORT void unmountArchive(const ArchiveReader& reader);

// C#'s Archive: the reader as an address (internal to the engine).
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL Result<uint64_t> openArchive(std::string_view utf8Path);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL void closeArchive(uint64_t archive);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL AssetId archiveStartScene(uint64_t archive);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL uint32_t archiveAssetCount(uint64_t archive);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL AssetId archiveAssetAt(uint64_t archive, uint32_t index);
// Copies up to into.size() of the scene's assets; returns how many it has.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL uint32_t archiveSceneAssets(uint64_t archive, AssetId scene,
                                                                     std::span<AssetId> into);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL void installArchive(uint64_t archive);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL Result<void> mountOpenedArchive(uint64_t archive);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL void unmountOpenedArchive(uint64_t archive);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL uint32_t archiveRole(uint64_t archive);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL AssetId archiveBuildId(uint64_t archive);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL AssetId archiveBaseBuildId(uint64_t archive);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL uint32_t archiveGameVersion(uint64_t archive, uint32_t part);

} // namespace crucible::assets
