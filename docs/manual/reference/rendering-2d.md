# 2D rendering components

The 2D path: sprites, the pixel camera, frame animation, and 2D lights.
It's built for **pixel art**: pictures stay on their pixel grid, their
colours stay exactly the texture's, and lighting changes a pixel at a
time.

## How 2D draws

Sprites are drawn by the **Sprites** render step, **after** the 3D image
has been tonemapped, so tonemapping and grading never change a sprite's
colours: a sprite under white light is exactly its texture. 2D and 3D
can be mixed in one scene (3D characters on a 2D background, or the
reverse), since both use the same transforms.

**Ordering** is by **sorting layer**, then **order in layer**, never by
depth. The project's sorting layers are listed in **File > Project
Settings…**, Sorting Layers, those in a lower row in front (a project
without any has one, "Default"). Each has three switches:

| Setting | Does |
|---|---|
| Y Sort | Within the layer, a sprite lower on screen draws in front: characters walking behind and in front of each other in a top-down game |
| Behind 3D | Drawn behind the 3D, showing only where the 3D drew nothing (a painted backdrop) |
| Unlit | 2D lights leave it as drawn (UI, sky, a glowing layer) |

Gameplay changes a sprite's sorting layer to move it between floors (up
a staircase, behind a bridge).

**Size**: a sprite's size in meters is its region's size in pixels over
its texture's **pixels per unit** (an import setting, 16 by default). A
texture is made a sprite by setting its import **Usage** to `Sprite`:
stored as the source's exact bytes (RGBA8 sRGB, uncompressed, no
mipmaps), since block compression and mipmaps would blur and shift
pixel art. The Sprite Sheet Editor (SpriteSheets plugin) slices sheets into
named sprites and clips.

## Sprite

A picture drawn at its entity's `Transform2D`: `Texture`, and the
`Region` of it to show (in pixels from the texture's top-left corner;
zero width and height for the whole texture). `Pivot` is the point of
the picture that sits on the entity's position: (0.5, 0.5) its centre,
(0.5, 0) its bottom middle, which suits characters standing on the
ground. `Tint` multiplies its colours (white leaves it as it is; alpha
fades it). `FlipX` and `FlipY` mirror it, which is how a character faces
left and right from one set of art. `Unlit` keeps it out of 2D lighting.

```csharp
Entity coin = world.CreateEntity(Components.Of<Transform2D>(), Components.Of<Sprite>());
world.Set(coin, Transform2D.Identity);
world.Set(coin, new Sprite { Texture = coinSheet, Region = new SpriteRegion { X = 0, Y = 0, Width = 16, Height = 16 } });

ref Sprite sprite = ref world.Get<Sprite>(hero);
sprite.FlipX = velocity.X < 0;   // face the way it's moving
```

Sprites are batched by texture, so many sprites from one sheet cost
little.

<!-- reference: Crucible.Render2D.Sprite -->
**`Crucible.Render2D.Sprite`** · 2D · from `Crucible.Engine`

