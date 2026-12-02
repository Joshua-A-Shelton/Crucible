// Layered archives (ADR 0143): a patch and DLC mounted over a game's
// archive, the newest layer's asset winning, read safely from other threads
// while the main thread mounts.

#include <crucible/ArchiveReader.h>
#include <crucible/AssetSource.h>

#include <doctest/doctest.h>

#include <atomic>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <string>
#include <thread>
#include <utility>
#include <vector>

using namespace crucible;
using namespace crucible::assets;

namespace {

AssetId idOf(uint8_t n)
{
    AssetId id{};
    id.bytes[15] = n;
    return id;
}

struct Layer
{
    PackRole role = PackRole::Game;
    uint8_t build = 1;
    uint8_t base = 0;
    uint32_t version[3] = {1, 0, 0};
    std::vector<std::pair<uint8_t, std::string>> assets; // sorted by ID
    uint32_t fileVersion = packFileVersion;
};

// A PACK file as the cooker writes one (crucible/PackFile.h), without its
// page alignment, which the reader doesn't need.
std::string write(const std::filesystem::path& folder, const char* name, const Layer& layer)
{
    std::vector<uint8_t> file(sizeof(PackHeader));
    std::vector<PackEntry> entries;
    for (const auto& [id, text] : layer.assets)
    {
        PackEntry entry{};
        std::memcpy(entry.id, idOf(id).bytes, 16);
        entry.offset = file.size();
        entry.size = text.size();
        std::memcpy(entry.extension, ".txt", 4);
        entries.push_back(entry);
        file.insert(file.end(), text.begin(), text.end());
    }
    PackHeader header{};
    header.kind = packFileKind;
    header.version = layer.fileVersion;
    header.entryCount = static_cast<uint32_t>(entries.size());
    header.indexOffset = file.size();
    header.role = layer.role;
    std::memcpy(header.gameVersion, layer.version, sizeof(layer.version));
    std::memcpy(header.buildId, idOf(layer.build).bytes, 16);
    if (layer.base != 0)
    {
        std::memcpy(header.baseBuildId, idOf(layer.base).bytes, 16);
    }
    const auto* index = reinterpret_cast<const uint8_t*>(entries.data());
    file.insert(file.end(), index, index + entries.size() * sizeof(PackEntry));
    header.fileSize = file.size();
    std::memcpy(file.data(), &header, sizeof(header));
    const std::filesystem::path path = folder / name;
    std::ofstream(path, std::ios::binary).write(reinterpret_cast<const char*>(file.data()), file.size());
    return path.string();
}

std::filesystem::path freshFolder(const char* name)
{
    std::error_code error;
    const std::filesystem::path folder = std::filesystem::temp_directory_path(error) / name;
    std::filesystem::remove_all(folder, error);
    std::filesystem::create_directories(folder, error);
    return folder;
}

// What the installed source gives for the asset; empty if nothing.
std::string readThrough(uint8_t id)
{
    std::string text;
    const AssetId asset = idOf(id);
    auto deliver = [](void* context, const uint8_t* data, uint64_t size) {
        static_cast<std::string*>(context)->assign(reinterpret_cast<const char*>(data), static_cast<size_t>(size));
    };
    if (assetSource().read(&asset, &text, deliver) != 0)
    {
        return {};
    }
    return text;
}

} // namespace

TEST_CASE("Mounted archives are layered and the newest one's asset wins")
{
    const std::filesystem::path folder = freshFolder("crucible-archive-layers");
    const std::string gamePath = write(folder, "Game.crpak", {.assets = {{1, "rock v1"}, {2, "tree"}}});
    const std::string patchPath = write(folder, "Patch.crpak",
                                        {.role = PackRole::Patch,
                                         .build = 2,
                                         .base = 1,
                                         .version = {1, 0, 1},
                                         .assets = {{1, "rock v2"}, {3, "bridge"}}});
    ArchiveReader* game = ArchiveReader::open(gamePath).value();
    ArchiveReader* patch = ArchiveReader::open(patchPath).value();

    REQUIRE(mountArchive(*game));
    CHECK(assetSource().threadSafe);
    CHECK(readThrough(1) == "rock v1");
    CHECK(readThrough(3).empty());

    REQUIRE(mountArchive(*patch));
    REQUIRE(mountArchive(*patch)); // mounted once, however often asked
    CHECK(readThrough(1) == "rock v2");
    CHECK(readThrough(2) == "tree");
    CHECK(readThrough(3) == "bridge");

    unmountArchive(*patch);
    CHECK(readThrough(1) == "rock v1");
    CHECK(readThrough(3).empty());

    // Installing one archive makes it the only layer.
    REQUIRE(mountArchive(*patch));
    installArchiveSource(*game);
    CHECK(readThrough(1) == "rock v1");

    unmountArchive(*game);
    CHECK(readThrough(2).empty());
    ArchiveReader::close(patch);
    ArchiveReader::close(game);
}

