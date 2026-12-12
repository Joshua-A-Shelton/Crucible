# 0163 — Animation state machines and animation sources

**Status:** Accepted (2026-12-11), from the owner's try of ADR 0162. Tried by
hand by the owner; names settled as built (2026-12-11; docs/naming.md). Renames what
ADRs 0081, 0107, and 0162 named; lays out ADR 0161's preview strip again.

## Context

ADR 0162 named the components beside an animator `ClipPlayer` and
`StateMachinePlayer`. The owner found "Player" ambiguous: it could name
something that plays animation, or the person playing the game.

The owner also asked whether every state machine is about animation,
because picking one under a "State Machine" field suggested either that
all state machines animate or that any state machine could drive an
animation. The asset is only about animation: each state plays one clip
or a blend space, transitions crossfade between them, and only the pose
runtime and the sprite animator read it. The name "State Machine"
claimed more than that, and would collide with a gameplay state machine
later.

In the preview strip, the time and state name sat on the heading's
line, far from the slider they describe. The clip choice's first option,
"Its own", didn't say what it was.

## Decision

Decided with the owner (2026-12-11):

- **Animation sources.** The components that say what plays an animator
  are named after the job they do:
  - `ClipAnimationSource` and `StateMachineAnimationSource`;
  - `ClipAnimationSource2D` and `StateMachineAnimationSource2D`.
- **Animation state machines.** The asset says it is about animation:
  - the kind is `AnimationStateMachine`;
  - its files are `.cranimstates` (authored JSON) and
    `.cranimmachine` (imported). `.cranimstatemachine` was drafted, but
    a game archive keeps an asset's extension in 16 bytes and it is 19;
    the owner chose the shorter name over widening the archive;
  - the importer is "AnimationStateMachine" (`AnimationStateMachineImporter`,
    version 3);
  - the file header is `AnimationStateMachineFile.h`, with
    `animationStateMachineFileKind`, `animationStateMachineFileVersion`,
    and `AnimationStateMachineInfo`.
  The file's tag (`STAT`), its other structs, and the runtime's internal
  `animation::StateMachine` keep their names: their place already says
  animation. The source component's field stays State Machine; its
  picker lists only animation state machines. The plain name "State
  Machine" stays free for a gameplay one.
- **The preview strip, top to bottom:**
  1. the heading;
  2. the Clip choice, with Speed beside it;
  3. Play, then the slider with the time at its left end and the
     length at its right;
  4. "Current State:" and the state's name, on a line of its own.
  It sits in one box, so it reads as one thing, and it starts paused
  when shown: the state, time, and length show before Play, and the
  character stands in its first pose as before.
  The first clip choice names its source: "Inherit from State Machine
  Animation Source" or "Inherit from Clip Animation Source" (the 2D
  ones likewise), or "Inherit (no source)" without one. With both
  sources it names the state machine's, since that one plays.

The samples' files are renamed and their scenes rewritten; no upgrader
reads the old names (ADR 0162's rule).

## Consequences

- The times at the slider's ends have fixed widths, so the slider never
  moves as they change, and the state's name has the strip's width (a
  long one trimmed, its tooltip showing it whole). Built first with the
  name and time sized to their text before the slider, the slider jumped
  as the name changed; then with them in a fixed width, the slider was
  short and the name cramped. The owner chose the times at its ends.
- Before, nothing showed until Play, since what plays and its length
  are only known once the runtime has it; starting paused costs nothing
  the character doesn't already show.
- The theme gives sliders a fixed width; the strip's clears it, so the
  slider fills its row.
- Projects with `.crstates` files rename them to `.cranimstates`; their
  GUIDs are inside, so references keep working (ADR 0165 later moved the
  GUID to the sidecar, keeping a file's own as it does). Saved scenes naming the
  old components lose their sources, as with ADR 0162.

## Names

The names above, plus:

- tests `AnimationStateMachineImporterTests` (its
  `AnAnimationStateMachineImportsLaidOutForTheRuntime`) and the native
  `AnimationStateMachineTests.cpp`;
- `AnimationPreviewStrip.Inherited` and `Scrubber` (internal);
- the editor style class `animation-preview`, the strip's box.
