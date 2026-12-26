// The Foliage plugin's materials (ADR 0183), FoliageToon and FoliagePbr, on
// one leaf: shaded as its ground, rounded, widened edge-on, lit through, and
// settled with distance.

#include "TestModels.h"
#include "Trampling.h"

#include <crucible/Camera.h>
#include <crucible/Ecs.h>
#include <crucible/MeshBatches.h>
#include <crucible/MeshInstance.h>
#include <crucible/Platform.h>
#include <crucible/Render.h>
#include <crucible/RenderCommands.h>
#include <crucible/Transform.h>
#include <crucible/Wind.h>

#include <doctest/doctest.h>
#include <slag/Slag.h>

#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstring>
#include <optional>
#include <thread>
#include <vector>

using namespace crucible;

namespace {

constexpr uint32_t width = 240, height = 160;
const assets::AssetId shaderId = test::idOf(51), materialId = test::idOf(52), leafId = test::idOf(53);

struct Leaf
{
    float across = 1; // meters
    float widen = 0, rounding = 0, translucency = 0, bend = 0;
    Vector4 farColor{1, 1, 1, 0};
    float farDistance = 1000;
    Vector3 ground{0, 1, 0};
    float turn = 0;
    Vector3 towardSun{0, 1, 0};
    float distance = 4; // the camera's, level with the leaf
    bool windy = false;
    float trample = 0;
    const foliage::Trampling* trampling = nullptr; // what's pressed around it
};

struct Seen
{
    int pixels = 0;            // the leaf's: black behind it
    float brightness = 0;      // their mean, 0 to 255
    float left = 0, right = 0; // each half's, by where the leaf is
    float redness = 0;         // red less green, their mean
    float middle = 0;          // its pixels' mean x
    float top = height;        // its highest pixel's y
};

// A leaf a meter high, its foot at the origin, facing -Z, its normals up as
// a tuft's are.
std::vector<uint8_t> leafModel(float across)
{
    const float x = across / 2;
    const float low[3] = {-x, 0, 0}, high[3] = {x, 1, 0};
    return test::meshModel({-x, 0, 0, -x, 1, 0, x, 1, 0, x, 0, 0}, {0, 32767, 0, 32767, 0, 32767, 0, 32767},
                           {0, 0x3c00, 0, 0, 0x3c00, 0, 0x3c00, 0x3c00}, {0, 1, 2, 0, 2, 3}, low, high,
                           {.remap = &materialId, .tangents = true});
}

Seen see(render::SurfaceHandle surface, const char* type, const Leaf& leaf)
{
    const test::TypeLayout layout = test::typeNamed(test::library[51], type);
    std::vector<uint8_t> values = layout.defaults;
    auto set = [&](const char* name, const auto& value) {
        std::memcpy(values.data() + layout.offsetOf(name), &value, sizeof(value));
    };
    set("widen", leaf.widen);
    set("rounding", leaf.rounding);
    set("translucency", leaf.translucency);
    set("bend", leaf.bend);
    set("flutter", 0.0f);
    set("trample", leaf.trample);
    set("color", Vector4{0.4f, 0.4f, 0.4f, 1});
    set("farColor", leaf.farColor);
    set("farDistance", leaf.farDistance);
    test::library[52] = test::materialFile(shaderId, layout.index, values, assets::AlphaMode::Opaque, true, {},
                                           assets::SpriteBlendMode::Alpha, 1.0f);
    test::library[53] = leafModel(leaf.across);

    const render::Camera camera{
        .projection = render::CameraProjection::Perspective, .fieldOfViewY = 0.6f, .nearPlane = 0.1f};
    REQUIRE(render::setSurfaceCamera(surface, {0, 0.5f, -leaf.distance}, {0, 0, 0, 1}, camera));
    Result<render::MeshHandle> model = render::acquireMesh(leafId);
    REQUIRE(model);
    const render::MeshPlacing placing = render::placing({.ground = normalize(leaf.ground), .turn = leaf.turn});
    Result<render::InstanceBlock> block = render::createInstanceBlock({&placing, 1});
    REQUIRE(block);
    render::MeshBatch batch{
        .model = model.value(), .block = block.value(), .count = 1, .boundsMin = {-1, 0, -1}, .boundsMax = {1, 1, 1}};
    struct Added
    {
        render::MeshBatch& batch;
        const foliage::Trampling* trampling;
    } added{batch, leaf.trampling};
    const render::MeshBatchSource source{.gather =
                                             [](render::MeshBatchGather& gather, void* user) {
                                                 Added& it = *static_cast<Added*>(user);
                                                 if (it.trampling != nullptr)
                                                 {
                                                     // Another source's come first: ours don't start at 0.
                                                     const uint32_t others[5] = {1, 2, 3, 4, 5};
                                                     CHECK(render::addBatchData(gather, others) == 0);
                                                     Vector<uint32_t> words{MemoryTag::General};
                                                     Vector<foliage::TrampledArea> areas{MemoryTag::General};
                                                     it.trampling->write(gather.camera, words, areas);
                                                     const uint32_t at = render::addBatchData(gather, words.span());
                                                     CHECK(at == 5);
                                                     it.batch.data.x = static_cast<float>(at + 1);
                                                 }
                                                 render::addMeshBatch(gather, it.batch);
                                             },
                                         .release = nullptr,
                                         .user = &added};
    render::addMeshBatchSource(source);
    Seen seen;
    {
        test::Scene scene;
        scene.sun(leaf.towardSun, {0.8f, 0.8f, 0.8f}, 1);
        scene.ambient({0.1f, 0.1f, 0.1f}, {0.1f, 0.1f, 0.1f});
        if (leaf.windy)
        {
            const ecs::ComponentId set[] = {ecs::componentIdOf<render::Wind>};
            const ecs::Entity wind = ecs::createEntity(*scene.world, set);
            *ecs::get<render::Wind>(*scene.world, wind) = {.direction = {1, 0, 0}, .speed = 5, .gusts = 0};
        }
        for (int i = 0;
             i < 1000 && (i < 4 || render::startMeshLoads(*scene.world) > 0 || render::drawStats().placed == 0); ++i)
        {
            scene.render(surface);
            std::this_thread::sleep_for(std::chrono::milliseconds(1));
        }
        for (int i = 0; i < 3; ++i)
        {
            scene.render(surface);
        }
        const std::vector<uint8_t> image = test::readPixels(surface, width, height);
        std::vector<int> xs;
        for (uint32_t i = 0; i < width * height; ++i)
        {
            if (image[i * 4] + image[i * 4 + 1] + image[i * 4 + 2] > 24)
            {
                xs.push_back(static_cast<int>(i % width));
                seen.middle += static_cast<float>(i % width);
                seen.top = std::min(seen.top, static_cast<float>(i / width));
            }
        }
        seen.pixels = static_cast<int>(xs.size());
        if (seen.pixels > 0)
        {
            seen.middle /= static_cast<float>(seen.pixels);
        }
        int lefts = 0, rights = 0;
        for (uint32_t i = 0; i < width * height; ++i)
        {
            const float b = image[i * 4], g = image[i * 4 + 1], r = image[i * 4 + 2]; // BGRA
            if (r + g + b <= 24)
            {
                continue;
            }
            const float value = (r + g + b) / 3;
            seen.brightness += value;
            seen.redness += r - g;
            const bool left = static_cast<float>(i % width) < seen.middle;
            (left ? seen.left : seen.right) += value;
            ++(left ? lefts : rights);
        }
        const auto all = static_cast<float>(std::max(seen.pixels, 1));
        seen.brightness /= all;
        seen.redness /= all;
        seen.left /= static_cast<float>(std::max(lefts, 1));
        seen.right /= static_cast<float>(std::max(rights, 1));
    }
    render::removeMeshBatchSource(source);
    render::destroyInstanceBlock(block.value());
    render::releaseMesh(model.value());
    render::stopDrawing(); // the material and model change with the next
    return seen;
}

} // namespace

