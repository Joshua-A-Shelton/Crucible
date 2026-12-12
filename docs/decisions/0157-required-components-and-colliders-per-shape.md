# 0157 — Required components and colliders per shape

**Status:** Accepted (2026-12-10); amends ADR 0156 after the owner's
try of the CharacterController. Built 2026-12-10; tried by hand by
the owner. Names settled as built (2026-12-10; docs/naming.md).

**Upgrade removed (2026-12-11, ADR 0164):** the samples were rewritten and
`ColliderUpgrade` is removed; old scenes no longer read the one `Collider`
with a Shape. The replacement rule stays with `Scene.AddComponentUpgrade`.

## Context

Trying ADR 0156's character by hand, the owner found that nothing said
the CharacterController, its RigidBody, and its Collider belong
together: each was a card of its own, any could be removed, and the
body's Kind could be set to Dynamic, which the controller then warned
about in play. The Collider was awkward too: Shape, then Size, Offset
and the rest, with Mesh, Mesh Index, and Generate If Missing at the
bottom, used by two of its five shapes, far from the Shape choosing
them; a capsule's Size.y was the distance between its caps' centers.

Unity has `[RequireComponent]` and a collider component per shape;
Godot has a body node with shape children; Unreal has a component per
shape too.

## Options

- **Linking the three:** a required-components rule (the requirer adds
  what it needs, which can't be removed while it's there), with the
  fields it depends on held; or one CharacterController carrying its
  own capsule and body; or both, the rule anyway.
- **The collider:** one Collider whose fields show by Shape; or a
  component per shape.
- **Mesh and convex:** one component with a Convex switch, or two.
- **Several colliders on one entity:** a compound body now, or one
  collider per entity now and compound bodies from children later.
- **2D:** split `Collider2D` now, or when 2D physics moves into its
  plugin.

## Decision

Decided by the owner (2026-12-10): required components, a component
per shape (no cost per entity: physics reads the one an entity has, by
queries made once), Mesh and Convex apart, one collider per entity now,
2D when it moves, and the controller kept as three components linked
by the rule. One new ADR, built before settling ADR 0156's names. Names
approved as drafted; those added while building are listed below.

1. **Required components:**
   - C++ `CRUCIBLE_HINT_REQUIRES(RigidBody, CapsuleCollider)` on a
     struct, C# `[RequiresComponents(typeof(...), ...)]`: adding the
     component in the editor adds those it requires, with their
     defaults, in the same undo step. While it's there, their cards say
     "Required by CharacterController" and their Remove Component is
     disabled with that tooltip.
   - C++ `CRUCIBLE_HINT_HOLDS(RigidBody, kind, Kinematic)`, C#
     `[HoldsField(typeof(RigidBody), "Kind", BodyKind.Kinematic)]`: the
     field is set when the holder is added, isn't editable, and says
     "Kinematic: held by CharacterController".
   - `editor.Inspector.SetUpRequired<T>(Action<Entity>)` replaces ADR
     0156's `AddCompanions`: an extension sets up what's added (a
     character's capsule size) before missing ones are added with
     defaults.
   - `editor.Inspector.AddWarning<T>(Func<World, Entity, string?>)`: a
     warning on a component's card, as of now.
2. **Shown when:** C++ `CRUCIBLE_HINT_SHOWN_WHEN(kind, Dynamic)`, C#
   `[ShownWhen("Kind", BodyKind.Dynamic)]`: a field shown only while
   another holds one of the values. RigidBody's Mass and Gravity Scale
   are shown only when it's Dynamic.
3. **Colliders per shape:** `BoxCollider` (`size`, full extents),
   `SphereCollider` (`radius`), `CapsuleCollider` (`radius`, `height`,
   from end to end, at least twice the radius), `ConvexCollider` and
   `MeshCollider` (`mesh`, `meshIndex`, `generateIfMissing`; a mesh
   collider has no offset and is static only), each with `friction`,
   `restitution`, `isTrigger`, and an `offset` where it has one.
   `Collider` is removed: an old one is upgraded as it's read into its
   shape's component (a capsule's height gaining its ends). `ShapeKind`
   stays, for queries.
