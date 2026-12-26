// Ribbons (ADR 0185): a trail is round and as long as its time at any frame
// rate, its texture lies as it says, and it begins and ends when emitting, or
// an animation window, does.

#include "AnimationTestSupport.h"
#include "Ribbons.h"

#include <crucible/AssetLoads.h>
#include <crucible/HitboxSweeps.h>
#include <crucible/Jobs.h>
#include <crucible/Sprite.h>

#include <chrono>
#include <cstdio>

using namespace crucible;
using namespace crucible::particles;
using crucible::render::ParticleQuad;

namespace {

constexpr float pi = 3.14159265f;

Ribbon plain()
{
    Ribbon ribbon{};
    ribbon.duration = 0.5f;
    ribbon.width = 0.4f;
    ribbon.color = {1, 1, 1, 1};
    ribbon.tint = {1, 1, 1, 1};
    ribbon.widthOverLife = ribbon.opacityOverLife = {{{0, 1}, {1, 0}}, 2};
    ribbon.emitting = true;
    return ribbon;
}

float widthOf(const ParticleQuad& point)
{
    const uint32_t half = point.size & 0xffff;
    return half == 0 ? 0
                     : std::ldexp(1.0f + static_cast<float>(half & 0x3ff) / 1024.0f, static_cast<int>(half >> 10) - 15);
}

float textureOf(const ParticleQuad& point)
{
    return std::bit_cast<float>(point.turnFrame);
}

float ageOf(const ParticleQuad& point)
{
    return static_cast<float>(point.ageRandom & 0xffff) / 65535.0f;
}

float opacityOf(const ParticleQuad& point)
{
    return static_cast<float>(point.color >> 24) / 255.0f;
}

// A trail laid along a path at a frame rate, for `seconds`.
template <class Path>
Trail laid(const Ribbon& ribbon, double seconds, double frame, Path&& path)
{
    Trail trail;
    trail.begin(0, nullptr);
    const int frames = static_cast<int>(std::lround(seconds / frame));
    for (int i = 0; i <= frames; ++i)
    {
        const double now = i * frame;
        TrailPoint point = ribbonPoint(ribbon, Matrix4x4::identity(), now);
        point.position = path(static_cast<float>(now));
        trail.add(point, ribbon.duration);
        trail.expire(now, ribbon.duration);
    }
    trail.build(ribbon, frames * frame, 0);
    return trail;
}

float pathLength(std::span<const ParticleQuad> points)
{
    float sum = 0;
    for (size_t i = 1; i < points.size(); ++i)
    {
        sum += length(points[i].position - points[i - 1].position);
    }
    return sum;
}

// A world whose ribbons are stepped as a game's are.
struct Game
{
    ecs::World* world;
    uint64_t clock = 1'000'000'000;

    Game()
    {
        scenes::registerTransforms();
        animation::registerAnimation();
        startRibbons();
        world = ecs::createWorld();
    }
    ~Game()
    {
        animation::releasePoses(*world);
        ecs::destroyWorld(world);
        stopRibbons();
    }
    Game(const Game&) = delete;
    Game& operator=(const Game&) = delete;

