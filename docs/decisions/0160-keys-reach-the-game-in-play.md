# 0160 — Keys reach the game in play

**Status:** Accepted (2026-12-11); fixes ADR 0141's input actions in the
editor's play mode, found by the owner trying the Crossing sample. Tried
by hand by the owner; names settled as built (2026-12-11;
docs/naming.md).

## Context

While playing in the editor, a click on the Game panel gives the game the
input, and Escape gives it back (ADR 0072). To keep the editor's
shortcuts off while the game has the input, the Game panel's view handled
every key. Since input actions (ADR 0141), what the UI handles is marked
used and the actions skip it, so no key ever reached the game's actions:
Crossing's hero walked with a gamepad but not with WASD or the arrows.
Gamepads worked because the editor's windows already leave them to the
game (`UIRoot.TakesGamepad`).

## Options

- **`UIRoot.TakesKeyboard`,** as `TakesGamepad`: while the game has the
  input, the editor's UI doesn't see keys or typed text at all, so nothing
  handles them and no shortcut runs; the play-mode input gate, which reads
  the frame's events, catches Escape.
- **Unmarking handled events:** keep the view swallowing keys in the UI
  and give them back to the actions with a native call. A second,
  opposite path through the handled list.

## Decision

Decided by the owner (2026-12-11): `UIRoot.TakesKeyboard`.

- **`UIRoot.TakesKeyboard`** (default on): off, `KeyDown`, `KeyUp` and
  `TextInput` events are left alone by that root, unhandled.
- **The editor** turns it off on every window, with `TakesGamepad`, while
  the Game panel has the input (`Shell.LeaveInputToGame`), at once when
  the panel takes or gives back the input and again in the gate each frame.
- **Escape** is caught by the play-mode input gate (`GameInputGate`) in
  the frame's events: it gives the input back and is marked used, so the
  game's actions don't see it. The Game panel's view no longer handles
  keys.
- **The check:** `PlayChecks` presses Ctrl+A (the editor's Select All)
  while the game has the input: "Ctrl+A reaches the game's input actions,
  not the editor's Select All". Without the fix it was handled and
  selected every entity. The gate takes events from the checks too
  (`GateGameInput(events, mark)`), for Escape.

## Consequences

- WASD and the arrows move Crossing's hero in the editor, as the gamepad
  did.
- A game can't bind Escape while playing in the editor: it's the editor's
  way back, as before. A packaged game gets it.
- A held key when the input changes hands may leave the editor's UI
  thinking it's still down until it's pressed again; the UI keeps no
  long-lived key state that matters.
