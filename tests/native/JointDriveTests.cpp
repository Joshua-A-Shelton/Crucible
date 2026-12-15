// Joints' springs, motors, and breaking on Box3D (ADR 0169): a spring pulls a
// joint back to how it sat when made, a motor drives a hinge or distance
// joint at its speed, and a joint past its threshold lets go, marks itself
// broken, and is reported, until the game clears it.

#include "PhysicsTestSupport.h"

using namespace crucible;
using namespace crucible::physics;
using namespace crucible::physics::testing;

namespace {

// A plank 2 m long held at its left end by a hinge to the world, turning
// about +Z, without gravity.
ecs::Entity hingedPlank(Scene& scene, Joint joint, Vector3 spin = {})
{
    RigidBody body = dynamic();
    body.gravityScale = 0;
    body.angularVelocity = spin;
    const ecs::Entity plank = scene.add(box({2, 0.2f, 0.2f}), {1, 4, 0}, &body);
    joint.kind = JointKind::Hinge;
    joint.anchor = {-1, 0, 0};
    joint.axis = {0, 0, 1};
    join(scene, plank, joint);
    return plank;
}

float turnAboutZ(Scene& scene, ecs::Entity entity)
{
    const Quaternion q = bodyPose(*scene.world, entity).rotation;
    return 2 * std::atan2(q.z, q.w);
}

// A block hanging by a fixed joint to the world, under gravity.
ecs::Entity weldedBlock(Scene& scene, Joint joint, float mass = 1)
{
    RigidBody body = dynamic(mass);
    const ecs::Entity block = scene.add(box({0.5f, 0.5f, 0.5f}), {0, 5, 0}, &body);
    joint.kind = JointKind::Fixed;
    join(scene, block, joint);
    return block;
}

std::vector<ecs::Entity> broken(Scene& scene)
{
    std::vector<ecs::Entity> found(brokenJoints(*scene.world, {}));
    (void)brokenJoints(*scene.world, found);
    return found;
}

} // namespace

TEST_CASE("A hinge's motor turns the entity at its speed the positive way about its axis")
{
    Scene scene;
    Joint joint{};
    joint.motorSpeed = 2;
    joint.motorMaxForce = 1000;
    const ecs::Entity plank = hingedPlank(scene, joint);
    scene.seconds(0.5);
    CHECK(turnAboutZ(scene, plank) == doctest::Approx(1).epsilon(0.1));
    scene.seconds(0.25);
    CHECK(turnAboutZ(scene, plank) == doctest::Approx(1.5).epsilon(0.05)); // still at 2 a second
}

TEST_CASE("A hinge without a motor force has no motor")
{
    Scene scene;
    Joint joint{};
    joint.motorSpeed = 2; // ignored: no force to drive it with
    const ecs::Entity plank = hingedPlank(scene, joint);
    scene.seconds(0.5);
    CHECK(std::fabs(turnAboutZ(scene, plank)) < 0.01f);
}

TEST_CASE("A hinge's spring pulls it back to where it started")
{
    // Spun the same way, the free plank keeps turning and the sprung one settles back.
    Scene scene;
    const ecs::Entity loose = hingedPlank(scene, Joint{}, {0, 0, 3});
    Joint sprung{};
    sprung.springHertz = 2;
    sprung.springDamping = 1;
    Scene other;
    const ecs::Entity plank = hingedPlank(other, sprung, {0, 0, 3});
    float most = 0;
    for (int i = 0; i < 180; ++i)
    {
        scene.step();
        other.step();
        most = std::max(most, turnAboutZ(other, plank));
    }
    CHECK(most > 0.03f);                                // it was turned
    CHECK(std::fabs(turnAboutZ(other, plank)) < 0.05f); // and came back
    CHECK(std::fabs(turnAboutZ(scene, loose)) > 1.0f);  // the free one didn't
}

TEST_CASE("A distance joint's motor lengthens it at its speed")
{
    // A block joined to a static hook 2 m above it, free between 0.5 and 10 m.
    Scene scene;
    RigidBody body = dynamic();
    body.gravityScale = 0;
    const ecs::Entity block = scene.add(box({0.5f, 0.5f, 0.5f}), {0, 3, 0}, &body);
    const ecs::Entity hook = scene.add(box({0.1f, 0.1f, 0.1f}), {0, 5, 0});
    Joint joint{JointKind::Distance, hook, {}, {}, {}, 0.5f, 10};
    joint.motorSpeed = 1;
    joint.motorMaxForce = 1000;
    join(scene, block, joint);
    scene.seconds(1);
    CHECK(scene.position(block).y == doctest::Approx(2).epsilon(0.05)); // 3 m from the hook
}

