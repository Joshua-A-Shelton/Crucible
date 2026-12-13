# Tilemap components

## Tilemap

<!-- reference: Crucible.Tilemaps.Tilemap -->
**`Crucible.Tilemaps.Tilemap`** · 2D · from `Tilemaps`

> Draws one layer of a tilemap, and can collide with its tiles' shapes.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Map` | Map | asset (.crtmap) | — |  |
| `Tint` | Tint | colour (RGBA) | `[1,1,1,1]` | Multiplied in; white leaves it as it is |
| `SortingLayer` | Sorting Layer | uint | `0` | a sorting layer |
| `OrderInLayer` | Order In Layer | int | `0` | Within the layer, higher draws on top |
| `Layer` | Layer | uint | `0` | The map's layer, by its id (a map's first is 0) |
| `Unlit` | Unlit | bool | `false` |  |
<!-- /reference -->

## TilemapLayers

<!-- reference: Crucible.Tilemaps.TilemapLayers -->
**`Crucible.Tilemaps.TilemapLayers`** · 2D · from `Tilemaps`

> Makes the entity a map: its children draw the map's layers.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Map` | Map | asset (.crtmap) | — |  |
<!-- /reference -->

## TilemapCollider2D

<!-- reference: Crucible.Tilemaps.TilemapCollider2D -->
**`Crucible.Tilemaps.TilemapCollider2D`** · Physics/2D · from `Tilemaps`

> Collides with the tiles of the entity's tilemap layer.

Requires: `Tilemap` (added with it, kept while it's there).

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Friction` | Friction | float | `0.5` | 0 to 2 |
| `Restitution` | Restitution | float | `0` | 0 to 1; Bounciness |
<!-- /reference -->
