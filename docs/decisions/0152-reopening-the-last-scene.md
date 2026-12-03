# 0152 — Reopening the last scene

**Status:** Accepted (2026-12-03); the owner's additions of 2026-12-03
(review findings, order 3). Built 2026-12-03; tried by hand by the owner.
Names settled as drafted (2026-12-03; docs/naming.md).

## Context

Restarting the editor reopened the project but never its scene: the
editor always started empty, and the scene had to be found and opened
again by hand (findings, Editor).

## Options

- **Where it's remembered:** the user's editor settings (`editor.json`),
  per project; a file in the project's Cache (lost when the Cache is
  cleared); the project file (shared with everyone using the project,
  changing as scenes are switched).

## Decision

Decided by the owner (2026-12-03): the editor settings.

1. **Remembered per project, the user's own:**
   `EditorSettings.LastScenes` maps a project file (its full path) to the
   scene open last, as its path under Assets (`"Scenes/Village.crscene"`),
   so a project moved keeps its scenes' names. `LastSceneOf` and
   `SetLastScene` read and write it.
2. **Recorded when a scene with a file becomes the open one:** opened,
   saved as, a new scene's first save, restored from recovery, or its
   file renamed. A new scene never saved leaves the record alone, so the
   last scene with a file reopens. Written to `editor.json` at once, so a
   crash keeps it.
3. **Reopened when the user opens the project:** at start without a
   scene given, Open Project…, and Recent (`Shell.ReopenLastScene`).
   `OpenProject` alone doesn't: the checks open their own scenes. The
   Log says "Reopened Scenes/Village.crscene"; a scene gone since opens
   nothing, saying "Scenes/Old.crscene, open last time, is gone".
4. **Recovery still asks:** the reopened scene offers its recovery copy,
   as opening any scene does (ADR 0148), and copies of other scenes are
   offered after it.

## Consequences

- `Shell.OpenProject` returns whether the project opened, so a failed
  open doesn't reopen the previous project's scene.
- Checked by `launcher.jit.last-scene` (`LastSceneChecks`, with a
  settings file of its own) and `SettingsKeepEachProjectsLastScene`.
