# 2D physics components

The Physics2D plugin's components: 2D bodies, colliders, joints, the 2D
character controller (CharacterController2D plugin), and 2D hitboxes. 2D
physics runs on **Box2D** and works exactly like 3D physics (previous
page) in the XY plane: the same four systems (`Physics2D.Sync`,
`Physics2D.Step`, `Physics2D.WriteBack` each tick, `Physics2D.Interpolate`
each frame), the same interpolation, the same 32 layers and
`QueryFilter`, a world only while the game plays. What differs:

- Bodies use a **`Transform2D`**: its position and angle. Its depth is
  left alone, and a body's scale scales its collider.
- Angles are radians, counterclockwise (+X toward +Y).
- Gravity is (0, −9.81) m/s².

```csharp
using Crucible.Physics2D;

RayHit2D hit = Physics2D.Raycast(world, from, Vector2.UnitX, distance: 20);
QueryShape2D box = new() { Kind = ShapeKind2D.Box, Size = new Vector2(1, 2) };
Span<Entity> found = stackalloc Entity[16];
int n = Physics2D.Overlap(world, box, at, angle: 0, found);

Span<ContactEvent2D> contacts = stackalloc ContactEvent2D[64];
int c = Physics2D.Contacts(world, contacts);   // began or ended during the frame's ticks

Physics2D.ApplyImpulse(world, ball, new Vector2(0, 3), at: ballCenter);
```

`Physics2D.ShapeCast`, `ShapeCastAll`, and `HitboxHits` work as their 3D
counterparts; query shapes are boxes, circles, and capsules.

## RigidBody2D

Makes its entity a 2D body: `Static` (never moves), `Kinematic` (moved by
the game, pushes but isn't pushed), or `Dynamic` (moved by the
simulation). It needs a 2D collider on the same entity; a collider alone
is a static body. `AngularVelocity` is one number, radians per second
counterclockwise. A new body is dynamic, 1 kg, on layer 1, colliding with
everything. `RigidBody2D.Pose(world, entity)` gives its pose as of the
last tick.

<!-- reference: Crucible.Physics2D.RigidBody2D -->
**`Crucible.Physics2D.RigidBody2D`** · Physics/2D · from `Physics2D`

> Moves the entity by 2D physics: dynamic, kinematic, or static.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Kind` | Kind | enum: Static, Kinematic, Dynamic | `Dynamic` |  |
| `Mass` | Mass | float | `1` | 0 to 10000; shown when `Kind` is `Dynamic`; Kilograms |
| `LinearVelocity` | Linear Velocity | Vector2 | `[0,0]` | Meters per second |
| `AngularVelocity` | Angular Velocity | float | `0` | Radians per second, +X toward +Y |
| `GravityScale` | Gravity Scale | float | `1` | -2 to 2; shown when `Kind` is `Dynamic` |
| `Layers` | Layers | layer mask | `1` | The layers it's on |
| `Mask` | Mask | layer mask | all layers | The layers it collides with |
<!-- /reference -->

## BoxCollider2D

A rectangle: `Size` its full extents, centred at `Offset`, scaled by each
axis of the entity's scale.
Like every 2D collider it has `Friction`, `Restitution` (bounciness),
and `IsTrigger` (reports contacts, doesn't collide); with several
colliders on one entity, physics uses the first of Box, Circle, Capsule,
Polygon, Chain.

<!-- reference: Crucible.Physics2D.BoxCollider2D -->
**`Crucible.Physics2D.BoxCollider2D`** · Physics/2D · from `Physics2D`

> A 2D box for physics and queries.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Size` | Size | Vector2 | `[1,1]` | Its full extents |
| `Offset` | Offset | Vector2 | `[0,0]` | From the entity's origin |
| `Friction` | Friction | float | `0.5` | 0 to 2; shown when `IsTrigger` is `false` |
| `Restitution` | Restitution | float | `0` | 0 to 1; shown when `IsTrigger` is `false`; Bounciness |
| `IsTrigger` | Is Trigger | bool | `false` | Reports contacts but doesn't collide |
<!-- /reference -->

## CircleCollider2D

A circle of `Radius` at `Offset`, scaled by the larger axis of the
entity's scale.

<!-- reference: Crucible.Physics2D.CircleCollider2D -->
**`Crucible.Physics2D.CircleCollider2D`** · Physics/2D · from `Physics2D`

