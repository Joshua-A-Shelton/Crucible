#pragma once

// Physics words shared by 3D physics (the Physics plugin, ADR 0156) and the
// core's 2D physics (ADR 0093): the collision layers, a body's kind, a
// contact's, and what a query hits. 3D's components, systems, and queries
// are the plugin's (its Native/Physics3D.h).
//
// Units are meters, seconds, and kilograms; Y is up (ADR 0024).

#include <crucible/Ecs.h>
#include <crucible/Expose.h>

#include <cstdint>

namespace crucible::physics {

// Collision layers: 32, as bits of a mask. A body or character is on the
// layers in its `layers` and collides with those in its `mask`; two collide
// when either's mask has a layer the other is on (Box3D's and Box2D's
// category and mask bits). Queries take a mask too. The project names the
// layers ("PhysicsLayers"); the inspector shows them by name.
inline constexpr uint32_t layerCount = 32;
inline constexpr uint32_t allLayers = 0xFFFFFFFFu;

enum class CRUCIBLE_EXPOSE BodyKind : uint32_t
{
    Static,    // never moves: the level
    Kinematic, // moved by the game through its transform; pushes, isn't pushed
    Dynamic,   // moved by the simulation
};

// What a query hits (ADR 0090): colliders on its layers, except one
// entity's and, unless asked for, triggers.
struct CRUCIBLE_EXPOSE QueryFilter
{
    uint32_t layers;    // the layers it hits (a collider on any of them)
    ecs::Entity ignore; // an entity left out (the one casting it), or none
    bool triggers;      // trigger colliders too
};

// All layers, nothing left out, no triggers (C#: QueryFilter.Default).
inline QueryFilter defaultQueryFilter()
{
    return {allLayers, {}, false};
}

enum class CRUCIBLE_EXPOSE ContactKind : uint32_t
{
    Begin,
    End,
};

} // namespace crucible::physics