4. **One collider per entity:** a second is warned about on the cards
   ("This entity has more than one collider; physics uses the
   BoxCollider"), and physics uses the first in the order Box, Sphere,
   Capsule, Convex, Mesh. A RigidBody with none is warned about too ("A
   RigidBody needs a collider on its entity"). Compound bodies from
   children are an open item.
5. **The controller** stays three components:
   `CharacterController` requires `RigidBody` and `CapsuleCollider` and
   holds the body's Kind at Kinematic. Adding one makes a capsule 0.4 m
   by 2.1 m, its feet at the origin.

## How it works

- **The hints** are BindGen's, as ADR 0069's are: a struct's
  `CRUCIBLE_HINT_REQUIRES` and `_HOLDS` become attributes on its C#
  mirror, naming other plugins' structs through the extern headers it
  already reads (`BindingModel.ExternStructs`); a field's
  `_SHOWN_WHEN` becomes `[ShownWhen]`, which the serializer generator
  puts in the field's `SerializedField` (`ShownWhen`,
  `ShownWhenValues`, as saved: an enum's member name).
- **The editor** reads the attributes by reflection when a component
  is added or its card is updated (`Shell.Requirements.cs`): adding is
  one history group, so undo removes all of it. Held fields are set by
  the same group. A held field found at another value (set by code or
  an older file) stays editable, with "Should be Kinematic: held by
  CharacterController" as a warning, so it can be put right. Required
  components can still be removed by code; the requirer's card then
  says "Needs a CapsuleCollider, which it requires".
- **Physics** (Box3dPhysics.cpp) reads an entity's collider into an
  internal description (`ColliderShape`). Sync finds the entities with
  colliders with five queries kept with its world, each excluding the
  kinds before it, so each entity is found once, its collider read from
  the chunk as it's found; no entity is looked up by kind (Results).
- **The upgrade** (`ColliderUpgrade`, from the Physics runtime's module
  initializer) uses ADR 0156's `Scene.AddComponentUpgrade`. A component
  upgrade can now replace its component: one it empties whose name is
  no longer registered is dropped, the components it added taking its
  place. Old defaults are kept (a 1 m box, friction 0.5).
- **The samples** (the Walker's scenes, the benchmark's prefabs and
  scene) are saved in the new form; `make_bench.py` writes it.
- **Joint's Other** lists entities with a `RigidBody` (it listed those
  with a `Collider`).
- **Added while building** (names marked `*` in docs/naming.md):
  - the warnings "Needs a *X*, which it requires" and "Should be *value*:
    held by *Holder*";
  - the colliders' icons: box, circle, pill, gem, mountain;
  - `Physics.CollidersOf(world, entity)`, `Physics.DestroyShape`,
    `Physics.DrawColliders`; `MeshCollider.CreateMesh`,
    `ConvexCollider.CreateHull`;
  - `ColliderUpgrade`, `ColliderDrawer<T>`, `ColliderShape`,
    `BindingModel.ExternStructs`, `Shell.Requirements.cs`;
  - the upgrade's replacement rule (above);
  - Joint's Other filtered by RigidBody;
  - tests `RequiredComponentsTests` (`RequiredComponentsAreAddedAndCantBeRemoved`,
    `AHeldFieldStaysAtItsValue`), `AnOldColliderBecomesItsShapesComponent`,
    `ACapsulesHeightNowIncludesItsEnds`; the required-components checks
    run in `launcher.jit.character-controller` rather than a
    `launcher.jit.required-components` of their own (they need a
    component that requires others, which only the plugin has); native
    tests keep a test-only `Collider` description, added as its shape's
    component.

## Results

The benchmark (ADR 0155), as ADR 0156's: Shipping packages at the
default sizes, medians per step in ms, on the same machine; ADR 0156's
numbers (before) beside them; the Linux "before" is ADR 0156's
measurement, which matched this machine's runs since. Every run's checksum was
`3ecebedf60722ac7` (before, `cef060f0a3717956`), with the same bodies
(2050, none lost), characters, and queries: bodies are now made in the
order of their collider's kind, so Box3D meets them in another order.

**Linux,** Ryzen 9 7900X (23 workers), release engine; each run twice:

| System | JIT before | JIT after | NativeAOT before | NativeAOT after |
|---|---|---|---|---|
| Physics.Sync | 0.186 (0.187) | 0.176 (0.175) | 0.187 (0.184) | 0.173 (0.186) |
| Physics.Step | 1.104 (1.071) | 1.008 (1.018) | 1.158 (1.112) | 1.076 (1.047) |
| Physics.WriteBack | 0.150 (0.153) | 0.135 (0.136) | 0.161 (0.150) | 0.134 (0.134) |
| Physics.Interpolate | 0.064 (0.064) | 0.062 (0.062) | 0.063 (0.063) | 0.061 (0.062) |
| BenchRunners | 0.270 (0.271) | 0.261 (0.256) | 0.273 (0.271) | 0.257 (0.257) |
| BenchQueries | 0.786 (0.794) | 0.750 (0.753) | 0.797 (0.784) | 0.758 (0.758) |
| Total | 2.563 (2.542) | 2.389 (2.399) | 2.647 (2.581) | 2.461 (2.445) |

**Windows,** Core i7-9700 (7 workers), RTX 2070 SUPER, MSVC; the
committed step C built again and measured the same day, since this
machine varies from day to day (ADR 0156's runs did). Every run's
checksum was `019fd6a5fd6dd402` (before, `eb7364c1340b6707`); each run
twice:

| System | JIT before | JIT after | NativeAOT before | NativeAOT after |
|---|---|---|---|---|
| Physics.Sync | 0.407 (0.376) | 0.406 (0.390) | 0.371 (0.372) | 0.374 (0.377) |
| Physics.Step | 1.062 (1.055) | 1.099 (1.032) | 1.021 (1.041) | 1.015 (1.062) |
| Physics.WriteBack | 0.294 (0.272) | 0.291 (0.276) | 0.270 (0.274) | 0.268 (0.272) |
| Physics.Interpolate | 0.154 (0.152) | 0.150 (0.156) | 0.153 (0.153) | 0.149 (0.151) |
| BenchRunners | 0.492 (0.488) | 0.487 (0.483) | 0.485 (0.485) | 0.478 (0.479) |
| BenchQueries | 1.377 (1.360) | 1.379 (1.374) | 1.338 (1.340) | 1.332 (1.329) |
| Total | 3.815 (3.705) | 3.835 (3.724) | 3.646 (3.671) | 3.631 (3.679) |

**What it took.** The first build cost Physics.Sync about 20 µs on
Linux and 30–50 µs on Windows. Three changes brought it level with
before:

- The colliders are read from their query's chunk as they're
  gathered, not looked up kind by kind afterwards.
- The five queries are kept with the physics world, not made each tick.
- What Sync gathers (each entity with its collider, about nine times an
  entity's size) goes into a list kept between ticks. Before, it was a
  new list each tick, grown and copied as it filled.

Neither machine now shows the split costing a shipped game speed.

## Consequences

- Scenes and prefabs from before keep working, upgraded as they're
  read; saved again, they're in the new form.
- Game code using `Collider` changes to the shape's component; a
  capsule's height now includes its ends.
- Any plugin can make its components require others and hold their
  fields, and warn on cards.
