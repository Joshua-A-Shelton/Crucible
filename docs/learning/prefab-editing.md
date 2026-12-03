# Prefab editing

How the editor makes prefabs and changes them from the scene (ADR 0150).

## A prefab and its instances

A prefab is a saved piece of a scene (a house with its door and lamp)
that you can place many times. Each placed copy is an *instance*: it
remembers which prefab it came from and saves only what it changes, its
*overrides*. Change the prefab and every instance follows, except where
an instance overrides that value.

## Making one

Right-click an entity and pick Create Prefab…, which asks where to save
it, like Save As. Or drag its row into the Assets panel: onto a folder,
or onto the tiles, where a label tells you which folder it lands in. The
editor never quietly saves into whatever folder you last browsed to: a
place you didn't choose is a place you won't look for it. The entity and
everything under it are written as a `.crprefab` file, and the entity in
the scene becomes an instance of it, so you can keep working with it as
before.

There's a subtlety with IDs. Every entity in a scene has an ID, and an
instance's entities get IDs worked out from the instance's own (so two
houses' doors never clash). Making a prefab gives the entities under it
those worked-out IDs, keeping the same entities in the world, so anything
that pointed at them still does.

## Applying

When you change an instance, the changed field is marked. Its menu now
has **Apply to Prefab**, which puts your value in the prefab file, so
every instance gets it. A component's menu has **Apply All** for the
whole component, and the instance's row has **Apply All Overrides** for
everything: changed values, added and removed components, entities you
added or deleted.

**Revert** is the other direction: throw your change away and take the
prefab's value.

## Prefabs inside prefabs

A street prefab might hold cottage prefabs, which hold a house model.
Changing a house's position in a placed street raises a question: should
the new position go in the Street (only houses in streets move) or in the
Cottage (every cottage's house moves)? So Apply offers each: "Apply to
Street", "Apply to Cottage". Applying to the Cottage also removes any
override the Street had for that value, otherwise the Street would keep
hiding it.

Hover a field's name to see where its value comes from: "Overridden in
Village" means the scene changed it; "From Street" means the Street
prefab sets it over the Cottage's.

## Deleting part of an instance

Deleting an entity inside an instance doesn't change the prefab: the
instance writes down that it removed that entity, by ID. If you change
your mind, **Restore Removed** on the instance's row brings them back.
If the prefab itself later loses the entity, the note is simply dropped.

## Unpacking

**Unpack Prefab** turns an instance back into plain entities, one level
at a time: a street unpacked becomes a plain entity holding cottage
instances, which you could unpack in turn.

## Editing a prefab on its own

Open Prefab on an instance's row, or opening a `.crprefab` in Assets,
opens the prefab in a tab of its own: just the prefab, at the origin.
While you work there, the Hierarchy and Inspector show the prefab, not
the scene (see [Editor documents](editor-documents.md)). Ctrl+S writes the
file, and every instance in the open scene picks up the change.

There's a subtlety in that last step. The scene saves each instance as
"the prefab, plus my changes". So before the prefab file changes, the
editor saves the scene as it is, measured against the old prefab; then it
writes the prefab and loads the scene again. Each instance gets the new
prefab plus only its own changes. Saving the scene *after* the prefab
changed would compare the instances' old values with the new prefab, and
record them as changes, so nothing would update.

A prefab inside the one you're editing is changed in its own tab: open it
from its row.

## Undo

Applying changes files on disk as well as the scene, so its undo step
keeps both: the prefab files and the whole scene as they were before and
after. Undoing writes the files back and loads the scene again. Loading
by ID means references between entities survive, which matters more than
the small cost of reloading a scene.
