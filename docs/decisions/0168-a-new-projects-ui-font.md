# 0168 — A new project's UI font

**Status:** Accepted (2026-12-14), the owner's choice among three
options. Name settled: `Assets/UI/Theme.crstyle` (2026-12-14;
docs/naming.md).

## Context

Game UI had no default font (open items, found building ADR 0167). Text
is drawn only if a style gives an element a `Font` or code sets
`UIRoot.DefaultFont`, and the engine ships no font, so a new project's
labels and buttons drew no text, with nothing saying why. The layout
editor's preview borrowed the editor's font, so a layout could show text
there and none in the game. And the style importer didn't record the fonts
a theme names, so cooking could leave out a font only a theme used.

The options put to the owner:

- **A starter font in new projects:** New Project copies a font into the
  project and writes a theme that uses it. The project owns it, and a game
  pays for it only if it keeps it.
- **A font built into the engine:** every project shows text with no
  setup, but every shipped game carries the font (620 KB for Noto Sans),
  even one with its own.
- **A project setting:** a "Default font" beside the UI Theme. Clearer
  than a style rule, but it does what a theme's `"*"` rule already can.

## Decision

Decided with the owner (2026-12-14): **a starter font in new projects.**

- **File > New Project** adds, besides the empty folders:
  - `Assets/Fonts/NotoSans-Regular.ttf` (the editor's own, ADR 0057) and
    its licence, `Assets/Fonts/OFL.txt` (SIL Open Font License 1.1: free
    to ship with a game, the licence kept beside it);
  - `Assets/UI/Theme.crstyle`, one rule, `"*"` (every element) setting
    that font, chosen as the project's UI Theme (ADR 0167).

  They're ordinary assets: a game changes the font, restyles the theme,
  or deletes both. `Project.Create` itself (tests, the manual's reference
  project) stays empty; the starter comes from the editor, which has the
  font.
- **The engine still has no font.** Projects made before this, or that
  delete the starter, get a warning in the Log the first time the game's
  UI has text with nothing to draw it, once per run.
- **The layout editor's preview borrows nothing.** It draws as the game
  would, and its toolbar says when text has no font.
- **The style importer records the assets a theme's styles name**
  (fonts, also through tokens), as the layout importer does, so cooking
  packs them. Its version goes to 2 so existing themes import again.

## Consequences

- A new project shows text in game UI and the layout editor with no
  setup, and cooks the font with it.
- Every new project carries 620 KB of font until it's replaced. Noto Sans
  Regular covers Latin, Greek and Cyrillic; other scripts need a font of
  the game's choosing (there's no font fallback, ADR 0057).
- Existing projects (the samples) are unchanged; those with game UI text
  set their own font already.

## As built (2026-12-14)

- `Shell.AddStarterUI` (in `Shell.Projects.cs`), called by
  `Shell.NewProject`; `Shell.StarterFont`.
- `Theme.References()` (internal); `StyleImporter` version 2.
- `UIRoot.TextLacksFont` (internal), set by `ShapedText`; `GameUI` warns
  once per run; `UILayoutPreview.LacksFont` and the workspace's toolbar.
- Checks: `NewProjectChecks` (the starter files, the theme chosen, its
  font recorded), `GameUIChecks` (the warning, once),
  `UILayoutWorkspaceChecks` (the toolbar without a font, then quiet with
  one); `StyleImporterTests.TheFontsAThemeNamesAreRecorded`.

## Addendum: what a layout reload leaves behind (2026-12-14)

Two leftovers from ADR 0167 (open items), decided with the owner the same
day:

- **A table property a changed file drops goes back to its default.**
  When a layout is built again, a kept element's styled values were
  already cleared, but a layout-table property (`Text`, a slider's
  `Minimum`, a spinner's `Options`) that the old file set and the new one
  doesn't kept its old value. Now it's copied from a new element of the
  same type. Only what the old file set is reset: a value that game code
  set and no file did (a tooltip set in code) stays. Chosen over
  resetting every table property, which would also wipe what code set.
- **An image's texture follows the UI tree.** A layout's `Texture` called
  `AcquireTexture` and nothing released it: every rebuild acquired it
  again, and a dropped layout, or the editor's preview, kept it for good.
  Now `Image.TextureAsset` (name settled by the owner) names the asset; the image
  acquires it while it's in a root's tree and releases it when it leaves,
  as `ShapedText` does a font. `Image.Texture` stays for a handle the
  caller owns; setting it lets go of a `TextureAsset`. Chosen over
  `UILayout` owning its textures with a `Release()` a game must
  remember to call.

As built: `LayoutProperty.Reset` (each table property copies its value
from a fresh element), `UILayout` keeping the file it was built from;
`Image.TextureAsset`, acquired in `OnAttached`, released in
`OnDetached`. Checks: `UILayoutAssetTests` (dropped values reset, code's
kept), `UILayoutWorkspaceChecks` (a texture not held before it's shown,
released when a changed file drops it and when it's taken off the
screen).