    ecs::Entity add(const Ribbon& ribbon, Vector3 at = {}, ecs::Entity parent = ecs::nullEntity) const
    {
        const ecs::ComponentId set[] = {ecs::componentIdOf<Ribbon>, ecs::componentIdOf<scenes::LocalTransform>,
                                        ecs::componentIdOf<scenes::WorldTransform>};
        const ecs::Entity made = ecs::createEntity(*world, set);
        *ecs::get<Ribbon>(*world, made) = ribbon;
        *ecs::get<scenes::LocalTransform>(*world, made) = {at, Quaternion::identity(), {1, 1, 1}};
        if (parent.value != 0)
        {
            REQUIRE(ecs::setParent(*world, made, parent));
        }
        return made;
    }
    ecs::Entity add(const Ribbon2D& ribbon, Vector3 at = {}, ecs::Entity parent = ecs::nullEntity) const
    {
        const ecs::ComponentId set[] = {ecs::componentIdOf<Ribbon2D>, ecs::componentIdOf<scenes::LocalTransform>,
                                        ecs::componentIdOf<scenes::WorldTransform>};
        const ecs::Entity made = ecs::createEntity(*world, set);
        *ecs::get<Ribbon2D>(*world, made) = ribbon;
        *ecs::get<scenes::LocalTransform>(*world, made) = {at, Quaternion::identity(), {1, 1, 1}};
        if (parent.value != 0)
        {
            REQUIRE(ecs::setParent(*world, made, parent));
        }
        return made;
    }
    std::span<const render2d::SpriteInstance> points2D(ecs::Entity entity, size_t strip = 0) const
    {
        Trail* trail = trailOf(*world, entity);
        REQUIRE(trail != nullptr);
        REQUIRE(trail->strips().size() > strip);
        return trail->pointsOf2D(trail->strips()[strip]);
    }
    void place(ecs::Entity entity, Vector3 at) const
    {
        ecs::get<scenes::LocalTransform>(*world, entity)->position = at;
    }
    void step(double seconds)
    {
        ecs::advanceVersion(*world); // as a system's run does
        clock += static_cast<uint64_t>(seconds * 1e9);
        loop::SystemContext context{};
        context.world = world;
        context.deltaSeconds = seconds;
        context.frameStartNs = clock;
        stepRibbons(context, static_cast<float>(seconds));
    }
    size_t strips(ecs::Entity entity) const
    {
        const Trail* trail = trailOf(*world, entity);
        return trail == nullptr ? 0 : trail->strips().size();
    }
    std::span<const ParticleQuad> points(ecs::Entity entity, size_t strip = 0) const
    {
        const Trail* trail = trailOf(*world, entity);
        REQUIRE(trail != nullptr);
        REQUIRE(trail->strips().size() > strip);
        return trail->pointsOf(trail->strips()[strip]);
    }
};

} // namespace

TEST_CASE("A swing's trail is round at any frame rate")
{
    // Most of a circle of 1 m in 0.4 s: 54 degrees a frame at 15 a second.
    auto swing = [](float time) {
        const float angle = time / 0.4f * 1.8f * pi;
        return Vector3{std::cos(angle), 0, std::sin(angle)};
    };
    for (const double frame : {1.0 / 15, 1.0 / 30, 1.0 / 60, 1.0 / 240, 1.0 / 1000})
    {
        CAPTURE(frame);
        const Trail trail = laid(plain(), 0.4, frame, swing);
        REQUIRE(trail.strips().size() == 1);
        const std::span<const ParticleQuad> points = trail.pointsOf(trail.strips()[0]);
        CHECK(points.size() > 40);
        CHECK(points.size() < 200); // however many frames there were
        for (size_t i = 0; i < points.size(); ++i)
        {
            CHECK(length(points[i].position) == doctest::Approx(1).epsilon(frame > 0.05 ? 0.03 : 0.006));
            if (i > 0)
            {
                CHECK(ageOf(points[i]) <= ageOf(points[i - 1]));
                CHECK(textureOf(points[i]) >= textureOf(points[i - 1]));
            }
        }
    }
}

TEST_CASE("A trail is as long as its time and changes along it")
{
    Ribbon ribbon = plain();
    ribbon.widthOverLife = {{{0, 1}, {1, 0.25f}}, 2};
    const Trail trail = laid(ribbon, 3, 1.0 / 60, [](float time) { return Vector3{time * 10, 0, 0}; });
    REQUIRE(trail.strips().size() == 1);
    const Trail::Strip& strip = trail.strips()[0];
    const std::span<const ParticleQuad> points = trail.pointsOf(strip);
    CHECK(points.size() < 80);                                     // straight, so few
    CHECK(pathLength(points) == doctest::Approx(5).epsilon(0.01)); // half a second at 10 m/s
    CHECK(points.back().position.x == doctest::Approx(30).epsilon(0.001));
    CHECK(widthOf(points.front()) == doctest::Approx(0.1f).epsilon(0.02));
    CHECK(widthOf(points.back()) == doctest::Approx(0.4f).epsilon(0.02));
    CHECK(opacityOf(points.front()) < 0.01f);
    CHECK(opacityOf(points.back()) == 1);
    CHECK(textureOf(points.front()) == doctest::Approx(0));
    CHECK(textureOf(points.back()) == doctest::Approx(1));
    CHECK(strip.boundsMin.x == doctest::Approx(24.8f).epsilon(0.01));
    CHECK(strip.boundsMax.y == doctest::Approx(0.2f));
    // Halfway along it's halfway changed.
    for (const ParticleQuad& point : points)
    {
        CHECK(widthOf(point) == doctest::Approx(0.4f - 0.3f * (30 - point.position.x) / 5).epsilon(0.02));
    }
    // No time, no trail.
    ribbon.duration = 0;
    CHECK(laid(ribbon, 1, 0.1, [](float time) { return Vector3{time, 0, 0}; }).strips().empty());
}

