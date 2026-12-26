# 0186 — Project Settings

**Status:** Accepted and built (2026-12-25). Every choice below was the
owner's, asked one at a time.

## Context

The owner chose to make how far and how much grass is trampled (ADR 0183) a
setting of the project's. There was nowhere for one: the editor has Build
Settings and File > Plugins…, and sorting layers, physics layers, and the
input asset are edited by hand in the `.crproject`. A plugin had no way to
have settings of its own that reach a shipped game.

## Decision

1. **A window, `Project Settings`,** opened with **File > Project
   Settings…** (greyed out in a mod's project, as Plugins… is). A tab that
   docks, its sections listed on the left and the chosen one shown. Each
   change is saved into the `.crproject` at once.
2. **It holds everything from the start:** Input (Input Actions), UI (UI
   Theme, which moves here from Build Settings), Sorting Layers, Physics
   Layers, then a section for each plugin with settings under PLUGINS, and
   the game's own under the project's name.
3. **Every change can be undone,** a step in the editor's history that saves
   the file again. Build Settings still has no undo.
4. **Sorting layers** can be added (32 at most), renamed, reordered by
   dragging, and deleted, each with Y Sort, Behind 3D, and Unlit. Scenes
   store a layer as its place in the list, so moving or deleting one
   rewrites every scene and prefab to keep each entity on its own layer, in
   the same undo step. Saved games and numbers in code aren't fixed.
   Deleting one in use asks first, saying how many entities in how many
   scenes and prefabs are on it; they go to the layer named Default, or to
   the first without one. An unused one goes without asking; the last can't.
5. **Physics layers** are 32 rows, each a name box. They're only named.
6. **A plugin declares its values** as a struct, like a component's, with the
   same hints; the editor draws it as the Inspector would, and saving,
   loading, and packing come with it. **A game's own code can too.**

   ```csharp
   [ProjectSettings("Foliage")]
   public partial struct FoliageSettings { … }

   FoliageSettings settings = ProjectSettings.Get<FoliageSettings>();
   ```

7. **In the file,** `"Settings": { "Foliage": { "TrampleDistance": 48 } }`:
   only what differs from the starting values, and a plugin that's turned off
   keeps its own.
8. **Foliage's** are Trample Distance (32 m, from 8 to 128) and Trample
   Patches (64, from 1 to 1024), under Trampling. A change shows at once in
   the scene view.
9. **While the game plays in the editor, the whole window is greyed out,**
   chosen over tuning values during Play (which 8 once allowed).
10. **The window's look:** a sorting layer's row has a grip, its name (a
    double-click renames it), a checkbox under each of the Y Sort, Behind 3D,
    and Unlit columns, and a bin; a line shows where a dragged row will go.
    The last layer's bin, and + Add at 32, are greyed out. Physics layers are
    numbered 0 to 31. The section open last is remembered.
11. **A sorting layer can't take another's name** ("There's a layer named
    Default already", in the status bar) or an empty one: the old one stays.
12. **If a scene or prefab that needs rewriting can't be** (damaged,
    read-only, a compiled plugin's), the move or delete doesn't happen, and
    the Console names the file.
13. **Editor code hears of a change** through `EditorContext`'s
    `SettingsChanged`, undo and redo included. In a game nothing changes while
    it runs.
14. **`ProjectSettings` is in `Crucible.Assets`.** A value of the wrong kind
    in the file is one error in the log, and its section runs on its starting
    values.
15. **In a component the editor doesn't know** (its code is missing), a value
    named `SortingLayer` is updated as one.
16. **Undoing or redoing a move or delete that can't be written** changes
    nothing, and the Console names the file. The step stays.
17. **A component saved by an older version of its code** is written as it is
    now, with its layer; the rest of the file stays as it was.
18. **A plugin's or the game's value that differs from its starting one** has
    the Inspector's bar, and Revert in its right-click menu.
19. **The list:** the sections under PLUGINS and under the project's name are
    in alphabetical order; a heading with nothing under it is left out. Of
    two with one name, the first is shown (plugins before the game) and the
    Console says so.
20. **During Play, undoing or redoing one of the window's changes** does
    nothing, and the status bar says why: stopping puts the scene and the
    history back as they were.
21. **A sorting layer in a plugin's or the game's settings** follows a move or
    delete as a scene's does. The question before deleting counts only
    entities.
22. **Entities copied in the editor** follow too: the clipboard's text is
    rewritten if it's still what the editor copied.
23. **The list on the left** is a lighter column than the page. It was the tab
    strip's color at first, and read as part of the frame.

The wording, as settled:

| Where | Text |
|---|---|
| Input Actions | The game's input asset |
| UI Theme | The game's theme, over the engine's own |
| Sorting Layers | Sprites in a lower row draw in front. Drag to reorder. |
| Y Sort | Sprites lower on the screen draw in front |
| Behind 3D | Drawn under the 3D, through a pixel camera |
| Unlit | 2D lights don't change it |
| + Add | Makes "Layer 2", "Layer 3"… |
| Trample Distance | How far from the camera plants are pressed, in meters |
| Trample Patches | The most trampled squares of 4 x 4 m drawn at once, nearest first; each is 2 KB sent to the graphics card every frame |
| Deleting | Delete the sorting layer "Characters"? 14 entities in 3 scenes and prefabs are on it. They move to "Default". (Cancel, Delete) |
| One entity, one file | 1 entity in 1 scene is on it. It moves to "Default". ("in 1 prefab"; "14 entities in 3 scenes are on it. They move to…") |
| Can't rewrite | The sorting layers weren't changed: Scenes/Level.crscene can't be read: <reason> (or "can't be written: <reason>", or "is in a compiled plugin") |
| Wrong value | The settings for Foliage can't be read, so its starting values are used: TrampleDistance: expected a number |
| Same name | Two settings are named Combat: Dialogue.CombatSettings and MyGame.CombatSettings. Only the first is shown. |
| Undo during Play | Stop playing to change the project's settings |
| A type that isn't one | Dialogue.Speeds isn't marked [ProjectSettings] |
| Not values at all | expected the settings of Foliage; for all of `"Settings"`, expected an object of settings |
| Undo steps | Change <setting>, Add / Delete / Move / Rename Sorting Layer, Rename Physics Layer |
