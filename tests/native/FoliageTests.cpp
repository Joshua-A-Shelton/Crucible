// The Foliage plugin (ADR 0183): where a tile's plants stand, which is all
// arithmetic, and the grounds drawn around a camera, on every backend.

#include "Foliage.h"
#include "FoliageFile.h"
#include "Ground.h"
#include "Plants.h"
#include "RenderInternal.h"
#include "TestModels.h"

#include <crucible/AssetLoads.h>
#include <crucible/Camera.h>
#include <crucible/Jobs.h>
#include <crucible/MeshBatches.h>
#include <crucible/Platform.h>
#include <crucible/WorldTime.h>

#include <slag/Slag.h>

#include <algorithm>
#include <chrono>
#include <cmath>
#include <set>
#include <string>
#include <thread>
#include <tuple>

using namespace crucible;
using namespace crucible::foliage;
using render::MeshPlacing;
using scenes::LocalTransform;
using scenes::WorldTransform;

namespace {

FoliageLayer grassLayer(uint8_t model = 0)
{
    FoliageLayer layer{};
    layer.model = test::idOf(model);
    layer.density = 4;
    layer.minScale = 0.8f;
    layer.maxScale = 1.2f;
    layer.maxSlope = 45;
    std::fill(layer.colorA, layer.colorA + 3, 1.0f);
    std::fill(layer.colorB, layer.colorB + 3, 1.0f);
    layer.viewDistance = 24;
    layer.clumpSize = 2;
    return layer;
}

std::vector<uint8_t> foliageFile(std::vector<FoliageLayer> layers, const std::vector<std::string>& names)
{
    std::vector<char> text;
    for (size_t i = 0; i < layers.size(); ++i)
    {
        layers[i].nameOffset = static_cast<uint32_t>(text.size());
        layers[i].nameLength = static_cast<uint32_t>(names[i].size());
        text.insert(text.end(), names[i].begin(), names[i].end());
    }
    binary::Writer* writer = binary::createWriter(foliageFileKind, foliageFileVersion);
    test::addSection(writer, binary::tag("LAYR"), layers);
    test::addSection(writer, binary::tag("NAME"), text);
    return test::fileBytes(writer);
}

std::vector<uint8_t> densityFile(const DensityInfo& info, const std::string& name, const std::vector<uint8_t>& texels)
{
    binary::Writer* writer = binary::createWriter(densityFileKind, densityFileVersion);
    test::addSection(writer, binary::tag("INFO"), std::vector<DensityInfo>{info});
    test::addSection(writer, binary::tag("LAYR"), std::vector<DensityLayer>{{0, static_cast<uint32_t>(name.size())}});
    test::addSection(writer, binary::tag("NAME"), std::vector<char>(name.begin(), name.end()));
    test::addSection(writer, binary::tag("TEXL"), texels);
    return test::fileBytes(writer);
}

// Level ground, 64 m square, middle at the origin.
void levelGround(MeshGround& ground, float height = 0)
{
    const Vector3 points[] = {{-32, height, -32}, {-32, height, 32}, {32, height, 32}, {32, height, -32}};
    const uint32_t corners[] = {0, 1, 2, 0, 2, 3};
    ground.build(points, corners);
}

struct Placed
{
    Vector<MeshPlacing> placings{MemoryTag::General};
    Vector<LayerRun> runs{MemoryTag::General};
};

Placed place(const LayerSet& set, const DensityMap* density, const MeshGround& ground, int x, int z,
             const Matrix4x4& world = Matrix4x4::identity())
{
    Placed placed;
    placeTile(set, density, ground, groundFrame(world), x, z, placed.placings, placed.runs);
    return placed;
}

LayerSet setOf(const std::vector<FoliageLayer>& layers, const std::vector<std::string>& names)
{
    LayerSet set(MemoryTag::General);
    REQUIRE(set.read(foliageFile(layers, names)));
    return set;
}

// The up vector a placing packs, as the shader reads it.
Vector3 upOf(const MeshPlacing& placing)
{
    const float x = static_cast<float>(static_cast<int16_t>(placing.up & 0xffff)) / 32767;
    const float y = static_cast<float>(static_cast<int16_t>(placing.up >> 16)) / 32767;
    Vector3 up{x, y, 1 - std::fabs(x) - std::fabs(y)};
    if (up.z < 0)
    {
        up = {(1 - std::fabs(y)) * (x >= 0 ? 1.0f : -1.0f), (1 - std::fabs(x)) * (y >= 0 ? 1.0f : -1.0f), up.z};
    }
    return normalize(up);
}

} // namespace

