# Components nothing registers

What happens to data whose code isn't there, and why the editor keeps it
(ADR 0154).

## Data outlives its code

A scene file stores each component under its type's name, with its fields
as JSON. To read one, the engine looks the name up among the components
registered in this run. When a plugin is turned off, or a game's code
isn't built, or a type is renamed, the lookup fails. The data is still in
the file; nothing in the program knows what it means.

## Skipping isn't safe in an editor

A game that meets such a component can only leave it out: it can't run
code it doesn't have. An editor that does the same has a trap in it. It
loads the scene without the component, the user moves something and
saves, and the file is written from what was loaded. The component is
gone, though nobody chose to delete it.

So the editor keeps what it can't read. Each unknown component rides on
its entity as plain JSON and is written back under its own name. Turning
the plugin back on brings the data back, because it never left the file.

## Treat it like any other value

The kept JSON behaves as much like a real component as it can. Copying or
duplicating an entity copies it. Undo restores it. In a prefab instance
it's merged with the prefab's value and saved as the difference, exactly
as a registered component is, so an instance's override survives too.

What it can't do is be understood. The Inspector shows a card with the
name and a Remove button, not fields to edit, and references to other
entities inside it stay as they were written rather than following a
copy. When an official plugin defines the component, the card offers to
turn that plugin on.

## Try it

1. Add a made-up component to a scene file by hand:
   `"Game.Gone": { "X": 1 }` in an entity's `Components`.
2. Open the scene: the Log says "kept unregistered Game.Gone", and the
   Inspector shows its card.
3. Save, and look at the file: it's still there.
