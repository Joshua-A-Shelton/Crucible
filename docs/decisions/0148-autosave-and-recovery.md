# 0148 — Autosave and recovery

**Status:** Accepted (2026-12-02); the review's findings, order 3:
autosave and recovery. Built 2026-12-02; tried by the owner (the editor
killed during Play, then restored). Names settled by the owner 2026-12-02
(docs/naming.md).

## Context

Play runs the game's code in the editor's own process, so a native crash
in Play takes the editor down, and every scene edit since the last save
is lost (findings, Editor). The open scene is the editor's only unsaved
work: asset editors write their files as they edit (ADR 0135).

## Options

- **Where:** a recovery copy in the Cache; or into the scene file itself.
- **When:** before Play, and after edits settle; only before Play; on a
  timer.
- **Recovery:** asked when the scene or project opens; restored
  automatically.

## Decision

Decided by the owner (2026-12-02): every first option.

1. **A recovery copy, never the scene's file** (`SceneRecovery`): the
   scene as Save would write it, `Cache/Recovery/<scene ID>.crscene`, and
   `<scene ID>.crrecovery` beside it (JSON: the scene's file, relative to
   the project, none if never saved; its name; when, UTC). A scene's ID
   names its copy, saved or not (as built: the draft named an unsaved one
   `Untitled-<n>`, but every scene has an ID from the start).
2. **When:** just before Play starts (from the snapshot Play takes), and
   `SettleSeconds` (2 s) after editing stops, no more often than
   `MinimumInterval` (30 s); only with unsaved changes, never during Play
   (the world is the game's then). The Log says so once per run of
   unsaved edits: "Kept unsaved changes to Level.crscene for recovery".
3. **Recovery:** opening a project offers its newest copy; opening a
   scene offers its own. "Restore unsaved changes to Level.crscene from
   14:32?" Restore opens the scene with the copy's content, as unsaved
   changes (`UndoHistory.MarkUnsaved`), so saving is still the person's
   choice; Discard removes it; Not Now keeps it, to be asked again. A copy
   older than its scene's file (saved since) isn't offered: it's removed,
   saying so.
4. **Gone when nothing's to recover:** on Save, on Don't Save, and on a
   clean quit (the open scene's).

## Consequences

- A crash in Play loses nothing; a crash while editing loses at most the
  last couple of seconds, or 30 s of continuous editing.
- Not yet: Play out of the editor's process, which would keep the editor
  up when the game crashes.
- The checks: `SceneRecoveryTests` (copies kept by ID, found again,
  replaced, a damaged one left out, stale once saved after, discarded);
  `launcher.jit.recovery` (`RecoveryChecks`): nothing offered with no
  copy; Play keeping the scene first, its file untouched; an imitated
  crash and restart offering the copy, and Restore bringing back the
  added entity as unsaved changes; an edit kept once editing stops (the
  interval shortened); Discard; a stale copy removed; Don't Save removing
  it.
