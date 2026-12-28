# Physics components

The Physics plugin's components: 3D rigid bodies, colliders, joints, the
character controller (the CharacterController plugin), and hitboxes. They
need the **Physics** official plugin (and CharacterController for its
component). Physics runs on **Box3D**, inside the plugin's native module.

## How physics runs

Units are meters, seconds, and kilograms; Y is up; gravity is
9.81 m/s² downward. There's one Box3D world per ECS world, made the first
time physics runs on it, and it only exists **while the game plays**:
editing a scene doesn't simulate it, and queries find nothing until Play.

Physics is four systems (chapter 3):

| System | Phase | Does |
|---|---|---|
| `Physics.Sync` | `PrePhysics`, each tick | Makes, changes, and removes Box3D bodies to match the components, and pushes in transforms the game wrote |
| `Physics.Step` | `Physics`, each tick | Advances the simulation one tick; gathers the tick's contacts |
| `Physics.WriteBack` | `PostPhysics`, each tick | Writes dynamic bodies' poses and velocities back into their components, keeping the last two ticks' poses |
| `Physics.Interpolate` | `Update`, each frame | Sets each dynamic body's `LocalTransform` between its last two ticks, by the frame's `FixedAlpha` |

So the boundary between C# and the native simulation is crossed once per
tick, never per body (chapter 1, §1.9), and dynamic bodies move smoothly
at any frame rate, drawn up to one tick (1/60 s) behind the simulation
(chapter 1, §1.6). `RigidBody.Pose(world, entity)` gives a body's pose as
of the last tick, when you need the simulation's own value rather than
the drawn one.

**Writing a transform or velocity yourself** works as you'd expect: the
physics remembers what it last wrote, so it tells your changes apart from
its own. Writing a dynamic body's `LocalTransform` teleports it; a
kinematic body's makes it move there over the next tick (pushing what's in
the way); a static body is just moved.

Box3D's tasks run on Crucible's job system, and its memory comes from
Crucible's allocator.

## Layers

Every body is on some of 32 **layers** (`Layers`, a bit mask) and collides
with the layers in its `Mask`. Two bodies collide only when each one's
mask includes a layer the other is on. Queries take a layer mask too. The
project names them in **File > Project Settings…**, Physics Layers, and the Inspector edits
masks as named checkboxes. A new body is on layer 1 (bit 0) and collides with
everything.

## Queries

Queries see the world as of the last tick:

```csharp
using Crucible.Physics;

// The first hit along a ray (direction normalized).
RayHit hit = Physics.Raycast(world, eye, forward, distance: 50,
    new QueryFilter { Layers = 0b0001, Ignore = player, Triggers = false });
if (hit.Hit) { /* hit.Entity, hit.Point, hit.Normal, hit.Distance */ }

// A shape swept along a ray: the first hit, or all of them.
QueryShape ball = new() { Kind = ShapeKind.Sphere, Size = new Vector3(0.3f, 0, 0) };
RayHit first = Physics.ShapeCast(world, ball, from, Quaternion.Identity, direction, 10);
Span<RayHit> hits = stackalloc RayHit[16];
int count = Physics.ShapeCastAll(world, ball, from, Quaternion.Identity, direction, 10, hits);

// Everything overlapping a shape.
Span<Entity> found = stackalloc Entity[32];
int near = Physics.Overlap(world, ball, at, Quaternion.Identity, found);

// Pushing a dynamic body (newton-seconds, at a world point).
Physics.ApplyImpulse(world, crate, impulse: new Vector3(0, 5, 0), at: crateCenter);
```

A ray starting inside a collider doesn't hit it; a mesh's back faces are
never hit; a cast shape already touching something hits it at distance 0.
`QueryFilter` defaults (`null`) to every layer, nothing ignored, no
triggers. With View > Queries on, the editor draws each frame's queries.

## Contacts and triggers

Contacts that began or ended during the frame's ticks, so a system that
reads them once a frame (in `PostPhysics`) misses none:

```csharp
Span<ContactEvent> events = stackalloc ContactEvent[64];
int n = Physics.Contacts(world, events);
for (int i = 0; i < n; ++i)
{
    ContactEvent e = events[i];   // e.Kind (Begin/End), e.Trigger, e.A, e.B, e.Point, e.Normal (a to b)
}
```

A collider with `IsTrigger` set doesn't collide: it only reports
contacts, with `Trigger` true. Use triggers for areas: a checkpoint, a
pickup's reach, a door's sensor.

## RigidBody

Makes its entity a body the simulation moves or collides with. It needs
a collider on the same entity, which gives it its shape. (A collider
alone, without a `RigidBody`, is a static body.)

