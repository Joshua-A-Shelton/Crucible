# Extension points

How an engine lets a plugin add to systems it doesn't own, without the
engine knowing the plugin exists, and how Tilemaps moved out of the core
that way (ADR 0138).

## Name the shape, not the feature

The renderer used to know tilemaps by name: it read their files, built
their quads, and sorted them with the sprites. To let a plugin do that,
the question is what the renderer needs from it, not what a tilemap is.

It needs quads to sort. So the extension point is a *sprite run*: some
quads, placed as one, with the same sort keys a sprite has (layer, order,
height). Tilemaps give their layers or rows as runs. Particles drawn as
sprites, or text made of glyphs, could too, and the renderer never
learns their names.

The same goes for physics. It doesn't need a tilemap. It needs loops of
points and an asset to load them from. So the collider kind is
`Outlines`, and a plugin says where an entity's outlines come from.

## Callbacks and a little state

Each extension point is a struct of function pointers plus a `user`
pointer:

- the renderer calls `gather` every frame, and `release` when its textures
  go;
- physics calls `resolve` on the main thread and `read` on a loading job.

Plain function pointers keep the C++ interface simple and usable from any
module. The plugin keeps its own state (its loaded maps). The core keeps
only what it already had: sorting, loading, waiting, and drawing outlines.

## Finding things by type

The editor used to list its importers by hand. A plugin can't edit that
list, so the editor looks inside each plugin's editor assembly for classes
that are importers, and makes one of each. The importer then says what
the editor used to hard-code:

- whether its files are text with their ID inside (`IsText`);
- what icon its assets get (`Icon`).

## Renaming without breaking saves

Scenes store a component under its type's full name, and an enum value
under its name. Both changed when the components moved:

- `Crucible.Render2D.Tilemap` became `Crucible.Tilemaps.Tilemap`;
- the shape `Tilemap` became `Outlines`.

An attribute with the old name (`[FormerlyNamed]`) lets the reader accept
either. Saving writes the new one, so old files update as they're saved.

## Built with the engine

A project plugin's C++ is built by the editor. An official plugin's is
built with the engine itself, once, in two forms:

- shared, which the editor and JIT games load;
- static, its entry points already renamed, which NativeAOT games link in.

A project that leaves the plugin out never loads either.

## Try it

1. Open a project and paint a map: the Log says "Loaded Tilemaps.Native"
   first.
2. Remove `"Tilemaps"` from the project file's `"Official"` list, keeping
   the others, and open it again. The maps' entities keep their data, but
   nothing draws or collides, and the `.crtilemap` files show as plain files.
3. Package a JIT game and look in `Data/Modules.txt`: `Tilemaps.Native`
   comes first.
