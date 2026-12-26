# 0184 — Searching the Hierarchy

**Status:** Accepted and built (2026-12-23). The owner asked for it on
opening ForestBench, whose scene is a flat list of 1,100 trees and rocks
with a `Wind` somewhere among them, and chose both answers below.

## Decision

A search field above the tree. While there's text in it:

- **The tree is trimmed, not flattened.** Matches stay under their parents,
  opened, and parents that don't match are quieter. A flat list was the
  other choice: shorter, but it says nothing of where a match lives, and
  its rows couldn't be reordered.
- **It matches names and components:** the label the row shows, or any
  component's name, as written or as the Inspector shows it
  ("DirectionalLight", "Directional Light"). A sun named Sun is found by
  "light". What every entity has (its transform, its name) doesn't count,
  or "transform" would find everything. A prefix for components (`t:light`)
  was turned down: it has to be known about.

What follows from hiding rows:

- **Select All selects the matches,** and not the parents holding them.
  Selecting the scene's top level, as it does otherwise, then deleting,
  would take what's out of sight.
- **Folds are put back as they were** when the search is cleared. While it
  lasts it has its own, so opening a match's parents changes nothing.
- **Clearing it shows the selection where it lives,** so finding something
  is also a way to get to it.
- Renaming an entity that's hidden clears it, and so does opening another
  scene.
- Enter goes to the first match, Down into the tree, Escape clears.

## Later, if wanted

A shortcut to the field, the matched text marked in its row, and the same
field over the asset browser.

## Settled afterwards (2026-12-25)

The owner went through what was built without asking. Changed, and built the
same day: a component's name matches whatever the component (transforms and names
aren't left out), and renaming an entity the search hides does nothing: the
search stays. Kept: Select All takes only the matches, folds are put back, and
the texts.
