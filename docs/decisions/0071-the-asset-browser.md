# 0071 — The asset browser

**Status:** Accepted (2026-11-09); built. Names settled by the owner as
drafted, including those added while building (docs/naming.md). Amended
(2026-12-02): files and folders rename and delete from their tiles and
the folder tree, and Create > Folder makes folders (see the end); tried
by hand by the owner, names settled as drafted (2026-12-02).

## Context

M7 step 5: the project's assets browsed in the editor, imported again when
files change, and models dragged into the scene. It decides drag and drop
and file watching. The asset database already listed, refreshed, and
imported; the UI's drags lived inside single controls; tab drags already
crossed OS windows through the platform's window drag (ADR 0066).

## Options

**Layout:** two panes (a folder tree, a grid of tiles); one tree; or a
grid with a breadcrumb.

**Watching:** .NET's `FileSystemWatcher`; a rescan when the window regains
focus only; or a native watcher of our own.

**Drag and drop:** in Crucible.UI, for games too; or inside the editor.

**Placing in the viewport:** on what's under the pointer; on the ground
plane; or a live preview that follows the pointer.

## Decision

1. **Two panes:** folders on the left (a `TreeView`), the folder's
   subfolders and files as `AssetTile`s on the right, a breadcrumb above.
2. **`FileSystemWatcher`** (`AssetWatcher`): changes reported once they've
   stopped for 0.3 s; the database then rescans and imports. Everything is
   rescanned when a window regains focus (a new platform event,
   `WindowFocusGained`) or the watcher's buffer overflows, and on Refresh.
3. **Drag and drop in Crucible.UI:** `UIRoot.BeginDrag(payload, preview)`,
   `CancelDrag`, `IsDragging`; elements with `AllowDrop` get `DragEnter`,
   `DragOver` (setting `DragEvent.Accepted`), `DragLeave`, and `Drop`.
4. **A live preview:** a model or prefab dragged into a viewport is
   instanced at once and follows the pointer, landing on what's under it.

## Details

- **Drags:**
  - starting one lets go of the pressed element; moves then go to the
    nearest element under the pointer that allows drops;
  - releasing checks the target once more, then drops if it accepted;
    Escape cancels; a preview element follows the pointer, beside it;
  - **between windows:** when the pointer leaves its window, the root
    tells its host (`DragOutside`); the editor's shell then starts a
    platform window drag with no window attached, and carries the drag to
    whichever of its windows the platform reports it over
    (`ContinueDrag`, `DropAt`). Where window drags aren't supported, a drag
    stays in its window.
- **Picking for placement:**
  - `PickResult.depth`: the pick step writes depth to a second target
    beside the entity IDs, and both pixels are read back (the depth at
    offset 512, where D3D12 wants copies placed). Reverse-Z with no far
    plane, so the distance along the view axis is near ÷ depth;
  - `setSurfacePickExclusion`: entities picking looks through (the
    instance being placed, which is always under the pointer). The draw
    list now keeps a CPU copy of its instance list, so batches holding an
    excluded entity are drawn one instance at a time without it;
  - the instance lands on the picked surface; over nothing, where the
    pointer's ray meets the ground plane (y = 0); looking up at nothing,
    10 m ahead. It's asked again every frame, so a still pointer follows
    a moving scene.
- **Placing:** leaving the viewport removes the instance unrecorded;
  dropping keeps it as one step ("Place House") and selects it. A drop on
  the hierarchy places it under the row (at its parent's origin), or at
  the top below the rows.
- **Tiles:**
  - kinds by importer and extension: Folder, Model, Prefab, Texture,
    Scene, Shader, Font, Style, Material, File;
  - a texture shows its own image (acquired from the renderer); the
    others a drawn icon (a folder, a cube, a landscape, a page);
  - a click selects (the status bar shows its path, importer, and import
    state); a double-click opens a folder or a scene (asking about unsaved
    changes); the right-click menu has Open, Reimport, and Refresh.
- **Reimporting:** `AssetDatabase.Import(id, force)` imports even an up-to-date
  asset. After a refresh, prefabs are read afresh; instances already placed
  keep what they were made from.

## Why

Two panes are what both big engines' browsers show and fit a docked
panel. .NET's watcher needs nothing new and works under AOT; the focus
rescan covers what watchers can drop. Drag and drop in the UI library
serves games' own interfaces too. The owner chose the live preview, as
Unity places assets.

## Not yet

- Rendered thumbnails of models, and a drop preview in the hierarchy.
- Already loaded meshes and textures reloaded after a reimport (step 6
  clears render caches): until then, a changed model shows after a restart.
- Moving files between folders in the browser (renaming and deleting
  came with the 2026-12-02 amendment).
- Cross-window drags on platforms without window drags (`None`).

## As built

- **Native:** `PickResult.depth`, `setSurfacePickExclusion`, the pick
  shader's second target, `DrawList::entities`, the event
  `WindowFocusGained`.
- **Engine:** `UIRoot.BeginDrag`, `CancelDrag`, `IsDragging`,
  `DragPayload`; `DragEvent`; `UIElement.AllowDrop` and the four drag
  events; `AssetDatabase.Import(id, force)`.
- **Editor:** `AssetsPanel`, `AssetTile`, `AssetDrag`, `AssetWatcher`; the
  shell's `AssetsChanged`, `RefreshAssets`, `Reimport`, `CanPlace`,
  `Placing`, `Place`; commands `Assets.Refresh` and `Assets.Reimport`.
- **Tests:**
  - **native:** a pick's depth, and excluded entities looked through
    while others in their batch aren't;
  - **`DragDropTests`:** targets entered, moved over, and left; drops only
    where accepted; Escape; the preview; drags carried in from another
    window;
  - **`AssetWatcherTests`:** changes reported once settled; hidden files
    ignored; MarkAll;
  - **`AssetBrowserTests`:** where a placed model lands;
  - **`launcher.jit.assets`:** on a copy of the Diorama's project (never
    the sources): folders and tiles, a copied file noticed and imported,
    a texture not placed, Escape, a house placed under the pointer and
    following it, dropped as one undo step, removed on leaving, and
    placed under a hierarchy row; saved as `assets.png` mid-drag.
