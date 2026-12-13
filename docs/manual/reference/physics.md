# Physics components

## RigidBody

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

## BoxCollider

<!-- reference: Crucible.Physics.BoxCollider -->
**`Crucible.Physics.BoxCollider`** · Physics · from `Physics`

> A box for physics and queries.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Size` | Size | Vector3 | `[1,1,1]` | Its full extents |
| `Offset` | Offset | Vector3 | `[0,0,0]` | From the entity's origin |
| `Friction` | Friction | float | `0.5` | 0 to 2 |
| `Restitution` | Restitution | float | `0` | 0 to 1; Bounciness |
| `IsTrigger` | Is Trigger | bool | `false` |  |
<!-- /reference -->

## SphereCollider

<!-- reference: Crucible.Physics.SphereCollider -->
**`Crucible.Physics.SphereCollider`** · Physics · from `Physics`

> A sphere for physics and queries.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Radius` | Radius | float | `0.5` |  |
| `Offset` | Offset | Vector3 | `[0,0,0]` | From the entity's origin |
| `Friction` | Friction | float | `0.5` | 0 to 2 |
| `Restitution` | Restitution | float | `0` | 0 to 1; Bounciness |
| `IsTrigger` | Is Trigger | bool | `false` |  |
<!-- /reference -->

## CapsuleCollider

<!-- reference: Crucible.Physics.CapsuleCollider -->
**`Crucible.Physics.CapsuleCollider`** · Physics · from `Physics`

> A capsule for physics and queries: characters, limbs.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Radius` | Radius | float | `0.5` |  |
| `Height` | Height | float | `2` | From end to end, its rounded ends included (at least twice its radius) |
| `Offset` | Offset | Vector3 | `[0,0,0]` | From the entity's origin to its middle |
| `Friction` | Friction | float | `0.5` | 0 to 2 |
| `Restitution` | Restitution | float | `0` | 0 to 1; Bounciness |
| `IsTrigger` | Is Trigger | bool | `false` |  |
<!-- /reference -->

## ConvexCollider

<!-- reference: Crucible.Physics.ConvexCollider -->
**`Crucible.Physics.ConvexCollider`** · Physics · from `Physics`

> A model's mesh, wrapped as a convex hull: for any body.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Mesh` | Mesh | asset (.crmesh) | — | The model |
| `MeshIndex` | Mesh Index | int | `0` | a mesh of `Mesh`; Which of its meshes |
| `GenerateIfMissing` | Generate If Missing | bool | `false` |  |
| `Offset` | Offset | Vector3 | `[0,0,0]` | From the entity's origin |
| `Friction` | Friction | float | `0.5` | 0 to 2 |
| `Restitution` | Restitution | float | `0` | 0 to 1; Bounciness |
| `IsTrigger` | Is Trigger | bool | `false` |  |
<!-- /reference -->

## MeshCollider

<!-- reference: Crucible.Physics.MeshCollider -->
**`Crucible.Physics.MeshCollider`** · Physics · from `Physics`

> A model's triangles as they are: for static bodies only.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Mesh` | Mesh | asset (.crmesh) | — | The model |
| `MeshIndex` | Mesh Index | int | `0` | a mesh of `Mesh`; Which of its meshes |
| `GenerateIfMissing` | Generate If Missing | bool | `false` |  |
| `Friction` | Friction | float | `0.5` | 0 to 2 |
| `Restitution` | Restitution | float | `0` | 0 to 1; Bounciness |
| `IsTrigger` | Is Trigger | bool | `false` |  |
<!-- /reference -->

## Joint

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
<!-- /reference -->

## CharacterController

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

<!-- reference: Crucible.Physics.Hitbox -->
**`Crucible.Physics.Hitbox`** · Physics · from `Physics`

> A shape that finds what it overlaps, for attacks and triggers.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Shape` | Shape | enum: Box, Sphere, Capsule, Mesh, Convex | `Sphere` | Box, Sphere, or Capsule |
| `Size` | Size | Vector3 | `[0.15,0,0]` | As a QueryShape's, scaled as a collider is |
| `Mask` | Mask | layer mask | all layers | The layers it hits |
| `Window` | Window | uint | `0` | an animation window's name; The animation window it's active in; none: whenever enabled |
| `Enabled` | Enabled | bool | `true` |  |
<!-- /reference -->
