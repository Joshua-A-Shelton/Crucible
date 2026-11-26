# Context menus

What makes a right-click menu feel right, and how the Hierarchy's and the
viewport's were rebuilt (ADR 0136).

## The menu is about what you clicked

A right-click asks "what can I do with *this*?" So the menu depends on
what's under the pointer:

- **On something:** actions on it. Opening the menu also selects it, so
  the commands, which act on the selection, act on what you clicked.
- **On empty space:** things to make, and things about the whole list
  (expand, collapse, paste).

One menu for both, showing everything everywhere, makes you hunt.

## Same thing, same menu

An entity is the same whether you right-click its row in the Hierarchy or
the entity itself in the viewport. Building every menu from one function
keeps them identical, including the Edit menu's Create, so learning one
teaches all of them.

## Order and groups

Menus read top to bottom, with separators between groups:

1. making (Create),
2. moving things in and out (Cut, Copy, Paste),
3. changing the thing itself (Duplicate, Rename, Delete),
4. everything else about it (Add Component, Frame, Show Prefab),
5. opening it elsewhere.

The most common and least destructive come first. Delete sits with its
siblings, not alone at the bottom where it's hit by habit.

## Copy and paste as text

Entities go on the system clipboard as the same text a scene file holds,
with a first line saying what it is. So they paste into another scene,
or into another editor window. A text field still takes Ctrl+C first, so
copying a word copies the word. Pasting gives everything new IDs: the
copy is a new thing, not the same one twice.

## A click versus a drag

In the viewport the right button already looks around. A press that
moves is a look; a press that comes back up where it went down is a
click, and only that opens the menu. A few pixels of slack absorb a
shaky hand.

## Try it

1. Right-click a row: its menu, the row selected.
2. Right-click below the rows: Create, Paste, Expand All, Collapse All.
3. Copy a house, open another scene, Paste: it's there, with its
   children.
4. Right-click the house in the viewport: the same menu.