TEST_CASE("A mesh ground answers with its topmost surface")
{
    MeshGround ground(MemoryTag::General);
    // A floor at 0, and over half of it a slope from 2 to 4.
    const Vector3 points[] = {{0, 0, 0}, {0, 0, 10}, {10, 0, 10}, {10, 0, 0},
                              {0, 2, 0}, {0, 2, 10}, {5, 4, 10},  {5, 4, 0}};
    const uint32_t corners[] = {0, 1, 2, 0, 2, 3, 4, 6, 5, 4, 7, 6}; // the slope's faces turned down: still ground
    ground.build(points, corners);
    SurfacePoint point{};
    REQUIRE(ground.surfaceAt(7.5f, 5, point));
    CHECK(point.height == doctest::Approx(0));
    REQUIRE(ground.surfaceAt(2.5f, 5, point));
    CHECK(point.height == doctest::Approx(3));
    CHECK(normalize(point.normal).y == doctest::Approx(std::cos(std::atan(0.4f))));
    CHECK_FALSE(ground.surfaceAt(-0.1f, 5, point));
    CHECK_FALSE(ground.surfaceAt(5, 10.1f, point));
    // Every point of it is on some triangle, their shared edges included.
    int missed = 0;
    for (int i = 0; i <= 100; ++i)
    {
        for (int j = 0; j <= 100; ++j)
        {
            missed += ground.surfaceAt(static_cast<float>(i) * 0.1f, static_cast<float>(j) * 0.1f, point) ? 0 : 1;
        }
    }
    CHECK(missed == 0);
}

TEST_CASE("A tile's plants are the same every time and spread to its density")
{
    MeshGround ground(MemoryTag::General);
    levelGround(ground, 1.5f);
    const LayerSet set = setOf({grassLayer()}, {"Grass"});
    const Placed one = place(set, nullptr, ground, 1, -2), again = place(set, nullptr, ground, 1, -2);
    REQUIRE(one.runs.size() == 1);
    CHECK(one.placings.size() == 256); // 64 square meters, 4 to each
    REQUIRE(one.placings.size() == again.placings.size());
    CHECK(std::memcmp(one.placings.data(), again.placings.data(), one.placings.size() * sizeof(MeshPlacing)) == 0);
    for (const MeshPlacing& plant : one.placings)
    {
        CHECK(plant.position.y == 1.5f);
        CHECK(plant.position.x >= 7.5f); // a place's middle is in the tile
        CHECK(plant.position.x <= 16.5f);
        CHECK(plant.scale >= 0.8f);
        CHECK(plant.scale <= 1.2f);
        CHECK(upOf(plant).y > 0.9999f);
    }
    // The first quarter of them, as drawn far away, are all over the tile:
    // some in each of its four corners.
    int corners[4] = {};
    for (size_t i = 0; i < one.placings.size() / 4; ++i)
    {
        const Vector3 p = one.placings[i].position;
        ++corners[(p.x > 12 ? 1 : 0) + (p.z > -12 ? 2 : 0)];
    }
    for (const int count : corners)
    {
        CHECK(count > 6);
    }
    // Every tile's together: no plant twice, none missing between tiles.
    std::set<std::tuple<float, float>> all;
    for (int x = -4; x < 4; ++x)
    {
        for (int z = -4; z < 4; ++z)
        {
            for (const MeshPlacing& plant : place(set, nullptr, ground, x, z).placings)
            {
                CHECK(all.insert({plant.position.x, plant.position.z}).second);
            }
        }
    }
    CHECK(all.size() == 64 * 64 * 4);
}