TEST_CASE("A repeating texture stays where it was laid")
{
    Ribbon ribbon = plain();
    ribbon.textureLength = 0.7f;
    auto along = [](float time) {
        return Vector3{time * 8, 0, 0};
    };
    // The part of a repeat at each point is where on the ground it is.
    for (const double seconds : {0.3, 1.0, 1.05, 7.3})
    {
        CAPTURE(seconds);
        const Trail trail = laid(ribbon, seconds, 1.0 / 60, along);
        const std::span<const ParticleQuad> points = trail.pointsOf(trail.strips()[0]);
        for (const ParticleQuad& point : points)
        {
            const float off = textureOf(point) - point.position.x / 0.7f;
            CHECK(std::fabs(off - std::round(off)) < 0.01f);
            CHECK(textureOf(point) >= 0);
            CHECK(textureOf(point) < 8); // kept small, for the GPU's precision
        }
    }
}

TEST_CASE("A trail behind something that stops is gone in its time")
{
    auto stops = [](float time) {
        return Vector3{std::min(time, 1.0f) * 10, 0, 0};
    };
    CHECK(pathLength(laid(plain(), 1.25, 1.0 / 60, stops).pointsOf(laid(plain(), 1.25, 1.0 / 60, stops).strips()[0])) ==
          doctest::Approx(2.5).epsilon(0.03));
    const Trail rested = laid(plain(), 1.6, 1.0 / 60, stops);
    CHECK((rested.strips().empty() || pathLength(rested.pointsOf(rested.strips()[0])) < 1e-3f));
    // And off again: only the new part, from where it rested.
    const Trail again = laid(plain(), 2.2, 1.0 / 60,
                             [&](float time) { return stops(time) + Vector3{0, std::max(time - 2, 0.0f) * 10, 0}; });
    REQUIRE(again.strips().size() == 1);
    const std::span<const ParticleQuad> points = again.pointsOf(again.strips()[0]);
    CHECK(pathLength(points) == doctest::Approx(2).epsilon(0.02));
    // Halfway up what it's moved since, it's half as old.
    for (const ParticleQuad& point : points)
    {
        if (point.position.y > 0.01f)
        {
            CHECK(ageOf(point) == doctest::Approx((2 - point.position.y) / 10 / 0.5f).epsilon(0.05));
        }
    }
}

TEST_CASE("A ribbon's width can lie along its entity's axis")
{
    const Matrix4x4 turned = Matrix4x4::rotation(Quaternion::fromAxisAngle({0, 1, 0}, pi / 2));
    Ribbon ribbon = plain();
    CHECK(ribbonAcross(ribbon, turned) == Vector3{});
    ribbon.facing = RibbonFacing::AxisY;
    CHECK(length(ribbonAcross(ribbon, turned) - Vector3{0, 1, 0}) < 1e-5f);
    ribbon.facing = RibbonFacing::AxisX;
    CHECK(length(ribbonAcross(ribbon, turned) -
                 rotate(Vector3{1, 0, 0}, Quaternion::fromAxisAngle({0, 1, 0}, pi / 2))) < 1e-5f);

    // The editor's sample: as long as moving at 5 m/s leaves, across its width.
    for (const RibbonFacing facing :
         {RibbonFacing::Camera, RibbonFacing::AxisX, RibbonFacing::AxisY, RibbonFacing::AxisZ})
    {
        CAPTURE(static_cast<int>(facing));
        ribbon.facing = facing;
        Trail trail;
        layRibbonSample(trail, ribbon, turned * Matrix4x4::translation({7, 0, 0}));
        trail.build(ribbon, 0, 0);
        REQUIRE(trail.strips().size() == 1);
        const std::span<const ParticleQuad> points = trail.pointsOf(trail.strips()[0]);
        CHECK(points.back().position.x == doctest::Approx(7));
        CHECK(opacityOf(points.back()) == 1);
        CHECK(opacityOf(points.front()) < 0.01f);
        CHECK(pathLength(points) == doctest::Approx(2.5).epsilon(0.06));
        for (size_t i = 1; i < points.size(); ++i)
        {
            CHECK(std::fabs(dot(points[i].position - points[i - 1].position, ribbonAcross(ribbon, turned))) < 1e-4f);
        }
    }
}

