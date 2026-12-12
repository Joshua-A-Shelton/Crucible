# 0164 — Retiring the engine's scene upgraders

**Status:** Accepted (2026-12-11), the step ADR 0162 left for later. Tried by
the owner; names settled as built (2026-12-11; docs/naming.md). Removes what
ADRs 0138, 0156, 0157, and 0159 added to read old scenes; keeps the tools
they were built with, bar one.

## Context

Four times the engine changed a saved component and kept old scenes and
prefabs reading, rewriting them as they loaded:

- ADR 0138 moved the Tilemap components into a plugin, and gave their types
  their old names (`[FormerlyNamed("Crucible.Render2D.Tilemap")]`, and
  `TilemapLayers`'s). It added `CRUCIBLE_HINT_FORMERLY` for a native enum
  value's old name.
- ADR 0156 gave the character controller its body beside it, with an
  upgrade (`Scene.AddComponentUpgrade`) moving an old controller's size and
  layers into a capsule and a Kinematic body.
- ADR 0157 split `Collider` into one component per shape (`ColliderUpgrade`).
- ADR 0159 did both for 2D (`Collider2DUpgrade`,
  `CharacterController2DUpgrade`).

ADR 0162 then set the engine's own rule: a change rewrites the samples
once, and no upgrader reads the old form, since the samples are test
scenes and shouldn't shape the engine. It left removing the older
upgraders as a step of its own.

By now every sample but two was already in the new forms: the Crossing
and PhysicsBench Arena2D scenes still named the Tilemap components the old
way. The owner's own uncommitted scenes and prefabs used none of the old
forms.

## Decision

Decided with the owner (2026-12-11):

- **The samples re-saved** by rewriting the two scenes' old Tilemap names,
  and the scripts that make them (`make_crossing.py`, `make_bench.py`), not
  by loading and saving every file: the diff is the change and nothing
  else.
- **The engine's upgrades removed:** `ColliderUpgrade`, `Collider2DUpgrade`,
  `CharacterController2DUpgrade`, `CharacterController`'s upgrade, and
  Tilemap's two `[FormerlyNamed]`. Their tests go, and the plugins'
  self-checks that opened an old scene now open an empty one
  (`Empty.crscene`) to do the rest of their checks in.
- **The tools kept, bar one.** Renaming or reshaping a component after a
  game has shipped levels is common and painful without help, and the
  tools cost nothing until an old name is read:
  - `Scene.AddComponentUpgrade` and `ComponentUpgrade` stay;
  - `[FormerlyNamed]` stays on component types, as on fields and C# enum
    values;
  - `CRUCIBLE_HINT_FORMERLY` goes, with BindGen's reading of it: nothing
    used it even before.
  With the engine's uses gone, the kept tools get tests of their own
  (`ComponentUpgradeTests`), so they don't quietly break.

## Consequences

- Scenes and prefabs saved before ADRs 0138, 0156, 0157, and 0159 no longer
  read their old components: as with any component nothing registers, the
  editor keeps them as the file had them (ADR 0154) and a game leaves them
  out with a warning. To keep one, open and save it
  with an engine from before this change.
- A game or plugin changing its own components has the tools, and a
  learning note on choosing between them.
- A native enum value can't be renamed and still read; add the hint back
  if one needs to be.
- A model's collision setting moving under the Physics plugin's name in
  its sidecar (ADR 0156) is a sidecar's upgrade, not a scene's, and stays.

## Names

- tests `ComponentUpgradeTests` (`AnUpgradeRewritesAnOldComponentAsASceneIsRead`,
  `ARenamedComponentIsReadByItsFormerName`), with their components
  `UpgradeHealth`, `UpgradeMover`, and `UpgradeBody` (test-only);
- `Empty.crscene`, the self-checks' scene;
- a "When a saved component changes" section in
  `docs/learning/scenes.md`.