| `Kind` | Moves | Use for |
|---|---|---|
| `Static` | Never (unless the game moves it) | The level: floors, walls, rocks |
| `Kinematic` | Where the game puts it; pushes dynamic bodies, isn't pushed | Moving platforms, doors, characters |
| `Dynamic` | By the simulation: gravity, collisions, impulses | Crates, debris, ragdolls, balls |

`Mass` and `GravityScale` only matter for dynamic bodies, and only show
then. Velocities are read and written as components; for an instant push,
`Physics.ApplyImpulse` is better than writing a velocity.

```csharp
ref RigidBody body = ref world.Get<RigidBody>(ball);
body.LinearVelocity = new Vector3(0, 8, 0);   // throw it up
```

<!-- reference: Crucible.Physics.RigidBody -->
**`Crucible.Physics.RigidBody`** · Physics · from `Physics`

> Moves the entity by physics: dynamic, kinematic, or static.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Kind` | Kind | enum: Static, Kinematic, Dynamic | `Dynamic` |  |
| `Mass` | Mass | float | `1` | 0 to 10000; shown when `Kind` is `Dynamic`; Kilograms |
| `LinearVelocity` | Linear Velocity | Vector3 | `[0,0,0]` | Meters per second |
| `AngularVelocity` | Angular Velocity | Vector3 | `[0,0,0]` | Radians per second, around each axis |
| `GravityScale` | Gravity Scale | float | `1` | -2 to 2; shown when `Kind` is `Dynamic` |
| `Layers` | Layers | layer mask | `1` | The layers it's on |
| `Mask` | Mask | layer mask | all layers | The layers it collides with |
<!-- /reference -->

A new body is dynamic with a mass of 1 kg, on layer 1, colliding with
everything (all zeros would be a body on no layer, colliding with
nothing, which is why the C# half has a constructor).

## BoxCollider

A box, `Size` its full extents (not half), centred at `Offset` from the
entity's origin, turned with the entity. Scaled by each axis of the
entity's scale.

Every collider has `Friction` (0: ice; around 0.5: most things; up to 2),
`Restitution` (bounciness: 0 stops dead, 1 bounces back as fast as it
came), and `IsTrigger`. Colliders are scaled with their entity. An
entity has one collider; with several, physics uses the first of Box,
Sphere, Capsule, Convex, Mesh, and the Inspector warns about the rest.

<!-- reference: Crucible.Physics.BoxCollider -->
**`Crucible.Physics.BoxCollider`** · Physics · from `Physics`

> A box for physics and queries.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Size` | Size | Vector3 | `[1,1,1]` | Its full extents |
| `Offset` | Offset | Vector3 | `[0,0,0]` | From the entity's origin |
| `Friction` | Friction | float | `0.5` | 0 to 2; shown when `IsTrigger` is `false` |
| `Restitution` | Restitution | float | `0` | 0 to 1; shown when `IsTrigger` is `false`; Bounciness |
| `IsTrigger` | Is Trigger | bool | `false` | Reports contacts but doesn't collide |
<!-- /reference -->

## SphereCollider

A sphere of `Radius`, at `Offset`. Scaled by the largest axis of the
entity's scale, so it stays a sphere.

<!-- reference: Crucible.Physics.SphereCollider -->
**`Crucible.Physics.SphereCollider`** · Physics · from `Physics`

> A sphere for physics and queries.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Radius` | Radius | float | `0.5` |  |
| `Offset` | Offset | Vector3 | `[0,0,0]` | From the entity's origin |
| `Friction` | Friction | float | `0.5` | 0 to 2; shown when `IsTrigger` is `false` |
| `Restitution` | Restitution | float | `0` | 0 to 1; shown when `IsTrigger` is `false`; Bounciness |
| `IsTrigger` | Is Trigger | bool | `false` | Reports contacts but doesn't collide |
<!-- /reference -->

## CapsuleCollider

A capsule standing upright along the entity's Y axis: `Height` from end to
end, its rounded ends included (at least twice the radius), centred at
`Offset`. The usual shape for characters: it slides over small bumps and
doesn't catch on edges. Its radius scales by the largest of X and Z.

<!-- reference: Crucible.Physics.CapsuleCollider -->
**`Crucible.Physics.CapsuleCollider`** · Physics · from `Physics`

> A capsule for physics and queries: characters, limbs.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Radius` | Radius | float | `0.5` |  |
| `Height` | Height | float | `2` | From end to end, its rounded ends included (at least twice its radius) |
| `Offset` | Offset | Vector3 | `[0,0,0]` | From the entity's origin to its middle |
| `Friction` | Friction | float | `0.5` | 0 to 2; shown when `IsTrigger` is `false` |
| `Restitution` | Restitution | float | `0` | 0 to 1; shown when `IsTrigger` is `false`; Bounciness |
| `IsTrigger` | Is Trigger | bool | `false` | Reports contacts but doesn't collide |
<!-- /reference -->

