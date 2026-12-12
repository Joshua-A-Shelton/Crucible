# Previewing animation in a scene

How the editor plays one character's animation in the level being built,
without the level changing (ADR 0161).

## Editing time and game time

An editor shows the game's world, but the game's clock doesn't run there:
nothing falls, nothing walks, nothing is decided by game code. That keeps
the level still while it's arranged, and keeps it the same as it was
saved. Animation is the exception people want: a character standing at a
counter looks different idling than frozen in its first pose. So one
character gets a clock of its own, the same kind the asset previews use,
and only it moves.

## Showing without changing

The rule is that previewing must never change what's saved. Some of an
animation's results are only shown: a skeleton's pose lives in the
animation runtime, not in any saved component, so the scene never sees
it. A sprite's frame is different: the sprite animator writes it into
the `Sprite` component the renderer reads, and that component is saved.
So the editor writes the frame just before its views draw and puts the
authored one back right after. Everything else that reads the scene
(saving, undo, the Inspector) only ever sees it as authored.

## What a preview leaves out

Root motion moves the character's entity, which is saved, so the preview
plays a walk in place. Events (footsteps, a sword's hit window) are
dropped: nothing in the editor's scene listens for them. A state machine
runs from its start with its parameters' defaults, since game code sets
them only while playing.

## What it plays

The first choice, "Inherit from" its animation source, is whatever plays
the character in the game: its ClipAnimationSource's clip, or its
StateMachineAnimationSource's machine (ADRs 0162, 0163). Changing that clip
while previewing plays the new one at once, since the preview reads it
as the game would. While a state machine plays, the line
under the slider names its current state, so a character idling before it walks doesn't look stuck.

Selecting a character starts its preview paused at the start, so the
state, the time, and the length show before Play. Paused at the start,
the character looks as it did: its first pose.

## Ending

A preview ends when its character is no longer what's being looked at:
another selection, another document, Play. Ending throws its runtime
state away, so the next posing starts fresh and the character stands in
its first pose again, as it would when the scene was opened.

## Try it

1. Open the Walker sample's Walk scene and select the Walker.
2. Under its Animator, the Preview box already shows "Current State:
   Idle" and the length. Press Play: its state machine idles.
3. Choose a clip from the list: it plays in place of the state machine.
   Pause, then drag the slider to look at one moment.
4. Select something else: the Walker stands in its first pose, and the
   scene has no unsaved changes.
5. In Crossing, select the hero and preview its sheet's walk clips.
