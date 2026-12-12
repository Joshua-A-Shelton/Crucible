# 0138 — Extension points and Tilemaps' runtime

**Status:** Accepted (2026-11-30, built 2026-11-30); step B of the owner's
fourth addition (milestones), tried by hand by the owner. Names settled by
the owner as drafted (2026-11-30; docs/naming.md).

**Upgrade removed (2026-12-11, ADR 0164):** the samples were rewritten and
Tilemap's two `[FormerlyNamed]` and `CRUCIBLE_HINT_FORMERLY` are removed;
old scenes no longer read the engine's Tilemap names. `[FormerlyNamed]` on
component types stays.

## Context

ADR 0123 moved the Tilemaps editor tools into an official plugin. The
runtime stayed in the engine because plugins couldn't carry native code:

- the drawing, in the Sprites step (`Sprites.cpp`): maps loaded and built
  into quads, and added as "runs" sorted with the sprites;
- the collision, in 2D physics (`Box2dPhysics.cpp`): `ShapeKind2D::Tilemap`
  read the map's outlines as chain loops;
- the components, `Crucible.Render2D.Tilemap` and `TilemapLayers`;
- the importers, listed by hand in the editor, their extensions hard-coded
  in the asset database as text files;
- the editor's preview, thumbnails, and icons, which knew maps by name.

ADR 0137 let plugins carry C++. This step gives the core places to plug
into, and moves all of the above into the plugin, so a project leaving
Tilemaps out loses its runtime too.

## Options

- **2D drawing:**
  - sprite runs: quads sorted and drawn with the sprites;
  - a plugin's own render passes, which can't sort between sprites;
  - both.
- **2D physics:**
  - a generic shape kind whose loops a plugin provides;
  - the core keeping the Tilemap kind, with only its reader provided.
- **Importers:**
  - found by type in plugins' editor assemblies;
  - registered through the extension API, after the database opens.
- **Official plugins' modules:**
  - prebuilt, loaded per project;
  - prebuilt, always loaded;
  - built from source in every project.

## Decision

Decided by the owner (2026-11-30): sprite runs, a generic outlines kind,
importers found by type, and prebuilt modules loaded per project. The
names were approved as drafted.

1. **Sprite runs** (`crucible/SpriteRuns.h`).
   - A `SpriteRunSource` (`gather`, `release`, `user`) is called once per
     surface each frame. It adds `SpriteRun`s with `addSpriteRun`.
   - A run is a block of `SpriteInstance` quads placed as one (its
     `placing`), with a sorting layer, order, y-sort height, and entity. It
     sorts with the sprites.
   - The core snaps a run to a pixel camera's grid, puts it behind the 3D
     where its layer is, and sets its entity.
   - `spriteTexture(id)` gives a texture's descriptor and size with the
     sprites' caching. `isLit` shares the unlit-layers rule.
   - `release` is called when the Sprites step drops its textures, so a
     source drops quads holding their descriptors.
2. **Outline sources** (`crucible/Physics2D.h`).
   - `ShapeKind2D::Tilemap` became `Outlines`.
   - An `OutlineSource` names a component. Its `resolve` gives the asset and
     the part of it (a map's layer) for an entity. Its `read` turns the
     asset's bytes into loops, off the main thread.
   - The physics keeps the loading, the waiting, reloads, and the debug
     outlines, as it does for chains.
3. **Importers found by type.**
   - When a project opens, before its database does, the editor makes
     every concrete `Importer` with a constructor taking nothing. It looks
     in the editor assemblies of the official plugins the project uses and
     of its compiled plugins.
   - `Importer.IsText` replaces the database's list of text-file
     extensions. `Importer.Icon` gives the Assets panel's icon.
4. **Official modules, prebuilt** (`plugins/CMakeLists.txt`).
   - Each official plugin's `Native/` is built with the engine. It's built
     as `<Name>.Native`, shared, in the editor's `Plugins/<Name>`. It's
     also built as `<Name>.Native.Static`, its entry points renamed, for
     NativeAOT. Its bindings' C# goes into the plugin's runtime assembly,
     `<Name>.dll`.
   - The module toolkit (`CrucibleModule.json`) lists them
     (`OfficialModules`). The shipping preset's toolkit lists its own.
   - A project using the plugin loads its module first. Run Standalone
     passes it, a JIT package copies it and lists it in `Modules.txt`,
     and a NativeAOT package links the static library.

## How it works

- **The plugin** (`plugins/Tilemaps`):
  - `Native/`: `Tilemap.h` and `TilemapFile.h` (namespace
    `crucible::tilemaps`), `TilemapDrawing.cpp` (the run source and its
    loads), `TilemapCollision.cpp` (the outline source), and `Tilemaps.cpp`
    (the entry points).
  - `Runtime/Tilemaps.csproj`: `Tilemaps.dll`, holding the components'
    C# halves (`Crucible.Tilemaps.Tilemap`, `TilemapLayers`) and the
    bindings.
  - `Tilemaps.Editor.dll`: the importers and the editor tools.
- **Old scenes read.**
  - `[FormerlyNamed]` now also goes on a component type, and
    `SavedComponents` finds it by its old name.
  - It also goes on an enum value, through a new bindgen hint,
    `CRUCIBLE_HINT_FORMERLY`. The serializer generator reads the old
    names, so `"Shape": "Tilemap"` reads as `Outlines`.
  - Saving writes the new names.
- **In the editor:**
  - The official plugins' runtime assemblies load once at start, with
    their editor assemblies. A game's context shares them.
  - Official modules load in place and once per process.
  - One left loaded by another project doesn't ask for a restart.
- **The preview, thumbnails, and reloads:**
  - `editor.Assets.AddPreview(kind, fill)` puts what shows an asset of a
    kind in the preview's world, as an `AssetPreview` (the root and its
    bounds). Thumbnails render those kinds.
  - `editor.Assets.Reimported` tells extensions an asset was imported
    again. The plugin reloads that map's tiles.
- **A text asset with no importer** (the plugin left out) is still kept by
  its own ID, with no sidecar written beside it.

## Consequences

- **A shipped game doesn't pay for plugins in speed** (the owner's goal,
  2026-12-01): plugins strip a game's size and surface area, not its
  speed. Hooks are per frame or per batch, never per entity per frame.
  Kept measured as more moves out of the core (open items, "Measure as
  more moves into plugins").

- The core no longer names tilemaps. Other plugins can draw sprite-like
  things and give colliders loops the same way.
- A project using any official plugin with a runtime assembly gets a game
  assembly built, even with no code of its own, as a project with a
  compiled plugin does.
- Not yet:
  - source plugins' importers (built with the game, after the database
    opens);
  - a plugin's own render passes, for things the sprite shader can't draw;
  - removing a load starter when a module stops.
- The checks:
  - The native sprite and collision tests link the plugin's static module.
  - `Tilemaps.Tests` holds the importers' tests, and reads a scene saved
    with the engine's names.
  - `PluginChecks` checks that a project leaving the official plugins out
    has no Tilemaps module.
  - The package checks' `Data/Modules.txt` and AOT links carry
    `Tilemaps.Native`.
