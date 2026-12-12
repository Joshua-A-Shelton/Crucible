# 0159 — 2D physics as a plugin

**Status:** Accepted (2026-12-10); step B of moving 2D physics into an
official plugin (milestones, after ADR 0158). Built 2026-12-10, in three
commits: the Physics2D plugin; the colliders per shape, Tilemaps'
`TilemapCollider2D`, and the old-scene upgrade; the CharacterController2D
plugin; then bodies made in entity order (after the benchmark). Tried
by hand by the owner. Names settled as built (2026-12-11;
docs/naming.md).

**Upgrade removed (2026-12-11, ADR 0164):** the samples were rewritten and
`Collider2DUpgrade` and `CharacterController2DUpgrade` are removed; old
scenes no longer read the one `Collider2D` or an old controller's own size
and layers.

## Context

2D physics (Box2D, its components, queries, the 2D hitboxes, the chain
importer, and the editor's 2D drawing) was still in the core, behind the
service 3D's had left (ADRs 0093, 0094). 3D physics moved into official
plugins through general hooks (ADRs 0156, 0157); the owner decided
(milestones, 2026-12-10) that 2D's moves the same way: two plugins, the
physics and its character controller; `Collider2D` split per shape;
Tilemaps using 2D physics and owning a `TilemapCollider2D`; Chains'
editing folded into the 2D physics plugin. ADR 0158 measured before the
move; this ADR's numbers are after it.

## Options

- **Tilemaps' collision:** Physics2D knowing about tilemaps (a
  `Tilemap` shape kind); or a plugin able to register a collider of its
  own made of loops, which Tilemaps uses.
- **Chains:** a plugin of its own using Physics2D; or folded into it.
- **The commits:** one; or one ADR and three commits.
- **Characters meeting characters** (asked while building commit 3):
  Box2D's mover cast takes no filter callback, so before the move each
  character's own capsule was hidden from every mover, and characters
  passed through each other (ADR 0094). With the character's body an
  ordinary Kinematic `RigidBody2D`, Physics2D no longer knows which
  bodies are characters. Either characters block each other, as 3D's
  do, layers and masks letting them pass where a game wants; or the
  controller registers its component so Physics2D hides those bodies from
  movers (a new call, all characters passing through all others).

## Decision

Decided by the owner (2026-12-10): B, Tilemaps registers a loop
collider; Chains folded in; one ADR, three commits; and characters block
each other as 3D's do, layers deciding who passes through whom (a party
walking through its own members, but not through anyone else). Names
approved as drafted; those added while building are listed below.

1. **The Physics2D plugin** (commit 1): `plugins/Physics2D`, "2D physics
   on Box2D: bodies, colliders, chains, joints, queries, hitboxes.";
   assemblies `Physics2D`, `Physics2D.Editor`, module `Physics2D.Native`,
   `CRUCIBLE_PHYSICS2D_API`. The C# types keep their
   `Crucible.Physics2D` names and the native namespace stays
   `physics2d::`; the systems keep theirs. Chains' `ChainImporter`, Edit
   Points, and its checks move in; `Physics2DExtension` draws the
   colliders and queries over the views.
2. **Colliders per shape** (commit 2): `BoxCollider2D` (`size`,
   `offset`), `CircleCollider2D` (`radius`, `offset`),
   `CapsuleCollider2D` (`radius`, `height` end to end, `offset`),
   `PolygonCollider2D` (`points`, `pointCount`), each with `friction`,
   `restitution`, `isTrigger`; `ChainCollider2D` (`chain`, `offset`,
   `friction`, `restitution`). `ShapeKind2D` keeps only the query and
   hitbox shapes. `Collider2DUpgrade` reads old scenes and prefabs. One
   collider an entity, as in 3D: "This entity has more than one 2D
   collider; physics uses the BoxCollider2D"; "A RigidBody2D needs a 2D
   collider on its entity". RigidBody2D's mass and gravity scale are
   shown only when Dynamic; Joint2D's other is picked among RigidBody2Ds.