TEST_CASE("A ribbon follows its entity and fades without it")
{
    Game game;
    const ecs::Entity missile = game.add(plain());
    Ribbon off = plain();
    off.emitting = false;
    const ecs::Entity quiet = game.add(off, {0, 5, 0});
    float x = 0;
    auto run = [&](int frames) {
        for (int i = 0; i < frames; ++i)
        {
            x += 0.1f; // 10 m/s
            game.place(missile, {x, 0, 0});
            game.place(quiet, {x, 5, 0});
            game.step(0.01);
        }
    };
    run(20);
    REQUIRE(game.strips(missile) == 1);
    CHECK(pathLength(game.points(missile)) == doctest::Approx(1.9).epsilon(0.01));
    CHECK(trailOf(*game.world, quiet) == nullptr);

    // Held, nothing changes, wherever it's put.
    game.place(missile, {50, 0, 0});
    game.step(0);
    CHECK(pathLength(game.points(missile)) == doctest::Approx(1.9).epsilon(0.01));

    // Off, it stays where it was and fades; on, it begins where it is.
    ecs::get<Ribbon>(*game.world, missile)->emitting = false;
    run(10);
    REQUIRE(game.strips(missile) == 1);
    CHECK(game.points(missile).back().position.x == doctest::Approx(2));
    CHECK(ageOf(game.points(missile).back()) == doctest::Approx(0.2f).epsilon(0.01));
    ecs::get<Ribbon>(*game.world, missile)->emitting = true;
    run(11);
    REQUIRE(game.strips(missile) == 2);
    CHECK(game.points(missile, 1).front().position.x == doctest::Approx(3.1f));
    CHECK(pathLength(game.points(missile, 1)) == doctest::Approx(1).epsilon(0.02));
    run(30);
    CHECK(game.strips(missile) == 1);

    // Cleared, it's gone at once, with no streak to where it went.
    x = 100;
    clearRibbon(*game.world, missile);
    CHECK(game.strips(missile) == 0);
    run(11);
    REQUIRE(game.strips(missile) == 1);
    CHECK(game.points(missile).front().position.x > 100);
    CHECK(pathLength(game.points(missile)) == doctest::Approx(1).epsilon(0.02));

    // Teleported, what's laid stays to fade and a new piece begins where it
    // landed; so does the trail of what's under it.
    game.step(0.6);
    run(11);
    REQUIRE(game.strips(missile) == 1);
    const float left = game.points(missile).front().position.x;
    x += 3;
    REQUIRE(scenes::teleport(*game.world, missile, Vector3{x, 0, 0}));
    game.step(0.01);
    run(10);
    REQUIRE(game.strips(missile) == 2);
    CHECK(game.points(missile).front().position.x == doctest::Approx(left));
    CHECK(game.points(missile, 1).back().position.x >= left + 2.9f);
    CHECK(pathLength(game.points(missile, 1)) == doctest::Approx(1).epsilon(0.02));

    // The entity gone, what it left is drawn until it has faded.
    ecs::destroyEntity(*game.world, missile);
    game.step(0.1);
    CHECK(trailOf(*game.world, missile) == nullptr);
    CHECK(ribbonsLeft(*game.world) == 1);
    game.step(0.3);
    CHECK(ribbonsLeft(*game.world) == 1);
    game.step(0.2);
    CHECK(ribbonsLeft(*game.world) == 0);

    // The game over, so is every trail.
    const ecs::Entity last = game.add(plain());
    game.step(0.1);
    game.place(last, {1, 0, 0});
    game.step(0.1);
    CHECK(game.strips(last) == 1);
    endRibbons();
    CHECK(ribbonsLeft(*game.world) == 0);
    clearRibbon(*game.world, last); // nothing to clear
}

