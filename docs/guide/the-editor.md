# The editor

The editor is a window of docked panels. Drag a panel's tab to move it, or
drop it on another panel's edge to split. **Window** turns panels on and off,
and **Window > Reset Layout** puts them back. The layout is saved with your
editor settings, not the project
([Docking and windows](../learning/docking-and-windows.md)).

## The panels

| Panel | What it's for |
|---|---|
| **Viewport** | The scene, seen through an editor camera that isn't part of it. Click to select; drag the handles to move. |
| **Game** | The scene through its own camera, as a player sees it. |
| **Hierarchy** | Every entity in the scene, as a tree. Drag to reparent; right-click for Create Empty, Create Prefab…, Add Component… and the rest. |
| **Inspector** | The selected entity's components and their fields, or the selected asset's import settings. |
| **Assets** | The project's `Assets` folder. Drag an asset into the Viewport or Hierarchy to place it; right-click > Create for new scenes, materials, state machines and the like. |
| **Log** | Messages from the editor and your game. |
| **Build Settings** | What a build includes and for which platforms (see [Shipping](shipping.md)). |

## Moving around the Viewport

| Input | Does |
|---|---|
| Right button held | Look around; WASD, Q and E fly; the wheel sets the speed |
| Alt + left button | Orbit |
| Middle button | Pan |
| Wheel | Dolly in and out |
| F | Frame the selection |
| W, E, R | Move, Rotate, Scale |
| P | Edit Points (on things that have them, like chains and colliders) |
| Escape | Back to Move |

The buttons beside the tools switch the handles between world and local
space, and between the selection's center and the active entity as the
pivot.
**View** shows skeletons, colliders and physics queries over the scene.
Plugins add tools of their own: tilemaps add painting tools, for instance
([Viewport tools](../learning/viewport-tools.md)).

## Scenes

**File > New Scene** (Ctrl+N), **Open Scene…** (Ctrl+Shift+O), **Save
Scene** (Ctrl+S) and **Save Scene As…** (Ctrl+Shift+S) do what they say.
A scene file is text, so it diffs and merges in source control
([Scenes](../learning/scenes.md)).

## Selecting and editing

- Click selects one entity. Ctrl+click adds or removes one, and Shift+click
  in the Hierarchy selects a range. **Ctrl+A** selects all. With several
  selected, the Inspector shows the fields they share and edits them all
  at once ([Multi-select](../learning/multi-select.md)).
- **Ctrl+D** duplicates, **F2** renames, **Delete** deletes. Cut, Copy,
  Paste and Paste as Child copy as text, so they work across scenes and even into
a text editor.
- **Ctrl+Z** and **Ctrl+Y** undo and redo every change, including field
  edits, moves and reparenting ([Undo and
  hierarchies](../learning/undo-and-hierarchies.md)).
- **Add Component…** searches every component your game and its plugins
  define. Some components bring others they need with them: a collider
  brings a body, for instance ([Required components and colliders per
  shape](../learning/required-components-and-colliders.md)).
- Fields carry hints from the game's code: ranges become sliders, and
  tooltips appear on hover ([Editor field hints](../learning/editor-field-hints.md)).

## Prefabs

A prefab is a saved entity tree you can place many times.

- **Create Prefab…** in the Hierarchy saves the selection as one.
- Placed copies follow the prefab. A field you change on a copy is an
  override and is shown as one.
- **Apply All Overrides** writes a copy's changes back into the prefab.
- **Open Prefab** edits the prefab itself in a tab of its own.
- **Unpack Prefab** cuts a copy loose so it's just entities.
- Prefabs nest, and overrides work through the nesting ([Prefab
  editing](../learning/prefab-editing.md)).

## Play

| Command | Shortcut | Does |
|---|---|---|
| **Play** | Ctrl+P | Builds your code and runs the scene in the editor. Again stops it and puts the scene back. |
| **Pause** | Ctrl+Shift+P | Pauses the game; the editor keeps running. |
| **Step** | Ctrl+Alt+P | Advances one frame while paused. |
| **Run Standalone** | | Runs the game in its own process, as a player would, without a build ([Running standalone](../learning/running-standalone.md)). |

Edit a `.cs` file while playing and it reloads in place. Save a texture,
model or shader and it reloads on the GPU.

Selecting a character with an animation shows a preview strip in the
Inspector that plays its animation in the scene without Play ([Previewing
animation in a scene](../learning/previewing-animation.md)).

## Workspaces

Some assets open in a tab of their own instead of the Inspector:
- prefabs;
- animation state machines (see [Animation](animation.md));
- editors plugins add, such as the Walker's character editor.

A workspace tab has its own toolbar, undo and saving. Close it with its ×,
and it asks first if anything is unsaved ([Workspaces](../learning/workspaces.md)).
Double-click an asset to open it in its usual editor; right-click > **Open
With** lists the others ([Opening editors](../learning/opening-editors.md)).

## When something goes wrong

The editor writes recovery copies of unsaved scenes into the project's
`Cache` as you work, and never into your files. If it crashes, reopening
the scene offers the recovered copy ([Autosave](../learning/autosave.md)).
Play runs your game inside the editor, so a crash in game code can take
the editor with it. That's what the recovery copies are for.

Components your code no longer defines aren't dropped: the Inspector keeps
each as a card naming it until the code is back or you remove it ([Components
nothing registers](../learning/unregistered-components.md)).
