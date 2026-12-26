// 2D effects, the official Particles plugin's (ADR 0185): they move in the
// plane, turn and flip with their entity, size and show their pictures, and
// sort and draw among the sprites.

#include "Emitter.h"
#include "Particles.h"
#include "TestModels.h"

#include <crucible/AssetLoads.h>
#include <crucible/Camera.h>
#include <crucible/Ecs.h>
#include <crucible/Platform.h>
#include <crucible/Render.h>
#include <crucible/RenderCommands.h>
#include <crucible/Sprite.h>
#include <crucible/Transform.h>
#include <crucible/Wind.h>

#include <doctest/doctest.h>
#include <slag/Slag.h>

#include <algorithm>
#include <array>
#include <cmath>
#include <vector>

using namespace crucible;
using namespace crucible::particles;
using crucible::render2d::SpriteInstance;

namespace {

constexpr float degrees = 3.14159265f / 180;

EmitterInfo steady()
{
    EmitterInfo info{};
    info.maxParticles = 1000;
    info.duration = 1;
    info.looping = 1;
    info.rate = 100;
    info.lifetime[0] = info.lifetime[1] = 1;
    info.speed[0] = info.speed[1] = 1;
    info.size[0] = info.size[1] = 1;
    std::fill_n(info.colorA, 3, 1.0f);
    std::fill_n(info.colorB, 3, 1.0f);
    info.turbulenceSize = 1;
    info.columns = info.rows = 1;
    return info;
}

std::vector<LifeRow> constant()
{
    return std::vector<LifeRow>(lifeRows, LifeRow{1, 1, 1, 1, {1, 1, 1}, 1});
}

Matrix4x4 placed(Vector2 at, float angle = 0, Vector2 scale = {1, 1})
{
    const Quaternion turned{0, 0, std::sin(angle * 0.5f), std::cos(angle * 0.5f)};
    return Matrix4x4::scale({scale.x, scale.y, 1}) * Matrix4x4::rotation(turned) *
           Matrix4x4::translation({at.x, at.y, 0});
}

// A 2D emitter by itself.
struct Bench
{
    EmitterInfo info = steady();
    Emitter2DInfo flat{};
    std::vector<LifeRow> life = constant();
    Emitter emitter;
    Matrix4x4 from = Matrix4x4::identity();
    Matrix4x4 to = Matrix4x4::identity();
    render::BlowingWind wind{};
    Vector2 picture{0.5f, 0.25f};
    double time = 0;

    void place(const Matrix4x4& at)
    {
        from = to = at;
    }
    void run(float seconds, float frame)
    {
        for (float at = 0; at < seconds - frame * 0.5f; at += frame)
        {
            emitter.step({.info = &info,
                          .bursts = {},
                          .life = life,
                          .from = from,
                          .to = to,
                          .time = time,
                          .seconds = frame,
                          .seed = 7,
                          .emitting = true,
                          .wind = wind,
                          .forward = {0, 0, 1},
                          .flat = &flat,
                          .picture = picture});
            time += static_cast<double>(frame);
            from = to;
        }
    }
    std::span<const SpriteInstance> sprites() const
    {
        return emitter.sprites();
    }
};

std::vector<uint8_t> effectFile(const std::vector<EmitterInfo>& emitters, const std::vector<Emitter2DInfo>& flat)
{
    std::vector<LifeRow> life;
    for (size_t i = 0; i < emitters.size(); ++i)
    {
        const std::vector<LifeRow> one = constant();
        life.insert(life.end(), one.begin(), one.end());
    }
    binary::Writer* writer = flat.empty() ? binary::createWriter(particlesFileKind, particlesFileVersion)
                                          : binary::createWriter(particles2DFileKind, particles2DFileVersion);
    test::addSection(writer, binary::tag("EMIT"), emitters);
    test::addSection(writer, binary::tag("BRST"), std::vector<EmitterBurst>{});
    test::addSection(writer, binary::tag("LIFE"), life);
    test::addSection(writer, binary::tag("NAME"), std::vector<char>{'A'});
    if (!flat.empty())
    {
        test::addSection(writer, binary::tag("EM2D"), flat);
    }
    return test::fileBytes(writer);
}

struct Game
{
    test::Scene scene;

