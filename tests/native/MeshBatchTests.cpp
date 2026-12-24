// Mesh batches (ADR 0183): drawn from a plugin's source, they give the same
// image as the same meshes drawn as entities, shadows included; they're
// culled whole, picked as their entity, and their blocks come and go.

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

#include <doctest/doctest.h>
#include <slag/Slag.h>

#include <algorithm>
#include <cmath>
#include <cstdlib>
#include <vector>

using namespace crucible;
using crucible::render::InstanceBlock;
using crucible::render::MeshBatch;
using crucible::render::MeshPlacing;
using crucible::scenes::LocalTransform;
using crucible::scenes::WorldTransform;

namespace {

// Adds whatever batches a test gives it.
struct TestSource
{
    std::vector<MeshBatch> batches;
    int gathered = 0;
    int released = 0;
    render::MeshBatchSource source{.gather =
                                       [](render::MeshBatchGather& gather, void* user) {
                                           auto& self = *static_cast<TestSource*>(user);
                                           ++self.gathered;
                                           for (const MeshBatch& batch : self.batches)
                                           {
                                               render::addMeshBatch(gather, batch);
                                           }
                                       },
                                   .release = [](void* user) { ++static_cast<TestSource*>(user)->released; },
                                   .user = this};

    TestSource()
    {
        render::addMeshBatchSource(source);
    }
    TestSource(const TestSource&) = delete;
    TestSource& operator=(const TestSource&) = delete;
    ~TestSource()
    {
        render::removeMeshBatchSource(source);
    }
};

// Where one copy stands, for both ways of drawing it.
struct Spot
{
    Vector3 position;
    Vector3 up;
    float turn;
    float scale;
};

const Spot spots[] = {
    {{-2.4f, 0.8f, 0}, {0, 1, 0}, 0, 1},
    {{-0.8f, 0.7f, 1}, {0, 1, 0}, 0.7f, 0.8f},
    {{0.9f, 0.9f, 0}, {0.6f, 0.8f, 0}, 2.1f, 1.1f},
    {{2.3f, 0.8f, 1}, {-0.3f, 0.7f, -0.648f}, -1.2f, 0.9f},
    {{0, 1.8f, 3}, {0, -1, 0}, 0.4f, 0.7f},
    {{-3, 1.7f, 3}, {0, 0, -1}, 1, 0.6f},
};

// The turn about +Y, then +Y tilted the shortest way onto `up`.
Quaternion rotationOf(const Spot& spot)
{
    const Vector3 y{0, 1, 0};
    const Vector3 up = normalize(spot.up);
    const Quaternion turn = Quaternion::fromAxisAngle(y, spot.turn);
    if (up.y > 0.9999f)
    {
        return turn;
    }
    const Vector3 axis = up.y < -0.9999f ? Vector3{1, 0, 0} : normalize(cross(y, up));
    return Quaternion::fromAxisAngle(axis, std::acos(std::clamp(up.y, -1.0f, 1.0f))) * turn;
}

ecs::Entity addCamera(test::Scene& scene)
{
    const ecs::ComponentId set[] = {ecs::componentIdOf<LocalTransform>, ecs::componentIdOf<WorldTransform>,
                                    ecs::componentIdOf<render::Camera>};
    const ecs::Entity camera = ecs::createEntity(*scene.world, set);
    *ecs::get<LocalTransform>(*scene.world,
                              camera) = {{0, 3, -7}, Quaternion::fromAxisAngle({1, 0, 0}, 0.3f), {1, 1, 1}};
    *ecs::get<render::Camera>(*scene.world, camera) = {
        .projection = render::CameraProjection::Perspective, .fieldOfViewY = 0.8f, .nearPlane = 0.1f};
    return camera;
}

// Pixels with a channel more than `tolerance` apart.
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

InstanceBlock blockOf(const std::vector<MeshPlacing>& placings)
{
    Result<InstanceBlock> block = render::createInstanceBlock(placings);
    REQUIRE(block);
    return block.value();
}

// Frames until the model can draw.
void waitForModel(test::Scene& scene, render::SurfaceHandle surface, render::MeshHandle model)
{
    for (int frame = 0; frame < 500 && !render::isMeshReady(model); ++frame)
    {
        scene.render(surface);
    }
    REQUIRE(render::isMeshReady(model));
}

template <class Body>
void onEveryBackend(Body&& body)
{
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
        body();
        render::shutdown();
    }
    platform::shutdown();
    assets::setAssetReader(0);
    test::library.clear();
}

} // namespace

