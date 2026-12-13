# 2D physics components

## RigidBody2D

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

<!-- reference: Crucible.Physics2D.BoxCollider2D -->
**`Crucible.Physics2D.BoxCollider2D`** · Physics/2D · from `Physics2D`

> A 2D box for physics and queries.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Size` | Size | Vector2 | `[1,1]` | Its full extents |
| `Offset` | Offset | Vector2 | `[0,0]` | From the entity's origin |
| `Friction` | Friction | float | `0.5` | 0 to 2 |
| `Restitution` | Restitution | float | `0` | 0 to 1; Bounciness |
| `IsTrigger` | Is Trigger | bool | `false` |  |
<!-- /reference -->

## CircleCollider2D

<!-- reference: Crucible.Physics2D.CircleCollider2D -->
**`Crucible.Physics2D.CircleCollider2D`** · Physics/2D · from `Physics2D`

> A 2D circle for physics and queries.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Radius` | Radius | float | `0.5` |  |
| `Offset` | Offset | Vector2 | `[0,0]` | From the entity's origin |
| `Friction` | Friction | float | `0.5` | 0 to 2 |
| `Restitution` | Restitution | float | `0` | 0 to 1; Bounciness |
| `IsTrigger` | Is Trigger | bool | `false` |  |
<!-- /reference -->

## CapsuleCollider2D

<!-- reference: Crucible.Physics2D.CapsuleCollider2D -->
**`Crucible.Physics2D.CapsuleCollider2D`** · Physics/2D · from `Physics2D`

> A 2D capsule for physics and queries: characters, limbs.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Radius` | Radius | float | `0.5` |  |
| `Height` | Height | float | `2` | From end to end, its rounded ends included (at least twice its radius) |
| `Offset` | Offset | Vector2 | `[0,0]` | From the entity's origin to its middle |
| `Friction` | Friction | float | `0.5` | 0 to 2 |
| `Restitution` | Restitution | float | `0` | 0 to 1; Bounciness |
| `IsTrigger` | Is Trigger | bool | `false` |  |
<!-- /reference -->

## PolygonCollider2D

<!-- reference: Crucible.Physics2D.PolygonCollider2D -->
**`Crucible.Physics2D.PolygonCollider2D`** · Physics/2D · from `Physics2D`

> A 2D convex shape of up to eight points, for physics and queries.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Points` | Points | Vector2 × 8 | `[[-0.5,-0.5],[0.5,-0.5],[0.5,0.5],[-0.5,0.5],[0,0],[0,0],[0,0],[0,0]]` |  |
| `PointCount` | Point Count | int | `4` | 0 to 8 |
| `Friction` | Friction | float | `0.5` | 0 to 2 |
| `Restitution` | Restitution | float | `0` | 0 to 1; Bounciness |
| `IsTrigger` | Is Trigger | bool | `false` |  |
<!-- /reference -->

## ChainCollider2D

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
<!-- /reference -->

## CharacterController2D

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

<!-- reference: Crucible.Physics2D.Hitbox2D -->
**`Crucible.Physics2D.Hitbox2D`** · Physics/2D · from `Physics2D`

> A 2D shape that finds what it overlaps, for attacks and triggers.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Shape` | Shape | enum: Box, Circle, Capsule, Polygon, Chain | `Circle` | Box, Circle, or Capsule |
| `Size` | Size | Vector2 | `[0.25,0]` | As its collider's, scaled the same way |
| `Mask` | Mask | layer mask | all layers | The layers it hits |
| `Window` | Window | uint | `0` | an animation window's name; The animation window it's active in; none: whenever enabled |
| `Enabled` | Enabled | bool | `true` |  |
<!-- /reference -->