    ecs::World& world()
    {
        return *scene.world;
    }
    void step(double seconds)
    {
        loop::SystemContext context{};
        context.world = &world();
        context.deltaSeconds = seconds;
        passParticleTime(context, nullptr);
        stepParticles(context, nullptr);
    }
    ecs::Entity entity(const ParticleEffect2D& effect, Vector2 at)
    {
        const ecs::ComponentId set[] = {ecs::componentIdOf<ParticleEffect2D>, ecs::componentIdOf<scenes::Transform2D>,
                                        ecs::componentIdOf<scenes::WorldTransform>};
        const ecs::Entity made = ecs::createEntity(world(), set);
        *ecs::get<ParticleEffect2D>(world(), made) = effect;
        *ecs::get<scenes::Transform2D>(world(), made) = {at, 0, {1, 1}, 0};
        return made;
    }
};

struct Plugin
{
    Plugin()
    {
        scenes::registerTransforms();
        scenes::registerMeshInstance();
        render::registerCamera();
        render::registerLights();
        render2d::registerSprite();
        assets::setAssetReader(reinterpret_cast<uint64_t>(&test::readTestAsset));
        startParticles();
    }
    Plugin(const Plugin&) = delete;
    Plugin& operator=(const Plugin&) = delete;
    ~Plugin()
    {
        stopParticles();
        assets::setAssetReader(0);
        test::library.clear();
    }
};

// One still particle that lasts, its texture's `size` times its own.
EmitterInfo still(float size)
{
    EmitterInfo info = steady();
    info.rate = 1000;
    info.maxParticles = 1;
    info.lifetime[0] = info.lifetime[1] = 1000;
    info.speed[0] = info.speed[1] = 0;
    info.size[0] = info.size[1] = size;
    return info;
}

std::vector<uint8_t> texture(uint32_t w, uint32_t h, const std::vector<uint8_t>& rgba, float pixelsPerUnit)
{
    binary::Writer* writer = binary::createWriter(assets::textureFileKind, assets::textureFileVersion);
    test::addSection(writer, binary::tag("INFO"),
                     std::vector<assets::TextureInfo>{{assets::TextureFormat::Rgba8, w, h, 1, 1}});
    REQUIRE(binary::addSection(*writer, assets::textureMipTag(0), 1, rgba, 16));
    test::addSection(writer, binary::tag("SPRT"), std::vector<float>{pixelsPerUnit});
    return test::fileBytes(writer);
}

} // namespace

TEST_CASE("2D shapes start particles in the plane where they say")
{
    Bench bench;
    bench.info.speed[0] = bench.info.speed[1] = 0;
    bench.info.radius = 2;
    bench.info.boxSize[0] = 3;
    bench.info.boxSize[1] = 1;
    auto all = [&](auto&& holds) {
        bench.emitter.clear();
        bench.time = 0;
        bench.run(0.9f, 0.1f);
        REQUIRE(bench.sprites().size() >= 90);
        return std::all_of(bench.sprites().begin(), bench.sprites().end(),
                           [&](const SpriteInstance& one) { return one.origin.z == 0 && holds(one.origin); });
    };
    CHECK(all([](Vector3 p) { return p.x == 0 && p.y == 0; }));
    bench.flat.shape = EmitterShape2D::Circle;
    CHECK(all([](Vector3 p) { return std::hypot(p.x, p.y) <= 2.001f; }));
    bench.info.surfaceOnly = 1;
    CHECK(all([](Vector3 p) { return std::fabs(std::hypot(p.x, p.y) - 2) < 0.001f; }));
    bench.flat.shape = EmitterShape2D::Rectangle;
    CHECK(all([](Vector3 p) {
        return std::fabs(p.x) <= 1.501f && std::fabs(p.y) <= 0.501f &&
               (std::fabs(std::fabs(p.x) - 1.5f) < 0.001f || std::fabs(std::fabs(p.y) - 0.5f) < 0.001f);
    }));
    bench.info.surfaceOnly = 0;
    CHECK_FALSE(all([](Vector3 p) { return std::fabs(p.x) > 1.4f || std::fabs(p.y) > 0.4f; }));

    // A fan leans out as far as it is to the side, its line's ends the most.
    bench.flat.shape = EmitterShape2D::Fan;
    bench.info.angle = 30 * degrees;
    CHECK(all([](Vector3 p) { return p.y == 0 && std::fabs(p.x) <= 2.001f; }));
    bench.info.speed[0] = bench.info.speed[1] = 1;
    bench.info.radius = 0;
    CHECK(all([](Vector3 p) { return p.y >= 0 && std::fabs(p.x) <= p.y * std::tan(30.1f * degrees) + 1e-4f; }));
}