TEST_CASE("A ribbon is as much wider as its entity is larger")
{
    // As it was when each part was laid: twice, and then three times as large.
    Ribbon ribbon = plain();
    ribbon.width = 0.5f;
    ribbon.widthOverLife = {};
    ribbon.textureLength = 0.1f;
    Trail trail;
    trail.begin(0, nullptr);
    for (int i = 0; i <= 10; ++i)
    {
        TrailPoint point = ribbonPoint(ribbon, Matrix4x4::identity(), i * 0.04);
        point.position = {i * 0.1f, 0, 0};
        point.scale = i < 5 ? 2.0f : 3.0f;
        trail.add(point, ribbon.duration);
    }
    trail.build(ribbon, 0.4, 0);
    REQUIRE(trail.strips().size() == 1);
    const std::span<const ParticleQuad> points = trail.pointsOf(trail.strips()[0]);
    CHECK(widthOf(points.front()) == doctest::Approx(1).epsilon(0.01));
    CHECK(widthOf(points.back()) == doctest::Approx(1.5).epsilon(0.01));
    CHECK(trail.strips()[0].boundsMax.y == doctest::Approx(0.75).epsilon(0.01));
    // So is each repeat of its texture: 0.4 m of 0.2 m each, 0.1 m between the two, and 0.5 m of 0.3 m.
    CHECK(textureOf(points.back()) - textureOf(points.front()) ==
          doctest::Approx(0.4 / 0.2 + 0.1 / 0.25 + 0.5 / 0.3).epsilon(0.01));

    // An entity's own, uneven: the average of its axes, as an effect's.
    Game game;
    ribbon.duration = 0.5f;
    const ecs::Entity giant = game.add(ribbon);
    for (int i = 0; i < 5; ++i)
    {
        ecs::get<scenes::LocalTransform>(*game.world, giant)->scale = {1, 2, 3};
        game.place(giant, {i * 0.1f, 0, 0});
        game.step(0.01);
    }
    REQUIRE(game.strips(giant) == 1);
    CHECK(widthOf(game.points(giant).back()) == doctest::Approx(1).epsilon(0.01));
}

TEST_CASE("A ribbon's curves run from its entity to its tail")
{
    Ribbon ribbon = plain();
    ribbon.widthOverLife = {{{0, 0.5f}, {0.25f, 2}, {1, 0}}, 3};
    ribbon.opacityOverLife = {{{0.5f, 1}, {1, 0}}, 2};
    ribbon.colorOverLife = {{{0, {1, 1, 1}}, {1, {1, 0, 0.5f}}}, 2};
    // At 15 frames a second too: enough points for the curves, not the frames.
    for (const double frame : {1.0 / 15, 1.0 / 60, 1.0 / 500})
    {
        CAPTURE(frame);
        const Trail trail = laid(ribbon, 1, frame, [](float time) { return Vector3{time * 10, 0, 0}; });
        REQUIRE(trail.strips().size() == 1);
        const std::span<const ParticleQuad> points = trail.pointsOf(trail.strips()[0]);
        CHECK(points.size() >= 32);
        CHECK(points.size() < 80);
        float widest = 0;
        for (const ParticleQuad& point : points)
        {
            const float age = ageOf(point);
            widest = std::max(widest, widthOf(point));
            CHECK(opacityOf(point) == doctest::Approx(age < 0.5f ? 1 : 2 - 2 * age).epsilon(0.02));
            CHECK((point.color & 0xff) == 255);
            CHECK(static_cast<float>(point.color >> 8 & 0xff) / 255 == doctest::Approx(1 - age).epsilon(0.01));
        }
        CHECK(widthOf(points.back()) == doctest::Approx(0.2f).epsilon(0.01));
        CHECK(widthOf(points.front()) < 0.01f);
        CHECK(widest == doctest::Approx(0.8f).epsilon(0.02));
        CHECK(trail.strips()[0].boundsMax.y == doctest::Approx(widest / 2).epsilon(0.01));
    }
}

