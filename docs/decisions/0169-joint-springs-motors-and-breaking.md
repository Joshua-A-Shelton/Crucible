# 0169 — Joint springs, motors, and breaking

**Status:** Accepted (2026-12-14), the owner's choices; names settled as
drafted (docs/naming.md).

## Context

ADR 0092 (3D) and ADR 0094 (2D) left motors, springs, and breaking out of
`Joint` and `Joint2D`; the engine review noted it ("address sooner rather
than later", open items). Both libraries have all three, in the same
shape:

- **Springs:** Box2D's and Box3D's revolute, prismatic (2D), and distance
  joints have a spring (stiffness in hertz, a damping ratio); their weld
  joints a linear and angular stiffness (a soft weld); Box3D's spherical
  joint a spring towards a target rotation.
- **Motors:** revolute (speed in radians a second, up to a torque),
  prismatic and distance (meters a second, up to a force); Box3D's
  spherical joint a motor with a three-axis velocity.
- **Breaking:** every joint has a force and a torque threshold; after a
  step, the world lists the joints past either (joint events).

## Decision

Decided with the owner (2026-12-14):

1. **Springs on every kind**, pulling back to how the joint sat when made
   (the frames line up then, so the target is no turn, no move, and the
   starting length): a hinge's, a slider's, a distance joint's, a soft
   weld on Fixed, and in 3D a spherical spring on BallSocket and
   SwingTwist (a ragdoll's stiffness). `springHertz` 0 is no spring.
2. **Motors on Hinge, Distance, and (2D) Slider.** The 3D spherical motor
   is left out: rarely used, and a ragdoll uses springs. A hinge's motor
   turns this entity (the positive way about its axis), a slider's moves
   it along its axis, as their limits count; a distance joint's lengthens
   it. `motorMaxForce` 0 is no motor; it's a torque on hinges.
3. **Breaking with a flag.** Past `breakForce` or `breakTorque` (0:
   never), physics sets the component's `broken` and destroys the native
   joint; the component and its settings stay, and clearing `broken`
   joins it again where the bodies are then. `brokenJoints(world, into)`
   lists the entities whose joints broke during the frame's ticks. Chosen
   over removing the component, which loses its settings.
4. **Names** (settled as drafted): `springHertz`, `springDamping`,
   `motorSpeed`, `motorMaxForce`, `breakForce`, `breakTorque`, `broken`;
   `brokenJoints` (C#: `Physics.BrokenJoints`, `Physics2D.BrokenJoints`).

New joints start with `springDamping` 1 (critically damped), so a spring
someone turns on settles rather than bouncing forever.

## How it works

- `makeJoint` fills the libraries' definitions: thresholds on the base
  (`FLT_MAX` for 0); the spring and motor per kind. Box2D and Box3D measure
  body B (the other) against body A (this one), so a hinge's or slider's
  motor speed is negated, as their limits are swapped and negated (ADR
  0092's amendment).
- A distance joint's motor needs the joint not rigid: with a motor and no
  spring it's made free (spring on at 0 Hz), within any limits.
- The step reads the world's joint events after the contacts, collects
  the entities (the joint's user data), then marks each component broken
  and destroys its joint (destroying first would invalidate the events).
  A broken component makes no joint until cleared; the list is cleared at
  the frame's first tick, as contacts are.
- The new fields join `sameJoint`, so changing one remakes the joint.

## Consequences

- Wheels, winches, lifts, drawbridges, swinging doors that close, soft
  attachments, breakable bridges and chains, and ragdolls with some
  stiffness need no game code beyond setting fields.
- A joint's force is measured once a tick, so a blow shorter than a tick
  may not break it.

## As built (2026-12-14)

- `Physics3D.h`, `Physics2D.h`: the fields on `Joint`, `Joint2D` (spring,
  motor, breaking sections in the Inspector; the motor shown only for the
  kinds that have one), `brokenJoints`.
- `Box3dPhysics.cpp`, `Box2dPhysics.cpp`: `breakThreshold`, the specs in
  `makeJoint`, the broken check in `syncJoint`, joint events in
  `stepWorld`, `PhysicsWorld::broken`.
- C#: `Joint()`, `Joint2D()` (damping 1), `Physics.BrokenJoints`,
  `Physics2D.BrokenJoints`.
- Tests: `JointDriveTests.cpp` (3D: hinge motor and its direction, no
  force no motor, hinge spring, distance motor and spring, soft weld,
  ball-and-socket spring, breaking, holding, rejoining); 2D's in
  `Joint2DTests.cpp`; `JointTests` and `Physics2DTests` (C#: breaking
  reported, default damping).

Also in this round (the owner, 2026-12-12): every collider with
`isTrigger` hides its friction and restitution while it's a trigger.