TEST_CASE("An archive's header says its role and build and the game's version")
{
    const std::filesystem::path folder = freshFolder("crucible-archive-headers");
    ArchiveReader* patch =
        ArchiveReader::open(
            write(folder, "Patch.crpak",
                  {.role = PackRole::Patch, .build = 7, .base = 5, .version = {2, 3, 4}, .assets = {{1, "a"}}}))
            .value();
    CHECK(patch->role() == PackRole::Patch);
    CHECK(patch->buildId() == idOf(7));
    CHECK(patch->baseBuildId() == idOf(5));
    CHECK(patch->gameVersion(0) == 2);
    CHECK(patch->gameVersion(1) == 3);
    CHECK(patch->gameVersion(2) == 4);
    CHECK(patch->gameVersion(3) == 0);
    ArchiveReader::close(patch);

    ArchiveReader* dlc =
        ArchiveReader::open(write(folder, "Dlc.crpak", {.role = PackRole::Dlc, .assets = {{1, "a"}}})).value();
    CHECK(dlc->role() == PackRole::Dlc);
    CHECK(dlc->baseBuildId() == AssetId{});
    ArchiveReader::close(dlc);

    // An archive of the version before layers is refused: cook it again.
    CHECK(ArchiveReader::open(write(folder, "Old.crpak", {.assets = {{1, "a"}}, .fileVersion = 2})).status() ==
          Status::Unsupported);
    Layer strange{.assets = {{1, "a"}}};
    strange.role = static_cast<PackRole>(9);
    CHECK(ArchiveReader::open(write(folder, "Strange.crpak", strange)).status() == Status::InvalidData);
}

TEST_CASE("Reads on other threads go on while layers are mounted and unmounted")
{
    const std::filesystem::path folder = freshFolder("crucible-archive-threads");
    ArchiveReader* game =
        ArchiveReader::open(write(folder, "Game.crpak", {.assets = {{1, "rock"}, {2, "tree"}}})).value();
    ArchiveReader* dlc =
        ArchiveReader::open(write(folder, "Dlc.crpak", {.role = PackRole::Dlc, .build = 3, .assets = {{4, "boat"}}}))
            .value();
    REQUIRE(mountArchive(*game));

    std::atomic<bool> stop{false};
    std::atomic<int> wrong{0};
    std::atomic<int> reads{0};
    std::vector<std::thread> readers;
    for (int t = 0; t < 4; ++t)
    {
        readers.emplace_back([&] {
            while (!stop.load())
            {
                // The game's assets, which every layering keeps.
                if (readThrough(2) != "tree" || readThrough(1) != "rock")
                {
                    ++wrong;
                }
                ++reads;
            }
        });
    }
    int boats = 0;
    for (int i = 0; i < 2000 || reads.load() < 2000; ++i)
    {
        REQUIRE(mountArchive(*dlc));
        boats += readThrough(4) == "boat" ? 1 : 0;
        unmountArchive(*dlc);
    }
    stop = true;
    for (std::thread& reader : readers)
    {
        reader.join();
    }
    CHECK(wrong.load() == 0);
    CHECK(boats >= 2000);

    unmountArchive(*game);
    ArchiveReader::close(dlc);
    ArchiveReader::close(game);
}

TEST_CASE("Mounting is refused past 32 layers and closing a mounted archive unmounts it")
{
    const std::filesystem::path folder = freshFolder("crucible-archive-limits");
    const std::string path = write(folder, "Game.crpak", {.assets = {{1, "rock"}}});
    std::vector<ArchiveReader*> readers;
    for (int i = 0; i < 33; ++i)
    {
        readers.push_back(ArchiveReader::open(path).value());
    }
    for (int i = 0; i < 32; ++i)
    {
        REQUIRE(mountArchive(*readers[static_cast<size_t>(i)]));
    }
    CHECK(mountArchive(*readers[32]).status() == Status::Unsupported);
    // All but the first unmounted; closing that one unmounts it (with a warning).
    for (size_t i = 1; i < readers.size(); ++i)
    {
        unmountArchive(*readers[i]);
    }
    CHECK(readThrough(1) == "rock");
    for (ArchiveReader* reader : readers)
    {
        ArchiveReader::close(reader);
    }
    CHECK(readThrough(1).empty());
}