TEST_SUITE("gpu")
{
    TEST_CASE("Foliage materials shade and widen a leaf on every backend")
    {
        scenes::registerTransforms();
        scenes::registerMeshInstance();
        render::registerCamera();
        render::registerLights();
        test::library[51] = test::readFile(CRUCIBLE_SHADER_DIR "/Foliage.crshader");
        assets::setAssetReader(reinterpret_cast<uint64_t>(&test::readTestAsset));
        REQUIRE(platform::initialize());
        for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
        {
            if (!slag::isBackendAvailable(backend) || !render::initialize(backend))
            {
                continue;
            }
            CAPTURE(static_cast<int>(backend));
            Result<render::SurfaceHandle> created = render::createOffscreenSurface(width, height);
            REQUIRE(created);
            const render::SurfaceHandle surface = created.value();
            for (const char* type : {"FoliageToon", "FoliagePbr"})
            {
                CAPTURE(type);
                const Seen plain = see(surface, type, {});
                CHECK(plain.pixels > 2000);

                // A hillside toward a low sun is brighter than one turned away.
                const Vector3 low{0.8f, 0.5f, 0};
                const Seen toward = see(surface, type, {.ground = {0.7f, 0.7f, 0}, .towardSun = low});
                const Seen away = see(surface, type, {.ground = {-0.7f, 0.7f, 0}, .towardSun = low});
                CHECK(toward.brightness > away.brightness * 1.2f);

                // Rounded, its side toward the sun is the brighter; flat, both alike.
                const Seen flat = see(surface, type, {.towardSun = low});
                const Seen round = see(surface, type, {.rounding = 1, .towardSun = low});
                CHECK(std::fabs(flat.right - flat.left) < 3);
                CHECK(round.right > round.left + 15);
                // Whichever side of it is seen.
                const Seen behind = see(surface, type, {.rounding = 1, .turn = 3.14159f, .towardSun = low});
                CHECK(behind.right > behind.left + 15);

                // Edge-on it vanishes, unless widened; from its face that changes nothing.
                const Seen thin = see(surface, type, {.across = 0.1f, .turn = 1.5707963f});
                const Seen widened = see(surface, type, {.across = 0.1f, .widen = 0.1f, .turn = 1.5707963f});
                CHECK(thin.pixels < 150);
                CHECK(widened.pixels > thin.pixels + 200);
                const Seen face = see(surface, type, {.across = 0.1f});
                const Seen faceWidened = see(surface, type, {.across = 0.1f, .widen = 0.1f});
                CHECK(std::abs(face.pixels - faceWidened.pixels) <= face.pixels / 20);

                // The sun behind it shines through; before it, there's nothing to.
                const Vector3 ahead{0, 0.25f, 1}, back{0, 0.25f, -1};
                const Seen dull = see(surface, type, {.towardSun = ahead});
                const Seen glowing = see(surface, type, {.translucency = 1, .towardSun = ahead});
                CHECK(glowing.brightness > dull.brightness + 30);
                CHECK(dull.brightness < 150); // no glare off a leaf seen level
                const Seen lit = see(surface, type, {.towardSun = back});
                const Seen litThrough = see(surface, type, {.translucency = 1, .towardSun = back});
                CHECK(std::fabs(lit.brightness - litThrough.brightness) < 2);

                // Settled past farDistance, it has farColor as far as its alpha; near, its own.
                const Leaf red{.farColor = {1, 0, 0, 1}, .farDistance = 3};
                Leaf near = red;
                near.farDistance = 60;
                Leaf half = red;
                half.farColor.w = 0.5f;
                CHECK(std::fabs(see(surface, type, near).redness) < 3);
                const float settled = see(surface, type, red).redness, halfway = see(surface, type, half).redness;
                CHECK(settled > 60);
                CHECK(halfway > 10);
                CHECK(halfway < settled - 10);

                // It leans with the wind, and its foot stays put.
                const Seen still = see(surface, type, {.across = 0.1f, .bend = 0.1f});
                const Seen blown = see(surface, type, {.across = 0.1f, .bend = 0.1f, .windy = true});
                CHECK(blown.middle > still.middle + 5);

                // Something walked by on its left: it lies to the right, as
                // far as its material lets it, its foot where it was.
                foliage::Trampling pressed{MemoryTag::General};
                pressed.press({-0.3f, 0, 0}, 1, 1, {});
                const Seen down = see(surface, type, {.across = 0.1f, .trample = 1, .trampling = &pressed});
                const Seen yielding = see(surface, type, {.across = 0.1f, .trample = 0.4f, .trampling = &pressed});
                const Seen stiff = see(surface, type, {.across = 0.1f, .trample = 0, .trampling = &pressed});
                CHECK(down.middle > still.middle + 10);
                CHECK(down.top > still.top + 20);
                CHECK(yielding.top > still.top + 1);
                CHECK(yielding.top < down.top - 5);
                CHECK(std::fabs(stiff.middle - still.middle) < 0.5f);
                CHECK(stiff.top == still.top);
                // Over a bridge, or in a cellar below, it's left alone.
                for (const float y : {3.0f, -3.0f})
                {
                    foliage::Trampling elsewhere{MemoryTag::General};
                    elsewhere.press({-0.3f, y, 0}, 1, 1, {});
                    CHECK(see(surface, type, {.across = 0.1f, .trample = 1, .trampling = &elsewhere}).top == still.top);
                }
            }
            render::destroySurface(surface);
            render::shutdown();
        }
        platform::shutdown();
        assets::setAssetReader(0);
        test::library.clear();
    }
}
