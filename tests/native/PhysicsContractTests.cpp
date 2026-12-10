// The Physics plugin's registration (ADR 0075, 0156): its components and
// gameplay systems, and its calls on a world with nothing in it.

#include "SubsystemTestSupport.h"

#include "CharacterController.h"
#include "Physics3D.h"

#include <crucible/Transform.h>

#include <doctest/doctest.h>

using namespace crucible;
using namespace crucible::physics;

TEST_CASE("The Physics plugin registers its components and gameplay systems")
{
    registerPhysics();
    for (std::string_view name : {"Physics.Sync", "Physics.Step", "Physics.WriteBack"})
    {
        CAPTURE(name);
        const int32_t index = test::systemIndex(name);
        REQUIRE(index >= 0);
        CHECK(loop::nativeSystemIsGameplay(static_cast<uint32_t>(index)));
    }
    CHECK(loop::nativeSystemPhase(static_cast<uint32_t>(test::systemIndex("Physics.Sync"))) == "PrePhysics");
    CHECK(loop::nativeSystemPhase(static_cast<uint32_t>(test::systemIndex("Physics.Step"))) == "Physics");
    CHECK(loop::nativeSystemPhase(static_cast<uint32_t>(test::systemIndex("Physics.WriteBack"))) == "PostPhysics");
    CHECK(ecs::componentIdOf<RigidBody> != ecs::invalidComponent);
    CHECK(ecs::componentIdOf<BoxCollider> != ecs::invalidComponent);
    CHECK(ecs::componentIdOf<SphereCollider> != ecs::invalidComponent);
    CHECK(ecs::componentIdOf<CapsuleCollider> != ecs::invalidComponent);
    CHECK(ecs::componentIdOf<ConvexCollider> != ecs::invalidComponent);
    CHECK(ecs::componentIdOf<MeshCollider> != ecs::invalidComponent);
    CHECK(ecs::componentIdOf<Joint> != ecs::invalidComponent);
}

TEST_CASE("Physics finds nothing in an empty world and a character there moves freely")
{
    registerPhysics();
    controller::registerCharacterController();
    scenes::registerTransforms();
    ecs::World* world = ecs::createWorld();
    const ecs::ComponentId set[] = {ecs::componentIdOf<scenes::LocalTransform>, ecs::componentIdOf<CharacterController>,
                                    ecs::componentIdOf<RigidBody>, ecs::componentIdOf<CapsuleCollider>};
    const ecs::Entity character = ecs::createEntity(*world, set);
    *ecs::get<scenes::LocalTransform>(*world, character) = {{1, 0, 0}, {0, 0, 0, 1}, {1, 1, 1}};
    *ecs::get<RigidBody>(*world, character) = {BodyKind::Kinematic, 1, {}, {}, 1, 1, allLayers};
    *ecs::get<CapsuleCollider>(*world, character) = {0.4f, 2.1f, {0, 1.05f, 0}, 0.6f, 0, false};
    CHECK_FALSE(simulates(*world));

    for (std::string_view name : {"Physics.Sync", "Physics.Step", "Physics.WriteBack"})
    {
        test::runSystem(name, *world);
    }
    CHECK_FALSE(raycast(*world, {0, 10, 0}, {0, -1, 0}, 100, defaultQueryFilter()).hit);
    CHECK_FALSE(shapeCast(*world, {ShapeKind::Sphere, {0.5f, 0, 0}}, {0, 10, 0}, {0, 0, 0, 1}, {0, -1, 0}, 100,
                          defaultQueryFilter())
                    .hit);
    ecs::Entity found[4];
    // But for the character's own body.
    CHECK(overlap(*world, {ShapeKind::Box, {10, 10, 10}}, {0, 0, 0}, {0, 0, 0, 1}, {allLayers, character, false},
                  found) == 0);
    ContactEvent events[4];
    CHECK(contacts(*world, events) == 0);
    CHECK(simulates(*world));

    const CharacterMove moved = controller::moveCharacter(*world, character, {0, 0, 2}, 0.5f);
    CHECK(moved.position.x == 1);
    CHECK(moved.position.z == 2);
    CHECK_FALSE(moved.grounded);
    CHECK(ecs::read<scenes::LocalTransform>(*world, character)->position.z == 2);
    ecs::destroyWorld(world);
}
