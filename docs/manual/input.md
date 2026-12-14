# 9. Input

Games read **actions** ("Jump", "Move", "Look"), not keys and buttons.
Which keys, buttons, and sticks drive each action is data, in an input
asset, so the same code works on keyboard and gamepad, players can
rebind, and Steam Input can drive the same actions. This chapter covers
the input asset, reading actions, rebinding, button prompts, raw events,
and how input timing works.

## 9.1 Why actions

A game that reads `Key.Space` has to be changed to support a gamepad,
changed again for rebinding, and again for Steam Input. A game that reads
"Jump" doesn't: the binding from inputs to actions is one place,
outside the code. Crucible's model (action sets of actions, each
with bindings and processing) is the same model Steam Input uses, so
Steam Input can supply the same actions with nothing extra in the game.

## 9.2 The input asset

A project's actions are in one **input asset**, a `.crinput` file (JSON,
with its ID inside, so it merges well). The project file names it:

```json
"Input": "ab51e7c4-4a71-5bff-be99-27df32f44045"
```

```json
{
  "$guid": "ab51e7c4-4a71-5bff-be99-27df32f44045",
  "Sets": [
    { "Name": "Gameplay", "Actions": [
      { "Name": "Move", "Kind": "Vector", "Bindings": [
        { "Key": "W", "Part": "Up" }, { "Key": "S", "Part": "Down" },
        { "Key": "A", "Part": "Left" }, { "Key": "D", "Part": "Right" },
        { "Stick": "Left", "DeadZone": 0.2 } ] },
      { "Name": "Look", "Kind": "Vector", "Bindings": [
        { "Mouse": "Motion", "Scale": 0.1 }, { "Stick": "Right", "Scale": 3 } ] },
      { "Name": "Jump", "Bindings": [ { "Key": "Space" }, { "Button": "South" } ] },
      { "Name": "Zoom", "Kind": "Axis", "Bindings": [ { "Wheel": "Y" }, { "Axis": "RightTrigger" } ] },
      { "Name": "QuickSave", "Bindings": [ { "Key": "S", "Modifiers": ["Ctrl"] } ] }
    ] },
    { "Name": "Menu", "Enabled": false, "Actions": [
      { "Name": "Back", "Bindings": [ { "Key": "Escape" }, { "Button": "East" } ] }
    ] }
  ]
}
```

**Sets** group actions that are used together: gameplay, a menu,
driving. Each starts enabled unless it says `"Enabled": false`. The game
enables and disables sets as it changes mode; an action in a disabled set
reads as nothing.

**Actions** have a **kind**:

| Kind | Value | Example |
|---|---|---|
| `Digital` (the default) | Held or not: 0 or 1 | Jump, Fire, Interact |
| `Axis` | −1 to 1 (0 to 1 for a trigger), or unbounded from the mouse | Zoom, Throttle |
| `Vector` | 2D, y up; length at most 1 from keys and sticks, unbounded from the mouse | Move, Look |

**Bindings** each read one input:

| Field | Reads | Values |
|---|---|---|
| `Key` | A key, by position (scancode) | `"W"`, `"Space"`, `"LeftShift"`, `"F5"` |
| `MouseButton` | A mouse button | `"Left"`, `"Middle"`, `"Right"`, `"X1"`, `"X2"` |
| `Mouse` | Mouse movement this frame, in pixels | `"Motion"` (a Vector), `"MotionX"`, `"MotionY"` |
| `Wheel` | Wheel notches this frame | `"Both"`, `"X"`, `"Y"` |
| `Button` | A gamepad button, by position | `"South"`, `"East"`, `"West"`, `"North"`, `"Start"`, `"DpadUp"`, … |
| `Axis` | One gamepad axis | `"LeftX"`, `"RightY"`, `"LeftTrigger"`, … |
| `Stick` | A whole stick, as a Vector | `"Left"`, `"Right"` |

and may add processing:

