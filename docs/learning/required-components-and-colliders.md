# Required components and colliders per shape

ADR 0157. Why a character's three components now say they belong
together, and why there's a collider component for each shape.

## Components that need each other

An ECS keeps data small and separate: a character is a controller, a
body, and a capsule, three components the physics reads on its own
terms. The price is that nothing in the data says they belong
together. In the editor, that showed: three unrelated cards, any of
which could be removed, and a body Kind the controller depended on but
anyone could change.

Unity's answer, which Crucible follows, is a rule on the component
type: `[RequireComponent]`. Here it's `[RequiresComponents]` in C# and
`CRUCIBLE_HINT_REQUIRES` in a plugin's header. The editor reads it:

- **Adding** the requirer adds what it requires, in the same undo
  step, so one undo takes all of it away.
- **Removing** what's required is disabled while the requirer is
  there, and its card says why ("Required by CharacterController").
- **Holding a field** (`[HoldsField]`, `CRUCIBLE_HINT_HOLDS`) goes one
  step further: the controller needs its body Kinematic, so the Kind is
  set when the controller is added and isn't editable while it's
  there.

It's an editor rule, not a run-time one. Code can still add and remove
anything; the cards then warn about what's missing. That keeps the
engine free of checks on every structural change, which a game pays
for every frame, and puts them where a person is making the mistake.

## Showing only what applies

A Kinematic body has no use for mass or gravity: it moves only as it's
told. `[ShownWhen("Kind", BodyKind.Dynamic)]` hides those fields unless
the body is Dynamic. It's a hint, like a range or a tooltip: the field
is still saved and read.

## A collider per shape

The old Collider had a Shape and every field any shape could use. A
sphere ignored two of Size's three numbers; a mesh ignored Size and
Offset; a box ignored the model fields at the bottom of the card. The
fields that mattered depended on one choice, made far from them.

A component per shape (`BoxCollider`, `SphereCollider`,
`CapsuleCollider`, `ConvexCollider`, `MeshCollider`) has only the fields
that shape uses, named for what they are: a sphere's radius, a
capsule's radius and height. It's what Unity and Unreal do too.

Does that cost anything at run time? Physics now finds the entities
with any collider using five queries, each excluding the kinds before
it, so every entity is visited once, and reads the component it has.
That's the same work as one Collider's query: the queries are made
once, and matching is per archetype (a group of entities with the same
components), not per entity.

A capsule's height now counts its rounded ends, as most tools measure
it: a 2 m character is a 2 m capsule, not 1.2 m between its caps'
centers.

## Old files

Scenes and prefabs saved with a Collider are upgraded as they're read
(ADR 0156's component upgrades): the Shape picks the new component and
the old values carry over, a capsule's height gaining its ends. An
upgrade can now replace the component it upgrades: one it empties,
whose type no longer exists, is dropped.

## One collider for now

An entity has one collider. A second is warned about, and physics uses
the first in the order Box, Sphere, Capsule, Convex, Mesh. Bodies made
of several shapes will come from child entities, each with its
collider, as in Unity: the body is the parent's.
