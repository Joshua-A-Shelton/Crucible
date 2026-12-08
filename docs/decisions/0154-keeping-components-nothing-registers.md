# 0154 — Keeping components nothing registers

**Status:** Accepted (2026-12-03); review findings, order 3, moved first
by the owner as step A of moving 3D physics into an official plugin.
Built 2026-12-03; tried by hand by the owner. Names settled as built
(2026-12-08; docs/naming.md).

## Context

A scene or prefab can name a component nothing in this run registers: its
plugin turned off, its game code not built, a type renamed without
`[FormerlyNamed]`. The loader left it out with a warning
(`SceneLoad.SkippedComponents`), and the next save wrote the file without
it, so its data was gone. Moving engine systems into official plugins
(3D physics next) makes this an everyday way to lose work: a project
opened with a plugin off, then saved.

## Options

- **Where they're kept:** on the entity, as a hidden component; beside the
  scene, in an editor-side table by entity ID (lost by copies and
  duplicates).
- **The Inspector:** a read-only card; a card showing the JSON; nothing.
- **A prefab instance's overrides of them:** kept too; entities only.
- **Who keeps them:** everywhere; the editor only.

## Decision

Decided by the owner (2026-12-03): on the entity, a read-only card,
overrides kept too, the editor only. Names approved as drafted, with the
changes made while building listed below.

1. **Kept on the entity.** `UnregisteredComponents` (internal, in
   `Crucible.Scenes`) holds each by its saved name as JSON. It isn't
   saved as itself: the writer writes each under its own name, in name
   order with the registered ones, so a file loaded and saved comes back
   the same.
2. **An instance's are values, as a registered component's.** Loading
   merges an override into the prefab's value (or adds it, or removes it);
   saving writes the difference from the prefab, the prefab's own
   unregistered components read in the scratch world it already compares
   against. A plain entity's are written whole.
3. **The editor only.** `Scene.KeepUnregistered` (internal, process-wide)
   is turned on when the editor's shell starts. A game leaves them out as
   before, naming them in `SkippedComponents`. Every path the editor loads
   through keeps them: opening, undo and redo, duplicate, copy and paste,
   prefab tabs, Play's snapshot.
4. **The Inspector shows each as a card:** its saved name, "Not
   registered: kept as it is", **Remove**, and **Turn On *plugin*** when an
   official plugin the project doesn't use defines it (as ticking it in
   the Plugins window and OK would, ADR 0153). Remove is an undo step, as
   Remove Component is: edits go through the same `ComponentEdit`.
5. **The Log** says "kept unregistered …" where it said "skipped …".

## How it works

- **Changed while building**, approved here with the rest:
  - `Scene.KeepUnregistered`, a switch the editor turns on, replaces the
    drafted `keepUnregistered` parameter: the editor loads scenes in a
    dozen places (undo, duplicate, prefab scratch worlds), and a missed
    one would lose data quietly.
  - `UnregisteredComponents` holds one dictionary, `Components`, not the
    drafted `Overrides` and `Removed`: with an instance's values merged,
    the diff that saves registered components saves these too.
  - Added: `Shell.OfficialPluginDefining(component)` and
    `TurnOnOfficialPlugin(plugin)`, `InspectorPanel.Unregistered`.
- `SceneIds.Read` and `Write` (the editor's component edits) fall back to
  the kept values, so Remove, undo, and redo need nothing new.

## Consequences

- A plugin turned off loses nothing it left in scenes and prefabs, unless
  the user chooses to strip it (ADR 0153) or removes a card.
- **Entity references inside a kept component aren't remapped:** they're
  written as they were read. A duplicate's copy, or one inside a prefab
  instance, may point at the original's entity. Read again once the
  plugin is on, the reference is checked like any other.
- A plugin turned off in the middle of a session keeps its components
  registered until the editor restarts (its runtime assembly stays
  loaded, ADR 0123), so they load as real components then: nothing is
  lost either way.
- Tests: `AComponentNothingRegistersIsKeptAndWrittenBack`,
  `AnInstancesUnregisteredOverridesAreKept`, `AGameLeavesThemOut`, and
  `launcher.jit.unregistered` (`UnregisteredChecks`, 12 checks, the
  Inspector saved as unregistered.png).
