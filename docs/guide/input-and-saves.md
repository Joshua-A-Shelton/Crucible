# Input and saves

## Input actions

Games read **actions** ("Jump", "Move"), not keys. An input asset says
Jump is Space or the gamepad's South button, and players can rebind it
without the code knowing ([Input actions](../learning/input-actions.md)).

### The input asset

A `.crinput` file in `Assets/` is JSON:

```json
{
  "$guid": "…",
  "Sets": [
    { "Name": "Gameplay", "Enabled": true, "Actions": [
      { "Name": "Move", "Kind": "Vector", "Bindings": [
        { "Key": "W", "Part": "Up" }, { "Key": "S", "Part": "Down" },
        { "Key": "A", "Part": "Left" }, { "Key": "D", "Part": "Right" },
        { "Stick": "Left", "DeadZone": 0.2 } ] },
      { "Name": "Jump", "Bindings": [ { "Key": "Space" }, { "Button": "South" } ] }
    ] }
  ]
}
```

- **The `$guid`** is the asset's ID. Make one up when you write the file,
  and keep it once anything refers to it.
- **Action kinds:**
  - a button, the default;
  - **`Axis`**, one value;
  - **`Vector`**, two values. Four keys make one, with diagonals scaled
    so they aren't faster.
- **Sets** (Gameplay, Menu) switch modes. A set turned on while its key is
  still held waits for the release, so one Escape doesn't both open a menu
  and close it.
- **Keys bind by position,** so WASD stays the same four keys on AZERTY.
- **Sticks** get a radial dead zone.

The project file's `"Input"` names the game's input asset by its ID
(as the Crossing sample's does). The game loads it at start.

### Reading actions

```csharp
using InputApi = Crucible.Input.Api;

InputAction jump = InputApi.Action("Jump");    // look up once
if (InputApi.WasPressed(jump)) { … }           // this frame's press
Vector2 move = InputApi.ActionVector(InputApi.Action("Move"));
```

| Call | Gives |
|---|---|
| `WasPressed`, `WasReleased` | Edges. Fixed-tick systems get their own per-tick edges, so a press is seen once whatever the tick count. |
| `IsHeld` | Whether it's down |
| `ActionValue`, `ActionVector` | Analog values |

`EnableActionSet` and `DisableActionSet` switch sets on and off.
`LastDevice` and `LastGamepadFamily` tell you which prompts to show.

### Rebinding

- **`ListenForBinding(action, index, device)`** makes the next key or
  button pressed the binding. Escape cancels.
- **`SetBinding`** and **`ResetBindings`** change bindings directly.

A packaged game keeps the player's bindings in `Input.json` in their data
folder and applies them over the asset's defaults.

## Save games

A save keeps only what play changed, not the whole world. Loading opens
the scenes as the game now ships them, then puts the saved changes back.
That way a fix in an update still reaches players' existing saves
([Save games](../learning/save-games.md)).

What's saved:
- **Entities marked `Saved`:** add the component to a chest, a door or the
  hero. An entity removed during play is saved as gone.
- **Your game's state,** kept in services marked both `[Service]` and
  `[Serialized]`: the party, quests, flags.

```csharp
SaveGames.Save("slot1", "Chapter 1");   // summary shown in a load menu
SaveGames.Load("slot1");
IReadOnlyList<SaveInfo> saves = SaveGames.List();
```

- **Saving doesn't hitch.** A save is captured quickly, then compressed and
  written in the background. The old save is kept as `.bak` until the new
  one is complete, so a crash never leaves half a save.
- **Saves survive updates:**
  - a renamed field or type takes `[FormerlyNamed]`;
  - a changed type gets a version and `Migrate`;
  - bigger reshapes get a `SaveMigration`.
- **Unknown data is kept,** so taking out a plugin loses nothing.
- **Tools > Unpack Save…** turns a save into readable JSON, for when a
  player's save does something odd.

In the editor, saves go to the project's `Cache/Saves`. A packaged game
writes them to the player's data folder.
