# 0136 — The Hierarchy's menu

**Status:** Accepted (2026-11-26); the third of the owner's additions
(milestones), tried by hand by the owner. Names settled by the owner as
drafted (2026-11-26; docs/naming.md).

## Context

The owner found the Hierarchy's right-click menu inconsistent and
incomplete:

- A row and empty space showed the same list.
- Create Empty sat at the top level, and "2D" held only the three 2D
  lights; extensions' items joined by their paths.
- Nothing made a 3D camera, light, or sky.
- A row added only Rename, Duplicate, and Delete.
- There was no copy and paste, no Add Component for the entity, no way
  to frame it or to move it back to the top level, and nothing about a
  prefab instance.
- The viewport had no right-click menu at all.

## Options

**Creating:** one Create submenu; Create items at the top. **A row's
actions** (beyond Rename, Duplicate, Delete): Copy, Paste, Paste as
Child; Frame and Add Component; Move to Top Level; Show Prefab in Assets.
**Elsewhere:** empty space's Create, Paste, Expand/Collapse All; the
viewport with the same menus.

## Decision

Decided by the owner (2026-11-26): all of them.

1. **One Create submenu:**
   - Empty.
   - 3D: Camera, Directional Light, Point Light, Spot Light, Sky.
   - 2D: Sprite, Pixel Camera, and a Lights submenu (Point, Spot,
     Ambient).
   - Extensions' items, by their paths ("2D/Tilemap" joins 2D).

   The same submenu is in the Edit menu, where Create Empty was. On a row
   it makes the entity's children; elsewhere, top-level entities.
2. **A row's menu:**
   - Create.
   - Cut, Copy, Paste, Paste as Child.
   - Duplicate, Rename, Delete.
   - Add Component…, Move to Top Level (when it has a parent), Frame in
     Viewport, and Show Prefab in Assets (on an instance).
   - Its editors ("Open in …").

   Opening it selects the row's entity, so the commands act on it.
3. **Empty space's:** Create, Paste, then in the Hierarchy Expand All and
   Collapse All.
4. **The viewport's:** a right click without a drag picks what's under
   the pointer (as a click selects it) and shows its menu, or empty
   space's. A right drag still looks and flies.

## How it works

- **One place builds them** (`Shell.EntityMenu`, `EmptyMenu`,
  `CreateMenu`), so the Hierarchy, the viewport, and the Edit menu match.
  The Edit menu's Create is rebuilt as extensions add or remove their
  items.
- **The clipboard:** Copy puts the entity and what's under it on the
  system clipboard as scene text, after a header line
  (`crucible-entities/1`). The same capture undo uses, so prefab instances
  stay instances. Paste reads it back with new scene IDs:
  - just after the selection, or as its child (Paste as Child), or last at
    the top with nothing selected;
  - one undo step;
  - extensions are told of the pasted entities as of copies
    (`Duplicated`), so a pasted map gets its own file as a duplicated one
    does.

  It works between scenes and between editors. Cut is Copy, then Delete.
  Pasting inside a prefab instance is refused, as other edits there are.
- **Shortcuts:** Ctrl+X, C, V, and Ctrl+Shift+V. A focused text field
  takes them first, so copying text still copies text.
- **Commands:** `Edit.Cut`, `Edit.Copy`, `Edit.Paste`,
  `Edit.PasteAsChild`, `Hierarchy.MoveToTopLevel` (keeping its place in
  the world), `View.Frame` (the Viewport frames the selection, as F does
  in it), `Hierarchy.AddComponent` (selects, then opens the Inspector's
  picker), `Hierarchy.ShowPrefab` (the Assets panel shows the instance's
  prefab or model, selected), `Hierarchy.ExpandAll`, and
  `Hierarchy.CollapseAll`.
- **New entities** get their components' defaults (lights lit, cameras
  usable) and a transform, 3D or 2D. Each is created as one undo step and
  selected.

## Consequences

- Entities move between scenes by copy and paste.
- Making and applying prefabs from the scene stays with the review's
  prefab-editing finding.
- The checks:
  - `HierarchyChecks`: the row's and empty space's menus, Create's
    submenus, Create > 3D > Camera, Paste with new IDs and undone, Paste
    as Child, Move to Top Level, and Cut.
  - `ViewportChecks`: a right click on the house selects it and opens its
    menu.
