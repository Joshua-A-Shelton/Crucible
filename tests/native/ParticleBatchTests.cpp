// Particle batches (ADR 0185): a plugin's quads give the same image as the
// same blended meshes, one draw a batch, sorted among them; they face as they
// should, and tell their material about themselves. With them, light a
// surface adds, and softEdge, on meshes too.

#include "RenderInternal.h"
#include "TestModels.h"

#include <crucible/Camera.h>
#include <crucible/Ecs.h>
#include <crucible/ParticleBatches.h>
#include <crucible/Platform.h>
#include <crucible/Render.h>
#include <crucible/Transform.h>

#include <doctest/doctest.h>
#include <slag/Slag.h>

#include <algorithm>
#include <cmath>
#include <cstring>
#include <vector>

using namespace crucible;
using crucible::render::ParticleBatch;
using crucible::render::ParticleFacing;
using crucible::render::ParticleQuad;
using crucible::render::particleQuad;
using crucible::scenes::LocalTransform;
using crucible::scenes::WorldTransform;
using crucible::test::Bgra;

namespace {

constexpr uint32_t width = 256, height = 128;
constexpr Quaternion upright{0, 0, 0, 1};

struct Batch
{
    std::vector<ParticleQuad> quads;
    ParticleBatch batch;
    Vector3 at; // sorted by its view depth
};

struct TestSource
{
    std::vector<Batch> batches;
    int gathered = 0;
    int released = 0;
    render::ParticleBatchSource source{.gather =
                                           [](render::ParticleBatchGather& gather, void* user) {
                                               auto& self = *static_cast<TestSource*>(user);
                                               ++self.gathered;
                                               for (Batch& batch : self.batches)
                                               {
                                                   batch.batch.quads = batch.quads;
                                                   batch.batch.depth = render::viewDepth(gather, batch.at);
                                                   render::addParticleBatch(gather, batch.batch);
                                               }
                                           },
                                       .release = [](void* user) { ++static_cast<TestSource*>(user)->released; },
                                       .user = this};

    TestSource()
    {
        render::addParticleBatchSource(source);
    }
    TestSource(const TestSource&) = delete;
    TestSource& operator=(const TestSource&) = delete;
    ~TestSource()
    {
        render::removeParticleBatchSource(source);
    }

    Batch& add(render::MaterialHandle material, std::vector<ParticleQuad> quads, Vector3 at = {},
               ParticleFacing facing = ParticleFacing::Camera)
    {
        batches.push_back({std::move(quads),
                           {.material = material, .facing = facing, .boundsMin = {-9, -9, -9}, .boundsMax = {9, 9, 9}},
                           at});
        return batches.back();
    }
};

struct Look
{
    Vector4 color{1, 1, 1, 1};
    float additive = 0;
    float soft = 0;
    uint32_t show = 0;
};

// Materials 20 and up, and quads with them 40 and up.
struct Looks
{
    std::vector<uint8_t> shader = test::readFile(CRUCIBLE_SHADER_DIR "/TestParticles.crshader");
    test::TypeLayout puff = test::typeNamed(shader, "Puff");
    uint8_t next = 0;

    Looks()
    {
        test::library[7] = shader;
    }