TEST_CASE("2D particles turn and flip with their effect or keep how they were made")
{
    Bench bench;
    bench.info.maxParticles = 1;
    bench.info.lifetime[0] = bench.info.lifetime[1] = 100;
    bench.info.turn[0] = bench.info.turn[1] = 90 * degrees;
    bench.info.space = EmitterSpace::Local;
    auto is = [&](Vector2 x, Vector2 y) {
        const SpriteInstance& one = bench.sprites()[0];
        return std::fabs(one.axisX.x - x.x) + std::fabs(one.axisX.y - x.y) + std::fabs(one.axisY.x - y.x) +
                   std::fabs(one.axisY.y - y.y) <
               0.001f;
    };
    bench.run(0.1f, 0.1f);
    REQUIRE(bench.sprites().size() == 1);
    CHECK(is({0, -1}, {1, 0})); // clockwise: its top to the right
    bench.place(placed({0, 0}, 90 * degrees));
    bench.run(0.1f, 0.1f);
    CHECK(is({1, 0}, {0, 1})); // back up, with its effect a quarter the other way
    bench.place(placed({0, 0}, 0, {-1, 1}));
    bench.run(0.1f, 0.1f);
    CHECK(is({0, -1}, {-1, 0})); // the mirror image
    const float width = bench.sprites()[0].localMax.x - bench.sprites()[0].localMin.x;
    CHECK(width == doctest::Approx(0.5f));
    bench.place(placed({0, 0}, 0, {3, 3}));
    bench.run(0.1f, 0.1f);
    CHECK(bench.sprites()[0].localMax.x - bench.sprites()[0].localMin.x == doctest::Approx(1.5f));

    // Left behind: as its effect stood when it was made.
    for (const bool flipped : {false, true})
    {
        Bench world;
        world.info = bench.info;
        world.info.space = EmitterSpace::World;
        world.place(placed({0, 0}, 0.4f, {flipped ? -2.0f : 2.0f, 2}));
        bench.emitter.clear();
        bench.time = 0;
        bench.place(world.to);
        world.run(0.1f, 0.1f);
        bench.run(0.1f, 0.1f);
        const SpriteInstance made = bench.sprites()[0]; // Local, so standing as its effect does
        world.place(Matrix4x4::identity());
        world.run(0.1f, 0.1f);
        const SpriteInstance after = world.sprites()[0];
        CAPTURE(flipped);
        CHECK(after.axisX.x == doctest::Approx(made.axisX.x));
        CHECK(after.axisX.y == doctest::Approx(made.axisX.y));
        CHECK(after.axisY.x == doctest::Approx(made.axisY.x));
        CHECK(after.axisY.y == doctest::Approx(made.axisY.y));
        CHECK(after.localMax.x == doctest::Approx(made.localMax.x));
    }
}

TEST_CASE("2D forces stay in the plane")
{
    Bench bench;
    bench.info.speed[0] = bench.info.speed[1] = 0;
    bench.info.maxParticles = 1;
    bench.info.lifetime[0] = bench.info.lifetime[1] = 100;
    bench.info.wind = 1;
    bench.wind.velocity = {2, 1, 50}; // toward the screen: ignored
    bench.run(1, 0.01f);
    REQUIRE(bench.sprites().size() == 1);
    CHECK(bench.sprites()[0].origin.x == doctest::Approx(2).epsilon(0.01));
    CHECK(bench.sprites()[0].origin.y == doctest::Approx(1).epsilon(0.01));
    CHECK(bench.sprites()[0].origin.z == 0);

    // Stirred, they go every way but out of it, and don't drift off together.
    Bench stirred;
    stirred.info.speed[0] = stirred.info.speed[1] = 0;
    stirred.info.turbulence = 1;
    stirred.info.boxSize[0] = stirred.info.boxSize[1] = 20;
    stirred.flat.shape = EmitterShape2D::Rectangle;
    stirred.info.rate = 1000;
    stirred.run(1, 0.02f);
    Vector3 low{1e9f, 1e9f, 1e9f}, high{-1e9f, -1e9f, -1e9f};
    for (const SpriteInstance& one : stirred.sprites())
    {
        CHECK(one.origin.z == 0);
        low = min(low, one.origin);
        high = max(high, one.origin);
    }
    CHECK(std::fabs(low.x + high.x) < 1.5f);
    CHECK(std::fabs(low.y + high.y) < 1.5f);

    // Along the way it goes, longer by its stretch.
    Bench along;
    along.info.maxParticles = 1;
    along.info.facing = static_cast<uint32_t>(render::ParticleFacing::Along);
    along.info.stretch = 0.5f;
    along.place(placed({0, 0}, -90 * degrees)); // up is to the right
    along.run(0.1f, 0.1f);
    REQUIRE(along.sprites().size() == 1);
    const SpriteInstance& spark = along.sprites()[0];
    CHECK(spark.axisY.x == doctest::Approx(1));
    CHECK(spark.localMax.y - spark.localMin.y == doctest::Approx(0.25f + 0.5f));
    CHECK(spark.localMax.x - spark.localMin.x == doctest::Approx(0.5f));
}

