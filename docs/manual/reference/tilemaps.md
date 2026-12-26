# Tilemap components

The Tilemaps plugin's components: tile maps drawn as 2D and collided
with. They need the **Tilemaps** official plugin (which uses Physics2D
for collision).

## How tilemaps work

A **tileset** (`.crtileset`, JSON) names a texture's tiles, each with an
optional collision shape. A **tilemap** (`.crtilemap`, JSON) is a grid of
cells across one or more **layers** (ground, walls, decoration), each
cell naming a tile of one of the map's tilesets, optionally flipped or
rotated. Both are text files the editor writes and you can merge.

The Tilemap importer turns a map into one `.crtmap` holding everything
drawing and collision need: each layer's cells, the textures they use,
and each layer's **collision outlines**, baked from the tiles' shapes by
merging neighbouring solid tiles into closed outlines (counterclockwise
around ground, clockwise around holes). So at run time nothing reads the
tileset, and collision is a few smooth chains rather than one box per
tile, so characters don't catch on tile seams.

Cell (x, y) covers x to x + 1 and y to y + 1 tiles from the map's
origin, with y up. Every tileset in a map has the same tile size, and
every texture the same pixels per unit, so the map is one grid.

**Editing**: Hierarchy > Create > 2D > Tilemap makes a map entity and its
`.crtilemap` file together. Opening it (the Inspector's Open button on
either component, or double-clicking the file) opens **map mode**, a
workspace tab of its own, with the **Palette** panel for choosing tiles
and a Layers panel. Its tools: **Stamp** (B), **Rectangle** (R),
**Fill** (F), **Eraser** (E), and **Select** (S); X and Y flip the tile
being painted. Each stroke is one undo step and writes the `.crtilemap`,
and the map is drawn from its new contents the next frame. The file is
kept with its entity: duplicating the entity copies the file, renaming
it renames the file (unless another entity uses it), and deleting it
asks whether the file goes too. The whole of map mode is built on the
public editor API (chapter 8).

A map in the scene is an entity with `TilemapLayers` and a child
entity per layer (`Tilemap`, plus `TilemapCollider2D` on layers with
collision).

## Tilemap

Draws **one layer** of a map (`Map`, `Layer` by its ID; a map's first
layer is 0) at its entity's `Transform2D`. The layer is drawn as part of
the sprites, sorted by `SortingLayer` and `OrderInLayer` like a sprite:
as one piece, or row by row in a sorting layer that y-sorts, so
characters walk behind a wall's upper rows and in front of its lower
ones. `Tint` multiplies its colours; `Unlit` keeps it out of 2D lighting.

<!-- reference: Crucible.Tilemaps.Tilemap -->
**`Crucible.Tilemaps.Tilemap`** · 2D · from `Tilemaps`

> Draws one layer of a tilemap, and can collide with its tiles' shapes.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Map` | Map | asset (.crtmap) | — |  |
| `Tint` | Tint | colour (RGBA) | `[1,1,1,1]` | Multiplied in; white leaves it as it is |
| `Material` | Material | asset (.crmat, `MaterialUse.Sprite`) | — | A sprite material for every tile of the layer (ADR 0171): water, swaying grass; none draws as before. sampleSprite reads each tile. |
| `MaterialData` | Material Data | Vector4 | `[0,0,0,0]` | The material's per-layer value, read as input.data. |
| `SortingLayer` | Sorting Layer | uint | `0` | a sorting layer |
| `OrderInLayer` | Order In Layer | int | `0` | Within the layer, higher draws on top |
| `Layer` | Layer | uint | `0` | The map's layer, by its id (a map's first is 0) |
| `Unlit` | Unlit | bool | `false` | Left as drawn by 2D lights (ADR 0113) |
<!-- /reference -->

## TilemapLayers

Marks the entity whose **children** are one map's layers, each child's
`Tilemap` drawing one layer of the same `Map`. It's for the editor: map
mode edits the layers together as one map. Nothing reads it at run time.

<!-- reference: Crucible.Tilemaps.TilemapLayers -->
**`Crucible.Tilemaps.TilemapLayers`** · 2D · from `Tilemaps`

> Makes the entity a map: its children draw the map's layers.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Map` | Map | asset (.crtmap) | — |  |
<!-- /reference -->

## TilemapCollider2D

Collides with the tiles of its entity's `Tilemap` layer, using the
layer's baked outlines as 2D chains. It's a 2D collider added by the
plugin: alone it makes the layer a static body; with a `RigidBody2D`, a
kinematic one (a moving platform made of tiles). Not for dynamic bodies,
as chains aren't. `Friction` and `Restitution` as for other colliders.

<!-- reference: Crucible.Tilemaps.TilemapCollider2D -->
**`Crucible.Tilemaps.TilemapCollider2D`** · Physics/2D · from `Tilemaps`

> Collides with the tiles of the entity's tilemap layer.

Requires: `Tilemap` (added with it, kept while it's there).

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Friction` | Friction | float | `0.5` | 0 to 2 |
| `Restitution` | Restitution | float | `0` | 0 to 1; Bounciness |
<!-- /reference -->
