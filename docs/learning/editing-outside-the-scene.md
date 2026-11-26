# Editing outside the scene

How a tilemap that isn't in the open scene gets edited anyway (ADR 0135),
and the general idea behind it: the data, and the world that shows it,
are separate things.

## The file is the truth

A tilemap's cells and layers live in its `.crtilemap` file. In a scene, a
map is an entity with a child per layer, and each child draws one layer
from the file. Painting changes the file, not the entities. The entities
are only how the scene shows it.

So editing a map doesn't need the scene. It needs something that shows
the file, and somewhere to aim the tools.

## A world of its own

An editor can make worlds besides the scene's: preview viewports do (ADR
0125). The map editor makes one, loads the map into it as a scene would
(a root and a child per layer), and points its view there.
The tools paint into the same file as before.

Two things keep it honest:

- **The world follows the file.** After every change, and every undo,
  the map's world is rebuilt to match the file's layers. Nothing about
  the map lives only in that world.
- **The scene keeps its own.** While a map is open on its own, you can
  still edit the scene, so code reacting to the scene (duplicating,
  renaming, deleting) keeps using the scene's world. Mixing the two is
  how an edit ends up in the wrong place.

## What doesn't come along

Some settings belong to the entity in a scene, not to the file: whether a
layer is visible (its tint) or collides (its collider). A map on its own
has no scene entity, so those switches are hidden there.

## Try it

1. In Assets, double-click a `.crtilemap` that the open scene doesn't
   use: the Map tab opens, titled by the file.
2. Paint, add a layer, undo: the file changes, and the scene doesn't.
3. Open a scene that uses the map: the new layer is offered back
   ("Layer 2 has no entity: Re-create").
