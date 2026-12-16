# 0175 — Panning UI previews, and the Fill screen size

**Status:** Accepted (2026-12-16), the owner's choices; names settled
(docs/naming.md). Supersedes ADR 0174's decision 4 on the wheel.

## Context

ADR 0174 had the wheel zoom a UI preview and a middle-button drag pan it.
Panning was easy to miss and impossible on a trackpad. And a fitted
16:9 screen in the theme editor's narrow preview column left wide empty
bands above and below it.

## Decision

Decided with the owner (2026-12-16), for the theme and layout editors'
previews alike:

1. **The wheel pans, Ctrl+wheel zooms,** as in design tools. The wheel
   moves the screen up and down, Shift+wheel sideways, and a trackpad's
   two-finger scroll both ways, the same directions as the editor's
   scroll views. Ctrl+wheel zooms about the pointer. A middle-button
   drag still pans, and so does a left drag with Space held; left clicks
   otherwise still pick elements. However far it's panned, a corner of
   the screen stays in sight.
2. **A "Fill" screen size** lays the UI out at the preview's own size, so
   it fills the preview with nothing around it, at 100%. It follows the
   preview as the tab is resized. The fixed sizes (1280×720 and so on)
   and the Game panel's stay, for checking real resolutions. Fill is the
   theme editor's default; the layout editor keeps 1920×1080.

## Consequences

- Panning a fitted screen holds it at the fitted size and leaves Fit's
  fitting; **Fit** brings that back.
- At Fill, a layout sized for a wide screen may overflow a narrow
  preview, as it would on such a screen; choosing a fixed size shows it
  as shipped.
