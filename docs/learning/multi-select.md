# Multi-select

How the editor works on several entities at once (ADR 0149).

## One of them is active

A selection is a list in the order you picked, and the last one picked is
the *active* one. Anything that can only work on one entity (renaming,
opening in an editor, an extension written before multi-select) works on
the active one, so nothing that worked before breaks.

## Clicks that add

The Hierarchy follows file managers: Ctrl+click adds or removes one row,
Shift+click selects every row from the last one you clicked. Pressing a
row that's already among several doesn't throw the others away at once,
because you might be about to drag them all; if you let go without
dragging, it selects just that row.

In the viewport, Ctrl+click adds or removes what's under the pointer, and
dragging from empty space draws a box. The box selects what a click could
pick (the top-level entities) whose position falls inside it.

## Doing things to several

Delete, Duplicate, Copy and Paste work on all of them, and each is one
step to undo. If you select a parent and its child, the child goes with
the parent rather than being copied twice.

## Where the handles go

With several selected, the move, rotate, and scale handles need a pivot.
**Center** puts it in the middle of them; **Active** puts it on the active
one. Moving moves them all by the same amount. Rotating swings each around
the pivot, like planets around a sun, and scaling spreads them out from it
as well as growing each.

## Editing fields across several

The Inspector shows only the components every selected entity has. Where
their values differ, the field shows "—". Typing a value sets it on all of
them, but only the part you changed: change a position's Y and each keeps
its own X and Z. That's done by comparing the value before and after your
edit and applying just the difference to each entity's own value.

## Outlining many

The renderer used to outline up to 16 entities, passed in a short list.
Now it gets one bit per entity in a buffer, so any number can be
outlined, and checking whether a pixel's entity is selected is a single
lookup.
