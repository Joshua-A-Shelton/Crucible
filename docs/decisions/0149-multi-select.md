# 0149 — Multi-select

**Status:** Accepted (2026-12-02); the review's findings, order 4:
multi-select. Built 2026-12-02; tried by the owner. Names settled by the
owner 2026-12-02 (docs/naming.md).

## Context

The editor selected one entity at a time (ADR 0067): moving, deleting,
duplicating, or editing a field across several meant doing each by hand
(findings, Editor). The renderer outlined at most 16 entities.

## Options

- **Selecting:** Ctrl, Shift, and a box; or Ctrl and Shift only.
- **Where handles act from:** a Center/Active toggle; always the center;
  always the active entity.
- **The Inspector with several:** shared components with mixed values; or
  only the active entity.
- **Extensions using `Selection.Selected`:** it stays, as the active one;
  or it changes meaning.

## Decision

Decided by the owner (2026-12-02): every first option.

1. **The selection** (`Selection`): any number of entities in the order
   picked (`All`, `Count`, `Contains`, `Add`, `Remove`, `Toggle`, `Set`,
   `Clear`); the active one is the last. `Selected` stays as the active
   one, and setting it selects that one alone, so extensions' code that
   works on one entity keeps working.
2. **The Hierarchy:** Ctrl+click adds or takes out a row; Shift+click
   selects the rows from the last one clicked (Ctrl+Shift adds them);
   Shift with the arrows goes on from there, Ctrl with them moves focus
   alone. A press on one of several selected keeps them all, so they can
   be dragged; released without moving, it selects just that one.
   Dragging moves them all, in the Hierarchy's order, as one step to undo
   (`TreeView.MultiSelect`, `SelectedNodes`, `SetSelection`).
3. **The viewport:** with Move, Rotate, or Scale, a click selects what's
   under it, Ctrl+click adds or takes it out, and a drag from off the
   handles draws a box that selects every top-level entity whose place is
   inside it (Ctrl adds). As built, the box goes by places, not by what's
   drawn: a click picks the topmost entity above what's drawn, and the box
   picks the same entities, by where they are. Escape clears.
4. **Commands on all:** Delete, Duplicate, Cut, Copy, Paste, and Move to
   Top Level act on every selected entity, leaving out any inside another
   selected (it goes with that one), each one undo step and one change for
   extensions (ADR 0122). The clipboard holds each entity after its own
   header line. Edit > Select All (Ctrl+A) selects the top-level entities.
   A row's menu on one of several selected acts on them all.
5. **The handles** (`PivotMode`, `Shell.Pivot`, kept in
   `EditorSettings.Pivot`; a toolbar toggle beside World/Local): Center,
   the default, puts them in the middle of the selected entities' places,
   turned as the active one is; Active puts them on the active one. Moving
   moves all by as much; rotating and scaling turn and grow each about the
   pivot, from where each was when the drag started. With one selected,
   nothing changes.
6. **The Inspector:** the components every selected entity has. A field
   whose values differ shows "—" (a number, a drop-down, text; a toggle
   shows off; a vector's numbers each). An edit sets what changed in each
   entity, keeping the rest of each one's value: a vector's one number,
   one angle of a rotation, a list's added item. Add Component adds to
   each that hasn't it; Remove Component removes from all; each one undo
   step. A prefab's overrides, and custom inspectors, show with one
   selected only.
7. **Outlines:** any number of entities, by a bit per entity in a buffer
   the outline step reads, instead of a list of 16.

## Consequences

- Undo in a group merges an entity's edits past other entities' (an
  `UndoStep` can say it's independent of a later one), so a drag of many
  entities keeps one step each, not one each a frame.
- Not yet: a box that picks by what's drawn (children, parts of a prefab),
  selecting assets several at a time, and custom inspectors with several.
- The checks: `SelectionTests` (order, the active one, toggling, an edit
  patched onto each value); `TreeViewTests` (Ctrl, Shift, a drag of
  several, the arrows); the native outline test (many outlined);
  `launcher.jit.multi-select` (`MultiSelectChecks`): the Hierarchy's
  clicks and marks, Select All, Delete, Duplicate, Copy and Paste on
  several in one step, the handles' Center and Active, the Inspector's
  shared components, "—", an edit to all, Add Component, a box in the
  viewport, several rows dragged at once.