TEST_CASE("Each part of a trail keeps its width and color and the tint is on it all")
{
    Game game;
    Ribbon ribbon = plain();
    ribbon.color = {1, 0, 0, 1};
    ribbon.widthOverLife = ribbon.opacityOverLife = {};
    const ecs::Entity blade = game.add(ribbon);
    float x = 0;
    auto run = [&](int frames) {
        for (int i = 0; i < frames; ++i)
        {
            x += 0.1f;
            game.place(blade, {x, 0, 0});
            game.step(0.01);
        }
    };
    run(20);
    ecs::get<Ribbon>(*game.world, blade)->width = 0.8f;
    ecs::get<Ribbon>(*game.world, blade)->color = {0, 0, 1, 0.5f};
    run(20);
    REQUIRE(game.strips(blade) == 1); // still one draw
    CHECK(widthOf(game.points(blade).front()) == doctest::Approx(0.4f).epsilon(0.01));
    CHECK(widthOf(game.points(blade).back()) == doctest::Approx(0.8f).epsilon(0.01));
    CHECK(game.points(blade).front().color == 0xff0000ff);
    CHECK(game.points(blade).back().color == 0x80ff0000);

    // The tint and the curves, on what's laid too.
    ecs::get<Ribbon>(*game.world, blade)->tint = {0, 1, 1, 0.5f};
    ecs::get<Ribbon>(*game.world, blade)->widthOverLife = {{{0, 0.5f}}, 1};
    run(1);
    CHECK(widthOf(game.points(blade).front()) == doctest::Approx(0.2f).epsilon(0.01));
    CHECK(game.points(blade).front().color == 0x80000000);
    CHECK(game.points(blade).back().color == 0x40ff0000);
}

TEST_CASE("A ribbon that faces another way leaves its old trail to fade")
{
    Game game;
    const ecs::Entity blade = game.add(plain());
    float x = 0;
    auto run = [&](int frames) {
        for (int i = 0; i < frames; ++i)
        {
            x += 0.1f; // 10 m/s
            game.place(blade, {x, 0, 0});
            game.step(0.01);
        }
    };
    run(20);
    REQUIRE(game.strips(blade) == 1);
    CHECK_FALSE(trailOf(*game.world, blade)->strips()[0].flat);

    // The old part stays, still turned to the camera, and the new one goes on
    // from where it ends.
    ecs::get<Ribbon>(*game.world, blade)->facing = RibbonFacing::AxisY;
    run(10);
    REQUIRE(game.strips(blade) == 2);
    CHECK_FALSE(trailOf(*game.world, blade)->strips()[0].flat);
    CHECK(trailOf(*game.world, blade)->strips()[1].flat);
    CHECK(pathLength(game.points(blade, 0)) == doctest::Approx(1.9).epsilon(0.01));
    CHECK(ageOf(game.points(blade, 0).back()) == doctest::Approx(0.2f).epsilon(0.01));
    CHECK(length(game.points(blade, 0).back().position - game.points(blade, 1).front().position) < 1e-4f);
    CHECK(pathLength(game.points(blade, 1)) == doctest::Approx(1).epsilon(0.01));

    // And once that has faded, only the new one is left.
    run(41);
    REQUIRE(game.strips(blade) == 1);
    CHECK(trailOf(*game.world, blade)->strips()[0].flat);
}