TEST_CASE("A layer's plants keep their places when the layers are reordered")
{
    MeshGround ground(MemoryTag::General);
    levelGround(ground);
    const Placed first = place(setOf({grassLayer(), grassLayer()}, {"Grass", "Flowers"}), nullptr, ground, 0, 0);
    const Placed second = place(setOf({grassLayer(), grassLayer()}, {"Flowers", "Grass"}), nullptr, ground, 0, 0);
    REQUIRE(first.runs.size() == 2);
    REQUIRE(second.runs[1].count == first.runs[0].count);
    CHECK(std::memcmp(&first.placings[first.runs[0].first], &second.placings[second.runs[1].first],
                      first.runs[0].count * sizeof(MeshPlacing)) == 0);
    // And two layers' aren't on top of each other.
    CHECK(first.placings[0].position.x != first.placings[first.runs[1].first].position.x);
}

TEST_CASE("Plants grow as densely as the map says and only where it does")
{
    MeshGround ground(MemoryTag::General);
    levelGround(ground);
    const LayerSet set = setOf({grassLayer(), grassLayer()}, {"Grass", "Flowers"});
    // Over x from 0 to 8, z from 0 to 16: full in the first 8 m, half in the next.
    const DensityInfo info{0, 0, 0.5f, 16, 32, 1};
    std::vector<uint8_t> texels(16 * 32, 255);
    std::fill(texels.begin() + 16 * 16, texels.end(), uint8_t{128});
    DensityMap map(MemoryTag::General);
    REQUIRE(map.read(densityFile(info, "Grass", texels)));
    CHECK(map.at(0, 4, 2) == 1);
    CHECK(map.at(0, 4, 12) == doctest::Approx(128 / 255.0));
    CHECK(map.at(0, 4, 8) == doctest::Approx((255 + 128) / 510.0)); // halfway between two texels
    CHECK(map.at(0, 8.1f, 4) == 0);
    const Placed full = place(set, &map, ground, 0, 0), half = place(set, &map, ground, 0, 1),
                 outside = place(set, &map, ground, 1, 0);
    CHECK(full.runs[0].count > 245); // the last row of texels blends into the next
    CHECK(half.runs[0].count > 100);
    CHECK(half.runs[0].count < 156);
    CHECK(outside.runs[0].count == 0);
    CHECK(full.runs[1].count == 0); // Flowers aren't in the map
    // Thinner leaves the rest where they were.
    const Placed whole = place(set, nullptr, ground, 0, 1);
    std::set<std::tuple<float, float>> before;
    for (uint32_t i = 0; i < whole.runs[0].count; ++i)
    {
        before.insert({whole.placings[i].position.x, whole.placings[i].position.z});
    }
    for (uint32_t i = 0; i < half.runs[0].count; ++i)
    {
        CHECK(before.contains({half.placings[i].position.x, half.placings[i].position.z}));
    }
}

TEST_CASE("Steep ground is bare and plants follow a slope only when asked")
{
    MeshGround ground(MemoryTag::General);
    // Rising 1 in 1 along x: 45 degrees.
    const Vector3 points[] = {{0, 0, 0}, {0, 0, 8}, {8, 8, 8}, {8, 8, 0}};
    const uint32_t corners[] = {0, 1, 2, 0, 2, 3};
    ground.build(points, corners);
    FoliageLayer gentle = grassLayer(), upright = grassLayer(), leaning = grassLayer();
    gentle.maxSlope = 40;
    upright.maxSlope = leaning.maxSlope = 50;
    leaning.followSlope = 1;
    const Placed placed = place(setOf({gentle, upright, leaning}, {"a", "b", "c"}), nullptr, ground, 0, 0);
    CHECK(placed.runs[0].count == 0);
    REQUIRE(placed.runs[1].count > 200);
    REQUIRE(placed.runs[2].count > 200);
    CHECK(upOf(placed.placings[placed.runs[1].first]).y > 0.9999f);
    const Vector3 up = upOf(placed.placings[placed.runs[2].first]);
    CHECK(up.x == doctest::Approx(-std::sqrt(0.5f)).epsilon(0.001));
    CHECK(up.y == doctest::Approx(std::sqrt(0.5f)).epsilon(0.001));
    // Turned over with its entity, the slope is a ceiling: bare.
    const Placed over = place(setOf({upright}, {"b"}), nullptr, ground, 0, 0, Matrix4x4::rotationX(3.14159265f));
    CHECK(over.runs[0].count == 0);
    // Flattened by its entity's scale, it's gentle: 1 in 4.
    const Placed flat = place(setOf({gentle}, {"a"}), nullptr, ground, 0, 0, Matrix4x4::scale({1, 0.25f, 1}));
    CHECK(flat.runs[0].count > 200);
}

