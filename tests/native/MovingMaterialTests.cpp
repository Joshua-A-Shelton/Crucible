// Materials that move their vertices (ADR 0183): moved the same in every
// pass, so what they draw is what a mesh standing there draws, shadow,
// outline, and picking included; culled by how far they move; and the wind.

#include "RenderInternal.h"
#include "TestModels.h"

#include <crucible/Camera.h>
#include <crucible/Ecs.h>
#include <crucible/MeshBatches.h>
#include <crucible/MeshInstance.h>
#include <crucible/Platform.h>
#include <crucible/Render.h>
#include <crucible/RenderCommands.h>
#include <crucible/Transform.h>
#include <crucible/Wind.h>
#include <crucible/WorldTime.h>

#include <doctest/doctest.h>
#include <slag/Slag.h>

#include <algorithm>
#include <chrono>
#include <cstdlib>
#include <cstring>
#include <thread>
#include <vector>

using namespace crucible;
using crucible::scenes::LocalTransform;

namespace {

constexpr uint32_t width = 320, height = 180;

const assets::AssetId shaderId = test::idOf(31), stillId = test::idOf(32), movedId = test::idOf(33),
                      stillModel = test::idOf(34), movedModel = test::idOf(35);

struct Moved
{
    Vector3 shift{};
    float sway = 0;
    Vector3 lean{};
    float spread = 0;
    float maxOffset = 0;
    uint32_t dark = 0; // a bool to the shader
    float brightness = 1;
    assets::AlphaMode alphaMode = assets::AlphaMode::Opaque;
    float outline = 0;
    Vector4 color{0.9f, 0.4f, 0.1f, 1};
};

std::vector<uint8_t> movedMaterial(const Moved& moved)
{
    const std::vector<uint8_t>& shader = test::library[31];
    const test::TypeLayout layout = test::typeNamed(shader, "Moved");
    std::vector<uint8_t> values = layout.defaults;
    auto set = [&](const char* name, const auto& value) {
        std::memcpy(values.data() + layout.offsetOf(name), &value, sizeof(value));
    };
    set("shift", moved.shift);
    set("sway", moved.sway);
    set("lean", moved.lean);
    set("spread", moved.spread);
    set("dark", moved.dark);
    set("brightness", moved.brightness);
    Vector4 color = moved.color;
    color.w = moved.alphaMode == assets::AlphaMode::Opaque ? 1.0f
              : moved.alphaMode == assets::AlphaMode::Mask ? 0.0f
                                                           : 0.5f;
    set("color", color);
    return test::materialFile(shaderId, layout.index, values, moved.alphaMode, true, {}, assets::SpriteBlendMode::Alpha,
                              moved.maxOffset, moved.outline);
}

// The two materials, on a cube each: one still, one moved.
void useMaterials(const Moved& still, const Moved& moved)
{
    test::library[32] = movedMaterial(still);
    test::library[33] = movedMaterial(moved);
    test::library[34] = test::cubeModel(false, {.remap = &stillId});
    test::library[35] = test::cubeModel(false, {.remap = &movedId});
}

int differing(const std::vector<uint8_t>& a, const std::vector<uint8_t>& b, int tolerance)
{
    int found = 0;
    for (size_t at = 0; at + 3 < a.size(); at += 4)
    {
        const int most =
            std::max({std::abs(a[at] - b[at]), std::abs(a[at + 1] - b[at + 1]), std::abs(a[at + 2] - b[at + 2])});
        found += most > tolerance ? 1 : 0;
    }
    return found;
}

template <class Body>
void onEveryBackend(Body&& body)
{
    scenes::registerTransforms();
    scenes::registerMeshInstance();
    render::registerCamera();
    render::registerLights();
    test::library[31] = test::readFile(CRUCIBLE_SHADER_DIR "/TestMovingMaterials.crshader");
    assets::setAssetReader(reinterpret_cast<uint64_t>(&test::readTestAsset));
    REQUIRE(platform::initialize());
    for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
    {
        if (!slag::isBackendAvailable(backend) || !render::initialize(backend))
        {
            continue;
        }
        CAPTURE(static_cast<int>(backend));
        Result<render::SurfaceHandle> surface = render::createOffscreenSurface(width, height);
        REQUIRE(surface);
        const render::Camera camera{
            .projection = render::CameraProjection::Perspective, .fieldOfViewY = 0.8f, .nearPlane = 0.1f};
        REQUIRE(
            render::setSurfaceCamera(surface.value(), {0, 3, -8}, Quaternion::fromAxisAngle({1, 0, 0}, 0.3f), camera));
        body(surface.value());
        render::destroySurface(surface.value());
        render::shutdown();
    }
    platform::shutdown();
    assets::setAssetReader(0);
    test::library.clear();
}

// A sun casting shadows on a floor.
void light(test::Scene& scene)
{
    const ecs::Entity sun = scene.sun({0.4f, 0.8f, -0.3f}, {1, 1, 1}, 1);
    ecs::get<render::DirectionalLight>(*scene.world, sun)->castsShadows = true;
    ecs::Entity floor = scene.quad(stillModel, {0, -0.5f, 2}, 1);
    ecs::get<LocalTransform>(*scene.world, floor)->scale = {14, 0.1f, 14};
}

std::vector<uint8_t> frame(test::Scene& scene, render::SurfaceHandle surface)
{
    for (int i = 0; i < 1000 && render::startMeshLoads(*scene.world) > 0; ++i)
    {
        scene.render(surface);
        std::this_thread::sleep_for(std::chrono::milliseconds(1));
    }
    REQUIRE(render::startMeshLoads(*scene.world) == 0);
    // Resolved, then both frame slots drawn.
    for (int i = 0; i < 4; ++i)
    {
        scene.render(surface);
    }
    return test::readPixels(surface, width, height);
}

} // namespace

