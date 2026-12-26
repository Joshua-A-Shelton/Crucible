// The official Particles plugin (ADR 0185): emitters make, move, and sort
// their particles as they say, whatever the frame rate; effects play on
// entities and by call, stop, and are drawn.

#include "Emitter.h"
#include "Particles.h"
#include "TestModels.h"

#include <crucible/AssetLoads.h>
#include <crucible/Camera.h>
#include <crucible/Ecs.h>
#include <crucible/Jobs.h>
#include <crucible/Platform.h>
#include <crucible/Render.h>
#include <crucible/RenderCommands.h>
#include <crucible/Transform.h>
#include <crucible/Wind.h>

#include <doctest/doctest.h>
#include <slag/Slag.h>

#include <algorithm>
#include <cmath>
#include <cstring>
#include <vector>

using namespace crucible;
using namespace crucible::particles;
using crucible::render::ParticleQuad;

namespace {

constexpr float degrees = 3.14159265f / 180;

EmitterInfo steady()
{
    EmitterInfo info{};
    info.material = test::idOf(20);
    info.maxParticles = 1000;
    info.duration = 1;
    info.looping = 1;
    info.rate = 100;
    info.lifetime[0] = info.lifetime[1] = 1;
    info.speed[0] = info.speed[1] = 1;
    info.size[0] = info.size[1] = 0.5f;
    std::fill_n(info.colorA, 3, 1.0f);
    std::fill_n(info.colorB, 3, 1.0f);
    info.turbulenceSize = 1;
    info.columns = info.rows = 1;
    return info;
}

std::vector<LifeRow> constant()
{
    return std::vector<LifeRow>(lifeRows, LifeRow{1, 1, 1, 1, {1, 1, 1}, 0});
}

// An emitter by itself.
struct Bench
{
    EmitterInfo info = steady();
    std::vector<EmitterBurst> bursts;
    std::vector<LifeRow> life = constant();
    Emitter emitter;
    Matrix4x4 from = Matrix4x4::identity();
    Matrix4x4 to = Matrix4x4::identity();
    render::BlowingWind wind{};
    Vector3 forward{0, 0, 1};
    double time = 0;
    bool emitting = true;

    void step(float seconds)
    {
        emitter.step({.info = &info,
                      .bursts = bursts,
                      .life = life,
                      .from = from,
                      .to = to,
                      .time = time,
                      .seconds = seconds,
                      .seed = 7,
                      .emitting = emitting && !Emitter::ended(info, time),
                      .wind = wind,
                      .forward = forward});
        time += static_cast<double>(seconds);
        from = to;
    }
    void run(float seconds, float frame)
    {
        for (float at = 0; at < seconds - frame * 0.5f; at += frame)
        {
            step(frame);
        }
    }
    std::span<const ParticleQuad> quads() const
    {
        return emitter.quads();
    }
};

float ageOf(const ParticleQuad& quad)
{
    return static_cast<float>(quad.ageRandom & 0xffff) / 65535.0f;
}

float randomOf(const ParticleQuad& quad)
{
    return static_cast<float>(quad.ageRandom >> 16) / 65535.0f;
}

float halfOf(uint32_t half)
{
    return half == 0 ? 0
                     : std::ldexp(1.0f + static_cast<float>(half & 0x3ff) / 1024.0f, static_cast<int>(half >> 10) - 15);
}

std::vector<uint8_t> effectFile(const std::vector<EmitterInfo>& emitters, const std::vector<EmitterBurst>& bursts = {})
{
    std::vector<LifeRow> life;
    for (size_t i = 0; i < emitters.size(); ++i)
    {
        const std::vector<LifeRow> one = constant();
        life.insert(life.end(), one.begin(), one.end());
    }
    binary::Writer* writer = binary::createWriter(particlesFileKind, particlesFileVersion);
    test::addSection(writer, binary::tag("EMIT"), emitters);
    test::addSection(writer, binary::tag("BRST"), bursts);
    test::addSection(writer, binary::tag("LIFE"), life);
    test::addSection(writer, binary::tag("NAME"), std::vector<char>{'A'});
    return test::fileBytes(writer);
}

// A puff: 10 at once, half a second long.
EmitterInfo puff()
{
    EmitterInfo info = steady();
    info.looping = 0;
    info.duration = 0;
    info.rate = 0;
    info.burstCount = 1;
    info.lifetime[0] = info.lifetime[1] = 0.5f;
    return info;
}

// A world the plugin steps, as the game loop would. World transforms aren't
// brought up to date first, as they aren't in the editor's Play.
struct Game
{
    test::Scene scene;

