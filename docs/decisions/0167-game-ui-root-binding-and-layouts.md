# 0167 — The game's UI root, data binding, and layout assets

**Status:** Accepted (2026-12-14), the owner's choice of what to build
before the vertical slice. Names settled as drafted (2026-12-14;
docs/naming.md). Built (2026-12-14): the root (c223bf9), binding
(354ecee), layout assets (b3ded02), and the layout editor (d58e812).

## Context

Three gaps in game UI, found by the engine review and the manual:

- **No UI root of the game's own** (open items, found writing the
  manual). To show UI, every game made a `UIRoot`, set its window, built
  its theme from a `.crstyle`'s bytes, inserted it into the render
  schedule after Tonemap, and removed it on Stop: the same fifteen lines
  in every game. In the editor's Play it was also wrong: the game is
  drawn inside the Game panel, but a root reads pointer positions in its
  window's coordinates, so only the engine, which knows where the panel
  is, can map the pointer for it.
- **No data binding** (review finding, "revisit before v1"). Controls
  are filled and read by hand each frame or on events, so an inventory
  list or a stat panel is all wiring.
- **Layouts are code only** (review finding, "revisit before v1").
  Themes are assets, but a screen's arrangement is built in C#, so a
  designer can restyle a HUD but not arrange it.

A turn-based RPG, the first game, is mostly UI, so all three come up on
its first day.

## Decision

Decided with the owner (2026-12-14):

### The game's UI root

- **The engine owns one root for the game, `GameUI.Root`.** Game code
  sets its `Content`. The engine sets its window and display scale, adds
  it to the render schedule as "UI" after Tonemap, and feeds it input
  through `UIInputSystem` as before. On Stop its content is cleared, so
  the editor's next Play starts empty.
- **Its theme is a project setting, `UITheme`**: a `.crstyle` asset
  layered over the default theme, set in Build Settings ("UI Theme") and
  carried to the game in its runtime settings like the input actions
  asset. In the editor's Play it reloads when the file changes, as the
  editor's own theme does.
- **In the editor's Play its pointer is mapped into the Game panel**:
  positions are taken relative to where the game's image is drawn, and
  scaled if the panel shows the image at another size.
- `UIRoot` stays public, for roots of a game's own (a second window, and
  later UI in the world).

### Data binding: polled

- **A binding is a function the UI calls once a frame**, and the control
  is touched only when the value changed:
  `health.Bind(() => world.Get<Health>(player).Current, v => $"HP {v}")`.
  Inputs take a second function that writes the value back
  (`volume.Bind(() => settings.Volume, v => settings.Volume = v)`).
  Lists bind a count and a function that fills an item
  (`ListBox.BindItems(count, bind)`), on top of `ListBox`'s existing
  `CreateItem` and `BindItem`.
- **Why polled, not observable values:** game state lives in plain
  struct components, which can't hold wrappers or raise change events. A
  polled binding reads them where they are. Its cost is one call per
  binding per frame; a HUD has tens.
- **NativeAOT-safe and allocation-free after warm-up:** bindings are
  delegates, not property paths found by reflection; a value is compared
  with the last one without boxing, and text is reformatted only on a
  change.

### Layout assets

- **A `.crui` file is a tree of elements** in JSON: each element's type,
  its `Name`, its classes, and its properties. The asset kind is "UI
  Layout"; it's imported like a theme and cooked into packages.
- **Properties reuse the theme's machinery.** Anything a style can set by
  name (`Margin`, `Background`, `Spacing`, ...) can be set in a layout
  without new code. A small table adds what styles don't set: `Text`,
  a slider's range, choices' options, grid rows and columns, and an
  element's place in its parent (grid cell, anchors).
- **Code loads and binds it:** `UILayout.Load(MyUi.Hud)` builds the tree,
  and `Find<T>(name)` returns a named element to bind or handle. The
  file holds the arrangement; behaviour stays in code.
- **Element types come from a generated table**, so loading works under
  NativeAOT: the engine's controls, and a game's own control types,
  registered the way its components are.
- **In the editor's Play a layout reloads when its file changes.**

### The UI Layout Editor

Built in this same piece of work (the owner's choice), a workspace tab
like the animation state machine editor (ADR 0165), opened from a `.crui`
(double-click, "Edit UI Layout") or made with Create > UI Layout:

- **Left, the element tree:** drag to reorder or re-parent, add from the
  element types, rename (F2), delete, duplicate.
- **Middle, a live preview** drawn with the project's UI theme at a
  chosen reference size (1280×720, 1920×1080, or the Game panel's).
  Clicking selects an element; an element inside an anchor panel can be
  dragged to move its offset. Elements in stacks and grids are placed by
  their parent, so they're arranged through the tree.
- **Right, the selected element's properties:** its type's own, its
  place in its parent, its classes, and style values set on it directly.
- Its own undo history and Ctrl+S saving, the tab marked while unsaved,
  as ADR 0165's workspace does.

## Consequences

- Games no longer wire a root; the manual's §10.8 example shrinks to
  setting content and binding.
- The UiShowcase sample keeps its own `UIRoot`: it tests the library at
  several scales on a headless surface, which the engine's root doesn't
  cover.
- A binding runs every frame even when nothing changed; a game with
  thousands of bound values should bind only what's visible.
- A layout's properties are only those with names, so a game's control
  type exposes its own by registering styled properties
  (`StyledProperty<T>.Register`); the layout table is the engine's.
- **As built:**
  - A game's element types need no attribute: every public,
    non-abstract element type with a public parameterless constructor is
    registered, the engine's by class name ("Button"), a game's by full
    name ("MyGame.UI.HealthBar").
  - A `.crui` keeps its GUID in its sidecar, as ADR 0165's state
    machines do; it imports into a `.crlay` holding the file's text.
    Element types and property names are checked when the layout is
    built, not on import, since a game's own types are only known to the
    running game.
  - A changed layout is built again in place: named elements of the same
    type, and the top element, are kept, so code holding them, their
    bindings, and their handlers carry on. Values set on them in code
    through styled properties are cleared; others (a label's text set in
    code) stay until the file sets them. ADR 0168 resets the table
    properties a changed file drops, and releases images' textures.
  - The preview also offers 2560×1440 and 1080×1920 (portrait).
  - The engine ships no font for game UI: a root's text needs a theme
    that sets `Font`, or a `DefaultFont` set in code. The preview falls
    back to the editor's font so text shows; the game doesn't (an open
    item). ADR 0168 resolves it: new projects start with a font, and the
    preview no longer falls back.
