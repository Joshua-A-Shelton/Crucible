# 0135 — Maps on their own

**Status:** Accepted (2026-11-26); the second of the owner's additions
(milestones), tried by hand by the owner. Names settled by the owner as
drafted (2026-11-26; docs/naming.md).

## Context

Double-clicking a tilemap in the Assets panel did nothing visible unless
an entity of the open scene used it: the Log said "No entity in
Village.crscene uses Patch.crtilemap". That came from ADR 0112's design,
where a map is edited through its entity (Edit Map), and the map editor's
tools paint in a view of the scene. It wasn't a technical limit: edits
already went to the `.crtilemap` file, each an undo step, and the scene's
layer entities only draw it. The plugin's hints and messages still said
"map mode", from before the Map tab (ADR 0119).

## Options

**A map the open scene doesn't use:** edit it on its own; offer the scene
that uses it; offer to place it in this one. **"Map mode" in what's shown:**
"the Map tab"; "the map editor".

## Decision

Decided by the owner (2026-11-26):

1. **Edited on its own.** The Map tab opens the map in a world of its own,
   an entity per layer as a scene would have it, with the Palette, the
   Layers, and the tools as ever. Edits go to its file. Scenes using it
   show them, and one missing a new layer's entity offers to re-create it
   as before. A map the open scene uses still opens on its entity.
2. **"The map editor"** in place of "map mode" in what the plugin shows.

## How it works

- **Its world:** a `PreviewView` the plugin makes and doesn't show. It
  isn't drawn, but the editor ticks it, which places its transforms and
  publishes its loads. `PreviewView.Load` instances a tilemap as a root
  with a `Tilemap` child per layer.
- **`SceneView.World`** (new, public, editor API): the world a view shows.
  Null, the default, is the scene's; an extension's own world shows
  without selection outlines, and the view advances its version after each
  draw, as the frame loop does the scene's (ADR 0125). The Map tab's view
  shows the map's world while it has one.
- **The map world:** the plugin's map editor, the Map tab, and its layer
  operations use `MapWorld`: the map's own world when it's open on its
  own, else the scene's. The plugin's handlers for the scene (duplicating,
  renaming, deleting entities, Create > 2D > Tilemap) keep the scene's,
  as the scene can still be edited meanwhile.
- **Layers on their own:** adding, deleting, renaming, and moving a layer
  change the file only. After each read of the file, the map's world is
  made to match it (`SyncOwnLayers`), undo included. Visible and Collides
  are hidden, as they're the scene's (its layer entity's tint and
  collider).
- **Its tab:** opened for the map's asset (`Workspace.Asset`), titled by
  its file ("Map: Patch.crtilemap"), restored after a restart, and its
  world let go when it closes. Opening a scene's map (Edit Map, or a file
  the scene uses) closes it first.

## Consequences

- Any tilemap opens from the Assets panel, in or out of the open scene.
- Extensions can show worlds of their own in a `SceneView` with their own
  tools (ADR 0121).
- `TilemapChecks` opens a map no entity uses on its own: its tab, title,
  and world; a layer added to its file and its world, not the scene;
  undone; its world let go when its tab closes.
