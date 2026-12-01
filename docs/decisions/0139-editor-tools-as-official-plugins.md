# 0139 — Editor tools as official plugins

**Status:** Accepted (2026-11-30, built 2026-11-30); step C of the owner's
fourth addition (milestones), tried by hand by the owner. Names settled by
the owner as drafted (2026-11-30; docs/naming.md).

## Context

ADR 0123 made the Tilemaps editor an official plugin, and ADR 0138 moved
its runtime in with it. Three more editor tools were built into the
editor itself, and a game can do without each of them:

- **The Sprite Sheet Editor** (ADR 0107). The editor opened it from three
  places: the Inspector's "Edit Sprite Sheet…" button, a texture becoming
  a sprite, and a single pixel-art image dropped in.
- **Chain editing** (ADR 0095, 0121). The editor held the Edit Points
  tool and its handles. It also put an Edit Points button in Collider2D's
  Inspector and Create > Chain in the Assets panel. Its Delete command
  asked chain editing first.
- **The 2D light gizmos** (ADR 0113). The transform tools drew the
  selected light's range and cone.

## Options

- **Drawing over the viewports:**
  - component gizmos, drawn while the selected entity has a component;
  - viewport overlays, drawn every frame;
  - both.
- **The lights plugin:**
  - the gizmos only;
  - the gizmos and Create > 2D > Lights.
- **Create > Chain:**
  - with chain editing;
  - left in the core.
- **The Sprite Sheet Editor's ways in:**
  - opener buttons in the Inspector, plus an event when settings are
    applied;
  - opener buttons only.

## Decision

Decided by the owner (2026-11-30): component gizmos, the gizmos only,
Create > Chain with chain editing, and opener buttons plus an event. The
names were approved as drafted.

1. **Three official plugins, editor assemblies only:**
   - `SpriteSheets` (`plugins/SpriteSheets`, `SpriteSheets.Editor.dll`):
     the Sprite Sheet Editor.
   - `Chains` (`plugins/Chains`, `Chains.Editor.dll`): Edit Points, its
     handles, Collider2D's button, and Create > Chain.
   - `Lights2D` (`plugins/Lights2D`, `Lights2D.Editor.dll`): the gizmos.

   The Chain collider, its importer, sprite animation, and the 2D lights
   stay in the engine. Making 2D lights stays in the editor.
2. **Gizmos:** `editor.Scene.AddGizmo<T>(draw)`.
   - `draw(entity, view, canvas)` runs over every viewport showing the
     scene, whatever tool is on, while the selected entity has `T`.
   - Gizmos draw under the tool's own overlay. A view of an extension's
     own world shows none.
3. **Settings applied:** `editor.Assets.SettingsApplied` gives the asset
   and the settings it had before (null for none).
   - It's raised for the person's own applies (the Inspector, a menu) and
     for a dropped image given its first settings.
   - It isn't raised for an extension's own `ApplySettings`.
   - SpriteSheets opens a texture that becomes a sprite.
4. **Opener buttons:** the Inspector shows "Open in …" for each editor
   that opens the selected asset. This replaces "Edit Sprite Sheet…".

## How it works

- **Found while building**, approved here with the rest:
  - `ToolView.SelectAt(at)` selects what's under a point, as a click with
    Move does. Edit Points uses it.
  - `ViewportTool.Delete()` lets Edit > Delete go to the active tool first
    (a chain's selected point). It replaces the core asking chain editing.
  - `IconButton` is public, for the Sprite Sheet Editor's rows.
- Edit Points hands the Viewport back to Move when editing stops (the
  selection moved on, or the collider changed).
- Create > Chain writes through `editor.Assets.WriteText`, so making a
  chain is now an undo step.
- **The checks moved into each plugin's checks assembly**
  (`<Name>.Editor.Checks.dll`, `OfficialPluginChecks`):
  - `SpriteSheetChecks` and `ChainHandleChecks`;
  - `Lights2DChecks`, which is new, with its own CTest
    (`launcher.jit.lights-2d-gizmos`). It takes over the cone image from
    `Light2DChecks`.
- `AssetChecks.LeaveOutLocalCode` and `OpenCopy` can keep named official
  plugins: each plugin's own checks keep it, and so do OpenWithChecks
  (SpriteSheets) and ViewportToolChecks (Chains).

## Consequences

- A project can leave out any of the three. It keeps its sprites, chains,
  and lights, but loses the tool that edits them.
- Other plugins get gizmos, an event to follow applied settings, and
  their asset editors listed in the Inspector.
- A drop of several pixel-art images still opens nothing, as before.