## ConvexCollider

The convex hull of one of a model's meshes (`Mesh`, `MeshIndex`): the
tightest shape around its vertices with no dents. Works on any kind of
body, so it's the shape for dynamic objects whose form a box or capsule
doesn't fit.

Where the hull comes from:

- **Imported:** the model's import settings have a Collision setting
  (Physics plugin) that builds hulls when the model imports, stored with
  it. This is the cheapest at run time.
- **Built at load:** with `GenerateIfMissing`, a model without imported
  collision data gets a hull when it loads.
- **Made in code:** `ConvexCollider.CreateHull(points, maxVertices)` makes
  one from any points (4 to 128 vertices) and returns an asset ID; set
  `Mesh` to it and `MeshIndex` to 0. `Physics.DestroyShape(id)` frees it.

<!-- reference: Crucible.Physics.ConvexCollider -->
**`Crucible.Physics.ConvexCollider`** · Physics · from `Physics`

> A model's mesh, wrapped as a convex hull: for any body.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Mesh` | Mesh | asset (.crmesh) | — | The model |
| `MeshIndex` | Mesh Index | int | `0` | a mesh of `Mesh`; Which of its meshes |
| `GenerateIfMissing` | Generate If Missing | bool | `false` | Generate the collision data at load if the model has none generated |
| `Offset` | Offset | Vector3 | `[0,0,0]` | From the entity's origin |
| `Friction` | Friction | float | `0.5` | 0 to 2; shown when `IsTrigger` is `false` |
| `Restitution` | Restitution | float | `0` | 0 to 1; shown when `IsTrigger` is `false`; Bounciness |
| `IsTrigger` | Is Trigger | bool | `false` | Reports contacts but doesn't collide |
<!-- /reference -->

## MeshCollider

A model's exact triangles. **Static bodies only**: Box3D collides
triangle meshes only with other shapes, never with each other, so a mesh
can't be dynamic. Use it for level geometry with a shape no hull fits:
terrain, a cave, stairs. It has no offset and is scaled with its entity.
Like `ConvexCollider`, its data is imported, built at load
(`GenerateIfMissing`), or made in code (`MeshCollider.CreateMesh(positions,
indices)`). A mesh's back faces never collide.

<!-- reference: Crucible.Physics.MeshCollider -->
**`Crucible.Physics.MeshCollider`** · Physics · from `Physics`

> A model's triangles as they are: for static bodies only.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Mesh` | Mesh | asset (.crmesh) | — | The model |
| `MeshIndex` | Mesh Index | int | `0` | a mesh of `Mesh`; Which of its meshes |
| `GenerateIfMissing` | Generate If Missing | bool | `false` | Generate the collision data at load if the model has none generated |
| `Friction` | Friction | float | `0.5` | 0 to 2; shown when `IsTrigger` is `false` |
| `Restitution` | Restitution | float | `0` | 0 to 1; shown when `IsTrigger` is `false`; Bounciness |
| `IsTrigger` | Is Trigger | bool | `false` | Reports contacts but doesn't collide |
<!-- /reference -->

## Joint

Joins its entity's body to another body (`Other`, or none to pin it to
the world). The anchors are where the joint is, in each entity's own
space; `Axis` is in this entity's space.

| `Kind` | Allows | Limits used |
|---|---|---|
| `Fixed` | No relative movement | |
| `Hinge` | Turning about `Axis` (a door, a wheel) | `LowerLimit`..`UpperLimit`, radians |
| `BallSocket` | Turning any way about the anchor (a chain link) | |
| `SwingTwist` | A ragdoll's shoulder or hip: swinging within a cone, twisting about `Axis` | `SwingLimit`, `TwistLimit`, radians |
| `Distance` | Keeping the anchors a distance apart (a rope) | `LowerLimit`..`UpperLimit`, meters |

**Springs.** With a `SpringHertz` above 0, any kind of joint gets a
spring that pulls it back to how it sat when it was made: a door that
swings shut on a hinge, a bungee or suspension on a distance joint, a
wobbly attachment on a fixed joint (a soft weld), and on `BallSocket` and
`SwingTwist` a stiffness that keeps a ragdoll from going completely limp.
`SpringHertz` is how fast it springs back (cycles a second: higher is
stiffer, and the sag under a weight is about 9.81 / (2π × hertz)² meters);
`SpringDamping` is how quickly it stops bouncing. At 1, the default, it
settles without overshooting; below 1 it bounces, above 1 it creeps back.

