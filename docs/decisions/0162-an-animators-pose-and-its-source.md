# 0162 — An animator's pose and its source

**Status:** Accepted (2026-12-11), after the owner's try of ADR 0161. Tried by
hand by the owner; names settled as built (2026-12-11; docs/naming.md). Amends ADRs
0079, 0081, and 0107 (what an Animator and a SpriteAnimator hold).

**Renamed (2026-12-11, ADR 0163):** the components drafted as
`ClipPlayer` and `StateMachinePlayer` (and their 2D ones) are animation
sources, named so throughout this record.

## Context

An Animator held its skeleton, speed, and root motion, and also two ways
of playing its base: a Clip (with Loop) and a State Machine. When both
were set, the state machine won, silently. The Inspector showed every
field, so the Walker showed a Clip drop-down that did nothing; the owner
changed it, saw no change, and took the preview for broken (ADR 0161's
amendment). SpriteAnimator had the same pair.

Other engines settle it three ways. Unity's Animator always runs a state
machine (a controller), so one looping clip needs an asset. Unreal's
skeletal mesh has an explicit Animation Mode (a blueprint, or one asset)
and hides the other mode's fields. Godot splits players (clips) from
trees (state machines and blends), the tree driving a player.

## Decision

Decided with the owner (2026-12-11), every recommended option. The
samples' saved scenes don't shape the engine (the owner's rule): they are
rewritten once, by a script that isn't kept, and no upgrader reads old
ones.

- **The pose, and one of two sources.** `Animator` keeps the pose:
  Skeleton, Speed, Root Motion. What plays its base is a component of its
  own beside it, requiring it (ADR 0157):
  - `ClipAnimationSource`: Clip and Loop; `Animator.Play` sets its Clip.
  - `StateMachineAnimationSource`: State Machine.
  With neither, the Animator holds the bind pose. With both, the state
  machine plays, and the Animator's card warns: "Has a ClipAnimationSource and a
  StateMachineAnimationSource; the state machine plays".
- **2D has its own.** `SpriteAnimator` keeps Speed; `ClipAnimationSource2D` (Clip;
  a sprite clip carries its own looping) and `StateMachineAnimationSource2D`
  (State Machine) beside it, as Collider2D sits beside Collider. Each
  Clip field takes one kind of clip.
- **Speed stays on the animator**, one speed for the character whichever
  source plays it.
- **Removing the old upgraders is a step of its own** (done in ADR 0164):
  the samples re-saved once, then the scene upgraders of ADRs 0138, 0156,
  0157, and 0159 and their tests deleted.

`Animator.Play` without a ClipAnimationSource now fails (`Unsupported`) rather than
finding a Clip field to set: a state-machine character has no clip to
change. Both sources are read where the pose is synced each frame, so
changing a ClipAnimationSource's Clip while editing or previewing plays it at
once; ADR 0161's following of the Clip field and its note under it are
gone, no longer needed.

## Consequences

- Each component does one job, and the Inspector shows only fields that
  matter. The Walker shows an Animator and a StateMachineAnimationSource; the
  Crossing's hero a SpriteAnimator and a ClipAnimationSource2D.
- The four new components are aligned to 4 in C++ (`alignas(4)`, as
  `MaterialOverride`): C# lays an `AssetId` (a `Guid`) out on 4, and the
  two sides register the same layout.
- Scenes saved before this lose their animators' clips and machines (their
  Animator keeps its skeleton, speed, and root motion). Only the samples
  had any, rewritten here.
- Game code reading `Animator.Clip` or `.StateMachine` reads the source
  components instead (the Crossing's hero sets its ClipAnimationSource2D's Clip).

## Names

- C++: `animation::ClipAnimationSource`, `animation::StateMachineAnimationSource`,
  `render2d::ClipAnimationSource2D`, `render2d::StateMachineAnimationSource2D`.
- C#: the same, in `Crucible.Animation` and `Crucible.Render2D`.
- Editor: the warning above; `Shell.BothSources` (internal).
- Tests: `AnimatorSplitTests` ("a source adds its animator", "an animator
  with both sources is warned"); the native "Without a ClipAnimationSource play()
  is refused and the Animator holds its pose".
