# Renaming and deleting assets

How the Assets panel renames and deletes files and folders (ADR 0071).

## Renaming

Press F2 on a tile, or pick Rename from its menu, and its name becomes a
text field. The part before the extension is selected, so typing replaces
just that: `Grass.png` becomes `Turf.png` by typing "Turf". Enter keeps
the new name, Escape keeps the old one.

Renaming a file changes its path, but not its *ID*. Every asset has an
ID, kept beside it in a small sidecar file (`Grass.png.crmeta`), and
scenes and prefabs refer to assets by ID, not by path. So the editor
moves the sidecar along with the file, and everything that used the
texture still finds it. Rename a file in your file manager and leave the
sidecar behind, and the editor would see a new asset and a missing one.

The extension can't change: it decides how the file is imported, so a
`.png` renamed to `.jpg` wouldn't be the same asset any more.

If you rename the folder holding the scene you have open, the editor
follows it, so Save still writes to the right place.

Folders rename the same way, from their tile or from their row in the
folder tree on the left (right-click, or F2 on a selected row).

## New folders

Right-click a folder's tile or row, or the empty space next to the tiles,
and pick Create > Folder. The editor makes "New Folder" straight away and
opens its name for typing, so the usual case, making a folder and naming
it, is one action. Making it first, rather than asking for a name in a
dialog, means the folder is already there when you press Escape: you get
"New Folder", and can rename it later.

One detail behind the scenes: making a folder tells the panel its
contents changed, and the panel rebuilds its tiles on the next frame. A
rebuilt tile is a new tile, so the name field you're typing into would
vanish. The panel waits while a name is being typed.

## Deleting

Press Delete on a tile, or pick Delete from its menu, and the file goes at
once, with no "are you sure?". Instead, the delete is an undo step: it
keeps the deleted bytes in memory, sidecars included, and Ctrl+Z writes
them back exactly as they were, IDs and all. A prompt you answer without
reading protects nothing; an undo you can reach for afterwards does.

A folder deletes with everything in it, and comes back the same way.

## Which Delete?

The scene has its own Delete (and F2) for the selected entities. When a
tile has focus, those keys are the tile's: the key goes to the focused
element first, which handles it, so the scene never sees it.
