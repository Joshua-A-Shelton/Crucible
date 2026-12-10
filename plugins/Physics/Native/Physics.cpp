// The Physics plugin's module (ADR 0156): the calls of Physics3D.h, on
// Box3D (ADR 0085, Box3dPhysics.cpp; its queries ADR 0090, its characters
// ADR 0091), and its start and stop.

#include "Box3dPhysics.h"
#include "Physics3D.h"

#include <crucible/Animation.h>
#include <crucible/Module.h>
#include <crucible/Systems.h>
#include <crucible/Transform.h>
#include <crucible/Vector.h>

#include <algorithm>
#include <cstring>

namespace crucible::physics {

RayHit raycast(ecs::World& world, Vector3 from, Vector3 direction, float distance, QueryFilter filter)
{
    return box3d::raycast(world, from, direction, distance, filter);
}

RayHit shapeCast(ecs::World& world, QueryShape shape, Vector3 from, Quaternion rotation, Vector3 direction,
                 float distance, QueryFilter filter)
{
    return box3d::shapeCast(world, shape, from, rotation, direction, distance, filter);
}

uint32_t shapeCastAll(ecs::World& world, QueryShape shape, Vector3 from, Quaternion rotation, Vector3 direction,
                      float distance, QueryFilter filter, std::span<RayHit> into)
{
    return box3d::shapeCastAll(world, shape, from, rotation, direction, distance, filter, into);
}

uint32_t overlap(ecs::World& world, QueryShape shape, Vector3 at, Quaternion rotation, QueryFilter filter,
                 std::span<ecs::Entity> into)
{
    return box3d::overlap(world, shape, at, rotation, filter, into);
}

uint32_t contacts(ecs::World& world, std::span<ContactEvent> into)
{
    return box3d::contacts(world, into);
}

CharacterMove moveCharacter(ecs::World& world, ecs::Entity character, Vector3 displacement, float seconds)
{
    return box3d::moveCharacter(world, character, displacement, seconds);
}

void launchCharacter(ecs::World& world, ecs::Entity character, float upwardSpeed)
{
    box3d::launchCharacter(world, character, upwardSpeed);
}

namespace {

thread_local Vector<uint8_t> cooked{MemoryTag::Physics};

} // namespace

uint32_t cookCollision(std::span<const Vector3> positions, std::span<const uint32_t> indices, bool hull,
                       uint32_t maxVertices)
{
    cooked.clear();
    const bool made =
        hull ? cookCollisionHull(positions, maxVertices, cooked) : cookCollisionMesh(positions, indices, cooked);
    return made ? static_cast<uint32_t>(cooked.size()) : 0;
}

void copyCooked(std::span<uint8_t> into)
{
    std::memcpy(into.data(), cooked.data(), std::min(into.size(), cooked.size()));
}

void registerPhysics()
{
    ecs::registerComponent<RigidBody>("Crucible.Physics.RigidBody");
    ecs::registerComponent<Collider>("Crucible.Physics.Collider");
    ecs::registerComponent<Joint>("Crucible.Physics.Joint");
    ecs::registerComponent<CharacterController>("Crucible.Physics.CharacterController");
    box3d::registerSystems();
    registerHitboxes();
    // Through the core's general hooks (ADR 0156).
    animation::installRootMotion([](ecs::World& world, ecs::Entity entity, Vector3 displacement, float seconds) {
        (void)moveCharacter(world, entity, displacement, seconds);
    });
    ecs::addWorldReleased(releasePhysics);
    ecs::addWorldReleased(forgetHitboxHits);
}

void unregisterPhysics()
{
    ecs::removeWorldReleased(forgetHitboxHits);
    ecs::removeWorldReleased(releasePhysics);
    animation::installRootMotion(nullptr);
}

} // namespace crucible::physics

CRUCIBLE_MODULE_EXPORT bool crucibleModuleStart()
{
    crucible::linkEngineComponents();
    crucible::physics::registerPhysics();
    return true;
}

CRUCIBLE_MODULE_EXPORT void crucibleModuleStop()
{
    crucible::physics::unregisterPhysics();
}