    uint8_t add(const Look& look, assets::AlphaMode alphaMode = assets::AlphaMode::Blend, const char* type = "Puff",
                float outline = 0)
    {
        const test::TypeLayout layout = test::typeNamed(shader, type);
        std::vector<uint8_t> values = layout.defaults;
        auto set = [&](const char* name, const auto& value) {
            std::memcpy(values.data() + layout.offsetOf(name), &value, sizeof(value));
        };
        set("color", look.color);
        if (std::string_view(type) == "Puff")
        {
            set("additive", look.additive);
            set("soft", look.soft);
            set("show", look.show);
        }
        const uint8_t i = next++;
        test::library[20 + i] =
            test::materialFile(test::idOf(7), layout.index, values, alphaMode, false, {}, {}, 0, outline);
        const assets::AssetId material = test::idOf(20 + i);
        test::library[40 + i] = test::quadModel({.remap = &material});
        return i;
    }
    static assets::AssetId model(uint8_t look)
    {
        return test::idOf(40 + look);
    }
    static render::MaterialHandle acquire(uint8_t look)
    {
        Result<render::MaterialHandle> material = render::acquireMaterial(test::idOf(20 + look));
        REQUIRE(material);
        return material.value();
    }
};

// Looking along +Z from 10 m, unless turned.
void addCamera(test::Scene& scene, Vector3 position = {0, 0, -10}, Quaternion rotation = upright,
               bool orthographic = false)
{
    const ecs::ComponentId set[] = {ecs::componentIdOf<LocalTransform>, ecs::componentIdOf<WorldTransform>,
                                    ecs::componentIdOf<render::Camera>};
    const ecs::Entity camera = ecs::createEntity(*scene.world, set);
    *ecs::get<LocalTransform>(*scene.world, camera) = {position, rotation, {1, 1, 1}};
    render::Camera& lens = *ecs::get<render::Camera>(*scene.world, camera);
    lens = {.projection = render::CameraProjection::Perspective, .fieldOfViewY = 0.9f, .nearPlane = 0.1f};
    if (orthographic)
    {
        lens.projection = render::CameraProjection::Orthographic;
        lens.orthographicHeight = 10;
        lens.farPlane = 100;
    }
}

struct Picture
{
    std::vector<uint8_t> pixels;
    render::ViewConstants view;

    Bgra at(Vector3 position) const
    {
        return test::pixelOf(pixels, view, position);
    }
};

Picture draw(test::Scene& scene, render::SurfaceHandle surface)
{
    for (int frame = 0; frame < 3; ++frame)
    {
        scene.render(surface);
    }
    return {test::readPixels(surface, width, height), render::viewConstants(scene.world, width, height, 0)};
}

// Pixels with a channel more than `tolerance` apart.
int differing(const Picture& a, const Picture& b, int tolerance)
{
    int found = 0;
    for (size_t at = 0; at + 3 < a.pixels.size(); at += 4)
    {
        int most = 0;
        for (size_t c = 0; c < 3; ++c)
        {
            most = std::max(most, std::abs(a.pixels[at + c] - b.pixels[at + c]));
        }
        found += most > tolerance ? 1 : 0;
    }
    return found;
}

int litPixels(const Picture& picture)
{
    int lit = 0;
    for (size_t at = 0; at + 3 < picture.pixels.size(); at += 4)
    {
        lit += picture.pixels[at] + picture.pixels[at + 1] + picture.pixels[at + 2] > 30 ? 1 : 0;
    }
    return lit;
}

// Undone: a byte on screen as the linear value it was drawn with, for those
// the tonemapper leaves alone but for its offset (0.04).
float linearOf(uint8_t byte)
{
    const float c = static_cast<float>(byte) / 255.0f;
    return c <= 0.04045f ? c / 12.92f : std::pow((c + 0.055f) / 1.055f, 2.4f);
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
        Result<render::SurfaceHandle> surface = render::createOffscreenSurface(width, height);
        REQUIRE(surface);
        body(surface.value());
        render::destroySurface(surface.value());
        render::shutdown();
    }
    platform::shutdown();
    assets::setAssetReader(0);
    test::library.clear();
}

} // namespace

TEST_CASE("A particle's numbers survive being packed")
{
    for (float value : {0.0f, 0.001f, 0.03f, 0.5f, 1.0f, 1.7f, 12.34f, 1000.0f, 60000.0f})
    {
        CAPTURE(value);
        const uint32_t half = render::detail::positiveHalf(value);
        const float back = half == 0 ? 0
                                     : std::ldexp(1.0f + static_cast<float>(half & 0x3ff) / 1024.0f,
                                                  static_cast<int>(half >> 10) - 15);
        CHECK(back == doctest::Approx(value).epsilon(0.0006));
    }
    CHECK(render::detail::positiveHalf(-1) == 0);
    CHECK(render::detail::positiveHalf(1e9f) == 0x7bff);
    const ParticleQuad quad = particleQuad({.turn = -1.57079633f, .frame = 3.25f, .age = 1, .random = 0.5f});
    CHECK((quad.turnFrame & 0xffff) == 49152);
    CHECK((quad.turnFrame >> 24) == 3);
    CHECK(((quad.turnFrame >> 16) & 0xff) == 64);
    CHECK((quad.ageRandom & 0xffff) == 65535);
    CHECK(quad.color == 0xffffffff);
}

