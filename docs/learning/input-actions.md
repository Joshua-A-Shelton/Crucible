# Input actions

Why games read "Jump" instead of "Space", and how Crucible's input layer
turns keys, buttons, and sticks into actions (ADR 0141).

## Actions, not keys

Game code that asks "is Space down?" has the key baked in. The player
can't change it, a gamepad needs a second check, and every place that
jumps repeats both. Instead the game asks "was Jump pressed?". An input
asset says Jump is Space, or the South button (A on Xbox pads), and the
player can change that without the code knowing.

## Sets switch modes

The same key often means different things: Escape opens a menu in
gameplay, and goes back in the menu. Actions are grouped in sets
(Gameplay, Menu), and the game turns sets on and off. When a set turns on
while its key is still held (the Escape that opened the menu), its action
waits for the key's release first, so one press doesn't do both.

## Shaping analog input

A stick never rests exactly at zero, so small tilts are ignored: a dead
zone. Doing it per axis makes diagonals snap to the axes, so a stick's is
*radial*: on its tilt, keeping its direction. An outer zone makes nearly
full tilt count as full. Four keys can make one 2D action (WASD as Move);
diagonals are scaled down so they aren't faster.

## Edges and fixed ticks

"Was pressed" is an *edge*: true once, when a press begins. Per-frame
code sees it the frame it happened. Physics and gameplay often run in
fixed ticks, zero to several per frame. If they read the frame's edge, a
frame with two ticks sees the press twice, and a frame with none loses it.
So edges are kept twice: per frame, and per tick (held until a tick has
run, then cleared). A quick tap pressed and released inside one frame
still counts, because actions are worked out after each event, not once a
frame.

## Where keys are, not what they say

Keys are bound by position (scancodes), so WASD is the same four keys on
an AZERTY keyboard. Button prompts show what the player's own layout
prints on them.

## Rebinding

The game asks the layer to listen. The next key or button the player
presses becomes the binding, and Escape cancels. A packaged game saves the
player's bindings in their data folder and reads them back over the
asset's defaults when it starts.

## Try it

1. Open the Crossing sample and play: WASD, the arrows, the D-pad, and the
   left stick all move the hero. They're one action, `Move`, in
   `Assets/Crossing.crinput`.
2. Change the stick's `DeadZone` there and play again.
3. Add `{ "Key": "I", "Part": "Up" }` to Move's bindings: I moves the hero up
   too.

## In the editor's play mode

What the UI handles is hidden from the actions, so a menu or text field
that used a key doesn't also move the hero. While the Game panel has the
input, the editor's windows stop taking keys and gamepads at all
(`UIRoot.TakesKeyboard`, `TakesGamepad`), so every key goes to the game's
actions. Escape is the one the editor keeps: it hands the input back
(ADR 0160).
