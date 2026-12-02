# Autosave

How the editor keeps unsaved work safe through a crash without touching
your files (ADR 0148).

## Why the editor can crash

Play runs the game's code inside the editor's own process. That's what
makes Play instant and hot reload possible, but it means a crash in the
game's C++ takes the editor with it. Everything since the last save would
be lost.

## Not into your file

The obvious autosave writes the scene file every few seconds. But then
every half-finished edit lands in the file you commit to source control,
and a broken autosave could damage the one copy you have. So the editor
writes a separate recovery copy into the project's Cache instead. Your
file changes only when you save, as before.

## When to write

Writing too often wastes work; too rarely loses it. Two moments matter:

- **Just before Play**, because that's where crashes happen. Play already
  takes a snapshot of the scene to restore when it stops, so the copy is
  that snapshot.
- **A couple of seconds after you stop editing**, so a crash while editing
  costs little, but no more than once every 30 seconds, so a long drag
  doesn't write constantly.

## Getting it back

After a crash, opening the project or the scene asks whether to restore
the unsaved changes, showing when they were kept. Restoring opens them as
unsaved changes, with the usual asterisk, so you still decide whether to
save. If you've saved the scene since (perhaps on another machine), the
copy is older than the file and is quietly removed instead.

When there's nothing to recover (you saved, chose Don't Save, or quit
normally), the copy is deleted, so only a crash leaves one behind.
