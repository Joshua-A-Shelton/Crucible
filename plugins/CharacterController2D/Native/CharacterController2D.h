#pragma once

// The official plugin CharacterController2D (ADR 0159; was the core's 2D
// physics', ADR 0094): a character that walks, steps over what's lower than
// its step height, slides along walls, and falls, in the plane, on the
// Physics2D plugin's mover calls (Physics2D.h), as the CharacterController
// plugin does in 3D (ADR 0156).
//
// A character is an entity with a CharacterController2D, a Kinematic
// RigidBody2D, and a CapsuleCollider2D, which the controller requires (ADR
// 0157's, in 2D): the capsule is its size and the RigidBody2D its layers and
// mask, and bodies meet it as that kinematic capsule, moved by the physics'
// sync. Characters block each other unless their layers and masks say
// otherwise (a party walking through its own members: a layer of its own,
// left out of its mask). Its entity's position is its feet: the bottom of
// the capsule. Characters are at the top of the hierarchy, and aren't scaled
// or turned.

#include <crucible/Ecs.h>
#include <crucible/Expose.h>
#include <crucible/Math.h>

namespace crucible::physics2d {

// What a character keeps besides its body: the moving the controller does.
struct CRUCIBLE_EXPOSE CRUCIBLE_HINT_REQUIRES(RigidBody2D, CapsuleCollider2D)
    CRUCIBLE_HINT_HOLDS(RigidBody2D, kind, Kinematic) CharacterController2D
{
    CRUCIBLE_HINT_RANGE(0, 1) float stepHeight;       // anything lower is stepped over
    CRUCIBLE_HINT_RANGE(0, 1.5708f) float slopeLimit; // radians; steeper is a wall
    // Of 2D gravity; 0 leaves moving up and down to the game.
    CRUCIBLE_HINT_RANGE(0, 4) float gravityScale;
    // Seconds to rise onto a step or settle down one (nine-tenths of the way);
    // 0 snaps at once.
    CRUCIBLE_HINT_RANGE(0, 0.5) float stepSmoothing;
};

struct CRUCIBLE_EXPOSE CharacterMove2D
{
    Vector2 position; // where it ended up (its feet)
    bool grounded;    // standing on something walkable
    Vector2 groundNormal;
    float fallSpeed; // its speed up (positive) or down after the move, meters per second
};

} // namespace crucible::physics2d

// The calls, in a namespace of their own: the generated C# is internal, under
// CharacterController2D.Move and Launch, and its Api class doesn't meet the
// Physics2D plugin's (Crucible.Physics2D.Api).
namespace crucible::physics2d::controller {

// Moves a character by a displacement over a time (ADR 0094), sliding
// along what it hits and stepping over what's lower than its step height,
// falling under gravity (times its gravityScale) off the ground and
// following the ground down slopes and steps; writes its Transform2D.
// Dynamic bodies in its way are pushed. An entity without a
// CharacterController2D, CapsuleCollider2D and RigidBody2D (warned once), or
// before the physics has a world (while editing), just moves.
CRUCIBLE_EXPOSE_INTERNAL CharacterMove2D moveCharacter(ecs::World& world, ecs::Entity character, Vector2 displacement,
                                                       float seconds);
// Sets a character's speed up (a jump), off the ground from its next move.
CRUCIBLE_EXPOSE_INTERNAL void launchCharacter(ecs::World& world, ecs::Entity character, float upwardSpeed);

// The module's start: registers the component and hooks world release; and
// its stop. Tests call them.
void registerCharacterController2D();
void unregisterCharacterController2D();

} // namespace crucible::physics2d::controller
