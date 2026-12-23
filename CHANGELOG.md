# Changelog

What changes for games, plugins, and mods made with Crucible: the public
engine and editor APIs, file formats, and anything an existing project has
to change or will notice. Everything may change until 1.0, and every such
change is listed here (ADR 0117).

It starts on 2026-12-22. Earlier changes are in `docs/decisions/`.

## Unreleased

### Added

- Editor code can ask an asset about itself: `AssetDatabase.LengthOf`
  (animation clips, sprite clips, sounds), `BoundsOf` (models), and
  `PixelSizeOf` (textures) (ADR 0182).

### Fixed

- Builds without a GPU (`--no-gpu`, remote builds) find the engine's
  shader library, so plugins' shaders import on a fresh project (ADRs 0146,
  0181).
