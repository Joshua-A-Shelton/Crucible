# 0174 — Themes edited as text, and zooming UI previews

**Status:** Accepted (2026-12-16), the owner's choices; names settled
(docs/naming.md). Supersedes ADR 0173's theme editor form. How the
previews zoom and pan (decision 4) is superseded by ADR 0175; the color
helpers in decision 3 (gutter swatches, underlines) by ADR 0176's inline
squares.

## Context

The first UI Theme Editor (ADR 0173) edited a `.crstyle` through a form:
a list of tokens, a tree of styles, typed fields for each property. Trying
it, the owner found it wasn't what they had in mind. Saving through the
form rewrote the file and dropped its comments, and a form is slower than
typing for a format this small. What they wanted was how the editor's own
theme is worked on (ADR 0129): text, with the look changing as it's
edited, but inside the editor instead of an outside text editor, and with
helpers such as a color picker. The live preview was right; it couldn't
zoom.

## Decision

Decided with the owner (2026-12-16):

1. **The theme tab is text beside its preview.** The form is removed. The
   tab shows the file's text on the left, the live preview in the middle
   (Controls or a project layout, as before), and Applied Styles on the
   right. The preview reads the text again on every change; while the
   text doesn't parse, it keeps the last theme that did, and the line
   that's wrong is marked and named in the toolbar. Saving writes the
   text exactly as typed, so comments and layout are kept.
2. **A code-style text editor (`CodeEditor`),** an editor control reusable
   for other text assets: Noto Sans Mono (OFL, from the Noto project, as
   Noto Sans is), line numbers, no wrapping (it scrolls both ways), Tab
   indenting two spaces and Shift+Tab taking them away, Enter keeping the
   line's indent, and the wrong line marked.
3. **Helpers in the text:**
   - **Colors:** each color written in hex, or token naming one, is
     underlined in its color and has a swatch in the gutter. A hex
     value's swatch opens the color picker, which rewrites the value in
     place (a drag undoes as one step); a token reference's swatch takes
     the caret to the token.
   - **Fonts:** a style's `Font` GUID is named by its file after the line;
     a click lists the project's fonts and writes the chosen one's GUID.
   - **Applied Styles:** clicking an element in the preview lists the
     styles that match it, most specific first, values as written,
     overridden ones marked; a style's button takes the caret to its line.
4. **UI previews zoom,** the theme editor's and the layout editor's alike:
   the wheel zooms about the pointer, a middle-button drag pans, and the
   toolbar shows the zoom with **Fit** and **100%** (one screen pixel to
   one of the editor's).

## How it maps

- `CodeEditor` wraps a multi-line `TextField`, which already has the
  caret, selection, clipboard, IME text, and undo; the engine's text field
  gained two internal hooks for it, a font loaded in code and an
  undoable replace whose runs can undo as one.
- `ThemeText` reads the text with the JSON reader, comments skipped, as
  far as it goes (half-typed text still has its earlier styles found),
  recording each style's start and each token and value's span. It turns
  `Theme.Parse`'s errors (`Styles[3] (Button).Set.Bckground…`, a token's
  name, JSON's line number) into the place to mark.
- A theme's `$guid` is its asset ID. Text whose `$guid` isn't the tab's
  asset (a theme pasted from elsewhere) is warned of in the toolbar:
  saving it would make it a different asset, and what used this one
  would lose it.

## Consequences

- Themes keep their comments and their authors' layout; the text is what
  the documentation shows, so nothing in the editor needs translating.
- `CodeEditor` is there for the next text assets (input actions,
  shaders) without an editor of their own yet.
- The structured form's file writer and its tests are gone; the layout
  editor keeps the shared typed fields (`PropertyFields`).
