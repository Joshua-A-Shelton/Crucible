# 0161 — Animation in the editor's scene

**Status:** Accepted (2026-12-11), from the review's finding "No animation
in the editor's scene" (order 3, the editor for building levels). Tried by
hand by the owner; names settled as built (2026-12-11; docs/naming.md).

**Laid out again (2026-12-11, ADR 0163):** the strip shows the clip
choice above Play, the time and length at the slider's ends, the
current state on a line under them, all in one box; it starts paused
when shown; and "Its own" is "Inherit from" its animation source.

## Context

While editing, a character holds its first pose: the engine's posing runs
on the scene, but the system that moves animation on runs only while the
game plays (ADR 0026). Only the asset previews (ADR 0125) run a clock of
their own, on worlds of their own. To see how a character moves, you had
to press Play, or open it in a preview without its scene around it.

## Decision

Decided with the owner (2026-12-11), every recommended option:

- **Where: the selected entity, from the Inspector.** The Animator's and
  SpriteAnimator's sections get a preview strip (`AnimationPreviewStrip`,
  headed "Preview"): Play/Pause, a slider and "time / length s" to scrub,
  Speed, and the clip it plays. With several entities selected there's
  none. Only that entity moves.
- **Both animators.** Skeletons (Animator) and sprites (SpriteAnimator),
  the same strip.
- **State machines run, or a clip in their place.** "Its own" plays the
  entity's own clip or state machine from its start, with its parameters'
  defaults; the other choices are its model's clips, or its sprite sheet's,
  played in its place.
- **One clock, shared.** The asset previews' clock is now `PreviewClock`,
  used by them and by the strip. Running chosen systems on a world in
  general (the core finding) stays open.

### Nothing changes in the scene

- The clip chosen, the time, and the speed live in the preview, never in
  the component: `animation::previewClip` plays a clip in place of the
  entity's own without changing its Animator or SpriteAnimator.
- `animation::advancePreview` moves only that entity on, its root motion
  not applied (a walk stays in place) and its events dropped.
- A skeleton's pose is runtime state, so it never reaches the scene. A
  sprite's frame is written to its `Sprite`, which is saved, so the shell
  sets it just before the views draw and puts the authored `Sprite` back
  just after: saves, undo steps, recovery, and the Inspector see the scene
  as authored.
- It ends (`Shell.EndScenePreview`, `animation::endPreview`) when the
  selection changes, the document in front changes, the entity goes, or
  Play starts (before the scene is kept for Stop). The pose is made again
  from its start, so the character is back in its first pose.

### How it maps

- **Skeletons:** the pose (ADR 0079) gains a clip played in place of the
  Animator's own, followed by its sync. One pose's update is now its own
  function, called for every pose by the update system and for one by the
  preview, the preview's without root motion.
- **Sprites:** the sprite animator's player (ADR 0107) gains the same, and
  one animator's update is its own function too.
- **Time and length:** `setPreviewTime`, `previewTime`, and
  `previewLength` read and set the base's clip, or the state machine's
  current state, for either animator.

These are internal calls (`CRUCIBLE_EXPOSE_INTERNAL`), for the editor.

## Checks

`AnimationPreviewChecks` (launcher.jit.animation-preview), on copies of
the Walker and Crossing:

- The Walker's state machine plays and its bones move, with no root motion.
- A chosen clip plays in place of its state machine, with its Animator
  unchanged.
- Pause holds it, and the slider scrubs it.
- No undo step and no unsaved change; the scene saves byte for byte as it
  was.
- Selecting away puts it back in its first pose, and Play ends it.
- Crossing's hero plays a clip from its sheet, its frames shown on its
  Sprite as the views draw and as authored between, the scene unchanged.

With the preview's advance switched off, four of the 22 checks fail.

## Consequences

- Characters can be watched in their level while it's built: a walk next
  to a doorway, an idle at a counter.
- Root motion isn't shown moving the character. Watching it travel is
  Play's.
- Events (footsteps, hitbox windows) don't fire in the preview, so its
  sounds aren't heard. Game code does that in Play.
- Layers and IK set by game code aren't previewed: the strip plays the
  base only.

## Amendment: after the owner's try (2026-12-11)

The owner tried the Walker and saw nothing play until it "looped", then
only the walk, whatever clip was chosen. They had changed the Animator's
own Clip field, which a state machine overrides, in the game too. "Its
own" ran the Walker's state machine, which starts in Idle (barely
moving for 2 seconds) and then blends into Walk. Decided with the owner
(2026-12-11), all three:

- **The strip's list is labelled.** "Clip" before it, and while a state
  machine plays, the time names its state ("Idle 0.42 / 2.00 s"), read
  from the machine's file.
- **The preview follows the Clip field.** Changing the Animator's (or
  SpriteAnimator's) own Clip while previewing plays that clip in the
  preview and shows it in the list, even with a state machine set, which
  the game would let choose. Setting it back to None plays its own again.
  What the field was is kept by the shell (`Shell.PreviewFieldClip`), so
  it follows even if the Inspector rebuilds the strip; a rebuilt strip
  shows the clip being played.
- **The ignored field is noted.** While a State Machine is set, the Clip
  field reads "Not played: the state machine chooses" under it.

Also fixed: the time sat over the slider's end, and the strip ran under
the Inspector's scrollbar. The time now sits on the heading's line, and
the strip has the fields' margins. The checks gained five: the time names
the state, the note shows, the field is followed and then let go, and a
clip clicked in the list plays when Play is clicked (27 in all).

The owner then asked why an Animator has a field a state machine makes
useless. ADR 0162 split it: a ClipAnimationSource or a StateMachineAnimationSource beside
the Animator says what plays. The Clip field's following and its note
went with it (a ClipAnimationSource's Clip simply is what plays); the "Clip"
label and the state's name stay. The checks now number 24.