> A 2D circle for physics and queries.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Radius` | Radius | float | `0.5` |  |
| `Offset` | Offset | Vector2 | `[0,0]` | From the entity's origin |
| `Friction` | Friction | float | `0.5` | 0 to 2; shown when `IsTrigger` is `false` |
| `Restitution` | Restitution | float | `0` | 0 to 1; shown when `IsTrigger` is `false`; Bounciness |
| `IsTrigger` | Is Trigger | bool | `false` | Reports contacts but doesn't collide |
<!-- /reference -->

## CapsuleCollider2D

A capsule upright along Y: `Height` from end to end, rounded ends
included (at least twice the radius), centred at `Offset`. The usual
shape for 2D characters.

<!-- reference: Crucible.Physics2D.CapsuleCollider2D -->
**`Crucible.Physics2D.CapsuleCollider2D`** · Physics/2D · from `Physics2D`

> A 2D capsule for physics and queries: characters, limbs.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Radius` | Radius | float | `0.5` |  |
| `Height` | Height | float | `2` | From end to end, its rounded ends included (at least twice its radius) |
| `Offset` | Offset | Vector2 | `[0,0]` | From the entity's origin to its middle |
| `Friction` | Friction | float | `0.5` | 0 to 2; shown when `IsTrigger` is `false` |
| `Restitution` | Restitution | float | `0` | 0 to 1; shown when `IsTrigger` is `false`; Bounciness |
| `IsTrigger` | Is Trigger | bool | `false` | Reports contacts but doesn't collide |
<!-- /reference -->

## PolygonCollider2D