3. **Loop colliders:** `physics2d::LoopCollider` (`component`,
   `resolve`, `read`), `addLoopCollider`, `removeLoopCollider`: a
   plugin's collider made of loops read from an asset. Tilemaps'
   `Crucible.Tilemaps.TilemapCollider2D` (`friction`, `restitution`,
   requiring `Tilemap`) is one.
4. **The CharacterController2D plugin** (commit 3):
   `plugins/CharacterController2D`, uses Physics2D, "A capsule character
   that walks, steps, and slides, on the Physics2D plugin's bodies.";
   assemblies `CharacterController2D`, `CharacterController2D.Editor`,
   module `CharacterController2D.Native`. `CharacterController2D` keeps
   `stepHeight`, `slopeLimit`, `gravityScale`, `stepSmoothing`; it
   requires `RigidBody2D` and `CapsuleCollider2D` and holds the body's
   Kind at Kinematic; adding one makes a capsule 0.3 m by 1.4 m, its feet
   at the origin. `Move` and `Launch` are kept; native
   `physics2d::controller::moveCharacter`, `launchCharacter`;
   `CharacterController2DExtension`, `CharacterController2DUpgrade`.
5. **The mover calls**, Physics2D's, for any controller:
   `castMover(world, capsule, from, displacement, filter)` →
   `MoverHit2D` (`hit`, `fraction`); `moverPlanes` → `MoverPlane2D`
   (`normal`, `offset`, `point`, `entity`); `MoverCapsule2D` (`bottom`,
   `top`, `radius`); `solveMover2D`, `stoppingImpulse2D`, `simulates2D`;
   `physics2d::applyImpulse`, C# `Physics2D.ApplyImpulse`.
6. **Projects:** a project listing its plugins gains Physics2D and
   CharacterController2D once (`"Plugins": 3`); a listed `"Chains"`
   becomes `"Physics2D"`, however new the file.
7. **Checks and tests:** `Physics2DChecks` (`check-physics2d`,
   `launcher.jit.physics2d`), `CharacterController2DChecks`
   (`launcher.jit.character-controller-2d`); the chain-handles check moves
   in; `Physics2D.Tests` with `AnOldCollider2DBecomesItsShapesComponent`,
   `ATilemapColliderBecomesATilemapCollider2D`,
   `AnOldCharacterController2DIsUpgraded`.

## How it works

- **The core keeps nothing of 2D physics** but the words it shares with
  3D (`crucible/Physics.h`) and the hitboxes' bookkeeping
  (`crucible/HitboxSweeps.h`). Box2D leaves the core's link. The hooks 3D
  added (a world released, the editor's overlay) were all 2D needed.
- **Loop colliders** are collider kinds after the five shapes: a
  registered one's component is gathered with the rest (each entity once,
  an earlier kind's collider winning), its `resolve` naming the asset
  and loop key and its `read` turning the asset's bytes into loops,
  rebuilt when the asset reloads. A removed one keeps its index, so the
  kinds never move.
- **Sync keeps its collider queries** between ticks, made again when a
  loop collider comes or goes, and its gathered list: making them each
  tick showed in Physics.Sync in 3D (ADR 0157). What it gathers is each
  entity with its collider's kind and its place in the chunk, not a copy
  of the collider (about 140 bytes an entity, which cost Sync 8–10 µs);
  the shape is built where it's used. Nothing changes the world's chunks
  while Sync runs, so those places hold.
- **Bodies are made in entity order,** usually the order they were
  spawned, as before the move; not kind by kind, as the colliders are
  gathered. Box2D's islands and solver follow the order bodies are made
  in: made kind by kind, the benchmark's settled pile never slept (its
  Step 0.45 ms after a 600-step warm-up, against 0.11). Sync syncs the
  bodies it has, then sorts only those it's about to make, so a tick
  with nothing new pays nothing.