| Field | Does |
|---|---|
| `Part` | Which part of a Vector or Axis a digital input moves: `Up`, `Down`, `Left`, `Right` (Up and Right are +1). Four keys make one Move |
| `Modifiers` | Keys that must be held too: `Shift`, `Ctrl`, `Alt`, `Gui` (Ctrl+S). Without it, any modifiers are allowed |
| `DeadZone` | Below it, a stick or axis reads 0 (radial for a stick, so diagonals aren't squashed) |
| `OuterZone` | From here it reads 1 (default 1) |
| `Threshold` | An axis or stick read as digital is held from here (default 0.5) |
| `Scale` | Multiplies the value (mouse sensitivity) |
| `Invert` | Negates it (inverted look) |

Keys bind by **position** (the scancode), not by the letter printed on
them, so WASD is the same keys on an AZERTY keyboard. Gamepad buttons
bind by position too: `South` is A on an Xbox pad, Cross on a
PlayStation one, B on a Nintendo one. A value from several bindings is
added together, then clamped as the kind says.

The importer checks the file and fails saying where a mistake is (for
example "the action Jump (the set Gameplay) is named twice: action names
are the asset's, across sets"). The asset is imported
to a compact binary (`.crinp`) the runtime loads.

## 9.3 Reading actions

```csharp
using Crucible.Input;

public sealed class PlayerControl : GameSystem
{
    private InputAction _move, _jump;
    private InputActionSet _gameplay, _menu;

    public override void Update(FrameContext context)
    {
        // Look them up once they're loaded (the asset loads after Start, once imported).
        if (_move.Value == 0)
        {
            _move = Api.Action("Move");
            _jump = Api.Action("Jump");
            _gameplay = Api.ActionSet("Gameplay");
            _menu = Api.ActionSet("Menu");
        }

        Vector2 move = Api.ActionVector(_move);      // length 0 to 1
        if (Api.WasPressed(_jump)) { /* jump */ }
        bool sprinting = Api.IsHeld(Api.Action("Sprint"));

        if (Api.WasPressed(Api.Action("Pause")))
        {
            Api.DisableActionSet(_gameplay);
            Api.EnableActionSet(_menu);
        }
    }
}
```

(`Api` here is `Crucible.Input.Api`; with other `Api` classes in scope,
write it out.) Actions and sets are small handles; `Value` 0 is none,
which is what a lookup by an unknown name returns.

| Call | Gives |
|---|---|
| `IsHeld(action)` | Whether it's held now (an axis or stick past its threshold) |
| `WasPressed(action)`, `WasReleased(action)` | An edge: it went down, or up |
| `ActionValue(action)` | A Digital's 0 or 1, an Axis's value, a Vector's length |
| `ActionVector(action)` | A Vector's value; an Axis's as (value, 0) |
| `ActionKind`, `ActionName`, `ActionCount` | About the actions (numbered 1 to the count) |
| `EnableActionSet`, `DisableActionSet`, `IsActionSetEnabled`, `ActionSetName`, `ActionSetCount` | Sets |

**Edges and the fixed tick.** A per-frame system (`Update`) sees an edge
in the frame it happened. A fixed-tick system (`FixedUpdate`) sees it
**once, on the first tick after it**: not lost in a frame with no tick
(at a high frame rate), and not repeated in a frame with several ticks
(at a low one). So a jump read in `FixedUpdate` always happens exactly
once.

**Enabling a set mid-press.** An action that's held when its set is
enabled waits for the input to be released before it reads as held. The
Escape that opened a menu doesn't also close it on the next frame.

## 9.4 When input is read

Each frame, in the `Input` phase:

1. The platform gathers the frame's events (keys, mouse, gamepads, text,
   window changes), each **timestamped** when the operating system
   delivered it.
2. The **UI** sees them first. Events it uses (a click on a button, typing
   in a text field) are marked handled and don't reach the actions, so
   clicking a menu doesn't also fire the gun.
3. `InputActionsSystem` updates every action from the rest, once.

Game systems in `Update` and later then read the actions. Reading is
polling, never callbacks, so code runs in the order the schedule says.

**Timestamps matter for feel.** A frame's events happened up to a frame
before the game sees them. Things that start from input (a sound, an
animation, a parry check) can use the event's time rather than "now":
audio schedules sounds by it (Audio reference), and animation windows
and hitbox hits carry times on the same clock, so "was the block pressed
within 100 ms of the swing starting?" can be answered exactly, whatever
the frame rate.

## 9.5 Rebinding

Players rebind actions in-game; their bindings are saved over the
asset's.

```csharp
// "Press a key for Jump": the next key or mouse button becomes binding 0.
Api.ListenForBinding(jump, index: 0, DeviceKind.KeyboardMouse);
// …later, each frame:
if (!Api.IsListening()) { /* done: show the new binding */ }
// Escape cancels listening for a key; or:
Api.CancelListening();

// Or change one directly (an "Invert look" option):
Binding look = Api.Binding(lookAction, 0);
look.Invert = invertLook;
Api.SetBinding(lookAction, 0, look);   // an index past the last adds a binding

Api.ResetBindings();   // everything back to the asset's
```

Listening takes the next input on that kind of device: a key or mouse
button, or a gamepad button, axis, or stick pushed past half. The
binding's processing (dead zone, scale, part) is kept. While listening,
actions read as nothing, so the key being bound doesn't also act.

**Saving** is automatic in a packaged game: every change is written to
`Input.json` in the player's data folder (beside the log), and loaded
over the asset's bindings at start. In the editor and in runs from a
project, changed bindings last until the game stops. `InputBindings`
reads and writes the same JSON yourself (`ToJson`, `FromJson`, `Save`,
`Load`), for a game that keeps settings elsewhere. `BindingsVersion()`
changes with every binding change.

## 9.6 Button prompts

To show "Press **Space**" or "Press **A**" or "Press **Cross**":

```csharp
DeviceKind device = Api.LastDevice();              // what the player last touched
string name = Api.BindingName(jump, device);       // "Space", "W/A/S/D", "A", "Cross", "Left Stick"
GamepadFamily family = Api.LastGamepadFamily();     // Xbox, PlayStation, Nintendo, Generic: pick glyphs
```

`LastDevice` switches as soon as the player uses the other kind, so
prompts follow them from keyboard to pad and back.

## 9.7 Devices and players

There's **one player**: every connected keyboard, mouse, and gamepad
drives the same actions. Gamepads are read through SDL, which knows most
controllers and maps them to the standard layout. Local multiplayer
(separate players on separate devices) isn't supported yet.

## 9.8 Steam Input

With the **Steam** plugin, Steam Input supplies the actions for the
controllers it handles, through the same action names. The editor writes
Steam Input's actions file (`game_actions_<AppId>.vdf`) from the input
asset (each set an action set; a Digital action a button, an Axis an
analog trigger, a Vector a joystick, or a mouse-like one when the asset
binds it to the mouse), so the configurations players make in Steam's
overlay drive the game. Under the hood, the plugin calls
`SetExternalAction(action, value)` each frame, which counts as one more
binding of the action.

The same call lets any other source (a network replay, an accessibility
tool, a test) drive actions.

## 9.9 Raw events

For what actions don't cover (text entry goes through the UI's text
fields; a debug key; a custom control scheme), a system can read the
frame's raw events:

```csharp
foreach (InputEvent e in context.Events)
{
    if (e.Type == InputEventType.KeyDown && e.Keycode == Keycode.F3) ToggleDebugOverlay();
}
```

Each has its `Type`, `Window`, `TimestampNs`, `Code` (the scancode,
button, or axis), `Value`, the pointer's `X`/`Y` and movement `Dx`/`Dy`,
`Modifiers`, and the `Keycode` (the key as the player's layout labels
it, which shortcuts match). Prefer actions: raw keys can't be rebound
and don't work on a gamepad.