TEST_CASE("A ribbon with a window begins and ends when it does")
{
    using namespace crucible::animation;
    const uint32_t swing = eventName("Swing");
    animation::testing::WalkerAssets::install();
    animation::testing::markClip(2, {}, {{0.225f, 0.415f, swing}});
    for (const float frame : {0.1f, 0.033f, 0.004f})
    {
        CAPTURE(frame);
        Game game;
        const ecs::ComponentId components[] = {ecs::componentIdOf<Animator>, ecs::componentIdOf<ClipAnimationSource>,
                                               ecs::componentIdOf<scenes::LocalTransform>,
                                               ecs::componentIdOf<scenes::WorldTransform>};
        const ecs::Entity walker = ecs::createEntity(*game.world, components);
        *ecs::get<Animator>(*game.world, walker) = {animation::testing::idOf(1), 1.0f, false};
        *ecs::get<ClipAnimationSource>(*game.world, walker) = {animation::testing::idOf(2), true};
        *ecs::get<scenes::LocalTransform>(*game.world, walker) = {{0, 0, 0}, Quaternion::identity(), {1, 1, 1}};
        Ribbon ribbon = plain();
        ribbon.duration = 10;
        ribbon.animationWindow = swing;
        const ecs::Entity blade = game.add(ribbon, {}, walker);
        const ecs::Entity free = game.add(ribbon); // no Animator: no window either

        // 10 m/s, so where it is says when.
        float time = 0;
        auto run = [&](float until) {
            while (time < until - frame * 0.5f)
            {
                time += frame;
                game.place(blade, {time * 10, 0, 0});
                game.place(free, {time * 10, 3, 0});
                advancePoses(*game.world, frame, game.clock + static_cast<uint64_t>(static_cast<double>(frame) * 1e9));
                evaluatePoses(*game.world);
                game.step(static_cast<double>(frame));
            }
        };
        run(0.2f);
        CHECK(game.strips(blade) == 0);
        run(0.8f);
        REQUIRE(game.strips(blade) == 1);
        CHECK(game.points(blade).front().position.x == doctest::Approx(2.25).epsilon(0.003));
        CHECK(game.points(blade).back().position.x == doctest::Approx(4.15).epsilon(0.003));
        run(1.8f); // the Walk loops each second
        REQUIRE(game.strips(blade) == 2);
        CHECK(game.points(blade, 1).front().position.x == doctest::Approx(12.25).epsilon(0.003));
        CHECK(game.points(blade, 1).back().position.x == doctest::Approx(14.15).epsilon(0.003));
        CHECK(game.strips(free) == 0);

        // Not emitting, the window changes nothing.
        ecs::get<Ribbon>(*game.world, blade)->emitting = false;
        run(2.8f);
        CHECK(game.strips(blade) == 2);
        releasePoses(*game.world);
    }
    animation::testing::markClip(2, {}, {});
}

namespace {

Ribbon2D plain2D()
{
    Ribbon2D ribbon{};
    ribbon.duration = 0.5f;
    ribbon.width = 8;
    ribbon.color = ribbon.tint = {1, 1, 1, 1};
    ribbon.widthOverLife = ribbon.opacityOverLife = {{{0, 1}, {1, 0}}, 2};
    ribbon.materialDataOverLife = {{{0, 0}, {1, 1}}, 2};
    ribbon.emitting = true;
    return ribbon;
}

} // namespace

TEST_CASE("A 2D ribbon is as wide as its pixels and lies across its path or along an axis")
{
    Game game;
    const ecs::Entity arrow = game.add(plain2D());
    Ribbon2D along = plain2D();
    along.facing = RibbonFacing2D::AxisX;
    const ecs::Entity blade = game.add(along);
    ecs::get<scenes::LocalTransform>(*game.world, blade)->scale = {2, 2, 2};
    for (int i = 1; i <= 30; ++i)
    {
        const float x = 0.1f * static_cast<float>(i);
        game.place(arrow, {x, 0, 0}); // to the right
        game.place(blade, {0, x, 0}); // up
        game.step(0.01);
    }
    const std::span<const render2d::SpriteInstance> points = game.points2D(arrow);
    const render2d::SpriteInstance& head = points.back();
    CHECK(head.localMax.y - head.localMin.y == doctest::Approx(0.5)); // 8 of 16 a meter
    CHECK(head.axisY.x == doctest::Approx(0));
    CHECK(head.axisY.y == doctest::Approx(1)); // the way's left
    CHECK(head.uvMin.x == doctest::Approx(1));
    CHECK(head.data.x == doctest::Approx(0));
    CHECK(head.data.y == points.front().data.y);
    CHECK(points.front().data.x == doctest::Approx(0.58f).epsilon(0.01));
    CHECK(points.front().uvMin.x == doctest::Approx(0));
    const render2d::SpriteInstance& wide = game.points2D(blade).back();
    CHECK(wide.localMax.y - wide.localMin.y == doctest::Approx(1)); // twice as large
    CHECK(wide.axisY.x == doctest::Approx(1));

    clearRibbon(*game.world, arrow);
    CHECK(game.strips(arrow) == 0);
}

