# 0156 — 3D physics as a plugin

**Status:** Accepted (2026-12-09); step C of moving 3D physics into an
official plugin (milestones, after ADRs 0154 and 0155). Built
2026-12-10, in three commits: the core's general hooks; the Physics
plugin; the CharacterController plugin. Tried by hand by the owner,
then amended by ADR 0157. Names settled as built (2026-12-10;
docs/naming.md). Supersedes ADR 0027's and 0075's swappable 3D physics
contract.

**Upgrade removed (2026-12-11, ADR 0164):** the samples were rewritten and
the controller's upgrade is removed; old scenes no longer read an old
controller's own size and layers. `Scene.AddComponentUpgrade` stays, for
games and plugins.

## Context

3D physics (Box3D, its components, queries, the 3D hitboxes, and the
editor's collider and query drawing) lived in the core, behind a service a
native module could replace (ADRs 0027, 0075). The owner decided
(milestones, 2026-12-03 and 2026-12-08) that it moves into an official
plugin through general hooks the core gains, that the character
controller becomes a plugin of its own on the physics plugin's public
API, and that a project listing its plugins by name gets them once. ADR
0155's benchmark measured the physics systems before the move; this
ADR's numbers are after it.

## Options

- **What stays in the core:** the words 2D physics shares with 3D (the
  layers, `QueryFilter`, `BodyKind`, `ContactKind`) and the hitboxes'
  shared bookkeeping; or a copy of each in each plugin.
- **The types' names:** kept (`Crucible.Physics.RigidBody` and the rest,
  in the plugin's assemblies), so scenes and game code don't change; or
  renamed after the plugin, with scenes migrated.
- **Generate Collision** (a model's cooked collision, ADR 0086): the
  model importer asking a physics plugin to cook (a hook for one job);
  a general import-extension hook, a plugin adding its own settings and
  sections to another importer's assets; or a second asset made beside
  the model.
- **The commits:** one; or one ADR and three commits.

## Decision

Decided by the owner (2026-12-09): the shared words stay in the core, the
names are kept, Generate Collision is a general import-extension hook
(built for models only for now), one ADR and three commits. Names
approved as drafted; those added while building are listed below.

1. **The core's general hooks** (commit 1):
   - `animation::installRootMotion(RootMotionMove)`: where root motion's
     displacement goes; without one, it moves the transform.
   - `ecs::addWorldReleased` / `removeWorldReleased`: told before a world
     is destroyed (a plugin frees its own per-world state).
   - `editor.Scene.AddOverlay(Action<World>)`, drawn every frame after the
     editor's own; `editor.Scene.ShowsColliders` and `ShowsQueries`, View
     menu's switches.
   - `ImportExtension<TSettings>`, `MeshImportExtension<TSettings>`,
     `MeshImportInput`: a plugin's settings kept in a sidecar under
     `"Extensions": {"<Plugin>": {...}}`, shown in the inspector under the
     plugin's name, and its own sections written into the asset, cooked
     from each mesh's positions and first level's indices. An installed
     extension's defaults are left out of the sidecar; an extension not
     installed keeps its block as it was. Turning a plugin on or off, or
     raising its `Version`, imports again the assets whose settings it
     has. An importer moves its old top-level fields into an extension's
     block as it reads them (`MovedToExtensions`).
2. **The Physics plugin** (`plugins/Physics`, "Physics", commit 2):
   - Native (`Physics.Native`): Box3D, the components, the four systems,
     the queries, contacts, run-time collision shapes, and the 3D hitbox
     sweep, from `Physics3D.h`. It links Box3D; the core no longer does.
     Its start registers them and hooks root motion and world release.
   - Runtime (`Physics.dll`): the components' C# halves and the
     `Physics` queries, in `Crucible.Physics` as before.
   - Editor: the colliders and queries overlay, the Collider's
     missing-collision notice (ADR 0087), Generate Collision in the
     inspector and the Assets menu, and a model's collision read again
     when it's reimported.
   - Generate Collision is its import extension: `"Collision"` and
     `"MaxHullVertices"` under `"Extensions": {"Physics": ...}`, writing
     the same `COLM` and `COLH` sections as before.
3. **The CharacterController plugin** (`plugins/CharacterController`,
   "CharacterController", Uses Physics; commit 3): the controller of ADR
   0091 on the Physics plugin's public calls, as another controller could
   be. A character is a `CharacterController` (`stepHeight`,
   `slopeLimit`, `gravityScale`, `stepSmoothing`) beside a Kinematic
   `RigidBody` (its layers and mask) and a capsule `Collider` (its size,
   from its feet up): bodies meet it as that kinematic capsule, moved by
   the physics' own sync. C# `CharacterController.Move` and `Launch`
   replace `Api.MoveCharacter` and `LaunchCharacter`. Its start hooks root
   motion and a world's release. In the editor, adding a controller adds
   the other two in the same undo step (`AddCompanions`). A scene's or
   prefab's old controller (its own radius, height, layers, and mask) is
   upgraded as it's read (`AddComponentUpgrade`), into the capsule and
   body it had. A Dynamic body beside one, or none, is warned about once.
4. **Projects:** a project file listing its official plugins (not `*`)
   from before gains Physics and CharacterController once, and is marked
   `"Plugins": 2`. New projects are marked from the start.

## How it works

- **The core keeps** `crucible/Physics.h` with the shared words (and an
  inline `defaultQueryFilter`, unexposed, so the plugin alone generates
  `Crucible.Physics.Api`), `crucible/HitboxSweeps.h` (what a hitbox keeps
  between sweeps, its active stretches of the frame, its owner), and
  `crucible/TransformParts.h`, made public for the plugin. Box2D, 2D
  physics, and the 2D hitboxes stay.
- **The swappable contract** (ADR 0027, 0075) is gone for 3D: the
  `PhysicsService` and `installPhysics` are removed; another physics is
  another plugin. Audio keeps its service.
- **The native module is found** by the plugin's runtime as a loaded
  module, as any plugin's is (ADR 0138). The import extension may cook
  before the editor loads the module (a project opening, the no-GPU
  build's process): it then loads `Physics.Native` from the editor's
  `Plugins/Physics`. Cooking needs it loaded, not started.
- **The Physics plugin's mover calls** are Box3D's mover, for a
  controller in another module: `moverPlanes` (what a capsule touches),
  `solveMover` (the plane solver), `castMover`, `stoppingImpulse` and
  `applyImpulse` (pushing what it walks into), and `simulates` (whether
  the physics has a world yet: before, a character just moves, as it
  did). They see the last tick's world as queries do, and aren't drawn
  with them; the controller's ground probes are ordinary `shapeCast` and
  `raycast` queries, drawn with View > Queries.
- **One official module calling another's:** Physics.Native exports
  those calls (`CRUCIBLE_PHYSICS_API`) and CharacterController.Native
  links against it (`USES Physics`); a plugin's uses load first, so the
  library is loaded already when the controller's is. In a NativeAOT game
  both static libraries link into the executable. The controller reads
  the Physics plugin's components by the IDs their names were given.
- **Its calls' namespace:** the controller's native calls are in
  `crucible::physics::controller`, generating an internal
  `Crucible.Physics.Controller.Api`, so it doesn't meet the Physics
  plugin's `Crucible.Physics.Api`. Official modules' interop moved to
  `Crucible.Interop.<Name>`: a namespace `Crucible.CharacterController`
  would hide the type from code in Crucible's namespaces.
- **The upgrade** runs from the controller's runtime assembly's module
  initializer, which runs before its components register, in the editor
  and in games alike: a plugin's runtime has no start of its own.
  Overrides are upgraded too (the Walker's Level adds its controller as a
  prefab instance's override). The samples' scenes and the benchmark's
  Runner are saved in the new shape.
- **The editor's checks** that left every official plugin out of a copy
  of the Walker keep the plugins the engine moved into, as the Walker's
  game uses them; `launcher.jit.import-settings` became the plugin's
  `launcher.jit.physics` (`PhysicsChecks`).
- **Tests** moved with the code: native tests link `Physics_Native_static`;
  the C# ones are `Physics.Tests`, JIT only (they were also NativeAOT in
  `Crucible.Engine.Tests`; the NativeAOT packages of the Walker and the
  benchmark still run the plugin's code AOT).
- **Added while building** (names marked `*` in docs/naming.md):
  - `editor.Assets.AddMenuItem(path, shows, run, isChecked)`: an item in
    an asset's right-click menu, for Generate Collision there.
  - `editor.Scene.ColliderColor`, `QueryMissedColor`, `QueryHitColor`:
    the editor's colors, for an overlay drawing as the editor does.
  - `crucible/HitboxSweeps.h` (`crucible::hitboxes`: `Kept`, `FrameSpan`,
    `Stretch`, `HitboxSet`, `beginRun`, `keptFor`, `endRun`, `ownerOf`,
    `ownedBy`, `stretchesOf`, `frameEvents`, `hitboxActive`).
  - `physics::cookCollision` and `copyCooked`, the cooking the import
    extension calls; `CollisionExtension`, `CollisionImportSettings`,
    `PhysicsExtension`; `ProjectFile.Plugins`, `Project.PluginsVersion`,
    `Project.MovedIntoPlugins`.
  - `crucible_add_official_module(<Name> LIBRARIES ...)`.
  - The test `launcher.jit.physics` (`--game-arg check-physics=`).
  - The controller: `MoverCapsule`, `MoverHit`, `MoverPlane`,
    `solveMover`, `stoppingImpulse`, `simulates`, `CRUCIBLE_PHYSICS_API`,
    `USES`; `physics::controller` (`registerCharacterController`);
    `CharacterController.Capsule` and `Body`, for game code making a
    character; `CharacterControllerExtension`; `Scene.AddComponentUpgrade`
    and `ComponentUpgrade` (drafted as a native `scenes::addComponentUpgrade`:
    scenes are read in C#); the warning for a character with no body;
    `launcher.jit.character-controller` (`CharacterControllerChecks`).
  - The assemblies are named as Tilemaps' are (`Physics`,
    `CharacterController`, and their `.Editor`), not `Crucible.Physics`
    as drafted.

## Results: after the move

As ADR 0155's: Shipping packages at the default sizes, medians per step
in ms, on the same machines; ADR 0155's numbers (before) beside them.
Every Linux run's checksum was `cef060f0a3717956` (before,
`e7d7a680eef30130`): the scene doesn't do quite the same work any more.
A character's body used to be the controller's own Box3D body; now
Physics.Sync builds it from the character's Kinematic RigidBody and
capsule Collider like any body's, so the bodies meet it a little
differently.

**Linux,** Ryzen 9 7900X (23 workers), release engine; NativeAOT ran
four times, the last two in brackets after the slash:

| System | JIT before | JIT after | NativeAOT before | NativeAOT after |
|---|---|---|---|---|
| Physics.Sync | 0.181 (0.180) | 0.186 (0.187) | 0.180 (0.179) | 0.187 (0.184 / 0.188, 0.183) |
| Physics.Step | 1.129 (1.133) | 1.104 (1.071) | 1.092 (1.108) | 1.158 (1.112 / 1.114, 1.129) |
| Physics.WriteBack | 0.137 (0.140) | 0.150 (0.153) | 0.136 (0.138) | 0.161 (0.150 / 0.142, 0.143) |
| Physics.Interpolate | 0.061 (0.063) | 0.064 (0.064) | 0.060 (0.061) | 0.063 (0.063 / 0.062, 0.063) |
| BenchRunners | 0.261 (0.260) | 0.270 (0.271) | 0.263 (0.263) | 0.273 (0.271 / 0.265, 0.269) |
| BenchQueries | 0.766 (0.760) | 0.786 (0.794) | 0.762 (0.766) | 0.797 (0.784 / 0.769, 0.775) |
| Total | 2.540 (2.552) | 2.563 (2.542) | 2.503 (2.526) | 2.647 (2.581 / 2.564, 2.577) |

Under the JIT the totals are the same. NativeAOT's are about 2% higher
(the first run's 5%), spread over every row rather than in the
controller's (BenchRunners, the calls across modules, is 1–4%), which
reads as the changed scene and run-to-run noise rather than a cost of
the plugin; Windows, below, shows no cost either. 95th percentiles were
3.1–3.4 ms in total.

**Windows,** Core i7-9700 (7 workers), RTX 2070 SUPER, MSVC, release
engine; every run's checksum was `eb7364c1340b6707` (before,
`4dc1c94da437bb87`):

| System | JIT before | JIT after | NativeAOT before | NativeAOT after |
|---|---|---|---|---|
| Physics.Sync | 0.406 (0.443) | 0.372 (0.377) | 0.399 (0.407) | 0.378 (0.375) |
| Physics.Step | 1.128 (1.205) | 1.017 (1.021) | 1.126 (1.153) | 1.030 (1.015) |
| Physics.WriteBack | 0.296 (0.318) | 0.274 (0.272) | 0.289 (0.289) | 0.272 (0.272) |
| Physics.Interpolate | 0.152 (0.153) | 0.152 (0.154) | 0.148 (0.150) | 0.154 (0.154) |
| BenchRunners | 0.474 (0.478) | 0.483 (0.482) | 0.477 (0.478) | 0.487 (0.485) |
| BenchQueries | 1.367 (1.403) | 1.333 (1.335) | 1.363 (1.375) | 1.339 (1.338) |
| Total | 3.866 (4.050) | 3.631 (3.644) | 3.847 (3.901) | 3.667 (3.646) |

Faster, if anything (Step most, where the scene changed), and the
controller's calls across modules (BenchRunners) cost 1–2%. 95th
percentiles were 3.9–4.0 ms in total. Neither machine shows the plugins
costing a shipped game speed.

## Consequences

- 2D physics moves the same way next, through the same hooks.
- A game making characters in code adds their RigidBody and Collider
  (`CharacterController.Body()` and `Capsule()`); without them it's
  warned once and its character moves without colliding.
- Native and C# tests of physics and characters run from the plugins'
  libraries; the C# ones under the JIT only.
- Tests: `launcher.jit.physics`, `launcher.jit.character-controller`,
  `Physics.Tests` (the upgrade, the extension, characters), the native
  physics and character tests, the benchmark.