- **Tried by the owner on KWin (2026-11-09):** dragging from a floating
  Assets window into the main window placed nothing; afterwards clicks
  and drags were dead; and placing in the viewport stuttered. Fixed:
  - **the stutter:** every pointer move asked for a new pick and moved the
    frame the answer had to come from, so while the pointer moved no
    answer was ever new enough. Each frame's ask now remembers its pixel,
    and every new answer is used with the pixel it was for;
  - **dead clicks:** once the platform drag takes the pointer, the source
    window never sees the release, so its UI stayed mid-drag and ate the
    next press. A press during a drag now ends it and acts as a press
    (`DragDropTests`); a carried drag no window holds is forgotten;
  - **between windows:** with `CRUCIBLE_DEBUG_DRAGS=1`, the carried drag,
    the main window's handling of it, and where the placed asset lands are
    logged. With the fixes above, the owner's next drag from the floating
    window placed the house; `launcher.jit.assets` checks a drag carried
    in from another window.
- **Tried again by the owner on KWin:** drags from the floating window
  then worked every other time. Two causes:
  - **placing began only on entering the viewport**, which a drag handed
    over between windows could miss: the viewport now also begins placing
    on a move over it (`launcher.jit.assets` checks it);
  - **SDL drops the click that focuses a window** (on Wayland, Windows,
    and X11, unless `SDL_MOUSE_FOCUS_CLICKTHROUGH` is set). After a drop
    KWin focused the main window, so the next press on the floating one
    only focused it. The editor's launcher now sets the hint (games keep
    SDL's default); every drag then worked.
- **Tried again by the owner on KWin:** dragging from the floating
  window, placing in the main window (smooth), a file copied in being
  noticed, and a model dropped on a hierarchy row all work. The copied
  image (250×250) couldn't import as block-compressed, as designed, but
  its failure was logged at every rescan (window focus changes rescan):
  a failure is now logged once, until its message changes or it imports.

## Amendment: renaming and deleting (2026-12-02)

Asked for by the owner: the panel couldn't rename or delete. Options were
an undo step or a confirmation prompt for Delete, and a dialog or the
tile's own name for Rename; the owner chose an undo step and in place.

- **Delete** (a tile's menu, or Delete on a focused tile) removes the file
  with its `.crmeta` sidecar, or the folder with everything in it, at
  once. The undo step keeps every file's bytes, so undo writes them back
  exactly, asset IDs included. The status line says what went: "Deleted
  Textures/Leaves.png: Ctrl+Z brings it back", or "Deleted Models (10
  files): …" for a folder. Memory is the price; an asset folder's bytes
  are small next to what the editor already holds.
- **Rename** (a tile's menu, or F2) turns the tile's name into a text
  field with the name selected, a file's extension left out. Enter keeps
  it and Escape doesn't; focus leaving keeps it, as in the Hierarchy. The
  sidecar moves with the file, so its asset ID and everything referring
  to it stay; a folder moves whole. The open scene's path follows when
  it, or a folder holding it, is renamed. One undo step moves it back.
- **Refused**, saying why in the status line: read-only assets (a
  compiled plugin's, the game's in a mod project), a name already taken
  (compared ignoring case, as Windows does), a changed extension (it
  would change the importer), and names that are empty, start with `.`
  (the panel hides those), or hold `/ \ : * ? " < > |`.
- Keys on a focused tile are its own: F2 and Delete there don't reach
  the scene's Rename and Delete.
- A folder whose name only changes case moves through a passing name
  (`.tmp-rename`, hidden like other `.tmp-` names), since Windows calls
  the old and new names the same folder.
- **The folder tree** (added after the owner's first try, 2026-12-02:
  they looked for Rename on a folder's row, which had no menu): a row's
  right-click menu has Rename (in place in the tree), Delete, Create, and
  Refresh, and F2 and Delete work on a focused row. A root (Assets, a
  plugin's, the game's) has only Create and Refresh. Renaming the folder
  shown, or one holding it, keeps showing it under its new name.
- **Create > Folder** (asked for then too, the owner chose its place): the
  first item of every Create submenu (a tile's, a row's, and the empty
  space by the tiles, which now has a menu of its own for the folder
  shown). It makes "New Folder" ("New Folder 2"… if taken) as an undo
  step, shows it, and opens its name for typing. The panel holds back its
  refresh while a name is being typed, which would otherwise rebuild the
  tile out from under the field.

Checked by `launcher.jit.asset-files` (`AssetFileChecks`).