- **The upgrades** run from each runtime assembly's module initializer.
  An old Collider2D becomes the collider of its shape (a capsule's height
  now includes its ends; Outlines, or Tilemap, its older name, becomes a
  `TilemapCollider2D`). An old CharacterController2D's radius, height,
  layers, and mask become its `CapsuleCollider2D` (reaching down to its
  feet, as its body did, with Box2D's default friction, 0.6, which that
  body had) and a Kinematic `RigidBody2D`. The samples' files are saved
  in the new shapes, their generators updated to match.
- **Characters meeting characters.** A character's own capsule is round
  its mover's capsule wherever it moves, and Box2D's mover cast passes
  through what it starts inside, so it never blocks itself; its planes
  and ground probes skip its entity by filter. Other characters' capsules
  are ordinary bodies, seen when their layers are in its mask.
  Triggers still leave the mover bit out of their masks: movers never
  see them.
- **The benchmark's runners** are on a layer of their own, left out of
  their mask: they walk through each other as before the move, so its
  numbers compare.
- **Tests** moved with the code: native tests link
  `Physics2D_Native_static` and `CharacterController2D_Native_static`;
  the C# ones are `Physics2D.Tests`, JIT only (they were also NativeAOT
  in `Crucible.Engine.Tests`; the NativeAOT packages of the Walker and
  the benchmark still run the plugins' code AOT). The project-file tests
  (`AProjectFromBeforeGetsThe2DPhysicsPlugins`,
  `AProjectListingChainsGetsPhysics2D`) are in `Crucible.Assets.Tests`
  beside 3D's, not in `Physics2D.Tests` as drafted.
- **Added while building** (settled with the rest, 2026-12-11):
  - `Hitboxes2D.cpp` and `Physics2D.cpp` (the module's start and stop);
    `registerPhysics2D`, `unregisterPhysics2D`, `registerHitboxes2D`,
    `releasePhysics2D`, `forgetHitboxHits2D`.
  - C# `Physics2D.CollidersOf`, `Physics2D.AddCollider<T>()` (a plugin's
    collider counted with the rest, for the warnings), and
    `Physics2D.DrawColliders` (was `Collider2D.DrawColliders`); a new
    `PolygonCollider2D` is a 1 m square.
  - `ChainColliderDrawer`; the component icons square, circle, pill,
    hexagon, spline, and grid-2x2-check for `TilemapCollider2D`.
  - `Project`'s `FoldedPlugins`.
  - `CharacterController2D.Capsule(radius, height)` and `Body(layers,
    mask)`, as 3D's; the warnings "CharacterController2D: its RigidBody2D
    is Dynamic; a character's body must be Kinematic" and
    "CharacterController2D: entity *n* has no CapsuleCollider2D and
    RigidBody2D; it moves without colliding".
  - `raycast` and `shapeCast` exported (`CRUCIBLE_PHYSICS2D_API`) for the
    controller's ground probes.
  - Tests: `Collider2DUpgradeTests`; "2D characters block each other
    unless their layers say otherwise"; Physics2DTestSupport.h's
    `character2D` gains `layers` and `mask`; make_bench.py's `RUNNERS`.

## Results: after the move