TEST_CASE("Plants move with their ground and keep their density under its scale")
{
    MeshGround ground(MemoryTag::General);
    levelGround(ground);
    const LayerSet set = setOf({grassLayer()}, {"Grass"});
    const Matrix4x4 moved = Matrix4x4::rotationY(0.6f) * Matrix4x4::translation({100, 5, -40});
    const Placed still = place(set, nullptr, ground, 0, 0), there = place(set, nullptr, ground, 0, 0, moved);
    REQUIRE(still.placings.size() == there.placings.size());
    for (size_t i = 0; i < still.placings.size(); ++i)
    {
        const Vector3 expected = transformPoint(still.placings[i].position, moved);
        CHECK(length(expected - there.placings[i].position) < 1e-3f);
    }
    // Twice as wide: a tile is still 8 m of the world, as many plants in it.
    const Placed wide = place(set, nullptr, ground, 0, 0, Matrix4x4::scale({2, 2, 2}));
    CHECK(wide.placings.size() == still.placings.size());
    CHECK(wide.runs[0].boundsMax.x < 8.6f);
    float x = 0, z = 0;
    REQUIRE(onPlan(groundFrame(Matrix4x4::scale({2, 2, 2}) * moved), transformPoint({6, 1, -3}, moved), x, z));
    CHECK(x == doctest::Approx(6));
    CHECK(z == doctest::Approx(-3));
    CHECK_FALSE(onPlan(groundFrame(Matrix4x4::scale({1, 0, 1})), {1, 2, 3}, x, z));
}

TEST_CASE("A clump's plants share its height and color and lean")
{
    MeshGround ground(MemoryTag::General);
    levelGround(ground);
    FoliageLayer own = grassLayer(), together = grassLayer();
    own.density = together.density = 16;
    own.clumpSize = together.clumpSize = 4;
    together.clumpHeight = together.clumpColor = together.clumpTurn = together.clumpLean = 1;
    std::fill(own.colorA, own.colorA + 3, 0.0f);
    std::fill(together.colorA, together.colorA + 3, 0.0f);
    // How much a plant differs from its nearest neighbor.
    auto differences = [&](const FoliageLayer& layer) {
        const Placed placed = place(setOf({layer}, {"Grass"}), nullptr, ground, 0, 0);
        double scale = 0, color = 0, lean = 0;
        for (size_t i = 0; i < placed.placings.size(); ++i)
        {
            size_t nearest = i;
            float best = INFINITY;
            for (size_t j = 0; j < placed.placings.size(); ++j)
            {
                const Vector3 apart = placed.placings[i].position - placed.placings[j].position;
                if (j != i && dot(apart, apart) < best)
                {
                    best = dot(apart, apart);
                    nearest = j;
                }
            }
            const MeshPlacing &a = placed.placings[i], &b = placed.placings[nearest];
            scale += std::fabs(a.scale - b.scale);
            color += std::abs(static_cast<int>(a.color & 0xff) - static_cast<int>(b.color & 0xff));
            lean += upOf(a).y;
        }
        const auto count = static_cast<double>(placed.placings.size());
        return std::tuple{scale / count, color / count, lean / count};
    };
    const auto [ownScale, ownColor, ownUp] = differences(own);
    const auto [scale, color, up] = differences(together);
    CHECK(ownScale > 0.1); // of 0.4: strangers
    CHECK(scale < ownScale / 4);
    CHECK(color < ownColor / 4);
    CHECK(ownUp > 0.9999);
    CHECK(up < 0.98); // leaning
    CHECK(up > 0.8);
}

