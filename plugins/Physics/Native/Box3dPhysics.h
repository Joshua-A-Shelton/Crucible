#pragma once

// The Physics plugin's Box3D (ADR 0085, 0156): its four systems, and the
// calls Physics.cpp forwards (contacts, and the queries of ADR 0090).

#include "Physics3D.h"

#include <span>

namespace crucible::physics::box3d {

// Registers "Physics.Sync", "Physics.Step", "Physics.WriteBack", and
// "Physics.Interpolate", unless an implementation registered them first.
void registerSystems();

uint32_t contacts(ecs::World& world, std::span<ContactEvent> into);
uint32_t brokenJoints(const ecs::World& world, std::span<ecs::Entity> into);
RayHit raycast(ecs::World& world, Vector3 from, Vector3 direction, float distance, QueryFilter filter);
RayHit shapeCast(ecs::World& world, QueryShape shape, Vector3 from, Quaternion rotation, Vector3 direction,
                 float distance, QueryFilter filter);
uint32_t shapeCastAll(ecs::World& world, QueryShape shape, Vector3 from, Quaternion rotation, Vector3 direction,
                      float distance, QueryFilter filter, std::span<RayHit> into);
uint32_t overlap(ecs::World& world, QueryShape shape, Vector3 at, Quaternion rotation, QueryFilter filter,
                 std::span<ecs::Entity> into);

} // namespace crucible::physics::box3d