> Draws a texture, or a region of one, on the 2D plane.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Texture` | Texture | asset (.crtexture) | — |  |
| `Region` | Region | object (members below) |  |  |
| `Region.X` | X | uint | `0` |  |
| `Region.Y` | Y | uint | `0` |  |
| `Region.Width` | Width | uint | `0` | 0 with height: the whole texture |
| `Region.Height` | Height | uint | `0` |  |
| `Pivot` | Pivot | Vector2 | `[0.5,0.5]` | The point of the picture on the entity's position: (0, 0) its bottom-left corner, (1, 1) its top-right. |
| `Tint` | Tint | colour (RGBA) | `[1,1,1,1]` | Multiplied in; white leaves it as it is |
| `Material` | Material | asset (.crmat, `MaterialUse.Sprite`) | — | A sprite material (ADR 0171), drawing it in place of the engine's look; none draws as before. |
| `MaterialData` | Material Data | Vector4 | `[0,0,0,0]` | The material's own per-sprite value, read as input.data: a flash's amount, a dissolve's progress, a palette's row. |
| `FlipX` | Flip X | bool | `false` |  |
| `FlipY` | Flip Y | bool | `false` |  |
| `Unlit` | Unlit | bool | `false` | Left as drawn by 2D lights (ADR 0113) |
| `SortingLayer` | Sorting Layer | uint | `0` | a sorting layer; Which of the project's sorting layers it's in; gameplay changes it to move it between floors. |
| `OrderInLayer` | Order In Layer | int | `0` | Within the layer, higher draws on top |
<!-- /reference -->

## PixelCamera

The 2D camera for pixel art. Sprites are drawn into an image of its
**virtual resolution** (`Width` × `Height`, 320 × 180 by default), then
scaled up to the window, so every pixel of the art is the same size on
screen, and nothing ever sits between pixels: the camera's position is
snapped to the pixel grid. `PixelsPerUnit` is how many virtual pixels
make a meter, and should match the art's import setting.

When the window isn't a whole multiple of the resolution, `Fit` decides:

| `Fit` | Does |
|---|---|
| `Sharp` | Fills the window: the largest whole-number scale, then the rest of the way with blending only at pixel edges, so pixels stay crisp and nearly square |
| `Exact` | Whole-number scales only, with black bars around |

It's placed by its entity's transform, like a camera, but isn't a
`Camera`: a scene can have both, the 3D drawn through its `Camera` and
the sprites through the pixel camera. Without one, sprites draw through
the main camera at the window's resolution.

<!-- reference: Crucible.Render2D.PixelCamera -->
**`Crucible.Render2D.PixelCamera`** · 2D · from `Crucible.Engine`

> Renders the 2D view at a low resolution for crisp pixel art.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Width` | Width | uint | `320` | The virtual resolution, in pixels |
| `Height` | Height | uint | `180` |  |
| `PixelsPerUnit` | Pixels Per Unit | float | `16` | Virtual pixels a meter |
| `Fit` | Fit | enum: Sharp, Exact | `Sharp` |  |
<!-- /reference -->

## SpriteAnimator

Frame animation: the 2D counterpart of `Animator`. It animates its
entity's `Sprite` by setting the sprite's texture and region each frame,
at `Speed` (1 as authored, 0 holds the current frame). What plays is a
component beside it: a `ClipAnimationSource2D` or a
`StateMachineAnimationSource2D` (with both, the state machine plays and
the Inspector warns). It's advanced by `Animation.Update`, like 3D
animation, so it plays while the game plays.

The same calls drive it as 3D characters: `Animator.SetFloat`,
`SetBool`, `Trigger` for its state machine's parameters, and
`Animator.Events` for its clips' events (a footstep on frame 3).

### Events and animation windows on sprite clips

Both are part of a clip, and made in the Sprite Sheet Editor. An **event** is
typed on its frame, in the Events column, and comes when that frame begins.

An **animation window** is a name for some of the clip's frames: "Swing" for
those a sword strikes on. Press **Add Animation Window**, name it, and set its
**First** and **Last** frame, counted from 0 as the list of frames is. It opens
as the first begins and closes as the last ends. While the clip's preview
plays, the names of those open show at its bottom left.

It stays on its frames: move them, add some before them, or remove others, and
its ends follow. Remove all of its own and it goes too.

A `Hitbox2D` or a `Ribbon2D` whose `AnimationWindow` names it is on only while
it's open, with no code: put the hitbox on an entity under the character's. In
code, it's as for 3D clips: `Animator.Events` has its opening and closing, and
`Animator.ActiveAnimationWindows` lists those open now (*Animation components*).

<!-- reference: Crucible.Render2D.SpriteAnimator -->
**`Crucible.Render2D.SpriteAnimator`** · 2D · from `Crucible.Engine`

> Animates the entity's Sprite; a ClipAnimationSource2D or StateMachineAnimationSource2D plays it.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Speed` | Speed | float | `1` | 1 as authored; 0 holds the frame |
<!-- /reference -->

## ClipAnimationSource2D