TEST_SUITE("gpu")
{
    TEST_CASE("A moving material draws what a mesh standing there does on every backend")
    {
        onEveryBackend([](render::SurfaceHandle surface) {
            const Vector3 rest{-1.5f, 0.6f, 0}, shift{2.5f, 0.3f, 1};
            struct Case
            {
                assets::AlphaMode alphaMode;
                float outline;
            };
            for (const Case& c : {Case{assets::AlphaMode::Opaque, 0}, Case{assets::AlphaMode::Opaque, 3},
                                  Case{assets::AlphaMode::Mask, 0}, Case{assets::AlphaMode::Blend, 0}})
            {
                CAPTURE(static_cast<int>(c.alphaMode));
                CAPTURE(c.outline);
                useMaterials({.alphaMode = c.alphaMode, .outline = c.outline},
                             {.shift = shift, .maxOffset = 3, .alphaMode = c.alphaMode, .outline = c.outline});
                std::vector<uint8_t> images[3];
                for (int i = 0; i < 3; ++i)
                {
                    test::Scene scene;
                    light(scene);
                    if (i == 1)
                    {
                        scene.quad(stillModel, rest + shift);
                    }
                    if (i == 2)
                    {
                        scene.quad(movedModel, rest);
                    }
                    images[i] = frame(scene, surface);
                }
                render::stopDrawing(); // the materials change with the next case
                CHECK(differing(images[1], images[0], 16) > 300);
                CHECK(differing(images[2], images[1], 2) <= static_cast<int>(width * height / 2000));
            }
        });
    }

    TEST_CASE("A moving material is culled by how far it moves and picked where it is")
    {
        onEveryBackend([](render::SurfaceHandle surface) {
            REQUIRE(render::addEditorSteps(0));
            useMaterials({}, {.shift = {-60, 0, 0}, .maxOffset = 60});
            {
                test::Scene scene;
                light(scene);
                const ecs::Entity entity = scene.quad(movedModel, {60, 0.6f, 0}, 2); // at rest, far out of view
                (void)frame(scene, surface);
                CHECK(render::drawStats().visible == 2);
                const render::CameraOverride own{
                    Matrix4x4::rotation(Quaternion::fromAxisAngle({1, 0, 0}, 0.3f)) *
                        Matrix4x4::translation({0, 3, -8}),
                    {.projection = render::CameraProjection::Perspective, .fieldOfViewY = 0.8f, .nearPlane = 0.1f}};
                const render::ViewConstants view = render::viewConstants(scene.world, width, height, 0, &own);
                const Vector4 clip = transform(Vector4{0, 0.6f, 0, 1}, view.viewProjection);
                const uint64_t asked = render::framesSubmitted(surface) + 1;
                render::requestPick(surface, static_cast<uint32_t>((clip.x / clip.w + 1) * 0.5f * width),
                                    static_cast<uint32_t>((1 - clip.y / clip.w) * 0.5f * height));
                for (int i = 0; i < 8 && render::pickResult(surface).frame < asked; ++i)
                {
                    scene.render(surface);
                }
                (void)render::renderQueue()->waitIdle();
                CHECK(render::pickResult(surface).hit);
                CHECK(render::pickResult(surface).entity == entity);
            }
            render::stopDrawing();
            // Saying it moves less than it does hides it.
            useMaterials({}, {.shift = {-60, 0, 0}, .maxOffset = 1});
            {
                test::Scene scene;
                light(scene);
                scene.quad(movedModel, {60, 0.6f, 0}, 2);
                (void)frame(scene, surface);
                CHECK(render::drawStats().visible == 1);
            }
            for (const char* step : {"Grid", "Pick", "Overdraw", "SelectionOutline"})
            {
                REQUIRE(render::removeStep(0, step)); // the schedule outlives the renderer
            }
        });
    }

    TEST_CASE("Moving materials read the wind and their height and their batch's data")
    {
        onEveryBackend([](render::SurfaceHandle surface) {
            const Vector3 rest{-1, 0.6f, 0};
            // A still cube moved by hand against the same moved by `moved`.
            auto matches = [&](const Moved& moved, Vector3 by, bool withWind) {
                useMaterials({}, moved);
                std::vector<uint8_t> images[2];
                for (int i = 0; i < 2; ++i)
                {
                    test::Scene scene;
                    light(scene);
                    const ecs::ComponentId set[] = {ecs::componentIdOf<render::Wind>};
                    if (withWind)
                    {
                        const ecs::Entity wind = ecs::createEntity(*scene.world, set);
                        *ecs::get<render::Wind>(*scene.world, wind) = {
                            .direction = {0, 0, 10}, .speed = 2, .gusts = 0, .gustLength = 5};
                    }
                    scene.quad(i == 0 ? stillModel : movedModel, i == 0 ? rest + by : rest);
                    images[i] = frame(scene, surface);
                }
                render::stopDrawing();
                return differing(images[0], images[1], 2) <= static_cast<int>(width * height / 2000);
            };
            // The wind's velocity: its direction at any length, times its speed.
            CHECK(matches({.sway = 1, .maxOffset = 2}, {0, 0, 2}, true));
            CHECK(matches({.sway = 1, .maxOffset = 2}, {0, 0, 0}, false)); // calm
            CHECK_FALSE(matches({.sway = 1, .maxOffset = 2}, {0, 0, 0}, true));
            // Gusts, as simulated things feel them: windStrength() is the
            // shader's windAt(), here with the time held.
            {
                useMaterials({}, {.sway = 1, .maxOffset = 4});
                for (const Vector3 place : {Vector3{-1, 0.6f, 0}, Vector3{0.7f, 0.6f, 1.2f}})
                {
                    std::vector<uint8_t> images[2];
                    float strength = 0;
                    for (int i = 0; i < 2; ++i)
                    {
                        test::Scene scene;
                        light(scene);
                        const ecs::ComponentId set[] = {ecs::componentIdOf<render::Wind>};
                        const ecs::Entity wind = ecs::createEntity(*scene.world, set);
                        *ecs::get<render::Wind>(*scene.world, wind) = {
                            .direction = {0, 0, 1}, .speed = 1, .gusts = 1, .gustLength = 3};
                        render::advanceWorldTime(*scene.world, 0);
                        const render::BlowingWind blowing = render::blowingWind(*scene.world);
                        strength = render::windStrength(blowing, place);
                        scene.quad(i == 0 ? stillModel : movedModel,
                                   i == 0 ? place + blowing.velocity * strength : place);
                        images[i] = frame(scene, surface);
                    }
                    render::stopDrawing();
                    CHECK(std::abs(strength - 1) > 0.02f);
                    CHECK(differing(images[0], images[1], 2) <= static_cast<int>(width * height / 2000));
                }
            }
            // Height above the origin: leaning by it turns a cube into a
            // sheared one, whose middle stays put.
            CHECK_FALSE(matches({.lean = {1, 0, 0}, .maxOffset = 1}, {0, 0, 0}, false));

            // A batch's data, and each of its instances' own random numbers.
            useMaterials({}, {.spread = 4, .maxOffset = 4});
            Result<render::MeshHandle> model = render::acquireMesh(movedModel);
            REQUIRE(model);
            struct Batch
            {
                render::MeshBatch batch;
            } given{};
            const render::MeshBatchSource source{
                .gather = [](render::MeshBatchGather& gather,
                             void* user) { render::addMeshBatch(gather, static_cast<Batch*>(user)->batch); },
                .release = nullptr,
                .user = &given};
            {
                std::vector<uint8_t> images[2];
                {
                    test::Scene scene;
                    light(scene);
                    scene.quad(stillModel, {2, 1.6f, 0});
                    images[0] = frame(scene, surface);
                }
                // At rest at x = -1: +2 by its data, +1 by random (0.75 of 4, less half).
                const render::MeshPlacing placing = render::placing({.position = {-1, 0.6f, 0}, .random = {0.75f, 0}});
                Result<render::InstanceBlock> block = render::createInstanceBlock({&placing, 1});
                REQUIRE(block);
                given.batch = {.model = model.value(),
                               .block = block.value(),
                               .count = 1,
                               .boundsMin = {-1.5f, 0.1f, -0.5f},
                               .boundsMax = {-0.5f, 1.1f, 0.5f},
                               .castsShadows = true,
                               .data = {1, 0.5f, 0, 2}};
                render::addMeshBatchSource(source);
                test::Scene scene;
                light(scene);
                images[1] = frame(scene, surface);
                CHECK(render::drawStats().placed == 1);
                render::removeMeshBatchSource(source);
                render::destroyInstanceBlock(block.value());
                CHECK(differing(images[0], images[1], 2) <= static_cast<int>(width * height / 1000));
            }
            render::releaseMesh(model.value());
            render::stopDrawing();
        });
    }

    TEST_CASE("A material reads its bools and what follows them on every backend")
    {
        onEveryBackend([](render::SurfaceHandle surface) {
            std::vector<uint8_t> images[4];
            const Vector4 color{0.8f, 0.8f, 0.8f, 1};
            const Moved looks[4] = {{.color = color},
                                    {.dark = 1, .color = color},
                                    {.brightness = 0.25f, .color = color}, // as dark
                                    {.brightness = 0.5f, .color = color}};
            for (int i = 0; i < 4; ++i)
            {
                useMaterials({}, looks[i]);
                {
                    test::Scene scene;
                    light(scene);
                    scene.quad(movedModel, {0, 0.6f, 0});
                    images[i] = frame(scene, surface);
                }
                render::stopDrawing();
            }
            CHECK(differing(images[0], images[1], 16) > 300);
            CHECK(differing(images[1], images[2], 1) == 0);
            CHECK(differing(images[1], images[3], 8) > 300);
        });
    }

    TEST_CASE("A lamp's shadow of a swaying mesh stays at rest")
    {
        onEveryBackend([](render::SurfaceHandle surface) {
            // Its shadow map is kept until something moves, so it's drawn
            // without the wind rather than freezing one moment of it.
            useMaterials({}, {.sway = 1, .maxOffset = 3});
            test::Scene scene;
            const ecs::Entity floor = scene.quad(stillModel, {0, -0.5f, 2}, 1);
            ecs::get<LocalTransform>(*scene.world, floor)->scale = {14, 0.1f, 14};
            scene.quad(movedModel, {0, 0.6f, 0});
            const ecs::ComponentId lampSet[] = {ecs::componentIdOf<LocalTransform>,
                                                ecs::componentIdOf<scenes::WorldTransform>,
                                                ecs::componentIdOf<render::SpotLight>};
            const ecs::Entity lamp = ecs::createEntity(*scene.world, lampSet);
            *ecs::get<LocalTransform>(*scene.world,
                                      lamp) = {{0, 8, 0}, Quaternion::fromAxisAngle({1, 0, 0}, 1.5707963f), {1, 1, 1}};
            render::SpotLight& spot = *ecs::get<render::SpotLight>(*scene.world, lamp);
            spot.color = {1, 1, 1};
            spot.intensity = 200;
            spot.range = 20;
            spot.innerConeAngle = 1.2f;
            spot.outerConeAngle = 1.4f;
            spot.castsShadows = true;
            const ecs::ComponentId windSet[] = {ecs::componentIdOf<render::Wind>};
            const ecs::Entity wind = ecs::createEntity(*scene.world, windSet);
            *ecs::get<render::Wind>(*scene.world,
                                    wind) = {.direction = {1, 0, 0}, .speed = 2.5f, .gusts = 0, .gustLength = 5};
            const std::vector<uint8_t> pixels = frame(scene, surface);
            const render::CameraOverride own{
                Matrix4x4::rotation(Quaternion::fromAxisAngle({1, 0, 0}, 0.3f)) * Matrix4x4::translation({0, 3, -8}),
                {.projection = render::CameraProjection::Perspective, .fieldOfViewY = 0.8f, .nearPlane = 0.1f}};
            const render::ViewConstants view = render::viewConstants(scene.world, width, height, 0, &own);
            const test::Bgra under = test::pixelOf(pixels, view, {0, -0.45f, 0});
            const test::Bgra beside = test::pixelOf(pixels, view, {-1.5f, -0.45f, 0});
            CHECK(beside.r > under.r + 40);
            render::stopDrawing();
        });
    }

    TEST_CASE("Several winds blow as one and a world's time can be held")
    {
        render::registerLights();
        ecs::World* world = ecs::createWorld();
        const ecs::ComponentId set[] = {ecs::componentIdOf<render::Wind>};
        auto add = [&](const render::Wind& wind) {
            const ecs::Entity entity = ecs::createEntity(*world, set);
            *ecs::get<render::Wind>(*world, entity) = wind;
            return entity;
        };
        CHECK(render::blowingWind(*world).velocity.x == 0);
        // Together, at any length of direction: across each other, between.
        add({.direction = {2, 0, 0}, .speed = 3, .gusts = 1, .gustLength = 10});
        const ecs::Entity other = add({.direction = {0, 0, 1}, .speed = 1, .gusts = 0, .gustLength = 2});
        render::BlowingWind wind = render::blowingWind(*world);
        CHECK(wind.velocity.x == doctest::Approx(3));
        CHECK(wind.velocity.z == doctest::Approx(1));
        CHECK(wind.gusts == doctest::Approx(0.75)); // 3 parts to 1
        CHECK(wind.gustLength == doctest::Approx(8));
        // Against each other they cancel, a second later.
        *ecs::get<render::Wind>(*world, other) = {.direction = {-1, 0, 0}, .speed = 3, .gusts = 1, .gustLength = 10};
        render::advanceWorldTime(*world, 0);
        const double then = render::worldTime(*world);
        CHECK(render::worldTime(*world) == then); // held
        for (int i = 0; i < 180; ++i)
        {
            render::advanceWorldTime(*world, 1.0 / 60);
            wind = render::blowingWind(*world);
        }
        CHECK(render::worldTime(*world) == doctest::Approx(then + 3));
        CHECK(std::abs(wind.velocity.x) < 0.01f);
        // Held, the gusts are too.
        CHECK(render::blowingWind(*world).travel.y == wind.travel.y);
        render::releaseWorldTime(*world);
        CHECK(render::worldTime(*world) >= then + 2.99); // on from there
        ecs::destroyWorld(world);
    }

    TEST_CASE("The wind's gusts travel with it and don't jump when it changes")
    {
        onEveryBackend([](render::SurfaceHandle) {
            render::LightState* lights = render::createLightState(0);
            test::Scene scene;
            const ecs::ComponentId set[] = {ecs::componentIdOf<render::Wind>};
            const ecs::Entity entity = ecs::createEntity(*scene.world, set);
            render::Wind& wind = *ecs::get<render::Wind>(*scene.world, entity);
            wind = {.direction = {2, 0, 0}, .speed = 6, .gusts = 5, .gustLength = 3};
            render::ShadowRequests shadows;
            auto at = [&](float time) {
                render::ViewConstants view = render::viewConstants(scene.world, width, height, time);
                render::gatherLights(*lights, scene.world, 0, view, shadows);
                return view;
            };
            (void)at(10);
            const float start = at(10).windTravel.x;
            render::ViewConstants view = at(11);
            CHECK(view.wind.x == doctest::Approx(6));
            CHECK(view.windGusts == 1); // no further than still to twice
            CHECK(view.windTravel.x - start == doctest::Approx(2));
            ecs::get<render::Wind>(*scene.world, entity)->speed = 60;
            CHECK(at(11).windTravel.x == doctest::Approx(view.windTravel.x)); // the same moment, the same place
            // The wind itself turns, rises, and changes its gusts without a
            // jump, starting gently, and gets there.
            const float before = view.windTravel.x;
            ecs::get<render::Wind>(*scene.world, entity)->direction = {0, 0, 1};
            ecs::get<render::Wind>(*scene.world, entity)->gusts = 0;
            ecs::get<render::Wind>(*scene.world, entity)->gustLength = 6;
            float step = 0;
            for (int i = 1; i <= 120; ++i)
            {
                const render::ViewConstants next = at(11 + static_cast<float>(i) / 60);
                const Vector3 change = next.wind - view.wind;
                step = std::max(step, std::sqrt(dot(change, change)));
                if (i == 1)
                {
                    CHECK(step < 0.5f); // of the 60.3 there are to go
                }
                CHECK(std::abs(next.windGusts - view.windGusts) < 0.03f);
                CHECK(std::abs(next.windGustLength - view.windGustLength) < 0.1f);
                view = next;
            }
            CHECK(step < 2);
            CHECK(view.wind.z == doctest::Approx(60).epsilon(0.01));
            CHECK(view.wind.x == doctest::Approx(0).epsilon(0.1));
            CHECK(view.windGusts < 0.01f);
            CHECK(view.windGustLength == doctest::Approx(6).epsilon(0.01));
            CHECK(view.windTravel.x - before < 1);
            for (int second = 14; second < 120; ++second)
            {
                view = at(static_cast<float>(second));
                CHECK(view.windTravel.x >= 0);
                CHECK(view.windTravel.x < 256);
                CHECK(view.windTravel.y >= 0);
                CHECK(view.windTravel.y < 256);
            }
            ecs::get<render::Wind>(*scene.world, entity)->direction = {};
            CHECK(std::abs(at(130).wind.z) < 0.001f);
            ecs::destroyEntity(*scene.world, entity);
            view = at(131);
            CHECK(view.wind.z == 0);
            CHECK(view.windGustLength > 0); // divided by
            render::destroyLightState(lights);
        });
    }
}
