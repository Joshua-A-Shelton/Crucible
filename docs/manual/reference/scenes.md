# Scene components

The components every scene uses: names, transforms, and the save-game
marker. Each section says what the component is for, how to use it in
the editor and from code, and how it works inside, then lists every
property in a table generated from the component itself (manual
README, "The generated tables").

## EntityName

An entity's name, as the Hierarchy shows it and as F2 renames it. It
has no effect on the game; it's for people, and for finding entities by
name in code. Entities without one show as "Entity".

It's a **managed** component (a C# class holding a `string`), so C++
can't read it, and reading it costs a pool lookup. That's fine for names,
which aren't touched every frame.

```csharp
world.SetManaged(entity, new EntityName { Value = "Gate" });
string name = world.Has(entity, Components.Of<EntityName>())
    ? world.GetManaged<EntityName>(entity).Value : "";
```

<!-- reference: Crucible.Scenes.EntityName -->
**`Crucible.Scenes.EntityName`** · Scene · from `Crucible.Engine`

> The entity's name, as the Hierarchy shows it.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Value` | Value | string | empty |  |
<!-- /reference -->

In the editor, rename through `editor.Scene.Rename(entity, name)` so it's
an undo step (chapter 8, §8.4).

## LocalTransform

An entity's position, rotation, and scale in 3D, **relative to its
parent** (or to the world, at the top of the tree). Almost every 3D
entity has one; whatever draws, collides, or makes sound needs it to be
somewhere.

**Coordinates** are left-handed with Y up and Z forward, in meters: X
right, Y up, Z into the screen. Models from right-handed tools (glTF,
Blender) are mirrored on import, so they come in facing the right way.
Positive angles: a turn about Y (yaw) turns forward toward
the right, a turn about X (pitch) tips forward downward, and a turn
about Z (roll) raises the right side.

**Rotation is a quaternion.** The Inspector shows it as three angles in
degrees, labelled P, Y, R (pitch about X, yaw about Y, roll about Z,
applied yaw first, then pitch, then roll; resting on a label says which
way each turns), and keeps the angles you typed until the
rotation changes elsewhere, so editing one angle doesn't make the others
jump to an equivalent set. In code, use `System.Numerics.Quaternion`:

```csharp
ref LocalTransform t = ref world.Get<LocalTransform>(door);
t.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);   // turn 90° to the right
t.Position += new Vector3(0, 0, 1) * speed * seconds;                       // forward

Entity crate = world.CreateEntity(Components.Of<LocalTransform>());
world.Set(crate, LocalTransform.Identity);   // no turn, scale 1 (all zeros would be scale 0)
```