    ecs::World& world()
    {
        return *scene.world;
    }
    void step(double seconds = 0.1)
    {
        loop::SystemContext context{};
        context.world = &world();
        context.deltaSeconds = seconds;
        passParticleTime(context, nullptr);
        stepParticles(context, nullptr);
    }
    // Alive once the last step is over.
    uint32_t alive()
    {
        step(0);
        return particleStats().particles;
    }
    ecs::Entity entity(assets::AssetId effect, bool playOnStart, Vector3 at = {})
    {
        const ecs::ComponentId set[] = {ecs::componentIdOf<ParticleEffect>, ecs::componentIdOf<scenes::LocalTransform>,
                                        ecs::componentIdOf<scenes::WorldTransform>};
        const ecs::Entity made = ecs::createEntity(world(), set);
        *ecs::get<ParticleEffect>(world(), made) = {effect, playOnStart};
        *ecs::get<scenes::LocalTransform>(world(), made) = {at, {0, 0, 0, 1}, {1, 1, 1}};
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

} // namespace

TEST_CASE("An emitter makes what its rate says at any frame rate")
{
    std::vector<std::vector<ParticleQuad>> made;
    for (const float frame : {1.0f / 8, 1.0f / 32, 1.0f / 128})
    {
        CAPTURE(frame);
        Bench bench;
        bench.run(3, frame);
        // The one made at the very start of the last second is over.
        CHECK(bench.emitter.count() == 99);
        made.emplace_back(bench.quads().begin(), bench.quads().end());
        std::sort(made.back().begin(), made.back().end(),
                  [](const ParticleQuad& a, const ParticleQuad& b) { return ageOf(a) < ageOf(b); });
    }
    for (size_t i = 0; i < made[0].size(); ++i)
    {
        for (size_t rate = 1; rate < made.size(); ++rate)
        {
            // The same particles, in the same places.
            CHECK(randomOf(made[rate][i]) == doctest::Approx(randomOf(made[0][i])));
            CHECK(ageOf(made[rate][i]) == doctest::Approx(ageOf(made[0][i])).epsilon(0.001));
            CHECK(made[rate][i].position.y == doctest::Approx(made[0][i].position.y).epsilon(0.001));
        }
        CHECK(made[0][i].position.y == doctest::Approx(ageOf(made[0][i])).epsilon(0.001)); // 1 m/s for 1 s
    }
}

TEST_CASE("Bursts come once a loop and the most alive is kept to")
{
    Bench bench;
    bench.info.rate = 0;
    bench.info.delay = 0.5f;
    bench.info.lifetime[0] = bench.info.lifetime[1] = 0.25f;
    bench.bursts = {{0, 5}, {0.5f, 3}};
    std::vector<size_t> counts;
    for (int i = 0; i < 20; ++i) // to 2.5 s; halfway between the changes
    {
        bench.step(i == 0 ? 0.0625f : 0.125f);
        counts.push_back(bench.emitter.count());
    }
    CHECK(counts == std::vector<size_t>{0, 0, 0, 0, 5, 5, 0, 0, 3, 3, 0, 0, 5, 5, 0, 0, 3, 3, 0, 0});

    Bench once;
    once.info.looping = 0;
    once.info.rate = 0;
    once.bursts = {{0, 5}, {1, 3}};
    once.info.lifetime[0] = once.info.lifetime[1] = 100;
    once.run(3, 0.1f);
    CHECK(once.emitter.count() == 8);
    CHECK(Emitter::ended(once.info, once.time));

    Bench crowded;
    crowded.info.maxParticles = 30;
    crowded.info.lifetime[0] = crowded.info.lifetime[1] = 10;
    crowded.run(2, 0.05f);
    CHECK(crowded.emitter.count() == 30);

    // A frame that took far too long.
    Bench stalled;
    stalled.info.maxParticles = 50;
    stalled.info.rate = 100000;
    stalled.step(30);
    CHECK(stalled.emitter.count() <= 50);

    // Stopped, the living finish.
    Bench stopped;
    stopped.run(0.5f, 0.0625f); // 1/16 s, so no rounding adds one
    const size_t before = stopped.emitter.count();
    CHECK(before == 50);
    stopped.emitting = false;
    stopped.step(0.25f);
    CHECK(stopped.emitter.count() == before);
    stopped.step(1);
    CHECK(stopped.emitter.count() == 0);
}

TEST_CASE("Shapes start particles where they say")
{
    auto after = [](EmitterShape shape, bool surface, float speed, float angle = 0) {
        Bench bench;
        bench.info.rate = 0;
        bench.bursts = {{0, 800}};
        bench.info.shape = shape;
        bench.info.radius = 2;
        bench.info.angle = angle;
        bench.info.boxSize[0] = 2;
        bench.info.boxSize[1] = 4;
        bench.info.boxSize[2] = 6;
        bench.info.surfaceOnly = surface ? 1 : 0;
        bench.info.speed[0] = bench.info.speed[1] = speed;
        bench.step(0.5f);
        REQUIRE(bench.emitter.count() == 800);
        return std::vector<ParticleQuad>(bench.quads().begin(), bench.quads().end());
    };
    auto level = [](Vector3 p) {
        return std::sqrt(p.x * p.x + p.z * p.z);
    };
    for (const ParticleQuad& quad : after(EmitterShape::Point, false, 2))
    {
        REQUIRE(length(quad.position - Vector3{0, 1, 0}) < 1e-4f);
    }
    float least = 100, most = 0;
    for (const ParticleQuad& quad : after(EmitterShape::Sphere, false, 0))
    {
        least = std::min(least, length(quad.position));
        most = std::max(most, length(quad.position));
    }
    CHECK(least < 0.6f);
    CHECK(most > 1.9f);
    CHECK(most <= 2.001f);
    for (const ParticleQuad& quad : after(EmitterShape::Sphere, true, 2)) // from its surface, 1 m further out
    {
        REQUIRE(length(quad.position) == doctest::Approx(3).epsilon(0.001));
    }
    for (const ParticleQuad& quad : after(EmitterShape::Cone, false, 2, 30 * degrees))
    {
        REQUIRE(level(quad.position) <= 2.501f);
        REQUIRE(quad.position.y >= std::cos(30 * degrees) - 0.001f);
    }
    for (const ParticleQuad& quad : after(EmitterShape::Cone, true, 2, 30 * degrees))
    {
        REQUIRE(level(quad.position) == doctest::Approx(2.5).epsilon(0.001));
    }
    int inside = 0;
    for (const ParticleQuad& quad : after(EmitterShape::Box, false, 0))
    {
        const Vector3 p = quad.position;
        REQUIRE((std::fabs(p.x) <= 1 && std::fabs(p.y) <= 2 && std::fabs(p.z) <= 3));
        inside += std::fabs(p.x) < 0.9f && std::fabs(p.y) < 1.8f && std::fabs(p.z) < 2.7f ? 1 : 0;
    }
    CHECK(inside > 500);
    for (const ParticleQuad& quad : after(EmitterShape::Box, true, 0))
    {
        const Vector3 p = quad.position;
        REQUIRE((std::fabs(p.x) == 1 || std::fabs(p.y) == 2 || std::fabs(p.z) == 3));
    }
    for (const ParticleQuad& quad : after(EmitterShape::Ring, false, 2, 90 * degrees))
    {
        REQUIRE(level(quad.position) == doctest::Approx(2).epsilon(0.001));
        REQUIRE(quad.position.y == doctest::Approx(1).epsilon(0.001));
    }
}

TEST_CASE("Forces and lives change how particles move and look")
{
    Bench falling;
    falling.info.rate = 0;
    falling.bursts = {{0, 1}};
    falling.info.speed[0] = falling.info.speed[1] = 0;
    falling.info.lifetime[0] = falling.info.lifetime[1] = 10;
    falling.info.gravity = 1;
    falling.run(1, 0.001f);
    CHECK(falling.quads()[0].position.y == doctest::Approx(-4.905).epsilon(0.01));

    Bench slowing;
    slowing.info = falling.info;
    slowing.bursts = falling.bursts;
    slowing.info.gravity = 0;
    slowing.info.speed[0] = slowing.info.speed[1] = 2;
    slowing.info.drag = 2;
    slowing.run(5, 0.001f);
    CHECK(slowing.quads()[0].position.y == doctest::Approx(1).epsilon(0.01)); // speed / drag

    Bench blown;
    blown.info = falling.info;
    blown.bursts = falling.bursts;
    blown.info.gravity = 0;
    blown.info.wind = 0.5f;
    blown.wind = {.velocity = {4, 0, 0}};
    blown.run(1, 0.01f);
    CHECK(blown.quads()[0].position.x == doctest::Approx(2).epsilon(0.001));

    Bench swirled;
    swirled.info = falling.info;
    swirled.info.gravity = 0;
    swirled.info.shape = EmitterShape::Box;
    std::fill_n(swirled.info.boxSize, 3, 20.0f);
    swirled.info.turbulence = 1;
    swirled.info.turbulenceSize = 3;
    swirled.bursts = {{0, 400}};
    swirled.step(0.1f);
    float speed = 0;
    REQUIRE(swirled.emitter.count() == 400);
    const std::vector<ParticleQuad> then(swirled.quads().begin(), swirled.quads().end());
    swirled.step(0.1f);
    for (size_t i = 0; i < then.size(); ++i)
    {
        speed += length(swirled.quads()[i].position - then[i].position) / 0.1f / 400;
    }
    CHECK(speed > 0.6f);
    CHECK(speed < 1.4f);

    Bench living;
    living.info.rate = 0;
    living.bursts = {{0, 1}};
    living.info.columns = 4;
    living.info.rows = 2;
    for (uint32_t i = 0; i < lifeRows; ++i)
    {
        const float age = static_cast<float>(i) / static_cast<float>(lifeRows - 1);
        living.life[i] = {2 * age, 0, 1, 1 - age, {1, age, 0}, 0};
    }
    living.step(0.5f);
    const ParticleQuad half = living.quads()[0];
    CHECK(halfOf(half.size & 0xffff) == doctest::Approx(0.5).epsilon(0.001));
    CHECK(halfOf(half.size >> 16) == doctest::Approx(0.5).epsilon(0.001));
    CHECK(half.position.y == 0);
    CHECK((half.color & 0xff) == 255);
    CHECK((half.color >> 8 & 0xff) == 128);
    CHECK((half.color >> 24) == 128);
    CHECK((half.turnFrame >> 16) == 896); // 3.5, halfway through eight frames

    Bench streak;
    streak.info.rate = 0;
    streak.bursts = {{0, 1}};
    streak.info.facing = static_cast<uint32_t>(render::ParticleFacing::Along);
    streak.info.speed[0] = streak.info.speed[1] = 4;
    streak.info.stretch = 0.25f;
    streak.step(0.5f);
    CHECK(halfOf(streak.quads()[0].size & 0xffff) == doctest::Approx(0.5));
    CHECK(halfOf(streak.quads()[0].size >> 16) == doctest::Approx(1.5));
    CHECK(streak.emitter.boundsMax.y == doctest::Approx(2 + 0.5 * std::sqrt(0.25 + 2.25)));
}

TEST_CASE("Particles are left behind or carried along")
{
    for (const EmitterSpace space : {EmitterSpace::World, EmitterSpace::Local})
    {
        CAPTURE(static_cast<int>(space));
        Bench bench;
        bench.info.space = space;
        bench.info.speed[0] = bench.info.speed[1] = 0;
        // Twice as large, on its side, and 8 m/s to the right.
        const Matrix4x4 turned = Matrix4x4::scale({2, 2, 2}) * Matrix4x4::rotationZ(-90 * degrees);
        bench.from = turned;
        for (int i = 1; i <= 4; ++i)
        {
            bench.to = turned * Matrix4x4::translation({static_cast<float>(i), 0, 0});
            bench.step(0.125f);
        }
        REQUIRE(bench.emitter.count() == 50);
        CHECK(halfOf(bench.quads()[0].size & 0xffff) == doctest::Approx(1));
        for (const ParticleQuad& quad : bench.quads())
        {
            // Evenly along the way, though a dozen were made each frame.
            REQUIRE(quad.position.x ==
                    doctest::Approx(space == EmitterSpace::World ? 4 - ageOf(quad) * 8 : 4).epsilon(0.001));
        }

        Bench going;
        going.info.space = space;
        going.info.rate = 0;
        going.bursts = {{0, 1}};
        going.info.gravity = 1;
        going.from = going.to = turned;
        going.step(0.5f);
        const Vector3 at = going.quads()[0].position; // up is now right, at twice the speed
        CHECK(at.x == doctest::Approx(1).epsilon(0.001));
        CHECK(at.y < -1); // and down is still down
        CHECK(std::fabs(at.z) < 1e-4f);
    }
}

TEST_CASE("An emitter sorts its particles farthest first")
{
    for (const uint32_t count : {100u, 9000u}) // the second in several jobs
    {
        CAPTURE(count);
        Bench bench;
        bench.info.maxParticles = 10000;
        bench.info.rate = 0;
        bench.info.shape = EmitterShape::Box;
        std::fill_n(bench.info.boxSize, 3, 10.0f);
        bench.info.sorted = 1;
        bench.bursts = {{0, count}};
        bench.forward = {0, 0, 1};
        bench.step(0.25f);
        auto disorder = [&](Vector3 forward) {
            float worst = 0;
            for (size_t i = 1; i < bench.quads().size(); ++i)
            {
                worst = std::max(worst,
                                 dot(bench.quads()[i].position, forward) - dot(bench.quads()[i - 1].position, forward));
            }
            return worst;
        };
        REQUIRE(bench.emitter.count() == count);
        CHECK(disorder({0, 0, 1}) < 0.001f);
        bench.emitter.sort({0.6f, 0, -0.8f});
        CHECK(disorder({0.6f, 0, -0.8f}) < 0.001f);
        for (const ParticleQuad& quad : bench.quads())
        {
            REQUIRE((quad.position.x >= bench.emitter.boundsMin.x && quad.position.x <= bench.emitter.boundsMax.x));
        }
    }
}

TEST_CASE("An effect's file is checked as it's read")
{
    EmitterInfo info = puff();
    EffectData data;
    CHECK(data.read(effectFile({info}, {{0, 10}})));
    CHECK(data.burstsOf(0).size() == 1);
    CHECK(data.lifeOf(0).size() == lifeRows);
    CHECK_FALSE(data.read(effectFile({info}))); // a burst it hasn't
    info.lifetime[0] = 0;
    CHECK_FALSE(data.read(effectFile({info}, {{0, 10}})));
    CHECK_FALSE(data.read({}));
}

TEST_CASE("Effects play on entities and by call")
{
    Plugin plugin;
    const assets::AssetId fire = test::idOf(60), hit = test::idOf(61);
    test::library[60] = effectFile({steady()});
    test::library[61] = effectFile({puff()}, {{0, 10}});
    Game game;

    const ecs::Entity torch = game.entity(fire, true), unlit = game.entity(fire, false);
    game.step(0.5);
    CHECK(game.alive() == 50);
    CHECK(isEntityEffectPlaying(game.world(), torch));
    CHECK_FALSE(isEntityEffectPlaying(game.world(), unlit));
    playEntityEffect(game.world(), unlit);
    game.step(0.25);
    CHECK(isEntityEffectPlaying(game.world(), unlit));
    CHECK(game.alive() == 100);
    CHECK(particleStats().effects == 2);

    // Stopped, it finishes; cleared, it's gone.
    stopEntityEffect(game.world(), unlit, true);
    CHECK_FALSE(isEntityEffectPlaying(game.world(), unlit));
    CHECK(game.alive() == 75);
    stopEntityEffect(game.world(), torch, false);
    CHECK(isEntityEffectPlaying(game.world(), torch));
    game.step(2);
    CHECK_FALSE(isEntityEffectPlaying(game.world(), torch));
    CHECK(game.alive() == 0);

    // Given another effect as it plays, it goes on with that one; a stopped
    // one doesn't start.
    playEntityEffect(game.world(), torch);
    game.step(0.25);
    ecs::get<ParticleEffect>(game.world(), torch)->effect = hit;
    ecs::get<ParticleEffect>(game.world(), unlit)->effect = hit;
    game.step(0.1);
    CHECK(game.alive() == 35);
    CHECK_FALSE(isEntityEffectPlaying(game.world(), unlit));

    // By call, with no entity; many at once; and each for as long as it lasts.
    const uint32_t entities = ecs::entityCount(game.world());
    const PlayingEffect one = playEffect(hit, {5, 0, 0}, {0, 0, 0, 1}, 0);
    CHECK(isEffectPlaying(one));
    game.step(0.1);
    CHECK(game.alive() == 45);
    CHECK(ecs::entityCount(game.world()) == entities);
    game.step(1);
    CHECK_FALSE(isEffectPlaying(one));
    CHECK(game.alive() == 0);
    const PlayingEffect next = playEffect(hit, {5, 0, 0}, {0, 0, 0, 1}, 0);
    CHECK((next.index == one.index || next.generation != one.generation));
    stopEffect(one, true); // another's by now
    CHECK(isEffectPlaying(next));
    stopEffect(next, true);
    CHECK_FALSE(isEffectPlaying(next));
    CHECK_FALSE(isEffectPlaying({}));
    CHECK(playEffect({}, {}, {0, 0, 0, 1}, 0).generation == 0);
    CHECK(isEffectPlaying(playEffect(hit, {}, {0, 0, 0, 1}, 0)));

    // Its entity gone, what's alive finishes.
    const ecs::Entity brief = game.entity(fire, true);
    game.step(0.25);
    ecs::destroyEntity(game.world(), brief);
    game.step(0.05);
    CHECK(game.alive() == 35); // 25 of its own, and the last call's ten
    game.step(2);
    game.step(0);
    CHECK(particleStats().effects == 0);

    // Reimported, it starts over.
    const PlayingEffect again = playEffect(fire, {}, {0, 0, 0, 1}, 3);
    game.step(0.5);
    CHECK(game.alive() == 50);
    EmitterInfo sparse = steady();
    sparse.rate = 10;
    test::library[60] = effectFile({sparse});
    CHECK(reloadParticles(fire));
    CHECK_FALSE(reloadParticles(test::idOf(99)));
    game.step(0.5);
    CHECK(game.alive() == 5);
    CHECK(isEffectPlaying(again));

    // One that can't be read plays nothing, and is over.
    test::library[62] = {1, 2, 3};
    const PlayingEffect broken = playEffect(test::idOf(62), {}, {0, 0, 0, 1}, 0);
    game.step(0.1);
    CHECK_FALSE(isEffectPlaying(broken));
}

TEST_CASE("A teleported effect makes nothing on the way")
{
    Plugin plugin;
    EmitterInfo trail = steady();
    trail.speed[0] = trail.speed[1] = 0;
    trail.lifetime[0] = trail.lifetime[1] = 0.05f; // only the last half of a step's are left after it
    test::library[60] = effectFile({trail});
    for (const bool teleports : {false, true})
    {
        CAPTURE(teleports);
        Game game;
        const ecs::Entity torch = game.entity(test::idOf(60), true);
        game.step();
        game.step();
        if (teleports)
        {
            REQUIRE(scenes::teleport(game.world(), torch, Vector3{100, 0, 0}));
        }
        else
        {
            ecs::get<scenes::LocalTransform>(game.world(), torch)->position = {100, 0, 0};
        }
        game.step();
        const EffectCost cost = effectCost(game.world(), {}, {0, 0, -10}, {0, 0, 0, 1}, {1, 1});
        REQUIRE(cost.particles > 0);                 // it goes on
        CHECK((cost.boundsMin.x > 99) == teleports); // the earliest from halfway there
        CHECK(cost.boundsMin.x > 45);
    }
}

TEST_CASE("Effects hold while the game is paused and end when it stops")
{
    Plugin plugin;
    test::library[60] = effectFile({steady()});
    Game game;
    game.entity(test::idOf(60), true);
    const PlayingEffect called = playEffect(test::idOf(60), {}, {0, 0, 0, 1}, 0);
    game.step(0.5);
    REQUIRE(game.alive() == 100);

    // As the editor's Pause: drawing phases go on, and gameplay ones don't.
    loop::SystemContext context{};
    context.world = &game.world();
    context.deltaSeconds = 0.25;
    for (int frame = 0; frame < 3; ++frame)
    {
        stepParticles(context, nullptr);
    }
    CHECK(game.alive() == 100);

    // Stopped, the world stays.
    CHECK(isEffectPlaying(called));
    endParticles(context, nullptr);
    CHECK_FALSE(isEffectPlaying(called));
    CHECK(particleStats().effects == 0);
    CHECK(particleStats().particles == 0);
    game.step(0.25); // and played again, it starts from nothing
    CHECK(game.alive() == 25);
}

TEST_CASE("The editor plays effects where no game runs")
{
    Plugin plugin;
    const assets::AssetId fire = test::idOf(60), hit = test::idOf(61);
    test::library[60] = effectFile({steady()});
    test::library[61] = effectFile({puff()}, {{0, 10}});
    Game game;
    const ecs::Entity torch = game.entity(fire, true), unlit = game.entity(fire, false);
    auto edit = [&](std::span<const ecs::Entity> playing, bool all, float seconds) {
        stepEditedEffects(game.world(), playing, all, seconds, false);
    };
    auto alive = [&] {
        return effectCost(game.world(), {}, {0, 0, -10}, {0, 0, 0, 1}, {1, 1}).particles;
    };

    // Only what's named, whatever its playOnStart; or everything.
    edit({}, false, 0.5f);
    CHECK(alive() == 0);
    edit(std::span(&unlit, 1), false, 0.5f);
    CHECK(alive() == 50);
    edit({}, true, 0.25f);
    CHECK(alive() == 100);
    edit(std::span(&torch, 1), false, 0.25f);
    CHECK(alive() == 50); // the other's went at once
    edit(std::span(&torch, 1), false, 0);
    CHECK(alive() == 50); // held
    restartEditedEffects(game.world());
    CHECK(alive() == 0);
    edit(std::span(&torch, 1), false, 0.25f);
    CHECK(alive() == 25);
    CHECK(particleStats().effects == 0); // the game's

    // One that ends plays again, half a second later.
    ecs::get<ParticleEffect>(game.world(), torch)->effect = hit;
    edit(std::span(&torch, 1), false, 0.1f);
    CHECK(alive() == 10);
    int ends = 0;
    uint32_t before = 10;
    for (int frame = 0; frame < 40; ++frame)
    {
        edit(std::span(&torch, 1), false, 0.1f);
        const uint32_t now = alive();
        ends += before != 0 && now == 0 ? 1 : 0;
        before = now;
    }
    CHECK(ends >= 3);

    // A game starting there starts from nothing, and the editor leaves it be.
    edit({}, true, 0.5f);
    ecs::get<ParticleEffect>(game.world(), torch)->effect = fire;
    game.step(0.25);
    CHECK(game.alive() == 25);
    edit({}, true, 0.5f);
    CHECK(game.alive() == 25);
}

TEST_CASE("An effect changes as it plays")
{
    Plugin plugin;
    const assets::AssetId fire = test::idOf(60);
    EmitterInfo info = steady();
    info.lifetime[0] = info.lifetime[1] = 10;
    test::library[60] = effectFile({info});
    Game game;
    const ecs::Entity torch = game.entity(fire, true);
    auto edit = [&](float seconds) {
        stepEditedEffects(game.world(), std::span(&torch, 1), false, seconds, false);
    };
    auto alive = [&] {
        return effectCost(game.world(), {}, {0, 0, -10}, {0, 0, 0, 1}, {1, 1}).particles;
    };
    auto change = [&](const std::vector<EmitterInfo>& emitters) {
        const std::vector<LifeRow> life(emitters.size() * lifeRows, LifeRow{1, 1, 1, 1, {1, 1, 1}, 0});
        return changeParticles(fire, emitters, {}, life, {});
    };
    edit(0.5f);
    CHECK(alive() == 50);

    // Fewer from now on, and those there go on.
    info.rate = 10;
    CHECK(change({info}));
    CHECK(alive() == 50);
    edit(0.25f);
    CHECK(alive() == 53);
    info.rate = 100;
    CHECK(change({info}));
    edit(0.125f);
    CHECK(alive() == 66);

    // An emitter more, and one less.
    CHECK(change({info, info}));
    edit(0.125f);
    CHECK(alive() == 90);
    CHECK(change({info}));
    CHECK(alive() == 78);

    // Hidden, or in another space, they start over.
    info.maxParticles = 0;
    CHECK(change({info}));
    CHECK(alive() == 0);
    edit(0.25f);
    CHECK(alive() == 0);
    info.maxParticles = 1000;
    CHECK(change({info}));
    edit(0.25f);
    CHECK(alive() == 25);
    info.space = info.space == EmitterSpace::World ? EmitterSpace::Local : EmitterSpace::World;
    CHECK(change({info}));
    CHECK(alive() == 0);

    // Not sound: as it was.
    EmitterInfo unsound = info;
    unsound.lifetime[0] = 0;
    CHECK_FALSE(change({unsound}));
    edit(0.25f);
    CHECK(alive() == 25);

    // The imported one again.
    CHECK(reloadParticles(fire));
    edit(0.5f);
    CHECK(alive() == 50);
}

TEST_CASE("What an effect covers is told from where it's seen")
{
    Plugin plugin;
    EmitterInfo still = puff();
    still.lifetime[0] = still.lifetime[1] = 100;
    still.shape = EmitterShape::Sphere;
    still.radius = 0;
    still.speed[0] = still.speed[1] = 0;
    still.size[0] = still.size[1] = 1;
    test::library[60] = effectFile({still}, {{0, 10}});
    Game game;
    const ecs::Entity torch = game.entity(test::idOf(60), true);
    stepEditedEffects(game.world(), std::span(&torch, 1), false, 0.1f, false);
    stepEditedEffects(game.world(), std::span(&torch, 1), false, 0, false);
    auto coverage = [&](Vector3 camera, Vector2 slopes) {
        return effectCost(game.world(), {}, camera, {0, 0, 0, 1}, slopes).coverage;
    };
    // Ten squares a meter wide, 10 m away, in a view 20 m by 10 m there.
    CHECK(coverage({0, 0, -10}, {1, 0.5f}) == doctest::Approx(10.0 / 200).epsilon(0.01));
    CHECK(coverage({0, 0, -5}, {1, 0.5f}) == doctest::Approx(10.0 / 50).epsilon(0.01));
    CHECK(coverage({0, 0, -0.1f}, {1, 0.5f}) == doctest::Approx(10).epsilon(0.01));       // the whole view, ten times
    CHECK(coverage({10, 0, -10}, {1, 0.5f}) == doctest::Approx(5.0 / 200).epsilon(0.01)); // half out of it
    CHECK(coverage({0, 0, 10}, {1, 0.5f}) == 0);                                          // behind
}

TEST_CASE("An effect's particles go with its world")
{
    Plugin plugin;
    test::library[60] = effectFile({steady()});
    PlayingEffect playing;
    {
        Game game;
        game.entity(test::idOf(60), true);
        playing = playEffect(test::idOf(60), {}, {0, 0, 0, 1}, 0);
        game.step(0.5);
        CHECK(isEffectPlaying(playing));
    }
    CHECK_FALSE(isEffectPlaying(playing));
    Game next;
    CHECK(next.alive() == 0);
    CHECK(particleStats().effects == 0);
}

TEST_CASE("Effects step on the job system")
{
    REQUIRE(jobs::initialize(4));
    {
        Plugin plugin;
        EmitterInfo many = steady();
        many.maxParticles = 20000;
        many.rate = 10000;
        many.shape = EmitterShape::Sphere;
        many.radius = 3;
        many.sorted = 1;
        many.turbulence = 1;
        test::library[60] = effectFile({many, steady()});
        test::library[61] = effectFile({puff()}, {{0, 10}});
        Game game;
        game.entity(test::idOf(60), true);
        assets::startLoads(game.world());
        assets::waitForLoads();
        for (int frame = 0; frame < 120; ++frame)
        {
            const PlayingEffect hit = playEffect(test::idOf(61), {}, {0, 0, 0, 1}, 0);
            game.step(1.0 / 64);
            if (frame % 3 == 0)
            {
                stopEffect(hit, frame % 2 == 0);
            }
            assets::publishLoads();
        }
        CHECK(game.alive() > 10000);
    }
    jobs::shutdown();
}

TEST_SUITE("gpu")
{
    TEST_CASE("Effects are drawn on every backend")
    {
        std::vector<uint8_t> shader = test::readFile(CRUCIBLE_SHADER_DIR "/TestParticles.crshader");
        const test::TypeLayout layout = test::typeNamed(shader, "Puff");
        constexpr uint32_t width = 128, height = 64;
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
                test::library[7] = shader;
                test::library[20] =
                    test::materialFile(test::idOf(7), layout.index, layout.defaults, assets::AlphaMode::Blend);
                EmitterInfo cloud = puff();
                cloud.lifetime[0] = cloud.lifetime[1] = 100;
                cloud.shape = EmitterShape::Sphere;
                cloud.radius = 1;
                cloud.speed[0] = cloud.speed[1] = 0;
                cloud.size[0] = cloud.size[1] = 0.7f;
                cloud.sorted = 1;
                test::library[60] = effectFile({cloud}, {{0, 50}});
                Result<render::SurfaceHandle> surface = render::createOffscreenSurface(width, height);
                REQUIRE(surface);
                const render::Camera camera{
                    .projection = render::CameraProjection::Perspective, .fieldOfViewY = 0.9f, .nearPlane = 0.1f};
                REQUIRE(render::setSurfaceCamera(surface.value(), {0, 0, -10}, {0, 0, 0, 1}, camera));
                Game game;
                auto lit = [&] {
                    for (int frame = 0; frame < 3; ++frame)
                    {
                        game.step(0.01);
                        game.scene.render(surface.value());
                    }
                    const std::vector<uint8_t> pixels = test::readPixels(surface.value(), width, height);
                    int left = 0, right = 0;
                    for (uint32_t at = 0; at < width * height; ++at)
                    {
                        (at % width < width / 2 ? left : right) += pixels[at * 4 + 1] > 40 ? 1 : 0;
                    }
                    return std::pair(left, right);
                };
                CHECK(lit() == std::pair(0, 0));
                const PlayingEffect left = playEffect(test::idOf(60), {-4, 0, 0}, {0, 0, 0, 1}, 1);
                const auto [there, none] = lit();
                CHECK(there > 60);
                CHECK(none == 0);
                CHECK(particleStats().batches == 1);
                game.entity(test::idOf(60), true, {4, 0, 0});
                CHECK(lit().second > 60);

                // The editor's heat view: near black for none, brighter for more.
                REQUIRE(render::addEditorSteps(0));
                render::setSurfaceOverdraw(surface.value(), true);
                game.scene.render(surface.value());
                const std::vector<uint8_t> heat = test::readPixels(surface.value(), width, height);
                int dark = 0, bright = 0;
                for (uint32_t at = 0; at < width * height; ++at)
                {
                    const int most = std::max({heat[at * 4], heat[at * 4 + 1], heat[at * 4 + 2]});
                    dark += most < 40 ? 1 : 0;
                    bright += most > 150 ? 1 : 0;
                }
                CHECK(dark > static_cast<int>(width * height) / 2);
                CHECK(bright > 60);
                render::setSurfaceOverdraw(surface.value(), false);
                for (const char* step : {"Grid", "Pick", "Overdraw", "SelectionOutline"})
                {
                    REQUIRE(render::removeStep(0, step));
                }
                stopEffect(left, true);
                const auto [gone, stays] = lit();
                CHECK(gone == 0);
                CHECK(stays > 60);
                render::destroySurface(surface.value());
                render::shutdown(); // while the plugin still has its materials
                CHECK(particleStats().effects == 0);
            }
        }
        platform::shutdown();
    }
}
