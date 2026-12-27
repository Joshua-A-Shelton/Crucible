# 0194 — Imports off the frame's thread

**Status:** Accepted (2026-12-26). The window, where it shows, its look, and
the `ProgressBar` control are the owner's.

## Context

Opening a project for the first time imported its assets inside one frame.
Sponza's 70 took about 20 seconds, with the window frozen all the while and
nothing to say why.

## Decision

1. **What needs importing is imported first, on a thread of its own**, in an
   `AssetDatabase` only that thread uses. The project then opens, or its
   assets refresh, as before, and finds everything up to date. Nothing of the
   editor's is shared with the thread but the project's files.
2. **A window tells how it goes**, once it has taken half a second: "Importing
   assets", a bar, "41 of 70" (the file it's at), and that file's path. It's
   modal, in the middle, and Escape doesn't close it. What's behind it fades to half,
   over the page's own solid color.
3. **No button to stop it.** Closing the editor finishes the file it's at and
   quits; the rest are imported next time.
4. **What was there stays** (the start screen, or the project before) until
   the new project's assets are ready.
5. **It covers** opening and making projects and mod projects, files changed
   outside the editor, files dropped in, Refresh, Reimport, and applying
   import settings. What the editor's own tools import (a rename, a painted
   map) still happens at once, as what follows needs the result, and so does
   everything under `--build`.
6. **Only one writes at a time.** The editor importing something at once
   first stops the thread after its file, then imports the rest itself.
7. **A control for the bar, in the engine's UI**: `ProgressBar`, whose `Value`
   goes from 0 to 1. The empty part is the theme's `edge`, the filled part,
   `ProgressFill`, its `accent`.

## Consequences

- Opening a project whose assets are up to date waits for the thread, at most
  half a second, before the next frame, so it opens as directly as before.
- If the editor needs assets at once during a long import, it still freezes
  until they're done (6).
- Headless, imports stay in the frame, as the checks expect;
  `launcher.jit.importing` turns the thread on.