**The world matrix.** The engine derives each entity's
`WorldTransform` (a matrix, never saved) from its `LocalTransform` and
its ancestors', parents before children. That propagation runs in
`RenderPrepare`, so in `Update` and `LateUpdate` an entity's
`WorldTransform` is still last frame's. When you need the current one
(gameplay reading a parent it just moved), call
`world.ComputeWorldTransform(entity)`, which walks up the tree (its cost
is the entity's depth), or `world.UpdateWorldTransforms()` for all of
them at once. Matrices use row vectors (`worldPoint = point * matrix`).

A new entity with a `LocalTransform` gets its `WorldTransform` at the
next `RenderPrepare`.

**Teleporting.** Writing an entity's position says it *moved* there. Things
that follow it from frame to frame fill in the way: a ribbon draws a streak
along it, a `Trampler` presses the grass, an effect spreads its new particles
over it. That's right for a dash, however fast, and wrong for a portal or a
blink. For those, say so:

```csharp
Transforms.Teleport(world, player, new Vector3(20, 0, 5));
Transforms.Teleport(world, player, exit, Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI));
Transforms.Teleport(world, hero2D, new Vector2(4, 1));          // a Transform2D
Transforms.Teleport(world, hero2D, new Vector2(4, 1), angle);
```

- The place, and the rotation if you give one, are **in the world**, whatever
  the entity's parent. Its scale stays, and in 2D its depth.
- It counts for everything attached under the entity too: the ribbon on the
  sword in its hand breaks as well.
- **A ribbon** leaves what's laid to fade and starts a new piece where it
  lands. **An effect** goes on at the new place, with nothing made on the way.
  **A `Trampler`** presses only where it lands, and **a hitbox** hits only
  there.
- A physics body keeps its velocity, as when its transform is written.
- An entity that's dead or has no such transform throws
  `InvalidOperationException`. From C++ it's `scenes::teleport`
  (`crucible/Transform.h`), which returns `NotFound` instead.

<!-- reference: Crucible.Scenes.LocalTransform -->
**`Crucible.Scenes.LocalTransform`** · Scene · from `Crucible.Engine`

> Position, rotation, and scale in 3D, relative to its parent.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Position` | Position | Vector3 | `[0,0,0]` |  |
| `Rotation` | Rotation | rotation (quaternion; degrees in the Inspector) | `[0,0,0,1]` |  |
| `Scale` | Scale | Vector3 | `[1,1,1]` |  |
<!-- /reference -->

The editor adds `LocalTransform` at identity (not the all-zero value),
and the Move, Rotate, and Scale tools edit it. An entity has a
`LocalTransform` or a `Transform2D`, not both (if both, `LocalTransform`
wins); either kind can be the parent of either.

## Transform2D

A 2D entity's place, relative to its parent: a position in the XY
plane (Y up), an **angle** in radians about Z (counterclockwise as the
default 2D camera sees it), a scale in X and Y, and a **depth**, its Z.

It produces the same `WorldTransform` as a `LocalTransform` does, which
is why everything that draws 3D can also draw 2D, and why 2D and 3D
entities can be mixed and parented to each other. 2D physics and sprites
read it.

```csharp
ref Transform2D t = ref world.Get<Transform2D>(player);
t.Position += new Vector2(1, 0) * speed * seconds;
t.Angle = MathF.Atan2(aim.Y, aim.X);
```

**Depth doesn't order sprites.** Sprites are ordered by sorting layer
and order (see 2D rendering); depth is the entity's Z, for mixing with
3D and for parallax with perspective cameras. Leave it at 0 for plain 2D.

<!-- reference: Crucible.Scenes.Transform2D -->
**`Crucible.Scenes.Transform2D`** · Scene · from `Crucible.Engine`

> Position, angle, scale, and depth on the 2D plane, relative to its parent.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Position` | Position | Vector2 | `[0,0]` |  |
| `Angle` | Angle | float | `0` |  |
| `Scale` | Scale | Vector2 | `[1,1]` |  |
| `Depth` | Depth | float | `0` |  |
<!-- /reference -->

The Inspector shows `Angle` in degrees; code uses radians.

## Saved

Marks an entity whose state belongs in save games (chapter 4, §4.4).
Saving writes every `Saved` entity's components in full; for an entity
from a scene file that was destroyed, it records that it's gone.
Loading opens the scenes as they now ship and puts those entities'
saved state over them.

Add it to the entities whose state changes in play and matters later:
an opened chest, a dead boss, a moved crate, the player. Leave it off
everything else, so a game update's fixes to a scene reach saves made
before it, and saves stay small.

```csharp
world.Add(chest, Components.Of<Saved>());          // a scene entity
Entity dropped = world.CreateEntity(Components.Of<LocalTransform>(), Components.Of<Saved>());   // made in play
```

It's a **tag**: no data, no bytes per entity. Don't confuse it with
`[Serialized]`, which says a component *type* can be written to files.

<!-- reference: Crucible.Saves.Saved -->
**`Crucible.Saves.Saved`** · Saves · from `Crucible.Engine`

> Kept by save games: its components, or that it's gone.

A tag: it has no properties; being on the entity is what it says.
<!-- /reference -->
