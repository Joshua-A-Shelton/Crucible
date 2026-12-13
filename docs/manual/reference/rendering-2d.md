# 2D rendering components

## Sprite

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
| `FlipX` | Flip X | bool | `false` |  |
| `FlipY` | Flip Y | bool | `false` |  |
| `Unlit` | Unlit | bool | `false` |  |
| `SortingLayer` | Sorting Layer | uint | `0` | a sorting layer; Which of the project's sorting layers it's in; gameplay changes it to move it between floors. |
| `OrderInLayer` | Order In Layer | int | `0` | Within the layer, higher draws on top |
<!-- /reference -->

## PixelCamera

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

<!-- reference: Crucible.Render2D.SpriteAnimator -->
**`Crucible.Render2D.SpriteAnimator`** · 2D · from `Crucible.Engine`

> Animates the entity's Sprite; a ClipAnimationSource2D or StateMachineAnimationSource2D plays it.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Speed` | Speed | float | `1` | 1 as authored; 0 holds the frame |
<!-- /reference -->

## ClipAnimationSource2D

<!-- reference: Crucible.Render2D.ClipAnimationSource2D -->
**`Crucible.Render2D.ClipAnimationSource2D`** · 2D · from `Crucible.Engine`

> Plays one sprite clip on the entity's SpriteAnimator.

Requires: `SpriteAnimator` (added with it, kept while it's there).

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Clip` | Clip | asset (.crspriteclip) | — |  |
<!-- /reference -->

## StateMachineAnimationSource2D

<!-- reference: Crucible.Render2D.StateMachineAnimationSource2D -->
**`Crucible.Render2D.StateMachineAnimationSource2D`** · 2D · from `Crucible.Engine`

> A state machine chooses the sprite clips of the entity's SpriteAnimator.

Requires: `SpriteAnimator` (added with it, kept while it's there).

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `StateMachine` | State Machine | asset (.cranimmachine) | — |  |
<!-- /reference -->

## AmbientLight2D

<!-- reference: Crucible.Render2D.AmbientLight2D -->
**`Crucible.Render2D.AmbientLight2D`** · 2D/Lights · from `Crucible.Engine`

> Light over the whole 2D scene.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Color` | Color | colour (RGB) | `[0.35,0.4,0.6]` | Linear |
| `Intensity` | Intensity | float | `1` |  |
<!-- /reference -->

## PointLight2D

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
