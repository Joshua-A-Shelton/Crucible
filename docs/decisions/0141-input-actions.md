# 0141 — Input actions

**Status:** Accepted (2026-11-30, built 2026-11-30); the review's findings,
order 1: the input layer. Names settled by the owner as drafted
(2026-11-30; docs/naming.md), the handles as built.

## Context

Games read raw events (`FrameContext.Events`) and kept their own state. The
Crossing sample tracked held keys and buttons in sets, mapped WASD, the
arrows, and the D-pad by hand, and had no rebinding. The review asked for
an input layer: actions bound to keys and buttons, rebinding, and stick
dead zones (findings, Platform). Steam Input builds on it.

## Options

- **The model:** actions in action sets; or bindings only.
- **Where they're defined:** an asset; or C# code.
- **Its language:** the C++ core bound to C#; or C# only.
- **Its scope:** rebinding with one player; rebinding with local players; or
  defaults only.
- **Processing:** the essentials; or the essentials with smoothing.
- **Reading:** state with edges per tick; or per frame only.
- **The UI and gameplay:** the UI takes what it uses; or both see
  everything.
- **Button prompts:** the last device and binding names now; or later.

## Decision

Decided by the owner (2026-11-30): every first option. The names were
approved as drafted, but the handles became `InputAction` and
`InputActionSet` (see How it works).

1. **Actions in action sets**, Steam Input's own model.
   - Actions are named and of a kind: `Digital` (Jump), `Axis` (Zoom), or
     `Vector` (Move, Look).
   - They're grouped in sets (Gameplay, Menu) that the game enables and
     disables.
   - Steam Input can become another source of the same actions.
2. **An input asset**, `.crinput` (JSON, its GUID inside), imported by
   `InputImporter` into `.crinp`, an INPT file. The project's `Input` names
   the game's, and the cook packs it.
3. **In the C++ core** (`crucible/Input.h`, `crucible::input`), bound to C#
   as `Crucible.Input`, so C++ game and plugin modules read it too.
4. **Rebinding, one player.**
   - `listenForBinding` makes the next key, mouse button, gamepad button,
     axis, or stick the binding. Escape cancels listening for a key.
   - `setBinding` and `resetBindings` change bindings directly.
   - A packaged game keeps its player's bindings in `Input.json` in their
     data folder (beside the log), saved as they change.
   - Any connected device drives the actions.
5. **Processing on each binding:**
   - dead zones, radial for sticks, with an outer zone, so full tilt reaches
     1;
   - thresholds for an axis or stick read as digital;
   - invert and scale;
   - four inputs as one 2D action, or two as an axis (`Part`);
   - modifier keys (Ctrl+S).

   There's no smoothing: it adds latency.
6. **Reading is polling:** `isHeld`, `actionValue`, `actionVector`,
   `wasPressed`, and `wasReleased`.
   - Fixed-tick systems see an edge once, on the first tick after it, even
     when a frame has no tick or several.
   - Per-frame systems see an edge the frame it happened.
   - A tap pressed and released within one frame still presses and
     releases.
7. **The UI takes what it uses.** `UIRoot.ProcessInput` reports each event
   it used, and the UI's input system marks them (`markEventHandled`). They
   don't reach the actions, but a release still releases.
8. **Button prompts:** `lastDevice` (keyboard and mouse, or a gamepad),
   `lastGamepadFamily` (Xbox, PlayStation, Nintendo, generic), and
   `bindingName` ("Space", "A", "Cross", "Left Stick").

## How it works

- **In the loop:** `InputActionsSystem` runs in the Input phase, after the
  UI's input system.
  - It loads the game's asset once the asset source has it, with the
    player's bindings over it.
  - Then the frame's events update the actions, which are worked out again
    after each event that moves a device.
- **Fixed ticks:** the frame loop calls `beginFixedTick` and `endFixedTick`
  around each fixed tick, and so does the editor's single step. Reads inside
  a tick give the tick's edges.
- **Enabling a set** while one of its actions' inputs is held waits for that
  input's release, so the Escape that opened a menu doesn't also close it.
  Disabling a set reads its actions as nothing.
- **Keys are bound by position** (SDL's scancodes, named in the asset: "W",
  "Space", "LeftShift"), so WASD stays WASD on any layout. Prompts name keys
  as the player's layout labels them.
- **The handles were renamed** from `Action` and `ActionSet` while building.
  In C#, `Crucible.Input.Action` would clash with .NET's `System.Action` in
  any file using both.
- **The Crossing sample** reads `Move` from `Crossing.crinput`. That asset
  binds WASD, the arrows, the D-pad, and the left stick with a 0.3 dead zone.

## Consequences

- Games read actions and players rebind them; the game's own menu does the
  rebinding through the API.
- Not yet:
  - an editor for input assets (they're JSON for now);
  - local multiplayer, a device per player (with split screen);
  - Steam Input, with store integration.
- The checks:
  - `InputActionTests` (native): loading, kinds, processing, edges per
    frame and per tick, sets, the UI's events, rebinding, and prompts.
  - `InputImporterTests`: importing, mistakes said with where, and a
    player's bindings saved and read back.
  - `ControlsTests`: the UI marks what it used.
  - The schedule tests check the system's place after the UI's.
  - `samples.crossing` loads the Crossing actions.
