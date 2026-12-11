// 2D characters on Box2D's mover (ADR 0094), the CharacterController2D
// plugin's on the Physics2D plugin's mover calls (ADR 0159), as 3D's (ADR
// 0091): walking and stopping at walls, over low steps but not high ones,
// up walkable slopes but not steep ones, falling, jumping, pushing bodies,
// through triggers, met by bodies and queries, and blocking each other
// unless their layers say otherwise.

#include "Physics2DTestSupport.h"

using namespace crucible;
using namespace crucible::physics2d;
using namespace crucible::physics2d::testing;

namespace {

ecs::Entity polygon(Scene2D& scene, std::initializer_list<Vector2> points)
{
    PolygonCollider2D collider{};
    for (const Vector2 point : points)
    {
        collider.points[collider.pointCount++] = point;
    }
    return scene.add(collider, {0, 0});
}

} // namespace

TEST_CASE("A 2D character walks along the ground and stops at a wall")
{
    Scene2D scene;
    ground2D(scene);
    scene.add(box2D({1, 4}), {3, 2});
    const ecs::Entity walker = character2D(scene, {0, 0});
    scene.step();
    const CharacterMove2D moved = walk2D(scene, walker, {0.1f, 0}, 60);
    CHECK(moved.grounded);
    CHECK(moved.position.y == doctest::Approx(0).epsilon(0.02));
    CHECK(moved.position.x == doctest::Approx(3 - 0.5f - 0.4f).epsilon(0.02));
}

TEST_CASE("A 2D character climbs a low step and is blocked by a high one")
{
    for (const float height : {0.2f, 0.5f})
    {
        CAPTURE(height);
        Scene2D scene;
        ground2D(scene);
        scene.add(box2D({4, height}), {3, height / 2}); // from x = 1
        const ecs::Entity walker = character2D(scene, {0, 0});
        scene.step();
        const CharacterMove2D moved = walk2D(scene, walker, {0.05f, 0}, 60);
        if (height < 0.3f)
        {
            CHECK(moved.position.x > 2.5f);
            CHECK(moved.position.y == doctest::Approx(height).epsilon(0.02));
        }
        else
        {
            CHECK(moved.position.x < 1);
            CHECK(moved.position.y == doctest::Approx(0).epsilon(0.02));
        }
    }
}

TEST_CASE("Step Smoothing eases a 2D character up onto a step and down off it")
{
    Scene2D scene;
    ground2D(scene);
    scene.add(box2D({4, 0.2f}), {3, 0.1f}); // a 0.2 m step from x = 1
    const ecs::Entity walker = character2D(scene, {0.7f, 0});
    ecs::get<CharacterController2D>(*scene.world, walker)->stepSmoothing = 0.1f;
    scene.step();
    walk2D(scene, walker, {}, 2);
    // Up: partway on the first frame onto it, on top a little later.
    float up = 0;
    for (int i = 0; i < 20 && up == 0; ++i)
    {
        up = walk2D(scene, walker, {0.05f, 0}, 1).position.y;
    }
    CHECK(up > 0.01f);
    CHECK(up < 0.12f);
    CHECK(walk2D(scene, walker, {0.05f, 0}, 12).position.y == doctest::Approx(0.2f).epsilon(0.02));
    // Down, walking back off it: over the edge, then settling over about
    // 0.1 s, never dropping more than a little in one move, grounded all
    // the way.
    float previous = 0.2f, biggest = 0;
    bool grounded = true;
    CharacterMove2D later{};
    for (int i = 0; i < 60; ++i)
    {
        later = walk2D(scene, walker, {-0.05f, 0}, 1);
        biggest = std::max(biggest, previous - later.position.y);
        grounded = grounded && later.grounded;
        previous = later.position.y;
    }
    CHECK(grounded);
    CHECK(biggest < 0.06f);
    CHECK(later.position.y == doctest::Approx(0.0f).epsilon(0.02));
}

