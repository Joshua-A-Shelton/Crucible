# 0189 — 2D ribbons, sprites' animation windows, and folding sections

**Status:** Accepted (2026-12-26). Each choice below was the owner's, most
before building, and the changes after trying it by hand.

## Context

The Particles plugin had a ribbon for 3D games only (ADR 0185). A 2D sword
swing wants one too, and wants it tied to the frames it strikes on, which
sprite clips couldn't say: they had events, but no windows (ADR 0107).

## Animation windows

1. **A sprite clip has them**, as 3D clips do (ADR 0081): a name, and the
   first and last of the clip's frames it covers, numbered from 0. They're
   made in the Sprite Sheet Editor and kept in the sheet's import settings.
2. **They follow their frames.** An end moves with its frame; one whose
   frames are all removed goes with them. An end pushed past the other takes
   it along. Two on a clip may have the same name, for one with two strikes.
3. **The same events, calls, and closing** as a 3D clip's. A 2D hitbox or
   ribbon listens to the nearest `SpriteAnimator` or `Animator` at or above
   it. Who a hitbox belongs to is found as before. One list offers every name
   in the project, models' and sprites'.
4. **They're called animation windows everywhere, never only windows** (the
   owner, after trying it): the word is the screen's too. `Hitbox.Window` is
   `AnimationWindow`, `Animator.OpenWindows` is
   `Animator.ActiveAnimationWindows` ("open" could be read as an order), and
   so on (`docs/naming.md`).
5. **Files with the old names are still read**, and get the new ones when
   they're saved. C++ components had no way to say so:
   `CRUCIBLE_FORMERLY_NAMED`, as C#'s `[FormerlyNamed]`.

## Ribbon2D

6. **Its own component**, not a setting of `Ribbon`: a `Texture`, a sprite
   material or none, 2D lights unless `Unlit`, and sorting. Everything else is
   as the 3D one.
7. **Sizes are in pixels of its texture.** Without one it's a solid band, and
   a pixel is a pixel camera's, or 1/16 of a meter.
8. **Its path isn't snapped** to a pixel camera's grid; it's drawn through the
   camera, so its edges are.
9. **`Facing`** is across its path, or along the entity's X or Y.
10. **It's behind its own entity's sprite** where nothing else decides.
11. **`MaterialDataOverLife`** gives its material a value along it, and a
    second that's random for each ribbon, as a 2D effect's has.

## Use Sprite Layer

Trying it in the Crossing sample, the hero went under the bridge and the
trail stayed on it: the game moves the sprite between sorting layers, and the
trail had its own.

12. **`UseSpriteLayer`**, on to begin with, on `Ribbon2D` and
    `ParticleEffect2D`: drawn in the layer of the nearest sprite, on its
    entity or above it. `OrderInLayer` counts from the sprite's, and in a
    layer sorted by height it's the sprite's height that counts, so a sword's
    trail doesn't flip in front of its bearer mid-swing.
13. **Without a sprite its own `SortingLayer` counts**, and only then, or with
    the box unticked, does the Inspector show that field.
14. **Each part of a trail stays in the layer it was laid in.** Coming out
    from under the bridge, what's still under it stays under it. An effect
    changes layer whole: it sorts as one.

## Folding sections

The card had 14 rows and a graph.

15. **`[Section("…")]`** (`CRUCIBLE_HINT_SECTION`) on a component's field
    starts a section that folds, holding the fields up to the next. A custom
    card makes one with `DrawerContext.Section`.
16. **Always closed at first**, and not remembered. Its whole row is clicked.
    One with nothing to show is gone. On a prefab instance a closed one's name
    is marked for a change inside it, with a changed field's bar. What's inside
    is indented.
17. **Both ribbons' cards** show their six main fields, then Over life, Look,
    and (in 2D) Sorting. A 3D ribbon's `Material` is on top, as it shows
    nothing without one. `TextureLength` shows once there's a texture or
    material.
18. **The Inspector's column of names is 120 pixels wide**, was 92, and the
    panel as much wider in the default layout.

## As built

- **A strip is a sprite run** (`SpriteRun::strip`): its points are where
  sprites' instances are, 64 bytes each, and the sprite shader makes the
  vertices from two of them. So it sorts, lights, and takes sprite materials as
  sprites do. A trail that changes layer is a strip for each part.
- **Both kinds share the trail** (`Trail`) and the systems that fill it.
- **Ordinary sprites cost about what they did.** On an RX 7900 XT (Vulkan, the
  mean of four runs, a frame), 400 sprites filling 2048 × 2048 took 2.13 ms
  before and 2.16 after, and 100,000 small ones 9.5 and 10.0, where runs differ
  by as much. The first version drew a strip's pixels in a branch of their own,
  texture read and all, and slowed every sprite's by a tenth; now that branch
  only changes what the shared path reads.
- **3D ribbons cost 6% more to step**, 1,000 of them 0.32 ms rather than 0.30,
  spread over the background threads.
- **Animation windows on clips** are the same `WNDW` section in both files.

## Limits

- With several ribbons selected, the card is made from the fields alone: a
  graph for each curve, and `TextureLength` and `SortingLayer` always there.
- `[Section]` works on a component's own fields only, not in import settings.
