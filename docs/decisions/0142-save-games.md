# 0142 — Save games

**Status:** Accepted (2026-12-01, built 2026-12-01); the review's findings,
order 1: save games. Names settled by the owner as drafted (2026-12-01;
docs/naming.md).

## Context

ADR 0021 sketched save data: the same serializers, a versioned format of
its own, plain C# game state plus the world components a game marks as
saved, and loading across game updates. ADR 0041 made `[Serialized]`
services one JSON document of game state "which save games will build on".
None of it was built. The review made save games a priority, to decide
before there are saves to keep working (findings, Assets and scenes).
Cloud saves build on them.

## Options

- **What a save captures:** game state and marked entities; game state only;
  or the whole world.
- **Its format:** compressed JSON; plain JSON; binary of the exact layouts.
  - Tagged binary was also discussed: the big engines' choice, robust and
    fast.
- **Slots and writing:** named slots written on a job; or named slots
  written at once.
- **Versioning:** per-type plus a save version, keeping data the game no
  longer has; or per-type only.

## Decision

Decided by the owner (2026-11-30, 2026-12-01): every first option. On the
format, compressed JSON now, with a format field so tagged binary can be
added later. The names were approved as drafted.

1. **Game state and marked entities.** A save keeps:
   - the game's `[Serialized]` services;
   - the entities marked `Saved` (a tag component): their components whole,
     or, for a scene's, that it's gone;
   - entities made at run time that are marked;
   - which scenes are open.

   Loading opens those scenes as they now ship and puts the saved state over
   them, so a game update's scene fixes reach saves already made.
2. **Compressed JSON.** The file is a binary file of kind SAVE: HEAD, the
   `SaveHeader` as JSON, and DATA, the save as JSON, each compressed with
   zstd.
   - The header has the file's format version and an `Encoding`
     (`JsonZstd`), the game's save version, when the save was made, play
     time, and the game's own summary.
   - A load menu reads the header alone.
3. **Named slots, written safely.**
   - Slots are named with letters, digits, '-', '_', and spaces:
     `Saves/<slot>.crsave`.
   - A save is captured on the main thread and compressed and written on a
     job, to `.crsave.tmp`, then swapped in with the last kept as
     `.crsave.bak`.
   - A packaged game's saves are in the player's data folder,
     `<Game>/Saves`. A game run from its project, or the editor, uses the
     project's `Cache/Saves`, so saves made while developing never mix with
     a player's.
4. **Versioning:** each type's own `[Serialized(Version)]` and `Migrate`, and
   `[FormerlyNamed]`, as everywhere.
   - The game's `SaveMigration` (`Version`, `Migrate(save, fromVersion)`),
     set as `SaveGames.Migration`, runs first, on the whole save.
   - A save from a newer version is refused.
   - Services and components the game no longer has stay in the save, as
     JSON, and are written back.

## How it works

- **The API:** `SaveGames.Save(slot, summary)` and `SaveGames.Load(slot)`
  return a `SaveTask` (done, succeeded, why not). `List`, `Exists`,
  `Delete`, and `PathOf` serve a load menu. `PlaySeconds` counts while the
  game runs.
- **In the loop:** `SaveGamesSystem` runs in BeginFrame, after scenes load.
  It counts play time and moves a load on. A load:
  - is read and migrated on a job;
  - then the world's scene entities go, and the save's scenes load;
  - once they're in, the save is applied.
- **Open scenes:** `Scene.Load` gives each top-level entity a `SceneOrigin`
  (its scene, not saved in scenes). The open scenes are those of the
  entities there now.
- **Capturing:**
  - Marked entities without a scene ID get one.
  - Components are written as scenes write them, with entity references as
    scene IDs.
  - A marked scene entity that's gone is found by reading its scene file.
- **Applying:**
  - Services load, and those the game doesn't know are kept.
  - Each saved entity is found by scene ID (or made), placed under its
    parent, and given exactly its saved components.
  - Destroyed ones are destroyed with their children.
- **Tools > Unpack Save…** writes a save as readable JSON beside it, header
  and data (`SaveGames.Unpack`).

## Consequences

- Games save and load; a turn-based RPG's quests, party, and opened chests
  are services and marked entities.
- Not yet:
  - cloud saves, which sync this folder (store integration);
  - tagged binary, if loads ever need it;
  - screenshots in headers.
- The checks:
  - `SaveGameTests`: marked entities, services, what's gone, run-time
    entities and their references and parents, kept data written back, the
    game's migration, newer saves refused, and slots, listing, and deleting.
  - `PlayChecks`: a save written during Play into the project's Cache, its
    entity back after a load, and Unpack Save.