TEST_CASE("A 2D ribbon listens to the nearest sprite animator's windows")
{
    using namespace crucible::animation;
    render2d::registerSprite();
    Game game;
    const ecs::ComponentId animated[] = {ecs::componentIdOf<render2d::SpriteAnimator>};
    const ecs::Entity hero = ecs::createEntity(*game.world, animated);
    const ecs::Entity slash = ecs::createEntity(*game.world, animated);
    REQUIRE(ecs::setParent(*game.world, slash, hero));
    const ecs::Entity under = game.add(plain2D(), {}, slash);
    CHECK(hitboxes::animatorOf2D(*game.world, under) == slash);
    CHECK(hitboxes::animatorOf2D(*game.world, hero) == hero);
    CHECK(hitboxes::ownerOf(*game.world, under) == hero); // whose hits they are doesn't change
}

// Run by hand: what ribbons cost, a frame.
TEST_SUITE("benchmark" * doctest::skip())
{
    TEST_CASE("Ribbon steps")
    {
        using namespace crucible::animation;
        animation::testing::WalkerAssets::install();
        const uint32_t swing = eventName("Swing");
        animation::testing::markClip(2, {}, {{0.0f, 0.9f, swing}});
        jobs::initialize();
        struct Row
        {
            const char* name;
            int ribbons;
            bool window;
            bool animators;
        };
        for (int round = 0; round < 3; ++round)
        {
            for (const Row row : {Row{"no ribbons", 0, false, true}, Row{"1,000 without a window", 1000, false, true},
                                  Row{"1,000 with one", 1000, true, true}})
            {
                Game game;
                std::vector<ecs::Entity> made;
                for (int i = 0; i < 1000; ++i)
                {
                    const ecs::ComponentId components[] = {
                        ecs::componentIdOf<Animator>, ecs::componentIdOf<ClipAnimationSource>,
                        ecs::componentIdOf<scenes::LocalTransform>, ecs::componentIdOf<scenes::WorldTransform>};
                    const ecs::Entity walker = ecs::createEntity(*game.world, components);
                    *ecs::get<Animator>(*game.world, walker) = {animation::testing::idOf(1), 1.0f, false};
                    *ecs::get<ClipAnimationSource>(*game.world, walker) = {animation::testing::idOf(2), true};
                    *ecs::get<scenes::LocalTransform>(*game.world,
                                                      walker) = {{0, 0, 0}, Quaternion::identity(), {1, 1, 1}};
                    if (i < row.ribbons)
                    {
                        Ribbon ribbon = plain();
                        ribbon.duration = 0.3f;
                        ribbon.animationWindow = row.window ? swing : 0;
                        made.push_back(game.add(ribbon, {}, walker));
                    }
                }
                advancePoses(*game.world, 0, game.clock); // asks for their clips
                evaluatePoses(*game.world);
                assets::waitForLoads();
                double step = 0, wait = 0, most = 0;
                size_t points = 0;
                constexpr int frames = 240;
                for (int frame = -60; frame < frames; ++frame)
                {
                    const float angle = static_cast<float>(frame) * 0.15f;
                    for (size_t i = 0; i < made.size(); ++i)
                    {
                        game.place(made[i], {std::cos(angle), static_cast<float>(i), std::sin(angle)});
                    }
                    advancePoses(*game.world, 1.0f / 60, game.clock + 16'666'666);
                    evaluatePoses(*game.world);
                    const auto began = std::chrono::steady_clock::now();
                    game.step(1.0 / 60);
                    const auto stepped = std::chrono::steady_clock::now();
                    const Trail* first = made.empty() ? nullptr : trailOf(*game.world, made[0]);
                    const auto built = std::chrono::steady_clock::now();
                    if (frame >= 0)
                    {
                        const double ms = std::chrono::duration<double, std::milli>(stepped - began).count();
                        step += ms;
                        most = std::max(most, ms);
                        wait += std::chrono::duration<double, std::milli>(built - stepped).count();
                        points += first != nullptr && !first->strips().empty() ? first->strips()[0].count : 0;
                    }
                }
                std::printf("%-24s step %.4f ms (most %.4f), then waiting %.4f ms; %zu points each\n", row.name,
                            step / frames, most, wait / frames, points / frames);
            }
        }
        jobs::shutdown();
        animation::testing::markClip(2, {}, {});
    }
}