TEST_CASE("2D particles show frames and give their material its data")
{
    Bench bench;
    bench.info.rate = 10;
    bench.info.columns = 2;
    bench.info.rows = 2;
    for (uint32_t row = 0; row < lifeRows; ++row)
    {
        bench.life[row].materialData = static_cast<float>(row) / static_cast<float>(lifeRows - 1);
    }
    bench.run(0.95f, 0.01f);
    const std::span<const SpriteInstance> newestLast = bench.sprites();
    REQUIRE(newestLast.size() == 10);
    // The oldest is in the last of its four frames, the newest in the first.
    CHECK(newestLast[0].data.x == doctest::Approx(0.95f).epsilon(0.01));
    CHECK(newestLast[0].uvMin.x == 0.5f);
    CHECK(newestLast[0].uvMin.y == 0.5f);
    CHECK(newestLast[9].data.x < 0.1f);
    CHECK(newestLast[9].uvMin.x == 0);
    CHECK(newestLast[9].uvMax.x == 0.5f);
    CHECK(newestLast[9].uvMin.y == 0);
    CHECK(newestLast[0].data.y != newestLast[1].data.y);
    CHECK(newestLast[0].data.z == 0);

    const float random = newestLast[0].data.y;
    bench.flat.inFront = EmitterInFront::Oldest;
    bench.run(0.001f, 0.001f);
    CHECK(bench.sprites()[9].data.y == random);

    bench.emitter.showing(1234);
    CHECK(bench.sprites()[0].texture == 1234);
    CHECK(bench.sprites()[9].texture == 1234);
}

TEST_CASE("2D effects play on entities and by call and not as 3D ones")
{
    Plugin plugin;
    const assets::AssetId flat = test::idOf(60), solid = test::idOf(61);
    test::library[60] = effectFile({steady()}, {{}});
    test::library[61] = effectFile({steady()}, {});
    Game game;
    const ecs::Entity torch = game.entity({.effect = flat, .playOnStart = true}, {1, 2});
    const ecs::Entity waiting = game.entity({.effect = flat, .playOnStart = false}, {1, 2});
    game.step(0.5);
    CHECK(isEntityEffectPlaying(game.world(), torch));
    CHECK_FALSE(isEntityEffectPlaying(game.world(), waiting));
    playEntityEffect(game.world(), waiting);
    CHECK(isEntityEffectPlaying(game.world(), waiting));
    stopEntityEffect(game.world(), torch, true);
    CHECK_FALSE(isEntityEffectPlaying(game.world(), torch));

    // The wrong way around, nothing plays.
    const PlayingEffect wrong = playEffect2D(solid, {0, 0}, 0, 0, 0, 0);
    const PlayingEffect wronger = playEffect(flat, {0, 0, 0}, {0, 0, 0, 1}, 0);
    const PlayingEffect right = playEffect2D(flat, {5, 0}, 0, 0, 0, 1);
    game.step(0.1);
    CHECK_FALSE(isEffectPlaying(wrong));
    CHECK_FALSE(isEffectPlaying(wronger));
    CHECK(isEffectPlaying(right));
    stopEntityEffect(game.world(), waiting, true);

    // Moved without a rotation, it keeps its own: particles still go the way it points.
    stopEffect(right, true);
    const PlayingEffect turned = playEffect2D(flat, {0, 0}, 0, 0, -90 * degrees, 1);
    moveEffect(turned, {10, 0, 0}, {0, 0, 0, 1}, false);
    game.step(0.5);
    game.step(0);
    EffectCost cost = effectCost(game.world(), {}, {0, 0, -100}, {0, 0, 0, 1}, {1, 1});
    CHECK(cost.particles == 50);
    CHECK(cost.boundsMin.x > 9.9f);
    CHECK(cost.boundsMax.x > 10.4f);
    CHECK(cost.boundsMax.y < 0.2f);
}

