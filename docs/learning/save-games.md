# Save games

What a save game should keep, and how Crucible saves only the game's state
and loads it back over its scenes (ADR 0142).

## Save the changes, not the world

A save could hold every entity, which is simple. But then a game update
that fixes a misplaced tree or a typo in a sign never reaches anyone's
saves, and the file grows with the whole world.

So a save keeps only what play changes: the game's state (its services:
party, quests, flags) and the entities it marks `Saved` (a chest that's
open, the hero where they stood). Loading opens the scenes as the game
now ships them, then puts the saved changes back on top. A chest picked up
is saved as gone.

## Finding the same entity again

Every entity a scene makes has a scene ID that stays the same across
loads. A save names its entities by those IDs, so loading finds the chest
in the freshly opened scene and gives it its saved components. Entities
made during play get a scene ID when first saved. References between
entities (a coin's owner) are written as scene IDs too, and turned back
into entities on load.

## Writing without losing anything

A save is captured quickly on the main thread, then compressed and
written in the background so play doesn't hitch. It's written beside the
old one and swapped in at the end, keeping the old one as `.bak`. A crash
while writing never leaves half a save.

## Surviving game updates

Data changes shape as a game grows:

- a renamed field or type: `[FormerlyNamed]`;
- a changed type: its own version and `Migrate`;
- a change across types (a service split in two): the game's own
  `SaveMigration`, which gets the whole save as JSON first.

If a newer save meets an older game, it's refused. Data the game no longer
understands (a plugin taken out) is kept and written back, so nothing is
lost if it comes back.

## Readable when it matters

Saves are JSON, compressed, after a small header a load menu reads alone
(the summary, play time, when). Tools > Unpack Save… turns any save into
readable JSON beside it, for when a player's save does something odd.

## Try it

1. In a game's system: `SaveGames.Save("slot1", "Chapter 1")`, and later
   `SaveGames.Load("slot1")`.
2. Mark something in a scene with the Saved component, change it while
   playing, save, change it again, and load.
3. Unpack the save from the project's `Cache/Saves` and read it.
