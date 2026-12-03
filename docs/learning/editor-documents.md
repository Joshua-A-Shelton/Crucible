# Editor documents

How the editor edits more than one thing at a time (ADR 0151).

## One editor, several things

Most of the editor (the Hierarchy, the Inspector, the move and rotate
handles, Undo, Delete, Duplicate) was written to work on "the scene". A
prefab opened in its own tab is a second thing to edit, with its own
entities. Rather than give the tab a second Hierarchy and Inspector, the
editor has *documents*: a document is a world, what's selected in it, and
its undo history. The open scene is one; the Prefab tab holds another.

One document is *in front*. Every panel and command asks the editor for
"the world", "the selection", and "the history", and gets the front
document's. So switching documents switches everything at once, and none
of those panels had to change to support prefabs. An extension's panel
works the same way for free.

## Which one is in front

The tab you last clicked in. Pressing in the scene's Viewport, or
clicking its tab, brings the scene forward; pressing in the Prefab tab's
view, or clicking that tab, brings the prefab forward. A tab's header
doesn't take the keyboard focus, so the editor watches for a tab coming
forward as well as for focus moving. Clicking in the Hierarchy or Inspector doesn't change it, as
they show whichever is in front. Opening a Prefab tab brings it forward,
and closing it brings the scene back.

Each document keeps its own selection and undo history, so switching back
and forth loses neither: undo in the Prefab tab undoes your prefab edits,
not the scene's.

## Views of the other document

The scene's Viewport stays visible while the prefab is in front, but it
doesn't draw the prefab's selection or handles: those belong to views of
the document in front. Press in it and the scene comes forward.

## While the game plays

A prefab can't be changed while the game runs: saving it would reload the
scene the game is running in. Rather than check every way of changing it,
the editor simply won't bring it to the front while playing, and says so.
You can still look at it. It remembers you asked, though: press Stop and
the prefab comes back to the front.

## A pitfall: saving gave the lights IDs

Saving a file gives every entity it writes a scene ID if it doesn't have
one. It used to do that for *every* entity in the world, which never
mattered for a scene. The Prefab tab's world also holds the preview's
two lights, so the first save made them look like top-level entities, and
every later save was refused ("needs one entity at the top"). Now only
what's written gets an ID.