TEST_CASE("A 2D character walks up a walkable slope but not a steep one")
{
    {
        Scene2D scene;
        ground2D(scene);
        polygon(scene, {{0, 0}, {6, 0}, {6, 6 * 0.5773503f}}); // 30 degrees
        const ecs::Entity walker = character2D(scene, {-1, 0});
        scene.step();
        const CharacterMove2D moved = walk2D(scene, walker, {0.05f, 0}, 80);
        CHECK(moved.grounded);
        CHECK(moved.position.y > 1.0f);
    }
    {
        Scene2D scene;
        ground2D(scene);
        polygon(scene, {{0, 0}, {3, 0}, {3, 3 * 1.7320508f}}); // 60 degrees
        const ecs::Entity walker = character2D(scene, {-1, 0});
        scene.step();
        const CharacterMove2D moved = walk2D(scene, walker, {0.05f, 0}, 80);
        CHECK(moved.position.y < 0.35f);
        CHECK(moved.position.x < 0.5f);
    }
}

TEST_CASE("A 2D character falls lands and jumps")
{
    Scene2D scene;
    ground2D(scene);
    const ecs::Entity jumper = character2D(scene, {0, 3});
    scene.step();
    CHECK_FALSE(walk2D(scene, jumper, {}, 10).grounded);
    const CharacterMove2D landed = walk2D(scene, jumper, {}, 90);
    CHECK(landed.grounded);
    CHECK(landed.position.y == doctest::Approx(0).epsilon(0.02));
    controller::launchCharacter(*scene.world, jumper, 5);
    float highest = 0;
    for (int i = 0; i < 90; ++i)
    {
        highest = std::max(highest, walk2D(scene, jumper, {}, 1).position.y);
    }
    CHECK(highest == doctest::Approx(25 / (2 * 9.81f)).epsilon(0.05));
    CHECK(scene.transform(jumper).position.y == doctest::Approx(0).epsilon(0.02));
}

TEST_CASE("A 2D character pushes a ball and walks through a trigger")
{
    Scene2D scene;
    ground2D(scene);
    BoxCollider2D zone = box2D({1, 2});
    zone.isTrigger = true;
    scene.add(zone, {1, 1});
    const RigidBody2D body = dynamic2D();
    const ecs::Entity ball = scene.add(circle2D(0.3f), {3, 0.3f}, &body);
    const ecs::Entity walker = character2D(scene, {0, 0});
    scene.step();
    walk2D(scene, walker, {0.05f, 0}, 70);
    CHECK(scene.transform(walker).position.x > 2.5f); // through the trigger at x = 1
    CHECK(scene.transform(ball).position.x > 3.5f);   // and the ball pushed on
}

TEST_CASE("Bodies and queries meet a 2D character's capsule")
{
    Scene2D scene;
    ground2D(scene);
    const ecs::Entity walker = character2D(scene, {0, 0});
    const RigidBody2D body = dynamic2D();
    const ecs::Entity ball = scene.add(circle2D(0.2f), {0, 4}, &body);
    scene.seconds(2);
    // Its capsule reaches 0.4 + 0.3 + 1 + 0.4 = 2.1 m up: the ball rests on it.
    CHECK(scene.transform(ball).position.y == doctest::Approx(2.1f + 0.2f).epsilon(0.02));
    const RayHit2D hit = physics2d::raycast(*scene.world, {3, 1}, {-1, 0}, 10, physics::defaultQueryFilter());
    REQUIRE(hit.hit);
    CHECK(hit.entity.value == walker.value);
}

TEST_CASE("2D characters block each other unless their layers say otherwise")
{
    Scene2D scene;
    ground2D(scene);
    // One standing in the way, then one walking into it.
    const ecs::Entity standing = character2D(scene, {2, 0});
    const ecs::Entity walker = character2D(scene, {0, 0});
    scene.step();
    walk2D(scene, walker, {0.05f, 0}, 60);
    CHECK(scene.transform(walker).position.x < 2 - 0.7f); // stopped by the other's capsule
    CHECK(scene.transform(standing).position.x == doctest::Approx(2));

    // A party: on a layer of their own, left out of their masks.
    constexpr uint32_t party = 1u << 3;
    Scene2D partyScene;
    ground2D(partyScene);
    character2D(partyScene, {2, 0}, 1, party, physics::allLayers & ~party);
    const ecs::Entity member = character2D(partyScene, {0, 0}, 1, party, physics::allLayers & ~party);
    partyScene.step();
    walk2D(partyScene, member, {0.05f, 0}, 60);
    CHECK(partyScene.transform(member).position.x > 2.5f); // walked through
}