TEST_SUITE("gpu")
{
    TEST_CASE("2D effects draw among the sprites on every backend")
    {
        constexpr uint32_t size = 64;
        REQUIRE(platform::initialize());
        for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
        {
            if (!slag::isBackendAvailable(backend) || !render::initialize(backend))
            {
                continue;
            }
            CAPTURE(static_cast<int>(backend));
            {
                Plugin plugin;
                // Red over green, a meter wide and two tall.
                test::library[40] = texture(1, 2, {255, 0, 0, 255, 0, 255, 0, 255}, 1);
                test::library[41] = texture(1, 1, {0, 0, 255, 255}, 0.5f); // blue, 2 m
                EmitterInfo blueTint = still(16);
                std::fill_n(blueTint.colorA, 2, 0.0f);
                std::fill_n(blueTint.colorB, 2, 0.0f);
                test::library[60] = effectFile({still(1)}, {{.texture = test::idOf(40)}});
                test::library[61] = effectFile({still(16)}, {{}});                         // a white meter
                test::library[62] = effectFile({still(16), blueTint}, {{}, {}});           // white over blue
                test::library[63] = effectFile({blueTint, still(16)}, {{}, {.unlit = 1}}); // blue over white
                Result<render::SurfaceHandle> surface = render::createOffscreenSurface(size, size);
                REQUIRE(surface);
                // 8 m over 64 pixels, the middle at (32, 32).
                const render::Camera camera{.projection = render::CameraProjection::Orthographic,
                                            .orthographicHeight = 8,
                                            .nearPlane = 0.1f,
                                            .farPlane = 100};
                REQUIRE(render::setSurfaceCamera(surface.value(), {0, 0, -10}, {0, 0, 0, 1}, camera));
                Game game;
                std::vector<uint8_t> pixels;
                auto draw = [&] {
                    for (int frame = 0; frame < 4; ++frame)
                    {
                        game.step(0.01);
                        game.scene.render(surface.value());
                    }
                    pixels = test::readPixels(surface.value(), size, size);
                };
                using Color = std::array<int, 3>;
                auto at = [&](uint32_t x, uint32_t y) {
                    const size_t i = (size_t{y} * size + x) * 4;
                    return Color{pixels[i + 2], pixels[i + 1], pixels[i]};
                };
                const Color red{255, 0, 0}, green{0, 255, 0}, blue{0, 0, 255}, white{255, 255, 255};

                // Its picture's own size, centered: x 28 to 36, y 24 to 40.
                const PlayingEffect picture = playEffect2D(test::idOf(60), {0, 0}, 0, 0, 0, 1);
                draw();
                CHECK(particleStats().batches == 1);
                CHECK(at(32, 26) == red);
                CHECK(at(32, 38) == green);
                CHECK(at(29, 26) == red);
                CHECK(at(26, 32) != red);
                CHECK(at(26, 32) != green);
                CHECK(at(32, 21) != red);

                // A sprite like it is behind it, one a step up in front.
                const ecs::ComponentId set[] = {ecs::componentIdOf<render2d::Sprite>,
                                                ecs::componentIdOf<scenes::Transform2D>,
                                                ecs::componentIdOf<scenes::WorldTransform>};
                const ecs::Entity sprite = ecs::createEntity(game.world(), set);
                *ecs::get<scenes::Transform2D>(game.world(), sprite) = {{0, 0}, 0, {1, 1}, 0};
                *ecs::get<render2d::Sprite>(game.world(), sprite) = {
                    .texture = test::idOf(41), .pivot = {0.5f, 0.5f}, .tint = {1, 1, 1, 1}};
                draw();
                CHECK(at(32, 26) == red);
                CHECK(at(26, 32) == blue);
                ecs::get<render2d::Sprite>(game.world(), sprite)->orderInLayer = 1;
                draw();
                CHECK(at(32, 26) == blue);
                ecs::get<render2d::Sprite>(game.world(), sprite)->orderInLayer = 0;
                stopEffect(picture, true);

                // An entity's own effect is over its sprite, and its order moves it
                // under as it plays. No texture: white, 16 art pixels a meter.
                ecs::addComponent(game.world(), sprite, ecs::componentIdOf<ParticleEffect2D>);
                *ecs::get<ParticleEffect2D>(game.world(), sprite) = {.effect = test::idOf(61), .playOnStart = true};
                draw();
                CHECK(at(32, 32) == white);
                CHECK(at(26, 32) == blue);
                ecs::get<ParticleEffect2D>(game.world(), sprite)->orderInLayer = -1;
                draw();
                CHECK(at(32, 32) == blue);

                // The first emitter in front, and the later played of two.
                playEffect2D(test::idOf(62), {-2.5f, 0}, 0, 0, 0, 1);
                playEffect2D(test::idOf(63), {2.5f, 0}, 0, 0, 0, 1);
                draw();
                CHECK(at(12, 32) == white);
                CHECK(at(52, 32) == blue);
                playEffect2D(test::idOf(63), {-2.5f, 0}, 0, 0, 0, 1);
                draw();
                CHECK(at(12, 32) == blue);

                // The editor's heat view counts them, and its picks don't find them.
                REQUIRE(render::addEditorSteps(0));
                render::setSurfaceOverdraw(surface.value(), true);
                game.scene.render(surface.value());
                pixels = test::readPixels(surface.value(), size, size);
                const Color none = at(32, 4), two = at(52, 32), four = at(12, 32);
                auto heat = [](const Color& one) {
                    return one[0] + one[1] + one[2];
                };
                CHECK(heat(two) > heat(none));
                CHECK(heat(four) > heat(two));
                render::setSurfaceOverdraw(surface.value(), false);
                for (const char* step : {"Grid", "Pick", "Overdraw", "SelectionOutline"})
                {
                    REQUIRE(render::removeStep(0, step));
                }

                render::destroySurface(surface.value());
                render::shutdown();
            }
        }
        platform::shutdown();
    }

    TEST_CASE("A 2D ribbon draws its texture along its path behind its own sprite on every backend")
    {
        constexpr uint32_t size = 64;
        REQUIRE(platform::initialize());
        for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
        {
            if (!slag::isBackendAvailable(backend) || !render::initialize(backend))
            {
                continue;
            }
            CAPTURE(static_cast<int>(backend));
            {
                Plugin plugin;
                // Red then green over blue then white, a pixel a meter.
                test::library[40] =
                    texture(2, 2, {255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255}, 1);
                test::library[41] = texture(1, 1, {255, 255, 0, 255}, 0.5f); // yellow, 2 m
                Result<render::SurfaceHandle> surface = render::createOffscreenSurface(size, size);
                REQUIRE(surface);
                // 8 m over 64 pixels, the middle at (32, 32).
                const render::Camera camera{.projection = render::CameraProjection::Orthographic,
                                            .orthographicHeight = 8,
                                            .nearPlane = 0.1f,
                                            .farPlane = 100};
                REQUIRE(render::setSurfaceCamera(surface.value(), {0, 0, -10}, {0, 0, 0, 1}, camera));
                Game game;
                const ecs::ComponentId set[] = {ecs::componentIdOf<Ribbon2D>, ecs::componentIdOf<render2d::Sprite>,
                                                ecs::componentIdOf<scenes::Transform2D>,
                                                ecs::componentIdOf<scenes::WorldTransform>};
                const ecs::Entity arrow = ecs::createEntity(game.world(), set);
                *ecs::get<render2d::Sprite>(game.world(), arrow) = {
                    .texture = test::idOf(41), .pivot = {0.5f, 0.5f}, .tint = {1, 1, 1, 1}};
                Ribbon2D ribbon{};
                ribbon.texture = test::idOf(40);
                ribbon.duration = 100;
                ribbon.width = ribbon.textureLength = 2;
                ribbon.color = ribbon.tint = {1, 1, 1, 1};
                ribbon.emitting = true;
                *ecs::get<Ribbon2D>(game.world(), arrow) = ribbon;
                // From -2 to 2 m, to the right.
                for (int frame = 0; frame <= 8; ++frame)
                {
                    *ecs::get<scenes::Transform2D>(game.world(),
                                                   arrow) = {{-2 + 0.5f * static_cast<float>(frame), 0}, 0, {1, 1}, 0};
                    game.step(0.01);
                    game.scene.render(surface.value());
                }
                using Color = std::array<int, 3>;
                std::vector<uint8_t> pixels;
                auto draw = [&] {
                    for (int frame = 0; frame < 4; ++frame)
                    {
                        game.step(0.01);
                        game.scene.render(surface.value());
                    }
                    pixels = test::readPixels(surface.value(), size, size);
                };
                auto at = [&](uint32_t x, uint32_t y) {
                    const size_t i = (size_t{y} * size + x) * 4;
                    return Color{pixels[i + 2], pixels[i + 1], pixels[i]};
                };
                const Color red{255, 0, 0}, green{0, 255, 0}, blue{0, 0, 255}, white{255, 255, 255},
                    yellow{255, 255, 0};
                draw();
                // Its top on the left of its way, and again after 2 m.
                CHECK(at(20, 28) == red);
                CHECK(at(28, 28) == green);
                CHECK(at(20, 36) == blue);
                CHECK(at(28, 36) == white);
                CHECK(at(36, 28) == red);
                CHECK(at(36, 36) == blue);
                CHECK(at(20, 20) != red); // a meter to each side
                CHECK(at(12, 28) != red);
                CHECK(at(44, 28) == yellow); // the sprite over it
                ecs::get<Ribbon2D>(game.world(), arrow)->orderInLayer = 1;
                draw();
                CHECK(at(44, 28) == green);
                CHECK(at(44, 36) == white);
                CHECK(at(50, 32) == yellow);

                // Stretched once over it all, and tinted.
                ecs::get<Ribbon2D>(game.world(), arrow)->textureLength = 0;
                ecs::get<Ribbon2D>(game.world(), arrow)->tint = {1, 0, 0, 1};
                draw();
                CHECK(at(20, 28) == red);
                CHECK(at(30, 28) == red);
                CHECK(at(36, 28) == Color{0, 0, 0});
                CHECK(at(44, 36) == red);

                // In its sprite's layer, each part in the one it was laid in: laid
                // on under a bridge, only what came before is over it.
                const ecs::ComponentId bridgeSet[] = {ecs::componentIdOf<render2d::Sprite>,
                                                      ecs::componentIdOf<scenes::Transform2D>,
                                                      ecs::componentIdOf<scenes::WorldTransform>};
                const ecs::Entity bridge = ecs::createEntity(game.world(), bridgeSet);
                *ecs::get<scenes::Transform2D>(game.world(), bridge) = {{0, 0}, 0, {4, 1}, 0};
                *ecs::get<render2d::Sprite>(game.world(), bridge) = {
                    .texture = test::idOf(41), .pivot = {0.5f, 0.5f}, .tint = {0, 1, 0, 1}, .sortingLayer = 1};
                clearRibbon(game.world(), arrow);
                Ribbon2D plain = ribbon;
                plain.texture = {};
                plain.width = 16;
                plain.useSpriteLayer = true;
                *ecs::get<Ribbon2D>(game.world(), arrow) = plain;
                for (int frame = 0; frame <= 24; ++frame)
                {
                    ecs::get<render2d::Sprite>(game.world(), arrow)->sortingLayer = frame <= 12 ? 0 : 2;
                    *ecs::get<scenes::Transform2D>(game.world(),
                                                   arrow) = {{-3 + 0.25f * static_cast<float>(frame), 0}, 0, {1, 1}, 0};
                    game.step(0.01);
                    game.scene.render(surface.value());
                }
                draw();
                CHECK(at(16, 32) == green); // -2 m, laid under it
                CHECK(at(28, 32) == green);
                CHECK(at(36, 32) == white); // 0.5 m, after it came out
                CHECK(at(44, 32) == white);

                render::destroySurface(surface.value());
                render::shutdown();
            }
        }
        platform::shutdown();
    }

    TEST_CASE("A 2D ribbon draws with a sprite material and through a pixel camera on every backend")
    {
        constexpr uint32_t size = 64;
        const std::vector<uint8_t> shader = test::readFile(CRUCIBLE_SHADER_DIR "/TestSpriteMaterials.crshader");
        const test::TypeLayout paint = test::typeNamed(shader, "Paint");
        const test::TypeLayout shift = test::typeNamed(shader, "Shift");
        REQUIRE(platform::initialize());
        for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
        {
            if (!slag::isBackendAvailable(backend) || !render::initialize(backend))
            {
                continue;
            }
            CAPTURE(static_cast<int>(backend));
            {
                Plugin plugin;
                test::library[70] = shader;
                test::library[71] = test::materialFile(test::idOf(70), paint.index, paint.defaults);
                test::library[72] = test::materialFile(test::idOf(70), shift.index, shift.defaults);
                Result<render::SurfaceHandle> surface = render::createOffscreenSurface(size, size);
                REQUIRE(surface);
                // 8 m over 64 pixels, the middle at (32, 32).
                const render::Camera view{.projection = render::CameraProjection::Orthographic,
                                          .orthographicHeight = 8,
                                          .nearPlane = 0.1f,
                                          .farPlane = 100};
                REQUIRE(render::setSurfaceCamera(surface.value(), {0, 0, -10}, {0, 0, 0, 1}, view));
                Game game;
                const ecs::ComponentId set[] = {ecs::componentIdOf<Ribbon2D>, ecs::componentIdOf<scenes::Transform2D>,
                                                ecs::componentIdOf<scenes::WorldTransform>};
                const ecs::Entity arrow = ecs::createEntity(game.world(), set);
                std::vector<uint8_t> pixels;
                // Lays a trail between two places, and draws it.
                auto lay = [&](const Ribbon2D& ribbon, Vector2 from, Vector2 to) {
                    clearRibbon(game.world(), arrow);
                    *ecs::get<Ribbon2D>(game.world(), arrow) = ribbon;
                    for (int frame = 0; frame <= 12; ++frame)
                    {
                        const float share = std::min(static_cast<float>(frame) / 8, 1.0f);
                        *ecs::get<scenes::Transform2D>(game.world(), arrow) = {
                            {from.x + (to.x - from.x) * share, from.y + (to.y - from.y) * share}, 0, {1, 1}, 0};
                        game.step(0.01);
                        game.scene.render(surface.value());
                    }
                    pixels = test::readPixels(surface.value(), size, size);
                };
                auto at = [&](uint32_t x, uint32_t y) {
                    const size_t i = (size_t{y} * size + x) * 4;
                    return std::array<int, 3>{pixels[i + 2], pixels[i + 1], pixels[i]};
                };
                Ribbon2D ribbon{};
                ribbon.duration = 100;
                ribbon.width = 16; // a meter
                ribbon.color = ribbon.tint = {1, 1, 1, 1};
                ribbon.emitting = true;
                ribbon.materialDataOverLife = {.points = {{0, 0}, {1, 1}}, .count = 2};

                // Its data is its curve's: green toward the tail, black at the entity.
                ribbon.material = test::idOf(71);
                lay(ribbon, {-2, 0}, {2, 0});
                CHECK(at(17, 32)[0] == 0);
                CHECK(at(17, 32)[1] >= at(32, 32)[1]);
                CHECK(at(32, 32)[1] >= at(46, 32)[1]);
                // Moved a meter right, 8 pixels, by its material's offset().
                ribbon.material = test::idOf(72);
                lay(ribbon, {-2, 0}, {2, 0});
                CHECK(at(20, 32) == std::array<int, 3>{0, 0, 0});
                CHECK(at(28, 32) == std::array<int, 3>{255, 255, 255});
                CHECK(at(52, 32) == std::array<int, 3>{255, 255, 255});
                CHECK(at(60, 32) == std::array<int, 3>{0, 0, 0});

                // On a surface of the game's, not the editor's with a camera of its own.
                render::destroySurface(surface.value());
                surface = render::createOffscreenSurface(size, size);
                REQUIRE(surface);
                // On a slope through a pixel camera, 16 pixels across: whole ones, in steps.
                const ecs::ComponentId cameraSet[] = {ecs::componentIdOf<render2d::PixelCamera>,
                                                      ecs::componentIdOf<scenes::Transform2D>,
                                                      ecs::componentIdOf<scenes::WorldTransform>};
                const ecs::Entity camera = ecs::createEntity(game.world(), cameraSet);
                *ecs::get<scenes::Transform2D>(game.world(), camera) = {{0, 0}, 0, {1, 1}, 0};
                *ecs::get<render2d::PixelCamera>(game.world(), camera) = {16, 16, 4, render2d::PixelFit::Exact};
                ribbon.material = {};
                ribbon.width = 2; // of the camera's pixels, 4 a meter
                lay(ribbon, {-1.5f, -0.8f}, {1.5f, 0.7f});
                int lit = 0, broken = 0, rows = 0;
                for (uint32_t y = 0; y < size; y += 4)
                {
                    const int before = lit;
                    for (uint32_t x = 0; x < size; x += 4)
                    {
                        int count = 0;
                        for (uint32_t i = 0; i < 16; ++i)
                        {
                            count += at(x + i % 4, y + i / 4)[0] == 255 ? 1 : 0;
                        }
                        lit += count == 16 ? 1 : 0;
                        broken += count != 0 && count != 16 ? 1 : 0;
                    }
                    rows += lit > before ? 1 : 0;
                }
                CHECK(broken == 0);
                CHECK(lit > 18); // 13 long, 2 wide
                CHECK(lit < 36);
                CHECK(rows >= 6);
                render::destroySurface(surface.value());
                render::shutdown();
            }
        }
        platform::shutdown();
    }

    TEST_CASE("2D particles are snapped to a pixel camera's grid on every backend")
    {
        constexpr uint32_t size = 64;
        REQUIRE(platform::initialize());
        for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
        {
            if (!slag::isBackendAvailable(backend) || !render::initialize(backend))
            {
                continue;
            }
            CAPTURE(static_cast<int>(backend));
            {
                Plugin plugin;
                // Pixels of the art, one here and there.
                EmitterInfo dots = still(1);
                dots.maxParticles = 12;
                dots.boxSize[0] = dots.boxSize[1] = 3;
                test::library[60] = effectFile({dots}, {{.shape = EmitterShape2D::Rectangle}});
                Result<render::SurfaceHandle> surface = render::createOffscreenSurface(size, size);
                REQUIRE(surface);
                Game game;
                const ecs::ComponentId set[] = {ecs::componentIdOf<render2d::PixelCamera>,
                                                ecs::componentIdOf<scenes::Transform2D>,
                                                ecs::componentIdOf<scenes::WorldTransform>};
                const ecs::Entity camera = ecs::createEntity(game.world(), set);
                *ecs::get<scenes::Transform2D>(game.world(), camera) = {{0, 0}, 0, {1, 1}, 0};
                *ecs::get<render2d::PixelCamera>(game.world(), camera) = {16, 16, 4, render2d::PixelFit::Exact};
                playEffect2D(test::idOf(60), {0.07f, 0.03f}, 0, 0, 0, 5);
                for (int frame = 0; frame < 4; ++frame)
                {
                    game.step(0.05);
                    game.scene.render(surface.value());
                }
                const std::vector<uint8_t> pixels = test::readPixels(surface.value(), size, size);
                // Each virtual pixel is four of the window's: all white, or none is.
                int lit = 0, broken = 0;
                for (uint32_t y = 0; y < size; y += 4)
                {
                    for (uint32_t x = 0; x < size; x += 4)
                    {
                        int count = 0;
                        for (uint32_t i = 0; i < 16; ++i)
                        {
                            count += pixels[((y + i / 4) * size + x + i % 4) * 4] == 255 ? 1 : 0;
                        }
                        lit += count == 16 ? 1 : 0;
                        broken += count != 0 && count != 16 ? 1 : 0;
                    }
                }
                CHECK(broken == 0);
                CHECK(lit > 6);
                CHECK(lit <= 12);
                render::destroySurface(surface.value());
                render::shutdown();
            }
        }
        platform::shutdown();
    }
}