TEST_CASE("Layers thin out smoothly with distance")
{
    CHECK(keptAt(0, 60) == 1);
    CHECK(keptAt(20, 60) == 1);
    CHECK(keptAt(40, 60) == doctest::Approx(0.5));
    CHECK(keptAt(60, 60) == 0);
    CHECK(keptAt(100, 60) == 0);
}

TEST_CASE("Damaged foliage files are refused")
{
    LayerSet set(MemoryTag::General);
    CHECK_FALSE(set.read({}));
    FoliageLayer none = grassLayer();
    none.density = 0;
    CHECK_FALSE(set.read(foliageFile({none}, {"Grass"})));
    DensityMap map(MemoryTag::General);
    CHECK_FALSE(map.read(foliageFile({grassLayer()}, {"Grass"})));
    CHECK_FALSE(map.read(densityFile({0, 0, 0.5f, 4, 4, 1}, "Grass", std::vector<uint8_t>(15)))); // one short
    MeshGround ground(MemoryTag::General);
    CHECK_FALSE(ground.read({}, 0));
    CHECK_FALSE(ground.read(test::quadModel(), 1)); // it has one mesh
    CHECK(ground.read(test::quadModel(), 0));
}

TEST_CASE("A ray finds the nearest ground")
{
    MeshGround level(MemoryTag::General);
    levelGround(level, 2);
    float distance = 0;
    REQUIRE(level.raycast({3, 12, 4}, {0, -1, 0}, distance)); // straight down
    CHECK(distance == doctest::Approx(10));
    REQUIRE(level.raycast({-40, 12, 0}, {2, -1, 0}, distance)); // from outside, slanting
    CHECK(distance == doctest::Approx(10));
    REQUIRE(level.raycast({0, -3, 0}, {0, 1, 0}, distance)); // from under it
    CHECK(distance == doctest::Approx(5));
    CHECK_FALSE(level.raycast({0, 12, 0}, {0, 1, 0}, distance));   // away
    CHECK_FALSE(level.raycast({40, 12, 0}, {0, -1, 0}, distance)); // past its edge
    CHECK_FALSE(level.raycast({0, 12, 0}, {0, 0, 0}, distance));
    CHECK_FALSE(MeshGround(MemoryTag::General).raycast({0, 1, 0}, {0, -1, 0}, distance));

    // A bumpy grid: every ray lands where the surface is, whichever cells it
    // crosses, and nothing nearer was missed.
    constexpr uint32_t side = 40;
    std::vector<Vector3> points;
    std::vector<uint32_t> corners;
    for (uint32_t z = 0; z <= side; ++z)
    {
        for (uint32_t x = 0; x <= side; ++x)
        {
            const float px = static_cast<float>(x) - 20, pz = static_cast<float>(z) - 20;
            points.push_back({px, 2 * std::sin(px * 0.7f) * std::cos(pz * 0.5f), pz});
            if (x < side && z < side)
            {
                const uint32_t at = z * (side + 1) + x;
                corners.insert(corners.end(), {at, at + side + 1, at + side + 2, at, at + side + 2, at + 1});
            }
        }
    }
    MeshGround hills(MemoryTag::General);
    hills.build(points, corners);
    for (int i = 0; i < 200; ++i)
    {
        const float way = static_cast<float>(i) * 0.37f;
        const Vector3 from{std::cos(way) * 25, 6, std::sin(way) * 25};
        const Vector3 to{std::sin(way * 3) * 15, 0, std::cos(way * 5) * 15};
        const Vector3 direction = to - from;
        REQUIRE(hills.raycast(from, direction, distance));
        const Vector3 hit = from + direction * distance;
        SurfacePoint surface{};
        REQUIRE(hills.surfaceAt(hit.x, hit.z, surface));
        CHECK(surface.height == doctest::Approx(hit.y).epsilon(0.01));
        for (int step = 0; step < 100; ++step)
        {
            const Vector3 before = from + direction * (distance * static_cast<float>(step) / 101);
            if (hills.surfaceAt(before.x, before.z, surface))
            {
                CHECK(surface.height < before.y + 1e-3f);
            }
        }
    }
}

