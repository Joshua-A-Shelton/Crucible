# Moving a part of the engine into a plugin

How 3D physics and the character controller moved out of the engine's core
into official plugins, and what the core gained so they could (ADR 0156).

## Why move it

A core that holds everything is one a game can't do without. 3D physics
was in the core: every game carried Box3D, its components were always
registered, and a game wanting another physics had a special contract
(a "service") to replace it with. As a plugin, physics is something a
project turns on or off like any other, and another physics is just
another plugin. The character controller moved into a plugin of its own,
on the physics plugin's public calls: a game can bring its own controller
on the same physics.

## Hooks, not special cases

The core called into physics in a few places: root motion moved a
character, a world's release freed its physics, the editor drew colliders,
and the model importer cooked collision. Each became a general hook any
plugin can use:

- **Root motion's move** (`installRootMotion`): who moves an entity when
  its animation travels. Without one, its transform moves.
- **A world released** (`addWorldReleased`): told before a world goes, so
  a plugin frees what it kept for it.
- **An overlay** (`editor.Scene.AddOverlay`): a plugin's drawing over the
  scene views each frame.
- **An import extension** (`MeshImportExtension`): a plugin's own settings
  in a model's import settings, and its own data cooked into the model.

The test of a good hook is that it isn't shaped like its first user: 2D
physics, when it moves, uses the same four.

## Keeping names, so files keep working

Scenes store components by name (`Crucible.Physics.RigidBody`). The types
kept their names and namespace in the plugins' assemblies, so every scene,
prefab, and line of game code that used them still does. What changed
shape was upgraded as it was read: a scene's old character controller, which
had its own size and layers, became a controller beside a capsule
Collider and a Kinematic RigidBody (`Scene.AddComponentUpgrade`), until
the samples were rewritten and the upgrade removed (ADR 0164). A
model's old collision setting moves under the plugin's name in its
sidecar the same way.

A project that listed its official plugins by name gains the two once,
marked by `"Plugins": 2` in its file, so turning one off afterwards
sticks.

## A plugin using another's native code

The controller's native module calls the physics plugin's: a capsule's
cast, the planes it touches, an impulse. The physics module exports those
functions, and the controller's links against it; a plugin's uses load
first, so the library is already there when the controller's loads. In a
NativeAOT game both are static libraries linked into the executable, and
the calls are direct.

## Costs, measured

A plugin must never cost a shipped game speed. The call into a hook or
another module is one indirect call per character move; the benchmark
(ADR 0155) ran before and after the move at the same sizes on the same
machines, and its numbers are in ADR 0156.

## 2D, the second time

2D physics moved the same way (ADR 0159): a Physics2D plugin with Box2D,
its components, queries, 2D hitboxes, chains, and drawing, and a
CharacterController2D plugin on its public calls. The hooks 3D needed
were enough: nothing new went into the core. What was different:

- **A plugin folded into another.** Chains' editing (Edit Points, Create >
  Chain) was a plugin of its own; it became part of Physics2D. A project
  listing `"Chains"` now lists `"Physics2D"` instead, however new the
  file, and a project from before gains Physics2D and
  CharacterController2D once (`"Plugins": 3`).
- **A plugin adding a collider to another.** A tilemap's collision is
  made of its tiles' outlines, which only Tilemaps knows how to read.
  Physics2D lets a plugin register a collider of its own made of loops
  (`addLoopCollider`): its component, how to find the asset and loop
  key behind it, and how to read the loops. Tilemaps registers
  `TilemapCollider2D` that way, so Physics2D never learns what a tilemap
  is.
- **Colliders split per shape,** as 3D's were (ADR 0157), with an
  upgrade as old scenes are read.
- **The character's body is a body.** Before, Box2D's mover couldn't skip
  shapes by entity, so each character's own capsule was hidden from every
  mover, and characters passed through each other. As a plugin, a
  character is a Kinematic `RigidBody2D` with a `CapsuleCollider2D`, and
  characters block each other as 3D's do. Box2D's mover cast passes
  through what it starts inside, so a character's own capsule is still
  never in its way.

### Walking through your party

Whether two characters meet is their layers' business, as for any two
bodies. A character's moves see only what's on the layers in its body's
mask. So in a game where the party walks through each other but not
through anyone else:

| Who | Layers | Mask |
|---|---|---|
| The player and party members | Party | everything but Party |
| Townsfolk | NPC | everything |
| Enemies | Enemy | everything |

It can be one-sided too: an enemy whose mask leaves out Party walks
through the party, while the party still bumps into it. The benchmark's
runners use this to walk through each other as they did before the move.

### Measuring the move fairly

Three things the 2D move's numbers taught (ADR 0159):

- **Build "before" again, and run it in turns with "after".** A machine
  that's indexing files, or a different day, moves the numbers by 5%, as
  much as what you're looking for. Run both on the same day, taking turns.
  Read the code that didn't change too (here 3D's): it tells you whether
  the machine is behaving.
- **Measure the same scene too.** The runners became bodies, so "after"
  simulated 2,050 bodies against 2,000. Running both with no runners
  (`characters=0`) gave the same work on both sides, and showed what was
  the move's own cost.
- **The order things are made in is behaviour.** Gathering colliders kind
  by kind made bodies in a new order, and Box2D's islands followed it: a
  pile that used to fall asleep kept simulating. Logging every body as it
  was made showed the bodies matched exactly and only the order differed.
  A 600-step warm-up made it plain: Step 0.45 ms against 0.11. A short
  warm-up hid it.
