# 0182 — Asset info

**Status:** Accepted (2026-12-22, built 2026-12-22); a finding of the
engine review, brought before the turn-based RPG by the owner.

## Context

Editor code couldn't ask an asset about itself: the Walker's Character
workspace measured a clip's length by setting its time past the end. The
imported files hold the answers, but reading them means knowing their
layout.

## Decision

Three methods on `AssetDatabase`, which editor code reaches as
`editor.Assets.Database`, named as its `KindOf` and `BoneNamesOf` are:

- `LengthOf(asset)`: an animation clip's, sprite clip's, or sound's
  seconds.
- `BoundsOf(asset)`: a model's smallest and largest corners.
- `PixelSizeOf(asset)`: a texture's imported width and height.

Each answers at once from the imported file, without the GPU or the
runtime's loading, and null for another kind of asset or one not imported.
Answers are kept by the imported file's path, which a new import changes.

**Bounds are what the model's prefab shows:** each mesh's box where the
nodes place it, without bones and what hangs below them, a skinned mesh in
its bind pose. They're boxes around boxes: reading every vertex would be
tighter for turned parts, and slow.

## Not chosen

- One method returning everything known about an asset: a type with mostly
  empty fields, and every new fact changes it.
- Triangle and frame counts, sample rates, formats: when a tool needs them.
- The same in games: they'd ask the runtime's loaded assets, a separate
  API.

## Consequences

- `ImportedFacts` reads the files; the editor's previews ask it for a
  sprite's size, and the Walker's Character workspace a clip's length.
- The importers' tests check each answer against known files, after a
  reimport too.