Plays one sprite clip. A **sprite clip** (`.crspriteclip`) is a list of
frames with durations (and optionally events), defined in a sprite
sheet's import settings (with the Sprite Sheet Editor) and imported as a
sub-asset of the sheet ("Hero.png / Walk"). Each frame is baked to its
region of the sheet at import, so nothing is sliced at run time.

<!-- reference: Crucible.Render2D.ClipAnimationSource2D -->
**`Crucible.Render2D.ClipAnimationSource2D`** · 2D · from `Crucible.Engine`

> Plays one sprite clip on the entity's SpriteAnimator.

Requires: `SpriteAnimator` (added with it, kept while it's there).

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Clip` | Clip | asset (.crspriteclip) | — |  |
<!-- /reference -->

## StateMachineAnimationSource2D

A state machine chooses the sprite clips: the same `.cranimmachine`
assets 3D characters use, with states playing sprite clips instead of
3D clips.

<!-- reference: Crucible.Render2D.StateMachineAnimationSource2D -->
**`Crucible.Render2D.StateMachineAnimationSource2D`** · 2D · from `Crucible.Engine`

> A state machine chooses the sprite clips of the entity's SpriteAnimator.

Requires: `SpriteAnimator` (added with it, kept while it's there).

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `StateMachine` | State Machine | asset (.cranimmachine) | — |  |
<!-- /reference -->

## AmbientLight2D

The light every lit sprite starts from: a night's dark blue, a cave's
near-black. One per world (the lowest entity index wins).

**How 2D lighting works**: each frame, a light buffer the size of the
sprites' image (the pixel camera's virtual resolution) starts at the
ambient light, and each 2D light adds itself in. A lit sprite's colours
are multiplied by the buffer at each of its pixels, up to twice the
art's brightness. Because the buffer is at the art's resolution, light
changes a whole pixel at a time and stays on the grid. Light multiplies
the art's linear colours, so under white light (or with no
`AmbientLight2D` at all, which means white) the art is exactly as drawn,
and lights can only brighten it.

<!-- reference: Crucible.Render2D.AmbientLight2D -->
**`Crucible.Render2D.AmbientLight2D`** · 2D/Lights · from `Crucible.Engine`

> Light over the whole 2D scene.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Color` | Color | colour (RGB) | `[0.35,0.4,0.6]` | Linear |
| `Intensity` | Intensity | float | `1` |  |
<!-- /reference -->

## PointLight2D

A circle of light at the entity, fading to nothing at `Range` meters. With
`Bands` above 0, the fade steps into that many flat rings instead of a
smooth gradient: the look of hand-drawn pixel-art lighting.

<!-- reference: Crucible.Render2D.PointLight2D -->
**`Crucible.Render2D.PointLight2D`** · 2D/Lights · from `Crucible.Engine`

> Light from a point on the 2D plane.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Color` | Color | colour (RGB) | `[1,1,1]` | Linear |
| `Intensity` | Intensity | float | `1` |  |
| `Range` | Range | float | `3` | Meters: no light past it |
| `Bands` | Bands | int | `0` | 0 to 16 |
<!-- /reference -->

## SpotLight2D

A 2D light limited to a cone pointing along the entity's local **down**
(−Y), so a lamp hung from a ceiling shines down without being turned.
The cone angles are full angles, in radians: full strength inside the
inner one, nothing outside the outer. `Bands` as for the point light.
The Lights2D plugin draws its range and cone in the viewport.

<!-- reference: Crucible.Render2D.SpotLight2D -->
**`Crucible.Render2D.SpotLight2D`** · 2D/Lights · from `Crucible.Engine`

> A cone of light on the 2D plane.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Color` | Color | colour (RGB) | `[1,1,1]` | Linear |
| `Intensity` | Intensity | float | `1` |  |
| `Range` | Range | float | `3` |  |
| `InnerConeAngle` | Inner Cone Angle | float | `0.69813174` | 0 to 6.283 |
| `OuterConeAngle` | Outer Cone Angle | float | `1.0471976` | 0 to 6.283 |
| `Bands` | Bands | int | `0` | 0 to 16 |
<!-- /reference -->