TEST_CASE("A placing packs its up vector and random numbers and color")
{
    const MeshPlacing up = render::placing({.position = {1, 2, 3}, .turn = 0.5f, .scale = 2});
    CHECK(up.position.y == 2);
    CHECK(up.up == 0x7fff0000u);             // (0, 1)
    CHECK((up.turnGround & 0xffff) == 5215); // of 65536 a circle
    CHECK((up.turnGround >> 16) == 0xe7ff);  // the ground faces its up: 2047, 4094, 12 bits each
    CHECK((up.color >> 24) == 0xff);
    CHECK(up.scale == 2);
    CHECK(up.random == 0);
    CHECK((up.color & 0xffffff) == 0xffffff);
    const MeshPlacing other = render::placing({.up = {0, -1, 0}, .random = {1, 0.5f}, .color = {1, 0, 0}});
    CHECK(other.up == 0x80010000u); // (0, -1)
    CHECK(other.random == 0x8000ffffu);
    CHECK((other.color & 0xffffff) == 0x0000ff);
}

TEST_CASE("Instance blocks need the renderer")
{
    const MeshPlacing one = render::placing({});
    CHECK(render::createInstanceBlock({&one, 1}).status() == Status::Unsupported);
    render::destroyInstanceBlock({}); // none: ignored
}