**Motors.** A `Hinge` or `Distance` joint with a `MotorMaxForce` above 0
is driven at `MotorSpeed`: a hinge turns this entity at that many radians
a second, the positive way about `Axis` (a wheel, a fan, a drawbridge),
pushing with at most `MotorMaxForce` newton-meters; a distance joint
lengthens at that many meters a second (negative shortens it: a winch),
with at most that many newtons. A motor that can't push hard enough is
held back, which also makes a hinge motor with speed 0 a brake. A distance
joint with a motor isn't rigid, so give it limits for it to stop at.

**Breaking.** With `BreakForce` (newtons) or `BreakTorque`
(newton-meters) above 0, a joint pulled or twisted harder than that lets
go: physics sets its `Broken`, and the bodies come apart. The component
and its settings stay, so the Inspector shows it broken, and clearing
`Broken` joins it again where the bodies are then. Each frame,
`Physics.BrokenJoints(world, into)` lists the entities whose joints broke
during it, to play a sound or spawn debris:

```csharp
Span<Entity> broken = stackalloc Entity[16];
int count = Physics.BrokenJoints(world, broken);
for (int i = 0; i < Math.Min(count, broken.Length); ++i)
{
    Entity snapped = broken[i]; // its Joint's Broken is set: play a snap, drop the bridge's planks...
}
```

A force of 0 never breaks. Box3D measures a joint's force once per tick,
so a joint can survive a blow shorter than a tick.

<!-- reference: Crucible.Physics.Joint -->
**`Crucible.Physics.Joint`** · Physics · from `Physics`

