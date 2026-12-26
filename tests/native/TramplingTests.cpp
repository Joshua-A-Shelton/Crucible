// The Foliage plugin's map of pressed plants (ADR 0183): pressed outward,
// springing back, forgotten, and written for the materials.

#include "Trampling.h"

#include <doctest/doctest.h>

#include <bit>
#include <cmath>
#include <limits>

using namespace crucible;
using namespace crucible::foliage;

TEST_CASE("Trampling presses plants outward and lets them stand again")
{
    Trampling trampling(MemoryTag::General);
    CHECK(trampling.empty());
    trampling.press({10.1f, 2, -3.1f}, 1, 2, {});
    const TrampledCell* right = trampling.at(10.6f, -3.1f);
    REQUIRE(right != nullptr);
    CHECK(right->pressed == 1);
    CHECK(right->awayX > 0.9f);
    CHECK(std::fabs(right->awayZ) < 0.3f);
    CHECK(right->bottom == 1);
    CHECK(right->top == 3);
    const TrampledCell* back = trampling.at(10.1f, -3.9f);
    REQUIRE(back != nullptr);
    CHECK(back->awayZ < -0.9f);
    CHECK(back->pressed < 1); // toward its edge, less
    CHECK(back->pressed > 0);
    const TrampledCell* past = trampling.at(11.4f, -3.1f);
    CHECK((past == nullptr || past->pressed == 0));

    trampling.step(1);
    CHECK(trampling.at(10.6f, -3.1f)->pressed == doctest::Approx(0.5f));
    trampling.press({10.1f, 2, -3.1f}, 1, 2, {}); // still there
    CHECK(trampling.at(10.6f, -3.1f)->pressed == 1);
    trampling.step(1.9f);
    CHECK_FALSE(trampling.empty());
    trampling.step(0.2f);
    CHECK(trampling.empty());
}

TEST_CASE("Plants lie away from what walks among them on every side at any frame rate")
{
    for (const float step : {0.002f, 0.02f, 0.1f})
    {
        CAPTURE(step);
        Trampling trampling(MemoryTag::General);
        for (int left = static_cast<int>(std::lround(2 / step)); left >= 0; --left) // to 0
        {
            trampling.step(step / 1.4f); // at 1.4 m/s
            trampling.press({static_cast<float>(-left) * step, 0, 0}, 0.5f, 5, {});
        }
        const auto way = [&](float atX, float atZ) {
            const TrampledCell* cell = trampling.at(atX, atZ);
            REQUIRE(cell != nullptr);
            CHECK(cell->pressed > 0.2f);
            CHECK(cell->awayX * cell->awayX + cell->awayZ * cell->awayZ == doctest::Approx(1));
            return *cell;
        };
        // Around it: ahead, behind, and to either side.
        CHECK(way(0.35f, 0.1f).awayX > 0.7f);
        CHECK(way(-0.35f, 0.1f).awayX < -0.7f);
        CHECK(way(0.1f, 0.35f).awayZ > 0.7f);
        CHECK(way(0.1f, -0.35f).awayZ < -0.7f);
        // Its trail: parted, and leaning back.
        for (float behind = -1.4f; behind < -0.7f; behind += 0.25f)
        {
            CAPTURE(behind);
            CHECK(way(behind, 0.1f).awayX < -0.5f);
            CHECK(way(behind, 0.35f).awayZ > 0.4f);
            CHECK(way(behind, -0.35f).awayZ < -0.4f);
        }
    }
}

TEST_CASE("Plants turn around underfoot rather than snap over")
{
    Trampling trampling(MemoryTag::General);
    trampling.press({0, 0, 0.125f}, 0.5f, 5, {});
    REQUIRE(trampling.at(0.1f, 0.1f)->awayX > 0.9f);
    float last = trampling.at(0.1f, 0.1f)->awayX;
    for (int frame = 0; frame < 60; ++frame) // now from its other side
    {
        trampling.step(1.0f / 60);
        trampling.press({0.25f, 0, 0.125f}, 0.5f, 5, {});
        const TrampledCell* cell = trampling.at(0.1f, 0.1f);
        CHECK(cell->awayX <= last + 1.0e-4f);
        CHECK(last - cell->awayX < 0.5f);
        CHECK(cell->awayX * cell->awayX + cell->awayZ * cell->awayZ == doctest::Approx(1));
        last = cell->awayX;
    }
    CHECK(last < -0.95f);

    // The edge of what's on a bridge above turns nothing.
    trampling.step(0.05f);
    trampling.press({-0.3f, 5, 0.125f}, 0.5f, 5, {});
    CHECK(trampling.at(0.1f, 0.1f)->awayX < -0.95f);
}

TEST_CASE("Small and odd tramplers are safe")
{
    Trampling trampling(MemoryTag::General);
    const float none = std::numeric_limits<float>::quiet_NaN(), all = std::numeric_limits<float>::infinity();
    trampling.press({0, 0, 0}, 0, 1, {});
    trampling.press({0, 0, 0}, -1, 1, {});
    trampling.press({0, 0, 0}, none, 1, {});
    trampling.press({none, 0, 0}, 1, 1, {});
    trampling.press({0, all, 0}, 1, 1, {});
    trampling.press({0, 0, 1e12f}, 1, 1, {});
    CHECK(trampling.empty());
    // A mouse still presses the cell it's in, wherever in it.
    for (float x = 0; x < 0.25f; x += 0.05f)
    {
        Trampling mouse(MemoryTag::General);
        mouse.press({x, 0, x}, 0.01f, 1, {});
        const TrampledCell* cell = mouse.at(x, x);
        REQUIRE(cell != nullptr);
        CHECK(cell->pressed > 0);
    }
    // No recovery: gone with the next step.
    trampling.press({0, 0, 0}, 1, 0, {});
    CHECK_FALSE(trampling.empty());
    trampling.step(0.01f);
    CHECK(trampling.empty());
}