TEST_CASE("A distance joint's spring stretches and settles")
{
    // A block hanging 2 m under a point: rigid, it stays at 2 m; sprung, it
    // sags below and settles near where gravity balances the spring.
    for (const float hertz : {0.0f, 1.0f})
    {
        CAPTURE(hertz);
        Scene scene;
        RigidBody body = dynamic();
        const ecs::Entity block = scene.add(box({0.5f, 0.5f, 0.5f}), {0, 3, 0}, &body);
        // To the world at its anchor 2 m above it.
        Joint joint{JointKind::Distance, {}, {0, 2, 0}, {}, {}, 0, 0};
        joint.springHertz = hertz;
        joint.springDamping = 1;
        join(scene, block, joint);
        scene.seconds(3);
        const float y = scene.position(block).y;
        if (hertz == 0)
        {
            CHECK(y == doctest::Approx(3).epsilon(0.02));
        }
        else
        {
            // g / (2 pi f)^2 = 9.81 / 39.5: about 0.25 m lower.
            CHECK(y < 2.9f);
            CHECK(y > 2.5f);
        }
    }
}

TEST_CASE("A fixed joint with a spring is a soft weld")
{
    Scene rigid;
    const ecs::Entity held = weldedBlock(rigid, Joint{});
    Scene soft;
    Joint joint{};
    joint.springHertz = 2;
    joint.springDamping = 1;
    const ecs::Entity sagging = weldedBlock(soft, joint);
    rigid.seconds(2);
    soft.seconds(2);
    CHECK(rigid.position(held).y == doctest::Approx(5).epsilon(0.005));
    CHECK(soft.position(sagging).y < 4.99f); // it gives under gravity
    CHECK(soft.position(sagging).y > 4.5f);  // but holds
}

TEST_CASE("A ball and socket's spring holds it near how it started")
{
    // A plank on a ball joint at its top, spun: free, it swings round; sprung, it returns.
    Scene scene;
    RigidBody body = dynamic();
    body.gravityScale = 0;
    body.angularVelocity = {2, 0, 2};
    const ecs::Entity plank = scene.add(box({0.2f, 2, 0.2f}), {0, 4, 0}, &body);
    Joint joint{JointKind::BallSocket, {}, {0, 1, 0}, {}, {}, 0, 0};
    joint.springHertz = 2;
    joint.springDamping = 1;
    join(scene, plank, joint);
    scene.seconds(3);
    CHECK(tilt(scene, plank) < 0.05f);
}

TEST_CASE("A joint past its break force lets go and is marked broken and reported once")
{
    Scene scene;
    Joint joint{};
    joint.breakForce = 5; // a 1 kg block weighs about 9.8 N
    const ecs::Entity block = weldedBlock(scene, joint);
    std::vector<ecs::Entity> reported;
    for (int i = 0; i < 30; ++i)
    {
        scene.step();
        for (const ecs::Entity entity : broken(scene))
        {
            reported.push_back(entity);
        }
    }
    REQUIRE(reported.size() == 1);
    CHECK(reported[0].value == block.value);
    CHECK(ecs::read<Joint>(*scene.world, block)->broken);
    CHECK(scene.position(block).y < 4.5f); // it fell
    // The next frame's list starts empty.
    scene.step();
    CHECK(broken(scene).empty());
}

TEST_CASE("A joint under its break force holds and one without a threshold never breaks")
{
    for (const float threshold : {0.0f, 100.0f})
    {
        CAPTURE(threshold);
        Scene scene;
        Joint joint{};
        joint.breakForce = threshold;
        joint.breakTorque = threshold;
        const ecs::Entity block = weldedBlock(scene, joint, 5);
        scene.seconds(1);
        CHECK_FALSE(ecs::read<Joint>(*scene.world, block)->broken);
        CHECK(scene.position(block).y == doctest::Approx(5).epsilon(0.005));
    }
}

TEST_CASE("Clearing broken joins it again where it is")
{
    Scene scene;
    Joint joint{};
    joint.breakForce = 5;
    const ecs::Entity block = weldedBlock(scene, joint);
    scene.seconds(0.5);
    REQUIRE(ecs::read<Joint>(*scene.world, block)->broken);
    // Joined again with no threshold: it's held where it is now.
    Joint* again = ecs::get<Joint>(*scene.world, block);
    again->broken = false;
    again->breakForce = 0;
    scene.step();
    const float y = scene.position(block).y;
    scene.seconds(1);
    CHECK(scene.position(block).y == doctest::Approx(y).epsilon(0.02));
}