> Connects two bodies: a hinge, a ball joint, a slider, a weld.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Kind` | Kind | enum: Fixed, Hinge, BallSocket, SwingTwist, Distance | `Fixed` |  |
| `Other` | Other | entity (with Crucible.Physics.RigidBody) | — | The body it's joined to; none: the world |
| `Anchor` | Anchor | Vector3 | `[0,0,0]` | In this entity's space |
| `OtherAnchor` | Other Anchor | Vector3 | `[0,0,0]` | In the other's |
| `Axis` | Axis | Vector3 | `[0,0,0]` | In this entity's space |
| `LowerLimit` | Lower Limit | float | `0` |  |
| `UpperLimit` | Upper Limit | float | `0` |  |
| `SwingLimit` | Swing Limit | float | `0` | 0 to 3.142; Radians |
| `TwistLimit` | Twist Limit | float | `0` | 0 to 3.142; Radians |
| `SpringHertz` | Spring Hertz | float | `0` | under "Spring"; 0 to 1000; Stiffness; 0: none |
| `SpringDamping` | Spring Damping | float | `1` | 0 to 2; Damping ratio: 1 settles without bouncing |
| `MotorSpeed` | Motor Speed | float | `0` | under "Motor"; shown when `Kind` is `Hinge` or `Distance`; A motor: a hinge turns this entity at motorSpeed radians a second, a distance joint lengthens at motorSpeed meters a second. |
| `MotorMaxForce` | Motor Max Force | float | `0` | 0 to 1000000; shown when `Kind` is `Hinge` or `Distance`; The most it pushes with: newtons, or newton-meters on a hinge; 0: no motor |
| `BreakForce` | Break Force | float | `0` | under "Breaking"; 0 to 1000000; Newtons |
| `BreakTorque` | Break Torque | float | `0` | 0 to 1000000; Newton-meters |
| `Broken` | Broken | bool | `false` | Set when it broke; clear it to join again |
<!-- /reference -->

## CharacterController

From the **CharacterController** plugin. A character the game moves
itself: it slides along walls, steps over anything lower than
`StepHeight`, walks up slopes up to `SlopeLimit` (steeper is a wall),
follows the ground down slopes and steps, falls under gravity (times
`GravityScale`), and pushes dynamic bodies out of its way.

A character is three components, which the editor adds together: the
controller, a **Kinematic `RigidBody`** (held kinematic while the
controller is there; it gives the layers and mask), and a
**`CapsuleCollider`** (its size). The entity's position is the
character's **feet**: the bottom of the capsule. Characters sit at the top
of the hierarchy and aren't scaled.

Move it every frame, from `Update`:

```csharp
CharacterMove move = CharacterController.Move(world, hero, displacement: input * speed * seconds, seconds);
if (move.Grounded && jumpPressed)
{
    CharacterController.Launch(world, hero, upwardSpeed: 5);   // off the ground from its next move
}
// move.Position (its feet now), move.Grounded, move.GroundNormal, move.FallSpeed
```

`Move` writes the entity's `LocalTransform`. Before the physics has a
world (while editing), or on an entity missing its body, it just moves
the entity. An Animator with root motion drives a character through the
controller too (see Animation). `StepSmoothing` eases rising onto and
settling down steps over that many seconds, so the camera doesn't jolt;
0 snaps.

To move a crowd, pass every character at once to `MoveAll`, with a
displacement for each. It gives the same results as calling `Move` on
each in turn, but works them out on every core. For a handful of
characters, `Move` is as good.

```csharp
CharacterController.MoveAll(world, characters, displacements, seconds, results);   // results is optional
```

How it works: it's Box3D's "mover". Each move gathers the planes the
capsule touches, solves the displacement against them, and casts what's
left, a few times over. The plugin is built only on calls the Physics
plugin exports (`Api.CastMover`, `MoverPlanes`, `SolveMover`,
`StoppingImpulse`), so another controller could be written the same
way.

<!-- reference: Crucible.Physics.CharacterController -->
**`Crucible.Physics.CharacterController`** · Physics · from `CharacterController`

> Walks a character over the ground and up steps and slopes.

Requires: `RigidBody`, `CapsuleCollider` (added with it, kept while it's there).

Holds `RigidBody.Kind` at `Kinematic` while it's on the entity.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `StepHeight` | Step Height | float | `0.3` | 0 to 1; Anything lower is stepped over |
| `SlopeLimit` | Slope Limit | float | `0.785` | 0 to 1.571; Radians; steeper is a wall |
| `GravityScale` | Gravity Scale | float | `1` | 0 to 4; Of the world's gravity; 0 leaves moving up and down to the game. |
| `StepSmoothing` | Step Smoothing | float | `0.1` | 0 to 0.5; Seconds to rise onto a step or settle down one (nine-tenths of the way); 0 snaps at once. |
<!-- /reference -->

## Hitbox

A shape that **strikes**: a sword's blade, a fist, a projectile. It isn't
a collider: it doesn't block or get pushed, it reports what it passes
through. Put it on its own entity, usually under a `BoneAttachment` so it
follows a bone.

Each frame while active, the hitbox is **swept** from where it was to
where it is now, in steps turning at most 15°, so a fast swing's arc is
followed at any frame rate instead of skipping through targets between
frames. This runs in `Physics.Hitboxes`, in the `Animation` phase after
bone attachments are placed, while the game plays.

- It's **active** while `Enabled` and, if it names an `AnimationWindow`, while the
  nearest `Animator` at or above it has it open (a
  clip's "Swing", from its wind-up to its follow-through). So
  animators decide when attacks hit, at the exact moment within the frame.
- Each entity is hit **once per activation**, triggers included.
- Moved with `Transforms.Teleport` (*Scenes and transforms*), it or what it's
  attached to, it hits only where it lands: a blink in the middle of a swing
  hits nobody in between, and the swing goes on from there.
- It never hits its **owner** (that Animator's entity, or the top of its
  hierarchy) or anything under the owner.

```csharp
Span<HitboxHit> hits = stackalloc HitboxHit[32];
int n = Physics.HitboxHits(world, hits);
for (int i = 0; i < n; ++i)
{
    HitboxHit h = hits[i];   // h.Hitbox, h.Owner, h.Target, h.Point, h.Normal, h.Timestamp
}
```

`Timestamp` is when, on the input clock: the sweep covers the time from
the last frame's start to this one's, so a hit partway along is that far
between them. That's what lets parry windows be judged against input
timestamps precisely, not to the nearest frame.

<!-- reference: Crucible.Physics.Hitbox -->
**`Crucible.Physics.Hitbox`** · Physics · from `Physics`

> A shape that finds what it overlaps, for attacks and triggers.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Shape` | Shape | enum: Box, Sphere, Capsule, Mesh, Convex | `Sphere` | Box, Sphere, or Capsule |
| `Size` | Size | Vector3 | `[0.15,0,0]` | As a QueryShape's, scaled as a collider is |
| `Mask` | Mask | layer mask | all layers | The layers it hits |
| `AnimationWindow` | Animation Window | uint | `0` | an animation window's name; The animation window it's active in; none: whenever enabled |
| `Enabled` | Enabled | bool | `true` |  |
<!-- /reference -->