TEST_CASE("Painting replaces part of a density map")
{
    DensityMap map(MemoryTag::General);
    REQUIRE(map.read(densityFile({0, 0, 1, 4, 3, 1}, "Grass", std::vector<uint8_t>(12, 255))));
    const uint8_t two[] = {0, 51};
    CHECK(map.write(layerKey("Grass"), 1, 1, 2, 1, two));
    CHECK(map.at(0, 1.5f, 1.5f) == 0);
    CHECK(map.at(0, 2.5f, 1.5f) == doctest::Approx(0.2));
    CHECK(map.at(0, 3.5f, 1.5f) == 1);
    // A layer it hasn't is added, empty but for what's painted.
    CHECK(map.write(layerKey("Flowers"), 3, 2, 1, 1, std::span(two).last(1)));
    CHECK(map.info.layerCount == 2);
    CHECK(map.layerOf(layerKey("Flowers")) == 1);
    CHECK(map.at(1, 3.5f, 2.5f) == doctest::Approx(0.2));
    CHECK(map.at(1, 0.5f, 0.5f) == 0);
    CHECK(map.at(0, 0.5f, 0.5f) == 1);
    CHECK_FALSE(map.write(layerKey("Grass"), 3, 0, 2, 1, two)); // past the edge
    CHECK_FALSE(map.write(layerKey("Grass"), 0, 0, 1, 1, two)); // too many
}

