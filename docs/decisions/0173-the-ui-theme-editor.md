# 0173 — The UI Theme Editor, and opening assets outside the editor

**Status:** Accepted (2026-12-15), the owner's choices; names settled as
drafted (docs/naming.md). The theme editor's form (its section below, and
the as-built notes on writing the file, tokens, and the toolbar) is
superseded by ADR 0174: themes are edited as text beside the preview. Add
Font and Theme, Open Theme, and the Assets menu items stand.

## Context

Trying the UI Layout Editor (ADR 0167) on an existing project, the owner
met its "No font" message: ADR 0168 gives a starter font and theme only to
projects made with New Project, so every older project (the samples
included) has none, and the fix meant writing a `.crstyle` by hand, copying
a font, finding the file's GUID, and choosing the theme in Build Settings.
More generally, themes, input action assets and shaders are edited only by
hand, and nothing in the editor even opens them: double-clicking an asset
with no editor does nothing, and there's no way to reach its file.

## Decision

Decided with the owner (2026-12-15):

### Add Font and Theme

- The UI Layout Editor's "No font" message gets a button, **Add Font and
  Theme**, only when the project has **no UI theme set**. It does what New
  Project does (ADR 0168, `Shell.AddStarterUI`): Noto Sans and its licence
  into `Assets/Fonts/`, `Assets/UI/Theme.crstyle` with a `"*"` style
  setting that font, chosen as the project's UI theme. Files already there
  are reused, never overwritten.
- When a theme is set but gives no font, the editor doesn't change it: the
  message gets **Open Theme**, opening it in the UI Theme Editor.

### Opening an asset outside the editor

- Assets' right-click menu gets, for every asset, **Open in Default App**
  (the system's own opener: `xdg-open` on Linux, the shell's "open" on
  Windows, which asks for a program the first time for a kind it doesn't
  know) and **Show in Folder** (the file manager at the file).
- Double-click is unchanged: it opens Crucible's own editors only, and does
  nothing for an asset without one.

### The UI Theme Editor

A workspace tab like the UI Layout Editor (ADR 0167) and the animation
state machine editor (ADR 0165), for `.crstyle` files: opened by
double-click, **Edit UI Theme**, or **Open Theme**; made with **Create >
UI Theme** (`New UI Theme.crstyle`, one empty `"*"` style, not chosen as
the project's theme).

- **Left:** the theme's **Tokens** (a name and a value: colour, number or
  text) and its **Styles** in file order, shown by selector, dragged to
  reorder, since order breaks ties between equally specific styles.
- **Middle, a live preview** of the theme as it's edited: **Controls**, a
  built-in page of every control, each also disabled; or any `.crui` in the
  project, picked from a list. Pointing at a control shows `:hover` and
  `:pressed`.
- **Right, the selected style:** its selector as text, checked as typed (a
  selector that won't parse is marked and says why, and the file isn't
  changed until it does); its properties with the layout editor's typed
  fields and Add Property…, each able to use a token of the right kind
  (with `/N%` opacity for colours); and its transitions (a duration and
  easing per property).
- **Applied Styles:** clicking an element in the preview lists the styles
  that match it, most specific first, each property crossed out where
  another style wins; clicking one selects that style.
- Its own undo history, Ctrl+S, and the tab marked while unsaved, as the
  other workspaces. The file stays JSON in the same key order; the game's
  UI in Play reloads from it as before (ADR 0167).

## As built

- **Writing the file.** The editor keeps the file's tokens and styles in
  order and writes them back as the hand-written themes are laid out: one
  token a line, a style on one line when it fits in 120 characters,
  otherwise its `Selector`, `Set` and `Transitions` a line each. A theme
  written that way saves back byte for byte (`UIThemeFileTests`).
  Comments are read past but not kept (System.Text.Json has no
  comment-preserving writer), so a theme with comments says in the
  toolbar that saving there drops them.
- **The preview's theme** is the file's over the default theme, as the
  game gets it (`GameUI.OverDefault`, shared with `GameUI.ReadTheme`); a
  file that won't read keeps the last good theme and says why. Applied
  Styles lists the default theme's matching styles too, marked and not
  selectable. A value is marked overridden when a style listed above it
  sets the same property, or code set it on the element.
- **Tokens** show a colour, number or text field by what their value
  looks like; a property's token choice lists only tokens that read as
  its type, following tokens that name other tokens. Renaming a token
  renames its uses in tokens and styles, as one undo step.
- **The toolbar** says every problem at once, comments first, so a theme
  with comments and no font says both.
- **Found while building:** the asset database read a self-identifying
  file's `$guid` with a reader that rejected comments, so a theme or
  layout with a comment before it threw out of Refresh. `Scene.ReadId`
  now skips comments, and JSON it can't read there gives no ID (the file
  is skipped with a warning) instead of throwing.
- **Checks:** `launcher.jit.ui-theme` (`UIThemeWorkspaceChecks`, 27
  checks on a copy of the Diorama) covers Create, tokens, selectors,
  hover and Applied Styles, moves, transitions, undo, save, a project
  layout in the preview, Open Theme, and the Assets menu items. The
  checks never run Open in Default App or Show in Folder, which would
  open windows on the machine running them.

## Consequences

- An older project gets game UI text in one click from the layout editor;
  a project with its own theme is never edited behind its back.
- Shaders and input action assets are reachable from the editor (Open in
  Default App) without an editor of their own; an input actions editor is
  still to come.
- The layout editor's typed property fields are shared with the theme
  editor rather than copied.