The convex hull of up to 8 points (Box2D's limit), in the entity's space.
`PointCount` says how many of `Points` are used (at least 3). For a
shape with dents, use several entities, or a chain for static ground.

<!-- reference: Crucible.Physics2D.PolygonCollider2D -->
**`Crucible.Physics2D.PolygonCollider2D`** · Physics/2D · from `Physics2D`

> A 2D convex shape of up to eight points, for physics and queries.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Points` | Points | Vector2 × 8 | `[[-0.5,-0.5],[0.5,-0.5],[0.5,0.5],[-0.5,0.5],[0,0],[0,0],[0,0],[0,0]]` |  |
| `PointCount` | Point Count | int | `4` | 0 to 8 |
| `Friction` | Friction | float | `0.5` | 0 to 2; shown when `IsTrigger` is `false` |
| `Restitution` | Restitution | float | `0` | 0 to 1; shown when `IsTrigger` is `false`; Bounciness |
| `IsTrigger` | Is Trigger | bool | `false` | Reports contacts but doesn't collide |
<!-- /reference -->

## ChainCollider2D

Static ground and walls from a `.crchain` asset: a line of points, open
or looped. Solid on the **right** of the direction the points run, so
ground runs right to left, a solid island counterclockwise, and a cave
clockwise. Chains collide smoothly over their joins (a ball rolling along
doesn't catch on the seams between segments), which a row of boxes
can't. Not for dynamic bodies, and never a trigger.

The `.crchain` file is JSON (`"Points"`, `"Loop"`), edited in the
viewport with the Physics2D plugin's **Edit Points** tool. Tilemaps make
their collision outlines the same way.

<!-- reference: Crucible.Physics2D.ChainCollider2D -->
**`Crucible.Physics2D.ChainCollider2D`** · Physics/2D · from `Physics2D`

> Ground and walls along a chain of points, for static and kinematic bodies.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Chain` | Chain | asset (.crchn) | — |  |
| `Offset` | Offset | Vector2 | `[0,0]` | From the entity's origin |
| `Friction` | Friction | float | `0.5` | 0 to 2 |
| `Restitution` | Restitution | float | `0` | 0 to 1; Bounciness |
<!-- /reference -->

## Joint2D

Joins its entity's body to another (`Other`), or, with none, to the
world where it is when the joint is made. Limits are off unless set
(`LowerLimit` below `UpperLimit`); angles and positions count from how
the bodies sit when it's made.

| `Kind` | Allows | Limits |
|---|---|---|
| `Fixed` | No relative movement | |
| `Hinge` | Turning about Z | radians |
| `Distance` | Keeping the anchors apart (a rope) | meters |
| `Slider` | Moving along `Axis` without turning (a piston, an elevator) | meters |

Springs, motors, and breaking work as 3D's `Joint`'s do (physics.md):
every kind has a spring (`SpringHertz`, `SpringDamping`); `Hinge`,
`Distance`, and `Slider` have a motor (`MotorSpeed`, `MotorMaxForce`), a
hinge's turning counterclockwise when positive and a slider's moving this
entity along `Axis`; and past `BreakForce` or `BreakTorque` a joint lets
go and sets `Broken`, listed by `Physics2D.BrokenJoints(world, into)`.

<!-- reference: Crucible.Physics2D.Joint2D -->
**`Crucible.Physics2D.Joint2D`** · Physics/2D · from `Physics2D`

> Connects two 2D bodies: a hinge, a distance, a slider, a weld.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Kind` | Kind | enum: Fixed, Hinge, Distance, Slider | `Fixed` |  |
| `Other` | Other | entity (with Crucible.Physics2D.RigidBody2D) | — | The body it's joined to |
| `Anchor` | Anchor | Vector2 | `[0,0]` | In this entity's space |
| `OtherAnchor` | Other Anchor | Vector2 | `[0,0]` | In the other's |
| `Axis` | Axis | Vector2 | `[0,0]` | Slider: in this entity's space |
| `LowerLimit` | Lower Limit | float | `0` |  |
| `UpperLimit` | Upper Limit | float | `0` |  |
| `SpringHertz` | Spring Hertz | float | `0` | under "Spring"; 0 to 1000; Stiffness; 0: none |
| `SpringDamping` | Spring Damping | float | `1` | 0 to 2; Damping ratio: 1 settles without bouncing |
| `MotorSpeed` | Motor Speed | float | `0` | under "Motor"; shown when `Kind` is `Hinge` or `Distance` or `Slider`; A motor: a hinge turns this entity at motorSpeed radians a second, a slider moves it and a distance joint lengthens at motorSpeed meters a second. |
| `MotorMaxForce` | Motor Max Force | float | `0` | 0 to 1000000; shown when `Kind` is `Hinge` or `Distance` or `Slider`; The most it pushes with: newtons, or newton-meters on a hinge; 0: no motor |
| `BreakForce` | Break Force | float | `0` | under "Breaking"; 0 to 1000000; Newtons |
| `BreakTorque` | Break Torque | float | `0` | 0 to 1000000; Newton-meters |
| `Broken` | Broken | bool | `false` | Set when it broke; clear it to join again |
<!-- /reference -->

## CharacterController2D

From the **CharacterController2D** plugin: the 2D character, which walks,
steps over what's lower than `StepHeight`, slides, follows slopes up to
`SlopeLimit`, and falls. It's three components the editor adds together,
as in 3D: the controller, a Kinematic `RigidBody2D`, and a
`CapsuleCollider2D`. The entity's position is its feet.

```csharp
CharacterMove2D move = CharacterController2D.Move(world, hero, new Vector2(input * speed * seconds, 0), seconds);
if (move.Grounded && jump) CharacterController2D.Launch(world, hero, upwardSpeed: 6);
```

A 2D character has no root motion, so the game moves it every frame (the
Walker sample's `PatrolSystem` is a complete example).

<!-- reference: Crucible.Physics2D.CharacterController2D -->
**`Crucible.Physics2D.CharacterController2D`** · Physics/2D · from `CharacterController2D`

> Walks a 2D character over the ground and up steps and slopes.

Requires: `RigidBody2D`, `CapsuleCollider2D` (added with it, kept while it's there).

Holds `RigidBody2D.Kind` at `Kinematic` while it's on the entity.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `StepHeight` | Step Height | float | `0.3` | 0 to 1; Anything lower is stepped over |
| `SlopeLimit` | Slope Limit | float | `0.785` | 0 to 1.571; Radians; steeper is a wall |
| `GravityScale` | Gravity Scale | float | `1` | 0 to 4; Of 2D gravity; 0 leaves moving up and down to the game. |
| `StepSmoothing` | Step Smoothing | float | `0.1` | 0 to 0.5; Seconds to rise onto a step or settle down one (nine-tenths of the way); 0 snaps at once. |
<!-- /reference -->

## Hitbox2D

The 2D hitbox: a box, circle, or capsule swept each frame while active,
reporting each entity it touches once per activation through
`Physics2D.HitboxHits`, with the same owner rule and timestamps as the 3D
`Hitbox`.

With an `AnimationWindow` it's active only while the nearest `SpriteAnimator`
or `Animator`, on its entity or above it, has that animation window open. A
sprite clip's are made in the Sprite Sheet Editor (*2D rendering components*,
*Events and animation windows on sprite clips*).

<!-- reference: Crucible.Physics2D.Hitbox2D -->
**`Crucible.Physics2D.Hitbox2D`** · Physics/2D · from `Physics2D`

> A 2D shape that finds what it overlaps, for attacks and triggers.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Shape` | Shape | enum: Box, Circle, Capsule, Polygon, Chain | `Circle` | Box, Circle, or Capsule |
| `Size` | Size | Vector2 | `[0.25,0]` | As its collider's, scaled the same way |
| `Mask` | Mask | layer mask | all layers | The layers it hits |
| `AnimationWindow` | Animation Window | uint | `0` | an animation window's name; The animation window it's active in; none: whenever enabled |
| `Enabled` | Enabled | bool | `true` |  |
<!-- /reference -->