TEST_SUITE("gpu")
{
    TEST_CASE("Particle batches give the image blended meshes do")
    {
        Looks looks;
        const uint8_t red = looks.add({.color = {0.6f, 0.1f, 0.1f, 0.6f}}),
                      green = looks.add({.color = {0.1f, 0.6f, 0.1f, 0.6f}}),
                      solid = looks.add({.color = {0.5f, 0.5f, 0.6f, 1}}, assets::AlphaMode::Opaque);
        onEveryBackend([&](render::SurfaceHandle surface) {
            for (bool orthographic : {false, true})
            {
                CAPTURE(orthographic);
                const Quaternion turned =
                    Quaternion::fromAxisAngle({0, 1, 0}, 0.2f) * Quaternion::fromAxisAngle({1, 0, 0}, 0.15f);
                const Vector3 eye{-2, 1.5f, -9};
                // Red in front of green, then behind it, and through a solid one.
                const Vector3 spots[] = {{-1.5f, 0, 1}, {-1, 0.3f, 2}, {1.4f, 0, 2}, {1, 0.4f, 1}, {3, 0.2f, 0}};
                test::Scene meshes;
                addCamera(meshes, eye, turned, orthographic);
                meshes.quad(looks.model(solid), {3, 0, 0}, 1.5f);
                for (size_t i = 0; i < std::size(spots); ++i)
                {
                    meshes.quad(looks.model(i % 2 == 0 ? red : green), spots[i], 1.6f, turned);
                }
                const Picture expected = draw(meshes, surface);

                TestSource source;
                test::Scene scene;
                addCamera(scene, eye, turned, orthographic);
                scene.quad(looks.model(solid), {3, 0, 0}, 1.5f);
                const render::MaterialHandle materials[] = {looks.acquire(red), looks.acquire(green)};
                for (size_t i = 0; i < std::size(spots); ++i)
                {
                    // One of them still a mesh, sorted with the batches.
                    if (i == 1)
                    {
                        scene.quad(looks.model(green), spots[i], 1.6f, turned);
                        continue;
                    }
                    source.add(materials[i % 2], {particleQuad({.position = spots[i], .size = {1.6f, 1.6f}})},
                               spots[i]);
                }
                const Picture batches = draw(scene, surface);
                CHECK(source.gathered == 3);
                CHECK(render::drawStats().particles == 4);
                CHECK(litPixels(expected) > 1500);
                CHECK(differing(expected, batches, 2) < 12); // edges
                for (render::MaterialHandle material : materials)
                {
                    render::releaseMaterial(material);
                }
            }
        });
    }

    TEST_CASE("Particles face as their batch says")
    {
        Looks looks;
        const uint8_t plain = looks.add({.color = {0.5f, 0.5f, 0.5f, 1}}), normals = looks.add({.show = 4}),
                      ups = looks.add({.show = 5});
        onEveryBackend([&](render::SurfaceHandle surface) {
            TestSource source;
            const render::MaterialHandle gray = looks.acquire(plain), normal = looks.acquire(normals),
                                         up = looks.acquire(ups);
            // The width and height, in meters, of what's drawn around the origin.
            auto extent = [](const Picture& picture) {
                Vector2 lo{1e9f, 1e9f}, hi{-1e9f, -1e9f};
                for (uint32_t y = 0; y < height; ++y)
                {
                    for (uint32_t x = 0; x < width; ++x)
                    {
                        if (picture.pixels[(y * width + x) * 4] > 60)
                        {
                            lo = {std::min(lo.x, static_cast<float>(x)), std::min(lo.y, static_cast<float>(y))};
                            hi = {std::max(hi.x, x + 1.0f), std::max(hi.y, y + 1.0f)};
                        }
                    }
                }
                const float meters = 10.0f / height; // the camera's height
                return Vector2{(hi.x - lo.x) * meters, (hi.y - lo.y) * meters};
            };
            auto shown = [&](render::MaterialHandle material, const render::ParticleQuadDesc& desc,
                             ParticleFacing facing, Quaternion turned = upright) {
                source.batches.clear();
                source.add(material, {particleQuad(desc)}, {}, facing);
                test::Scene scene;
                addCamera(scene, rotate(Vector3{0, 0, -10}, turned), turned, true);
                return draw(scene, surface);
            };
            auto direction = [](Bgra pixel) {
                auto back = [](uint8_t byte) {
                    return (linearOf(byte) + 0.04f - 0.35f) * 4;
                };
                return Vector3{back(pixel.r), back(pixel.g), back(pixel.b)};
            };
            auto near = [](Vector3 a, Vector3 b) {
                CAPTURE(a.x);
                CAPTURE(a.y);
                CAPTURE(a.z);
                CHECK(length(a - b) < 0.2f);
            };
            const float half = 0.7853982f;

            SUBCASE("The camera, turned about its view")
            {
                Vector2 seen = extent(shown(gray, {.size = {4, 1}}, ParticleFacing::Camera));
                CHECK(seen.x == doctest::Approx(4).epsilon(0.05));
                CHECK(seen.y == doctest::Approx(1).epsilon(0.1));
                seen = extent(shown(gray, {.size = {4, 1}, .turn = 2 * half}, ParticleFacing::Camera,
                                    Quaternion::fromAxisAngle({0, 1, 0}, 1)));
                CHECK(seen.x == doctest::Approx(1).epsilon(0.1));
                CHECK(seen.y == doctest::Approx(4).epsilon(0.05));
                // An eighth of a turn clockwise: a tall one leans right.
                const Picture leaning = shown(gray, {.size = {0.5f, 4}, .turn = half}, ParticleFacing::Camera);
                CHECK(leaning.at({1, 1, 0}).g > 60);
                CHECK(leaning.at({-1, 1, 0}).g < 20);
            }
            SUBCASE("Along a direction, and about it toward the camera")
            {
                const float s = std::sqrt(0.5f);
                const Picture leaning =
                    shown(gray, {.size = {0.5f, 4}, .axis = {s, s, 0}, .turn = 1}, ParticleFacing::Along);
                CHECK(leaning.at({1, 1, 0}).g > 60);
                CHECK(leaning.at({-1, 1, 0}).g < 20);
                // Half of it toward the camera: that much shorter, as wide.
                const Vector2 seen = extent(shown(gray, {.size = {1, 4}, .axis = {0, s, -s}}, ParticleFacing::Along));
                CHECK(seen.x == doctest::Approx(1).epsilon(0.1));
                CHECK(seen.y == doctest::Approx(4 * s).epsilon(0.05));
                near(direction(shown(normal, {.size = {2, 4}, .axis = {0, s, -s}}, ParticleFacing::Along).at({})),
                     {0, -s, -s});
                near(direction(shown(up, {.size = {2, 4}, .axis = {0, s, -s}}, ParticleFacing::Along).at({})),
                     {0, s, -s});
                // End on, it's still somewhere.
                CHECK(litPixels(shown(gray, {.size = {1, 4}, .axis = {0, 0, 1}}, ParticleFacing::Along)) >= 0);
            }
            SUBCASE("Flat on a surface, from both sides")
            {
                const Quaternion above = Quaternion::fromAxisAngle({1, 0, 0}, half),
                                 below = Quaternion::fromAxisAngle({1, 0, 0}, -half);
                const render::ParticleQuadDesc ring{.size = {4, 2}, .axis = {0, 1, 0}};
                for (const Quaternion& from : {above, below})
                {
                    const Vector2 seen = extent(shown(gray, ring, ParticleFacing::Flat, from));
                    CHECK(seen.x == doctest::Approx(4).epsilon(0.05));
                    CHECK(seen.y == doctest::Approx(2 * std::sqrt(0.5f)).epsilon(0.1));
                    near(direction(shown(up, ring, ParticleFacing::Flat, from).at({})), {0, 0, 1});
                }
                near(direction(shown(normal, ring, ParticleFacing::Flat, above).at({})), {0, 1, 0});
                near(direction(shown(normal, ring, ParticleFacing::Flat, below).at({})), {0, -1, 0});
                // Tilted, as a wall facing the camera, and turned there.
                const Vector2 wall =
                    extent(shown(gray, {.size = {4, 2}, .axis = {0, 0, -1}, .turn = 2 * half}, ParticleFacing::Flat));
                CHECK(wall.x == doctest::Approx(2).epsilon(0.1));
                CHECK(wall.y == doctest::Approx(4).epsilon(0.05));
            }
            for (render::MaterialHandle material : {gray, normal, up})
            {
                render::releaseMaterial(material);
            }
        });
    }

    TEST_CASE("A strip runs from its tail to where it grows")
    {
        Looks looks;
        const uint8_t uvs = looks.add({.show = 1}), ages = looks.add({.show = 3}), normals = looks.add({.show = 4}),
                      ups = looks.add({.show = 5});
        onEveryBackend([&](render::SurfaceHandle surface) {
            TestSource source;
            const render::MaterialHandle uv = looks.acquire(uvs), age = looks.acquire(ages),
                                         normal = looks.acquire(normals), up = looks.acquire(ups);
            // To the right, 4 m long and 2 m wide, narrowing to its tail.
            auto shown = [&](render::MaterialHandle material, ParticleFacing facing, Vector3 across,
                             Quaternion turned = upright) {
                source.batches.clear();
                std::vector<ParticleQuad> points;
                for (int i = 0; i <= 4; ++i)
                {
                    const float share = static_cast<float>(i) / 4;
                    points.push_back(render::particleStripPoint({.position = {share * 4 - 2, 0, 0},
                                                                 .along = {1, 0, 0},
                                                                 .across = across,
                                                                 .width = share * 2,
                                                                 .texture = share,
                                                                 .age = 1 - share,
                                                                 .random = 0.5f},
                                                                facing));
                }
                source.add(material, points, {}, facing).batch.strip = true;
                test::Scene scene;
                addCamera(scene, rotate(Vector3{0, 0, -10}, turned), turned, true);
                return draw(scene, surface);
            };
            auto near = [](Vector3 a, Vector3 b, float within) {
                CAPTURE(a.x);
                CAPTURE(a.y);
                CAPTURE(a.z);
                CHECK(length(a - b) < within);
            };
            auto twice = [](Bgra pixel) { // what the material halved
                return Vector3{linearOf(pixel.r), linearOf(pixel.g), linearOf(pixel.b)} * 2;
            };
            auto direction = [](Bgra pixel) {
                auto back = [](uint8_t byte) {
                    return (linearOf(byte) + 0.04f - 0.35f) * 4;
                };
                return Vector3{back(pixel.r), back(pixel.g), back(pixel.b)};
            };
            for (const ParticleFacing facing : {ParticleFacing::Camera, ParticleFacing::Flat})
            {
                CAPTURE(static_cast<int>(facing));
                const Vector3 across = facing == ParticleFacing::Flat ? Vector3{0, 1, 0} : Vector3{};
                const Picture picture = shown(uv, facing, across);
                // The texture's right edge where it grows, its top above.
                near(twice(picture.at({1, 0.6f, 0})), {0.75f, 0.1f, 0}, 0.12f);
                near(twice(picture.at({1, -0.6f, 0})), {0.75f, 0.9f, 0}, 0.12f);
                near(twice(picture.at({0, 0, 0})), {0.5f, 0.5f, 0}, 0.12f);
                // As wide as each point says, and between them.
                CHECK(picture.at({1.5f, 0.8f, 0}).r > 60);
                CHECK(picture.at({-1, 0.35f, 0}).g < 20);
                CHECK(picture.at({2.2f, 0, 0}).r < 20);
                CHECK(picture.at({-2.2f, 0, 0}).g < 20);
                near(twice(shown(age, facing, across).at({1, 0, 0})), {0.25f, 0.5f, 0}, 0.12f);
                near(direction(shown(normal, facing, across).at({1, 0, 0})), {0, 0, -1}, 0.2f);
                near(direction(shown(up, facing, across).at({1, 0, 0})), {0, 1, 0}, 0.2f);
            }
            // Lying flat: from above and below it's whole, from the side nothing.
            const Quaternion above = Quaternion::fromAxisAngle({1, 0, 0}, 1.5707963f),
                             below = Quaternion::fromAxisAngle({1, 0, 0}, -1.5707963f);
            CHECK(litPixels(shown(uv, ParticleFacing::Flat, {0, 0, 1})) < 200);
            const int whole = litPixels(shown(uv, ParticleFacing::Camera, {}));
            CHECK(whole > 500);
            for (const Quaternion& from : {above, below})
            {
                CHECK(litPixels(shown(uv, ParticleFacing::Flat, {0, 0, 1}, from)) ==
                      doctest::Approx(whole).epsilon(0.05));
                CHECK(litPixels(shown(uv, ParticleFacing::Camera, {}, from)) == doctest::Approx(whole).epsilon(0.05));
                const float side = dot(rotate(Vector3{0, 0, -1}, from), Vector3{0, 1, 0});
                near(direction(shown(normal, ParticleFacing::Flat, {0, 0, 1}, from).at({1, 0, 0})), {0, side, 0}, 0.2f);
            }
            // One point is no strip.
            source.batches[0].quads.resize(1);
            test::Scene scene;
            addCamera(scene);
            CHECK(litPixels(draw(scene, surface)) == 0);
            for (render::MaterialHandle material : {uv, age, normal, up})
            {
                render::releaseMaterial(material);
            }
        });
    }

    TEST_CASE("A particle tells its material its color and frame and age")
    {
        Looks looks;
        const uint8_t plain = looks.add({}), uv0 = looks.add({.show = 1}), uv1 = looks.add({.show = 2}),
                      own = looks.add({.show = 3});
        onEveryBackend([&](render::SurfaceHandle surface) {
            TestSource source;
            const render::MaterialHandle materials[] = {looks.acquire(plain), looks.acquire(uv0), looks.acquire(uv1),
                                                        looks.acquire(own)};
            // The second batch's, so its first quad isn't the frame's; its corner's linear color.
            auto corner = [&](int look, const render::ParticleQuadDesc& desc, float x, float y) {
                source.batches.clear();
                source.add(materials[0],
                           {particleQuad({.position = {50, 0, 0}}), particleQuad({.position = {50, 0, 0}})});
                Batch& batch =
                    source.add(materials[look], {particleQuad({.position = {60, 0, 0}}), particleQuad(desc)});
                batch.batch.columns = 4;
                batch.batch.rows = 2;
                test::Scene scene;
                addCamera(scene);
                const Bgra pixel = draw(scene, surface).at({x * 1.9f, y * 1.9f, 0});
                CHECK(render::drawStats().particles == 4);
                return Vector3{linearOf(pixel.r), linearOf(pixel.g), linearOf(pixel.b)};
            };
            auto near = [](Vector3 seen, Vector3 expected) {
                const Vector3 shown = test::pbrNeutral(expected);
                CAPTURE(seen.x);
                CAPTURE(seen.y);
                CAPTURE(seen.z);
                CHECK(length(seen - shown) < 0.03f);
            };
            const render::ParticleQuadDesc desc{.size = {4, 4}, .frame = 7.5f, .age = 0.75f, .random = 0.25f};
            // Frame 7 is the bottom right of 4 by 2, and the next the top left.
            near(corner(1, desc, -1, -1), {0.5f * 0.756f, 0.5f * 0.9875f, 0});
            near(corner(1, desc, 1, 1), {0.5f * 0.994f, 0.5f * 0.5125f, 0});
            near(corner(2, desc, 1, -1), {0.5f * 0.244f, 0.5f * 0.4875f, 0});
            near(corner(3, desc, 0, 0), {0.375f, 0.125f, 0.25f});
            // sRGB 0.5 is 0.214, over black at half.
            near(corner(0, {.size = {4, 4}, .color = {0.5f, 0.75f, 0, 0.5f}}, 0, 0), {0.107f, 0.2613f, 0});
            for (render::MaterialHandle material : materials)
            {
                render::releaseMaterial(material);
            }
        });
    }

    TEST_CASE("A blended surface covers what's behind it or adds to it")
    {
        Looks looks;
        const uint8_t back = looks.add({.color = {0.2f, 0.3f, 0.1f, 1}}, assets::AlphaMode::Opaque);
        const float amounts[] = {0, 0.5f, 1};
        uint8_t fronts[3];
        for (int i = 0; i < 3; ++i)
        {
            fronts[i] = looks.add({.color = {0.4f, 0.1f, 0.2f, 0.5f}, .additive = amounts[i]});
        }
        onEveryBackend([&](render::SurfaceHandle surface) {
            for (int i = 0; i < 3; ++i)
            {
                CAPTURE(amounts[i]);
                TestSource source;
                const render::MaterialHandle material = looks.acquire(fronts[i]);
                source.add(material, {particleQuad({.position = {2, 0, 0}, .size = {2, 2}})});
                test::Scene scene;
                addCamera(scene);
                scene.quad(looks.model(back), {0, 0, 3}, 12);
                scene.quad(looks.model(fronts[i]), {-2, 0, 0}, 2);
                const Picture picture = draw(scene, surface);
                const float kept = 1 - 0.5f * (1 - amounts[i]);
                const Vector3 expected =
                    test::pbrNeutral(Vector3{0.2f, 0.3f, 0.1f} * kept + Vector3{0.2f, 0.05f, 0.1f});
                for (float x : {-2.0f, 2.0f}) // the mesh and the particle
                {
                    const Bgra seen = picture.at({x, 0, 0});
                    CHECK(std::abs(seen.r - test::srgbByte(expected.x)) <= 2);
                    CHECK(std::abs(seen.g - test::srgbByte(expected.y)) <= 2);
                    CHECK(std::abs(seen.b - test::srgbByte(expected.z)) <= 2);
                }
                render::releaseMaterial(material);
            }
        });
    }

    TEST_CASE("Soft edges fade a surface where it meets something solid")
    {
        Looks looks;
        const uint8_t floor = looks.add({.color = {0.04f, 0.04f, 0.04f, 1}}, assets::AlphaMode::Opaque),
                      soft = looks.add({.color = {0.6f, 0.6f, 0.6f, 1}, .soft = 2}),
                      hard = looks.add({.color = {0.6f, 0.6f, 0.6f, 1}}),
                      opaque = looks.add({.color = {0.6f, 0.6f, 0.6f, 1}, .soft = 2}, assets::AlphaMode::Opaque),
                      outlined = looks.add({.color = {0.04f, 0.04f, 0.04f, 1}}, assets::AlphaMode::Opaque, "Puff", 2);
        onEveryBackend([&](render::SurfaceHandle surface) {
            const render::MaterialHandle material = looks.acquire(soft);
            for (uint32_t samples : {4u, 1u})
            {
                CAPTURE(samples);
                REQUIRE(render::setMsaaSamples(samples));
                for (bool orthographic : {false, true})
                {
                    CAPTURE(orthographic);
                    for (bool mesh : {false, true})
                    {
                        CAPTURE(mesh);
                        // A wall going away from the camera to the right, through a quad facing it: the wall
                        // is x meters behind the quad at x.
                        const Quaternion wall = Quaternion::fromAxisAngle({0, 1, 0}, -0.7853982f);
                        TestSource source;
                        test::Scene scene;
                        addCamera(scene, {0, 0, -10}, upright, orthographic);
                        scene.quad(looks.model(floor), {0, 0, 0}, 14, wall);
                        if (mesh)
                        {
                            scene.quad(looks.model(soft), {0, 0, 0}, 8);
                        }
                        else
                        {
                            source.add(material, {particleQuad({.size = {8, 8}})});
                        }
                        const Picture picture = draw(scene, surface);
                        float last = 0;
                        for (float x : {0.1f, 0.5f, 1.0f, 1.5f})
                        {
                            CAPTURE(x);
                            // Along the pixel's ray the wall is a little farther than along +Z from a perspective
                            // camera: at depth d where x (10 + d) / 10 = d.
                            const float behind = orthographic ? x : x / (1 - x / 10);
                            const float fade = std::min(behind / 2, 1.0f);
                            const float expected =
                                test::pbrNeutral(Vector3{1, 1, 1} * (0.6f * fade + 0.04f * (1 - fade))).x;
                            const float seen = linearOf(picture.at({x, 0, 0}).r);
                            CHECK(seen == doctest::Approx(expected).epsilon(0.08));
                            CHECK(seen > last);
                            last = seen;
                        }
                        CHECK(linearOf(picture.at({3, 0, 0}).r) == doctest::Approx(0.56f).epsilon(0.03));
                        CHECK(picture.at({-1, 0, 0}).r < 30); // behind the wall
                    }
                }

                // Over nothing at all it's whole, and so is an opaque material that asks.
                test::Scene scene;
                addCamera(scene);
                scene.quad(looks.model(soft), {-2, 0, 0}, 2);
                scene.quad(looks.model(opaque), {2, 0, 0}, 2);
                const Picture picture = draw(scene, surface);
                CHECK(linearOf(picture.at({-2, 0, 0}).r) == doctest::Approx(0.56f).epsilon(0.03));
                CHECK(linearOf(picture.at({2, 0, 0}).r) == doctest::Approx(0.56f).epsilon(0.03));
            }
            REQUIRE(render::setMsaaSamples(4));

            // Something nearer, its slanted edge in front: the same as without fading, for the wall is far behind.
            auto behind = [&](uint8_t look) {
                test::Scene scene;
                addCamera(scene);
                scene.quad(looks.model(floor), {0, 0, 8}, 40);
                scene.quad(looks.model(floor), {0, 0, -2}, 2, Quaternion::fromAxisAngle({0, 0, 1}, 0.3f));
                scene.quad(looks.model(look), {0, 0, 0}, 6);
                return draw(scene, surface);
            };
            CHECK(differing(behind(soft), behind(hard), 2) == 0);

            // Right after outlines, which write the depth it reads: D3D12 allowed that only in another layout, and
            // dropped the frame.
            test::Scene scene;
            addCamera(scene);
            scene.quad(looks.model(outlined), {-3, 0, 0}, 2);
            scene.quad(looks.model(soft), {2, 0, 0}, 2);
            CHECK(linearOf(draw(scene, surface).at({2, 0, 0}).r) == doctest::Approx(0.56f).epsilon(0.03));
            render::releaseMaterial(material);
        });
    }

    TEST_CASE("Particle batches out of view or without a fitting material aren't drawn")
    {
        Looks looks;
        const uint8_t good = looks.add({.color = {0.5f, 0.5f, 0.5f, 1}}),
                      meshes = looks.add({}, assets::AlphaMode::Blend, "MeshOnly"),
                      opaque = looks.add({}, assets::AlphaMode::Opaque);
        TestSource source;
        int backends = 0;
        onEveryBackend([&](render::SurfaceHandle surface) {
            ++backends;
            source.batches.clear();
            test::Scene scene;
            addCamera(scene);
            const render::MaterialHandle material = looks.acquire(good);
            const std::vector<ParticleQuad> one{particleQuad({})};
            source.add(material, one);
            draw(scene, surface);
            CHECK(render::drawStats().particles == 1);

            Batch& away = source.batches[0];
            away.batch.boundsMin = {40, -1, -1};
            away.batch.boundsMax = {42, 1, 1};
            CHECK(litPixels(draw(scene, surface)) == 0);
            CHECK(render::drawStats().particles == 0);

            for (uint8_t look : {meshes, opaque})
            {
                source.batches.clear();
                const render::MaterialHandle unfit = looks.acquire(look);
                source.add(unfit, one);
                source.add({}, one);
                source.add(material, {});
                CHECK(litPixels(draw(scene, surface)) == 0);
                CHECK(render::drawStats().particles == 0);
                render::releaseMaterial(unfit);
            }

            // More than the last frame's buffer holds.
            source.batches.clear();
            source.add(material, std::vector<ParticleQuad>(5000, one[0]));
            CHECK(litPixels(draw(scene, surface)) > 50);
            CHECK(render::drawStats().particles == 5000);
            source.batches.clear();
            CHECK(litPixels(draw(scene, surface)) == 0);
            render::releaseMaterial(material);
        });
        CHECK(source.released == backends);
    }
}