TEST_SUITE("gpu")
{
    TEST_CASE("Ground cover grows around the camera on every backend")
    {
        const assets::AssetId floor = test::idOf(41), meadow = test::idOf(43), map = test::idOf(44);
        scenes::registerTransforms();
        scenes::registerMeshInstance();
        render::registerCamera();
        render::registerLights();
        assets::setAssetReader(reinterpret_cast<uint64_t>(&test::readTestAsset));
        REQUIRE(platform::initialize());
        for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
        {
            if (!slag::isBackendAvailable(backend) || !render::initialize(backend))
            {
                continue;
            }
            CAPTURE(static_cast<int>(backend));
            startFoliage();
            // A quad facing up, 1 m square, scaled to 400: 50 tiles across.
            const float low[3] = {-0.5f, 0, -0.5f}, high[3] = {0.5f, 0, 0.5f};
            test::library[41] = test::meshModel({-0.5f, 0, -0.5f, -0.5f, 0, 0.5f, 0.5f, 0, 0.5f, 0.5f, 0, -0.5f},
                                                {0, 32767, 0, 32767, 0, 32767, 0, 32767}, std::vector<uint16_t>(8),
                                                {0, 1, 2, 0, 2, 3}, low, high, {.baseColor = {0, 0, 0, 1}});
            test::library[42] = test::cubeModel(false, {.baseColor = {1, 1, 1, 1}});
            FoliageLayer layer = grassLayer(42);
            layer.density = 1;
            layer.minScale = layer.maxScale = 0.3f;
            test::library[43] = foliageFile({layer}, {"Grass"});
            constexpr uint32_t width = 160, height = 90;
            Result<render::SurfaceHandle> created = render::createOffscreenSurface(width, height);
            REQUIRE(created);
            const render::SurfaceHandle surface = created.value();
            const render::Camera camera{
                .projection = render::CameraProjection::Perspective, .fieldOfViewY = 1.0f, .nearPlane = 0.1f};
            const Quaternion down = Quaternion::fromAxisAngle({1, 0, 0}, 0.5f);
            {
                test::Scene scene;
                scene.defaultLighting();
                const ecs::Entity ground = scene.quad(floor, {0, 0, 0}, 400);
                ecs::addComponent(*scene.world, ground, ecs::componentIdOf<GroundCover>);
                auto cover = [&] {
                    return ecs::get<GroundCover>(*scene.world, ground);
                };
                REQUIRE(render::setSurfaceCamera(surface, {0, 3, 0}, down, camera));
                auto settle = [&] {
                    for (int frame = 0; frame < 400; ++frame)
                    {
                        scene.render(surface);
                        if (frame > 40 && foliageStats().building == 0 && assets::pendingLoads() == 0)
                        {
                            break;
                        }
                    }
                };
                settle();
                CHECK(foliageStats().tiles == 0); // nothing named yet
                CHECK(render::drawStats().placed == 0);
                const std::vector<uint8_t> bare = test::readPixels(surface, width, height);

                cover()->foliage = meadow;
                settle();
                const FoliageStats grown = foliageStats();
                CHECK(grown.tiles > 30); // a circle of 24 m
                CHECK(grown.tiles < 80);
                CHECK(grown.plants == grown.tiles * 64);
                CHECK(render::drawStats().placed > 100);
                CHECK(render::drawStats().placed < grown.plants / 2); // culled by tile, and thinned
                std::vector<uint8_t> grass = test::readPixels(surface, width, height);
                int changed = 0;
                for (size_t i = 0; i < grass.size(); i += 4)
                {
                    changed += std::abs(grass[i] - bare[i]) > 24 ? 1 : 0;
                }
                CHECK(changed > 300);

                // Walked through, they're pressed near it, and stand again
                // once it's gone.
                CHECK(foliageStats().trampled == 0);
                const ecs::ComponentId walks[] = {ecs::componentIdOf<Trampler>, ecs::componentIdOf<LocalTransform>,
                                                  ecs::componentIdOf<WorldTransform>};
                const ecs::Entity walker = ecs::createEntity(*scene.world, walks);
                *ecs::get<Trampler>(*scene.world, walker) = {.radius = 1, .recovery = 0.05f};
                *ecs::get<LocalTransform>(*scene.world, walker) = {.position = {0, 0, 6}};
                scene.render(surface);
                CHECK(foliageStats().trampled >= 1);
                CHECK(foliageStats().trampled <= 4);
                ecs::get<LocalTransform>(*scene.world, walker)->position = {0, 0, 1000};
                scene.render(surface);
                std::this_thread::sleep_for(std::chrono::milliseconds(80));
                scene.render(surface);
                CHECK(foliageStats().trampled == 0);

                // Fast, the whole way is pressed; put somewhere, or far
                // too fast, only where it lands.
                auto dash = [&](float seconds, bool teleports) {
                    *ecs::get<Trampler>(*scene.world, walker) = {.radius = 0.5f, .recovery = 100};
                    REQUIRE(scenes::teleport(*scene.world, walker, Vector3{-12, 0, 6}));
                    render::advanceWorldTime(*scene.world, 1000);
                    scene.render(surface);
                    if (teleports)
                    {
                        REQUIRE(scenes::teleport(*scene.world, walker, Vector3{12, 0, 6}));
                    }
                    else
                    {
                        ecs::get<LocalTransform>(*scene.world, walker)->position = {12, 0, 6};
                    }
                    render::advanceWorldTime(*scene.world, seconds);
                    scene.render(surface);
                    return foliageStats().trampled;
                };
                CHECK(dash(0.1f, false) >= 7); // 240 m/s, over patches of 4 m
                CHECK(dash(0.1f, true) <= 4);
                CHECK(dash(0.07f, false) <= 4); // 343 m/s
                ecs::destroyEntity(*scene.world, walker);
                render::advanceWorldTime(*scene.world, 1000);
                scene.render(surface);
                render::releaseWorldTime(*scene.world);
                CHECK(foliageStats().trampled == 0);

                // Standing still, nothing is placed again; walking on, tiles
                // come, and the ones left behind go.
                scene.render(surface);
                CHECK(foliageStats().tiles == grown.tiles);
                for (int step = 0; step <= 60; ++step)
                {
                    REQUIRE(render::setSurfaceCamera(surface, {static_cast<float>(step), 3, 0}, down, camera));
                    scene.render(surface);
                }
                for (int frame = 0; frame < 200; ++frame)
                {
                    scene.render(surface);
                }
                CHECK(foliageStats().building == 0);
                CHECK(foliageStats().tiles > 30);
                CHECK(foliageStats().tiles < 80);
                CHECK(render::drawStats().placed > 100);

                // A map that's empty but for one spot.
                std::vector<uint8_t> texels(100 * 100);
                for (int z = 45; z < 55; ++z)
                {
                    std::fill_n(texels.begin() + z * 100 + 60, 10, uint8_t{255}); // x from 40 to 80, z from -20 to 20
                }
                test::library[44] = densityFile({-0.5f, -0.5f, 0.01f, 100, 100, 1}, "Grass", texels);
                cover()->density = map;
                settle();
                CHECK(foliageStats().plants > 500);
                CHECK(foliageStats().plants < 1700); // of 1600 square meters
                // Read again once it's reimported.
                test::library[44] =
                    densityFile({-0.5f, -0.5f, 0.01f, 100, 100, 1}, "Grass", std::vector<uint8_t>(texels.size()));
                CHECK(reloadFoliage(map));
                CHECK_FALSE(reloadFoliage(test::idOf(99)));
                settle();
                CHECK(foliageStats().plants == 0);
                CHECK(foliageStats().tiles > 30);
                CHECK(render::drawStats().placed == 0);

                // Painted where it's loaded: only the tiles it reaches are
                // placed again.
                const uint32_t kept = foliageStats().tiles;
                const std::vector<uint8_t> full(10 * 10, 255);
                CHECK(paintDensity(map, "Grass", {60, 45, 10, 10}, full));
                scene.render(surface);
                CHECK(foliageStats().tiles == kept); // none dropped meanwhile
                CHECK(foliageStats().building > 0);
                CHECK(foliageStats().building <= 42);
                settle();
                CHECK(foliageStats().tiles == kept);
                CHECK(foliageStats().plants > 500);
                CHECK(foliageStats().plants < 1700);
                CHECK_FALSE(paintDensity(map, "Grass", {95, 95, 10, 10}, full));
                CHECK_FALSE(paintDensity(test::idOf(99), "Grass", {0, 0, 10, 10}, full));
                // Every frame of a stroke, the plants follow it.
                for (int frame = 0; frame < 60; ++frame)
                {
                    CHECK(paintDensity(map, "Grass", {60, 45, 10, 10},
                                       std::vector<uint8_t>(100, frame < 30 ? uint8_t{255} : uint8_t{0})));
                    scene.render(surface);
                }
                CHECK(foliageStats().plants < 500);
                settle();
                CHECK(foliageStats().plants == 0);
                // What the brush asks of the ground.
                CHECK(groundSurface(floor, 0).ready == 1);
                CHECK(groundSurface(floor, 0).max.x == doctest::Approx(0.5));
                CHECK(groundUnder(floor, 0, {0.25f, 1, 0}, {0, -0.5f, 0}).distance == doctest::Approx(2));
                CHECK(groundUnder(floor, 0, {2, 1, 0}, {0, -1, 0}).hit == 0);
                CHECK(groundAt(floor, 0, 0.1f, 0.2f).hit == 1);
                CHECK(groundAt(floor, 0, 0.6f, 0.2f).hit == 0);

                // Without its component, nothing's kept.
                cover()->density = {};
                settle();
                CHECK(foliageStats().plants > 500);
                ecs::removeComponent(*scene.world, ground, ecs::componentIdOf<GroundCover>);
                scene.render(surface);
                CHECK(foliageStats().tiles == 0);
                CHECK(render::drawStats().placed == 0);
            }
            render::destroySurface(surface);
            render::shutdown(); // while the plugin still has its caches
            stopFoliage();
        }
        platform::shutdown();
        assets::setAssetReader(0);
        test::library.clear();
    }
}