TEST_SUITE("gpu")
{
    TEST_CASE("Mesh batches draw what the same entities do on every backend")
    {
        const assets::AssetId cube = test::idOf(21), ground = test::idOf(22), tested = test::idOf(23),
                              holes = test::idOf(24);
        onEveryBackend([&] {
            test::library[21] = test::cubeModel(false, {.baseColor = {0.9f, 0.5f, 0.2f, 1}});
            test::library[22] = test::quadModel({.baseColor = {0.6f, 0.7f, 0.6f, 1}});
            // Half its texels are cut away.
            test::library[24] = test::rowTexture({255, 255, 255, 255, 255, 255, 255, 0});
            test::library[23] =
                test::quadModel({.texture = &holes, .alphaMode = assets::AlphaMode::Mask, .doubleSided = true});
            constexpr uint32_t width = 320, height = 180;
            Result<render::SurfaceHandle> surface = render::createOffscreenSurface(width, height);
            REQUIRE(surface);
            for (const bool staging : {false, true})
            {
                CAPTURE(staging);
                render::forceStagingUploads(staging);
                for (const assets::AssetId& id : {cube, tested})
                {
                    CAPTURE(static_cast<int>(id.bytes[0]));
                    TestSource source;
                    test::Scene scene;
                    addCamera(scene);
                    const ecs::Entity sun = scene.sun({0.4f, 0.8f, -0.3f}, {1, 1, 1}, 1);
                    ecs::get<render::DirectionalLight>(*scene.world, sun)->castsShadows = true;
                    scene.ambient({0.22f, 0.24f, 0.3f}, {0.22f, 0.24f, 0.3f});
                    const ecs::Entity floor =
                        scene.quad(ground, {0, 0, 2}, 14, Quaternion::fromAxisAngle({1, 0, 0}, 1.5707963f));
                    Result<render::MeshHandle> model = render::acquireMesh(id);
                    REQUIRE(model);
                    waitForModel(scene, surface.value(), model.value());
                    scene.render(surface.value());
                    scene.render(surface.value());
                    const std::vector<uint8_t> empty = test::readPixels(surface.value(), width, height);

                    // As entities.
                    std::vector<ecs::Entity> entities;
                    std::vector<MeshPlacing> placings{render::placing({})}; // one before the run, not drawn
                    for (const Spot& spot : spots)
                    {
                        entities.push_back(scene.quad(id, spot.position, spot.scale, rotationOf(spot)));
                        placings.push_back(render::placing({.position = spot.position,
                                                            .up = normalize(spot.up),
                                                            .turn = spot.turn,
                                                            .scale = spot.scale}));
                    }
                    scene.render(surface.value());
                    scene.render(surface.value());
                    const std::vector<uint8_t> asEntities = test::readPixels(surface.value(), width, height);
                    CHECK(differing(asEntities, empty, 16) > 500);

                    // As one batch.
                    for (const ecs::Entity entity : entities)
                    {
                        ecs::destroyEntity(*scene.world, entity);
                    }
                    const InstanceBlock block = blockOf(placings);
                    source.batches = {{.model = model.value(),
                                       .block = block,
                                       .first = 1,
                                       .count = static_cast<uint32_t>(std::size(spots)),
                                       .boundsMin = {-4, 0, -1},
                                       .boundsMax = {4, 3, 4},
                                       .largestScale = 1.1f,
                                       .castsShadows = true,
                                       .entity = ecs::indexOf(floor)}};
                    scene.render(surface.value());
                    const std::vector<uint8_t> asBatch = test::readPixels(surface.value(), width, height);
                    CHECK(render::drawStats().placed == std::size(spots));
                    // A placing's up vector is 16 bits a component, so an edge
                    // may cross a sample here and there.
                    CHECK(differing(asBatch, asEntities, 2) <= static_cast<int>(width * height / 1000));

                    // Without shadows, only those go.
                    source.batches[0].castsShadows = false;
                    scene.render(surface.value());
                    const std::vector<uint8_t> unshadowed = test::readPixels(surface.value(), width, height);
                    CHECK(differing(unshadowed, asBatch, 16) > 60);
                    CHECK(render::drawStats().placed == std::size(spots));

                    // Out of view, or its block gone, nothing is drawn.
                    source.batches[0].boundsMin = {500, 0, 0};
                    source.batches[0].boundsMax = {501, 1, 1};
                    scene.render(surface.value());
                    CHECK(render::drawStats().placed == 0);
                    CHECK(differing(test::readPixels(surface.value(), width, height), empty, 2) == 0);
                    source.batches[0].boundsMin = {-4, 0, -1};
                    source.batches[0].boundsMax = {4, 3, 4};
                    render::destroyInstanceBlock(block);
                    render::destroyInstanceBlock(block); // again: ignored
                    scene.render(surface.value());
                    CHECK(render::drawStats().placed == 0);
                    CHECK(differing(test::readPixels(surface.value(), width, height), empty, 2) == 0);
                    source.batches.clear();
                    render::releaseMesh(model.value());
                }
            }
            render::forceStagingUploads(false);
            render::destroySurface(surface.value());
        });
    }

    TEST_CASE("A mesh batch shrinks its last copies as fewer are drawn")
    {
        const assets::AssetId cube = test::idOf(27);
        onEveryBackend([&] {
            test::library[27] = test::cubeModel(false, {.baseColor = {0.9f, 0.5f, 0.2f, 1}});
            constexpr uint32_t width = 320, height = 180;
            Result<render::SurfaceHandle> surface = render::createOffscreenSurface(width, height);
            REQUIRE(surface);
            TestSource source;
            {
                test::Scene scene;
                addCamera(scene);
                scene.defaultLighting();
                Result<render::MeshHandle> model = render::acquireMesh(cube);
                REQUIRE(model);
                waitForModel(scene, surface.value(), model.value());
                // The image of the first `count` spots, each at its share of
                // its size, or drawn at full size and shrunk by the batch.
                auto imageOf = [&](std::initializer_list<float> shares, float drawn, float over) {
                    std::vector<MeshPlacing> placings{render::placing({})}; // not drawn
                    size_t i = 0;
                    for (const float share : shares)
                    {
                        const Spot& spot = spots[i++];
                        placings.push_back(render::placing({.position = spot.position,
                                                            .up = normalize(spot.up),
                                                            .turn = spot.turn,
                                                            .scale = spot.scale * share}));
                    }
                    const InstanceBlock block = blockOf(placings);
                    source.batches = {{.model = model.value(),
                                       .block = block,
                                       .first = 1,
                                       .count = static_cast<uint32_t>(shares.size()),
                                       .boundsMin = {-4, 0, -1},
                                       .boundsMax = {4, 3, 4},
                                       .largestScale = 1.1f,
                                       .drawn = drawn,
                                       .shrinkOver = over}};
                    scene.render(surface.value());
                    source.batches.clear();
                    std::vector<uint8_t> image = test::readPixels(surface.value(), width, height);
                    render::destroyInstanceBlock(block);
                    return image;
                };
                // 4.5 drawn, shrinking over 2: the fourth is at 0.75, the fifth at 0.25.
                const std::vector<uint8_t> shrunk = imageOf({1, 1, 1, 1, 1}, 4.5f, 2);
                CHECK(differing(shrunk, imageOf({1, 1, 1, 0.75f, 0.25f}, 0, 0), 2) < 60);
                CHECK(differing(shrunk, imageOf({1, 1, 1, 1, 1}, 0, 0), 16) > 200);
                CHECK(differing(imageOf({1, 1, 1, 1, 1}, 7, 2), imageOf({1, 1, 1, 1, 1}, 0, 0), 2) == 0);
                render::releaseMesh(model.value());
            }
            render::destroySurface(surface.value());
        });
    }

    TEST_CASE("Mesh batches tint and pick as their entity and refuse blended materials")
    {
        const assets::AssetId white = test::idOf(25), glass = test::idOf(26);
        onEveryBackend([&] {
            test::library[25] = test::quadModel();
            test::library[26] = test::quadModel({.alphaMode = assets::AlphaMode::Blend});
            REQUIRE(render::addEditorSteps(0));
            constexpr uint32_t width = 128, height = 64;
            Result<render::SurfaceHandle> created = render::createOffscreenSurface(width, height);
            REQUIRE(created);
            const render::SurfaceHandle surface = created.value();
            TestSource source;
            {
                test::Scene scene;
                scene.defaultLighting();
                const render::Camera camera{
                    .projection = render::CameraProjection::Perspective, .fieldOfViewY = 0.8f, .nearPlane = 0.1f};
                REQUIRE(render::setSurfaceCamera(surface, {0, 0, -10}, {0, 0, 0, 1}, camera));
                const ecs::Entity owner = scene.quad(white, {0, 100, 0}); // out of view
                Result<render::MeshHandle> model = render::acquireMesh(white);
                Result<render::MeshHandle> blended = render::acquireMesh(glass);
                REQUIRE(model);
                REQUIRE(blended);
                waitForModel(scene, surface, model.value());
                waitForModel(scene, surface, blended.value());
                const InstanceBlock block =
                    blockOf({render::placing({.position = {-3, 0, 0}, .scale = 2, .color = {1, 0, 0}}),
                             render::placing({.position = {3, 0, 0}, .scale = 2, .color = {0, 0, 1}})});
                source.batches = {{.model = model.value(),
                                   .block = block,
                                   .count = 2,
                                   .boundsMin = {-4, -1, 0},
                                   .boundsMax = {4, 1, 0},
                                   .largestScale = 2,
                                   .entity = ecs::indexOf(owner)}};
                scene.render(surface);
                std::vector<uint8_t> pixels = test::readPixels(surface, width, height);
                const render::CameraOverride own{Matrix4x4::translation({0, 0, -10}), camera};
                const render::ViewConstants view = render::viewConstants(scene.world, width, height, 0, &own);
                const test::Bgra left = test::pixelOf(pixels, view, {-3, 0, 0});
                const test::Bgra right = test::pixelOf(pixels, view, {3, 0, 0});
                CHECK(left.r > 100);
                CHECK(left.b < left.r / 3);
                CHECK(right.b > 100);
                CHECK(right.r < right.b / 3);

                auto pick = [&] {
                    const Vector4 clip = transform(Vector4{-3, 0, 0, 1}, view.viewProjection);
                    const uint64_t asked = render::framesSubmitted(surface) + 1;
                    render::requestPick(surface, static_cast<uint32_t>((clip.x / clip.w + 1) * 0.5f * width),
                                        height / 2);
                    for (int frame = 0; frame < 8 && render::pickResult(surface).frame < asked; ++frame)
                    {
                        scene.render(surface);
                    }
                    (void)render::renderQueue()->waitIdle();
                    return render::pickResult(surface);
                };
                const render::PickResult picked = pick();
                CHECK(picked.hit);
                CHECK(picked.entity == owner);
                render::setSurfacePickExclusion(surface, {&owner, 1});
                CHECK_FALSE(pick().hit);
                render::setSurfacePickExclusion(surface, {});

                // A run past the block's end is skipped, and so is a blended material.
                source.batches[0].count = 3;
                scene.render(surface);
                CHECK(render::drawStats().placed == 0);
                source.batches[0].count = 2;
                source.batches[0].model = blended.value();
                scene.render(surface);
                pixels = test::readPixels(surface, width, height);
                CHECK(test::pixelOf(pixels, view, {-3, 0, 0}).r < 3);
                // The block is left for the renderer to free.
            }
            // The schedule outlives the renderer.
            for (const char* step : {"Grid", "Pick", "Overdraw", "SelectionOutline"})
            {
                REQUIRE(render::removeStep(0, step));
            }
            render::destroySurface(surface);
            render::shutdown();
            CHECK(source.released == 1);
            CHECK(source.gathered > 0);
        });
    }
}
