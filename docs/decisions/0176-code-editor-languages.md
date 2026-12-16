# 0176 — Languages for the code editor: highlighting, completion, inline editors

**Status:** Accepted (2026-12-16), the owner's choices; names settled
(docs/naming.md). Supersedes ADR 0174's color helpers (gutter swatches
and underlines). Shaders got their language in ADR 0177.

## Context

The text-based theme editor (ADR 0174) worked but was unwieldy: nothing
helped with what to type, and colors were picked from swatches in the
gutter. The owner wants the editor's bones reused for other text assets,
shaders first, so it should speak different languages, each with its own
highlighting, completion, and inline editors (a color's square in the
text that a click picks).

## Decision

Decided with the owner (2026-12-16):

1. **Highlighting through coloured ranges in the engine.** The engine
   drew a text layout in one color. `Canvas.DrawText` gains an overload
   taking `TextSpanColor`s (start, length, color) over the layout's text;
   the native glyph writer colors each glyph by the span holding it, so
   it costs what one color does. A language splits its text into tokens
   of a `CodeTokenKind`, and the editor theme's `code-<kind>` tokens
   (`code-comment`, `code-string`, …) color them, so Editor.crstyle
   decides the look.
2. **Completion as you type, and on Ctrl+Space.** A list opens under the
   word when typing starts something the language can complete, narrowed
   as you type (prefix matches first, then other matches); Up and Down
   choose, Enter or Tab writes the choice, Escape closes it.
3. **An inline color square.** A small square of the color sits in the
   text just before each color value, the text after it moved aside;
   clicking it opens the color picker (a token reference's goes to the
   token). The gutter's swatches and the underlines are gone; the gutter
   keeps line numbers and the error mark.
4. **The language interface now, the theme its first language.** Shaders
   get theirs when shader editing is designed (opening `.slang` files,
   compiling, Slang's errors).

## How it maps

- `ICodeLanguage` (editor) has two calls: `Read(text)` returns the
  tokens, inline editors (`CodeInlay`), and end-of-line notes
  (`CodeHint`); `Complete(text, caret, asked)` returns the word's span and
  its choices (`CodeCompletion`, `CodeChoice`), or null. `asked` is
  Ctrl+Space; typed, a language offers only where a list helps.
- Gaps: the native shaper learned `shapeTextWithGaps`, empty space before
  given characters; the caret, hit testing, and line widths move with
  it. `TextField` takes gaps and span colors through internal hooks, so
  only the editor uses them.
- The completion list is drawn by the editor over its text rather than
  as a popup, since a popup takes the keyboard and typing must go on.
- `ThemeLanguage` lexes JSON with comments as far as it goes, tracking
  where the caret is (the file, a style, its `Set`, `Transitions`, one
  transition, a selector) to choose what to offer: the properties a
  selector's control has (a styled property's owner type, all of them
  for `*`), enum values, project fonts, tokens after `@`, `:states`. A
  key written in an unclosed string is closed with its `":`.

## Consequences

- A new language is a class: its lexer, its kinds, its completions.
  Shaders will want kinds the theme doesn't use (`Type`, `Function`,
  `Preprocessor`), which are there with editor colors already.
- Inline editors are color squares only for now; another kind (a number
  dragger, say) extends `CodeInlay` when a language needs it.
- Engine fix found on the way: the engine's control list (`UILayout`) was
  marked registered before it was filled, so a second thread could see
  it empty; registration now holds a lock.
