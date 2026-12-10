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
shape is upgraded as it's read: a scene's old character controller, which
had its own size and layers, becomes a controller beside a capsule
Collider and a Kinematic RigidBody (`Scene.AddComponentUpgrade`). A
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
