# Reopening the last scene

When you start the editor on a project, it opens the scene you had open
last time (ADR 0152). This note is about where that's remembered and why.

## Yours, not the project's

Which scene you were working on is a fact about *you*, not about the
project. If it were written into the `.crproject`, everyone sharing the
project would open your scene, and the project file would change every
time you switched scenes: noise in version control. So it lives in your
editor settings (`editor.json`, beside your recent projects and window
layout), one entry per project.

The entry is the scene's path *under Assets* (`Scenes/Village.crscene`),
not its full path, so it still makes sense if the project folder moves.

## When it's recorded

Whenever a scene with a file becomes the open one: you open it, Save As,
save a new scene for the first time, restore one from recovery, or rename
its file. A brand-new scene you never saved doesn't count: next time you
get the last scene that actually exists on disk. It's written straight
away, so even a crash keeps it.

## When it's reopened

When *you* open the project: starting the editor on it, File > Open
Project…, or the Recent list. The editor's own checks open projects
without it, since they open the scene they test themselves. A scene
deleted since then opens nothing; the Log says it's gone.

If the scene has a crash-recovery copy, you're asked about it as usual.