TEST_CASE("Trampling is written around the camera")
{
    Trampling trampling(MemoryTag::General);
    Vector<uint32_t> words(MemoryTag::General);
    Vector<TrampledArea> areas(MemoryTag::General);
    trampling.write({0, 0, 0}, words, areas);
    CHECK(words.empty());

    trampling.press({-5, 1, 6}, 0.5f, 1, {});
    trampling.press({200, 1, 0}, 0.5f, 1, {}); // too far to see
    trampling.write({1, 10, -1}, words, areas);
    REQUIRE(areas.size() == 1);
    CHECK(areas[0].minX < -5);
    CHECK(areas[0].maxX > -5);
    CHECK(areas[0].minZ < 6);
    CHECK(areas[0].maxZ > 6);
    REQUIRE(words.size() == trampledHeader + 256 + 512);
    // Found as the shader finds it: the window's corner, then the table.
    const float originX = std::bit_cast<float>(words[0]), originZ = std::bit_cast<float>(words[1]);
    CHECK(std::bit_cast<float>(words[2]) == 10);
    const int cellX = static_cast<int>((-5 - originX) / trampledCellSize);
    const int cellZ = static_cast<int>((6 - originZ) / trampledCellSize);
    CHECK(words[3] == 16);
    const uint32_t start = words[trampledHeader + cellZ / 16 * 16 + cellX / 16];
    REQUIRE(start != 0);
    const uint32_t at = start + (cellZ % 16 * 16 + cellX % 16) * 2;
    CHECK((words[at] & 0xffff) == 65535);
    const float bottom = static_cast<float>(static_cast<int16_t>(words[at + 1] & 0xffff)) / 32767 * 64 + 10;
    CHECK(bottom == doctest::Approx(0.5f).epsilon(0.01));

    // A crowd: only the nearest patches.
    for (int x = -30; x < 30; x += 2)
    {
        for (int z = -30; z < 30; z += 2)
        {
            trampling.press({static_cast<float>(x), 0, static_cast<float>(z)}, 1, 1, {});
        }
    }
    trampling.write({0, 0, 0}, words, areas);
    CHECK(areas.size() == 64);
    CHECK(words.size() == trampledHeader + 256 + 512 * 64);
    CHECK(std::fabs(areas[0].minX + areas[0].maxX) < 8.1f);

    // The project's settings (ADR 0186): fewer of them, then farther.
    trampling.limit(8, 5);
    trampling.write({0, 0, 0}, words, areas);
    CHECK(words[3] == 4);
    CHECK(words.size() == trampledHeader + 16 + 512 * 5);
    trampling.press({100, 1, 0}, 0.5f, 1, {});
    trampling.limit(32, 1024);
    trampling.write({0, 0, 0}, words, areas);
    const size_t near = areas.size();
    trampling.limit(104, 1024);
    trampling.write({0, 0, 0}, words, areas);
    CHECK(words[3] == 52);
    CHECK(areas.size() > near);
    // Out of what's offered: kept within it.
    trampling.limit(-1, 0);
    trampling.write({0, 0, 0}, words, areas);
    CHECK(words[3] == 4);
    CHECK(areas.size() == 1);
    trampling.limit(1e9f, 1);
    trampling.write({0, 0, 0}, words, areas);
    CHECK(words[3] == 64);
}

TEST_CASE("A fast trampler presses the whole way it came")
{
    Trampling trampling(MemoryTag::General);
    trampling.step(0.1f);
    trampling.press({0, 0, 0}, {20, 0, 5}, 0.5f, 4, {});
    for (int i = 0; i <= 40; ++i)
    {
        const float along = static_cast<float>(i) / 40;
        const TrampledCell* cell = trampling.at(20 * along, 5 * along);
        REQUIRE(cell != nullptr);
        CHECK(cell->pressed > 0.9f);
    }
    const TrampledCell* beside = trampling.at(10, 4);
    CHECK((beside == nullptr || beside->pressed == 0));
    // Standing still presses as it does without a way.
    Trampling still(MemoryTag::General), before(MemoryTag::General);
    still.press({1, 0, 1}, {1, 0, 1}, 1, 2, {});
    before.press({1, 0, 1}, 1, 2, {});
    for (float x = 0; x <= 2; x += 0.2f)
    {
        const TrampledCell *a = still.at(x, 1.3f), *b = before.at(x, 1.3f);
        REQUIRE((a != nullptr && b != nullptr));
        CHECK(a->pressed == b->pressed);
        CHECK(a->awayX == b->awayX);
    }
}

TEST_CASE("A trampler can be any size")
{
    // All of what's seen, and near its middle; not the ground between.
    Trampling trampling(MemoryTag::General);
    const Vector3 camera{300, 0, 0};
    trampling.press({0, 0, 0}, 400, 5, camera);
    REQUIRE(trampling.at(300, 0) != nullptr);
    CHECK(trampling.at(300, 0)->pressed > 0.5f);
    CHECK(trampling.at(330, 30)->pressed > 0);
    REQUIRE(trampling.at(5, 5) != nullptr);
    CHECK(trampling.at(5, 5)->pressed == 1);
    CHECK(trampling.at(150, 0) == nullptr);
    Trampling endless(MemoryTag::General);
    endless.press({0, 0, 0}, std::numeric_limits<float>::infinity(), 5, camera);
    CHECK(endless.at(300, 0)->pressed == 1);
}
