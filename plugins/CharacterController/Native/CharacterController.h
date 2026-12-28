#pragma once

// The official plugin CharacterController (ADR 0156; was the core's, ADR
// 0091): a character that walks, steps over what's lower than its step
// height, slides along walls, and falls, on the Physics plugin's mover calls
// (Physics3D.h), as another controller could be.
//
// A character is an entity with a CharacterController, a Kinematic RigidBody,
// and a CapsuleCollider, which the controller requires (ADR 0157): the
// capsule is its size and the RigidBody its layers and mask, and bodies meet
// it as that kinematic capsule, moved by the physics' sync. Its entity's position is its feet: the bottom of the
// capsule. Characters are at the top of the hierarchy, and aren't scaled.

#include <crucible/Ecs.h>
#include <crucible/Expose.h>
#include <crucible/Math.h>

#include <span>

namespace crucible::physics {

// What a character keeps besides its body: the moving the controller does.
struct CRUCIBLE_EXPOSE CRUCIBLE_HINT_REQUIRES(RigidBody, CapsuleCollider)
    CRUCIBLE_HINT_HOLDS(RigidBody, kind, Kinematic) CharacterController
{
    CRUCIBLE_HINT_RANGE(0, 1) float stepHeight;       // anything lower is stepped over
    CRUCIBLE_HINT_RANGE(0, 1.5708f) float slopeLimit; // radians; steeper is a wall
    // Of the world's gravity; 0 leaves moving up and down to the game.
    CRUCIBLE_HINT_RANGE(0, 4) float gravityScale;
    // Seconds to rise onto a step or settle down one (nine-tenths of the way);
    // 0 snaps at once.
    CRUCIBLE_HINT_RANGE(0, 0.5) float stepSmoothing;
};

struct CRUCIBLE_EXPOSE CharacterMove
{
    Vector3 position; // where it ended up (its feet)
    bool grounded;    // standing on something walkable
    Vector3 groundNormal;
    float fallSpeed; // its speed up (positive) or down after the move, meters per second
};

} // namespace crucible::physics

// The calls, in a namespace of their own: the generated C# is internal, under
// CharacterController.Move and Launch, and its Api class doesn't meet the
// Physics plugin's (Crucible.Physics.Api).
namespace crucible::physics::controller {

// Moves a character by a displacement over a time (ADR 0091), sliding
// along what it hits and stepping over what's lower than its step height,
// falling under gravity (times its gravityScale) off the ground and
// following the ground down slopes and steps; writes its LocalTransform.
// Dynamic bodies in its way are pushed. An entity without a
// CharacterController, CapsuleCollider and RigidBody (warned once), or
// before the physics has a world (while editing), just moves.
CRUCIBLE_EXPOSE_INTERNAL CharacterMove moveCharacter(ecs::World& world, ecs::Entity character, Vector3 displacement,
                                                     float seconds);
// Moves many characters at once, each by its displacement, as moveCharacter
// on each in turn would, worked out on every core. `results`, if as long,
// takes how each went. Returns the first entity listed twice, having moved
// nothing, or nullEntity. Main thread.
CRUCIBLE_EXPOSE_INTERNAL ecs::Entity moveAll(ecs::World& world, std::span<const ecs::Entity> characters,
                                             std::span<const Vector3> displacements, float seconds,
                                             std::span<CharacterMove> results);
// Sets a character's speed up (a jump), off the ground from its next move.
CRUCIBLE_EXPOSE_INTERNAL void launchCharacter(ecs::World& world, ecs::Entity character, float upwardSpeed);

// The module's start: registers the component and hooks root motion (a
// character's walks it) and world release; and its stop. Tests call them.
void registerCharacterController();
void unregisterCharacterController();

} // namespace crucible::physics::controller