The benchmark (ADR 0158's Arena2D), Shipping packages at the default
sizes, medians per step in ms. ADR 0158's "before" was measured on
another day, and the machines differ from day to day: here the commit
before the move (d208a0a) was built again and run in turns with the
moved one, on the same machine, the same day.

The scene isn't quite the same after the move: the 50 runners are now
Kinematic bodies with capsules (2,050 bodies, not 2,000), on a layer of
their own so they still walk through each other. So it was also run
with `characters=0`: 2,000 bodies on both sides, the same scene.
Simulated step by step, that scene's bodies are where they were before,
to the bit (a hash of every body's position after each of 660 steps
matched); the checksums differ only because the benchmark now visits
the bodies in another order, kind by kind.

**Linux,** Ryzen 9 7900X (23 workers), release engine; medians of three
runs in turns. Checksums: with runners, before `01bd6d0beb715a80`,
after `4002aa28262f905d`; the same scene, before `02937046f1488c68`,
after `b658ede7ba25995c`.

| System | JIT before | JIT after | NativeAOT before | NativeAOT after |
|---|---|---|---|---|
| *With runners* | | | | |
| Physics2D.Sync | 0.165 | 0.163 | 0.154 | 0.161 |
| Physics2D.Step | 0.766 | 0.741 | 0.713 | 0.698 |
| Physics2D.WriteBack | 0.143 | 0.134 | 0.136 | 0.133 |
| BenchRunners2D | 0.321 | 0.292 | 0.317 | 0.292 |
| BenchQueries2D | 0.827 | 0.828 | 0.812 | 0.828 |
| Total | 2.343 | 2.282 | 2.249 | 2.234 |
| *The same scene* | | | | |
| Physics2D.Sync | 0.154 | 0.158 | 0.151 | 0.156 |
| Physics2D.Step | 0.524 | 0.532 | 0.499 | 0.506 |
| BenchQueries2D | 0.790 | 0.792 | 0.789 | 0.783 |
| Total | 1.734 | 1.743 | 1.696 | 1.693 |

After a 600-step warm-up the same scene sleeps on both sides: Step
0.105–0.108 before, 0.106–0.107 after (NativeAOT).

**Windows,** Core i7-9700 (7 workers), RTX 2070 SUPER, MSVC, release
engine; medians of three runs in turns. Checksums: with runners, before
`78a7ed19d27293c2` (ADR 0158's), after `41e096d1b5e5d622`; the same
scene, before `e9e63508325660d8`, after `9f62b0e11a726460`.

| System | JIT before | JIT after | NativeAOT before | NativeAOT after |
|---|---|---|---|---|
| *With runners* | | | | |
| Physics2D.Sync | 0.353 | 0.365 | 0.351 | 0.358 |
| Physics2D.Step | 0.538 | 0.534 | 0.541 | 0.528 |
| Physics2D.WriteBack | 0.255 | 0.255 | 0.254 | 0.256 |
| BenchRunners2D | 0.430 | 0.398 | 0.428 | 0.404 |
| BenchQueries2D | 1.302 | 1.287 | 1.297 | 1.299 |
| Total | 3.104 | 3.068 | 3.108 | 3.073 |
| *The same scene* | | | | |
| Physics2D.Sync | 0.339 | 0.347 | 0.344 | 0.348 |
| Physics2D.Step | 0.507 | 0.506 | 0.502 | 0.503 |
| BenchQueries2D | 1.248 | 1.223 | 1.231 | 1.231 |
| Total | 2.483 | 2.470 | 2.475 | 2.474 |

**What it shows.** With its runners the game is a little faster after
the move on both machines (1–3%), mostly in BenchRunners2D, 25–30 µs
faster: the controller is now in its own module, its capsule an
ordinary Kinematic body. In the same scene the totals are
level. Sync is the one row still higher, by 4–12 µs (2–3%): it gathers
kind by kind over five queries, where one query found every Collider2D.
Under the JIT on Linux, Step in the same scene was about 20 µs higher in
most runs, though NativeAOT's and Windows' were level; with tiered
compilation off it stayed, so it isn't the JIT recompiling, and it's
left as an open item.

**What it took.** The first after-runs showed Sync 8–10 µs higher on
both machines, Queries 2% higher, and Step 4–7% higher. Two changes
(above) brought them level: gathering without copies, and making bodies
in entity order. The second was found by logging every body as it was
made: each body and shape matched before's exactly, only the order
differed, and with the order restored the simulation matched step for
step.

## Consequences

- No physics is left in the core: a game without Physics2D carries no
  Box2D, and another 2D physics is another plugin.
- 2D characters block each other by default, as 3D's always have; a game
  wanting them to pass through each other gives them layers that say so.
- A plugin can give Physics2D a collider of its own made of loops.
- Edit Points for a polygon's points is left for later (open items).
- Box2D's results depend on the order bodies are made in, so Physics2D
  keeps that order (entity order) whatever order its colliders are
  gathered in.
