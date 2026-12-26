# Rendering components

The 3D rendering components: what's drawn (meshes and materials), what
it's seen through (cameras and their post-processing), and how it's lit
(the sky, ambient light, and lights), with the wind that moves it. They're the engine's own, so every
project has them.

All of them are **plain data** declared in C++ (`crucible/MeshInstance.h`,
`Camera.h`, `PostProcess.h`, `Sky.h`, `Wind.h`, `Lights.h`) and mirrored into C#.
The renderer reads them straight from the world each frame, in
`RenderPrepare`: there's no scene graph of the renderer's own to keep in
step, so changing a component changes the next frame, from either
language.

**Placement** always comes from the entity's `WorldTransform` (a
`LocalTransform` or `Transform2D`). Things that point (cameras,
directional and spot lights) point along the entity's **+Z**, with +Y up.

**Colours** are linear, not sRGB: the Inspector's colour picker converts.
**Light units** are unitless and π-normalized, as the shading models
expect: a white light of intensity 1 facing a white matte surface lights
it to exactly 1, before exposure and tonemapping.

## MeshInstance

Draws one mesh of an imported model. A model file (`.gltf`, `.glb`,
`.fbx`) imports to one `.crmesh` holding all its meshes, materials,
skin, and animations; `Mesh` picks which of its meshes this entity draws
(the Inspector lists them by name). Dropping a model into the scene makes
an entity per node of the model, each with the right `MeshInstance`, so
you rarely set these by hand.

```csharp
Entity rock = world.CreateEntity(Components.Of<LocalTransform>(), Components.Of<MeshInstance>());
world.Set(rock, LocalTransform.Identity);
world.Set(rock, new MeshInstance { Model = rockModel, Mesh = 0 });
```

Setting the component is what loads the model: the renderer asks for it
the first time it sees the instance, and draws the instance once the
mesh, its materials, and their textures have all loaded (chapter 5,
§5.4), so nothing pops in half-textured. A model no instance has used for
a while is unloaded. The renderer keeps its handle in a `LoadedMesh`
component it adds itself (never saved).

Instances of the same mesh with the same material are drawn together in
one instanced draw, so a thousand identical trees cost about one draw.
`NoShadows` stops a mesh casting shadows (it still receives them); it's
phrased as "no" because components start zeroed, and meshes should cast
by default. A skinned mesh follows the nearest `Animator` above it.

<!-- reference: Crucible.Scenes.MeshInstance -->
**`Crucible.Scenes.MeshInstance`** · Rendering · from `Crucible.Engine`

> Draws one mesh of a model.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Model` | Model | asset (.crmesh) | — | The model's asset: its imported MESH file |
| `Mesh` | Mesh | int | `0` | a mesh of `Model`; Which of the model's meshes |
| `NoShadows` | No Shadows | bool | `false` | Casts no shadows (ADR 0054); zero, the default, casts |
<!-- /reference -->

## MaterialOverride

Draws its entity's `MeshInstance` with one material in place of every
material slot's own: a team-colour swap, a hit flash, a ghost effect, a
material previewed on a sphere. Remove it (or set it to none) to draw the
model's own materials again. Overridden instances still batch with other
instances of the same mesh and material.

```csharp
world.Set(enemy, new MaterialOverride { Material = hitFlash });   // flash (Set adds it if missing)
world.Remove(enemy, Components.Of<MaterialOverride>());            // and back
```

<!-- reference: Crucible.Scenes.MaterialOverride -->
**`Crucible.Scenes.MaterialOverride`** · Rendering · from `Crucible.Engine`

> Draws the mesh with another material.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Material` | Material | asset (.crmat, `MaterialUse.Mesh`) | — | An imported .crmaterial |
<!-- /reference -->

## Camera

What the game is seen through: the camera's entity is its position and
direction (looking along +Z, Y up; scale is ignored). The view's aspect
ratio comes from the window or panel it draws to.

**Which camera draws** is decided by `Priority`: the highest wins, and
among equals the lowest entity index. To switch cameras (a cutscene, a
death cam), raise one's priority, rather than adding and removing
cameras. The editor's viewport uses its own camera; the Game panel and
the shipped game use the scene's.

- **Perspective**: `FieldOfViewY` is the full vertical angle in radians
  (0.8 is about 46°). There's **no far plane**: depth is reverse-Z with
  an infinite far plane, which gives even precision at every distance,
  so `FarPlane` is unused. Keep `NearPlane` as large as the game allows
  (0.1 m is fine for a person's eye height).
- **Orthographic**: `OrthographicHeight` is the view's full height in
  meters; `NearPlane` and `FarPlane` bound depth. 2D games use this (see
  `PixelCamera` for pixel art).

```csharp
ref Camera camera = ref world.Get<Camera>(mainCamera);
camera.FieldOfViewY = float.DegreesToRadians(70);
world.Get<Camera>(cutsceneCamera).Priority = 10;   // takes over
```

<!-- reference: Crucible.Render.Camera -->
**`Crucible.Render.Camera`** · Rendering · from `Crucible.Engine`

> What the game is seen through: perspective or orthographic.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Projection` | Projection | enum: Perspective, Orthographic | `Perspective` |  |
| `FieldOfViewY` | Field Of View Y | float | `0.8` | 0.01 to 3.13; Perspective: the full vertical angle, in radians |
| `OrthographicHeight` | Orthographic Height | float | `10` | Orthographic: the full height of the view, in meters |
| `NearPlane` | Near Plane | float | `0.1` | Meters from the camera |
| `FarPlane` | Far Plane | float | `1000` | Orthographic only |
| `Priority` | Priority | int | `0` | The renderer draws from the camera with the highest priority; among equals, the one with the lowest entity index. |
<!-- /reference -->

## PostProcess

How a camera's image is finished, on the camera's entity beside its
`Camera`. Every field is neutral at zero, so a `PostProcess` at its
defaults looks the same as none.

The order: the scene renders in linear HDR; **exposure** scales it (each
+1 EV doubles it); **bloom** adds a blurred copy of what's past the
threshold; **white balance** (temperature, tint); the **tonemapper**
maps HDR to the display's range; then **grading** (contrast, saturation,
lift, gamma, gain) on the tonemapped image.

| Tonemapper | Looks |
|---|---|
| `PbrNeutral` | Khronos PBR Neutral: colours stay as authored until they get very bright. The default: best for stylized art, where the textures' colours are the intent |
| `AgX` | Photographic: bright highlights desaturate toward white, as film does |
| `Aces` | Filmic, with ACES's punchier contrast and its hue shifts in highlights |

Lift, gamma, and gain are the classic three-way colour corrector, per
channel: lift tints the shadows, gamma the midtones, gain the highlights.

<!-- reference: Crucible.Render.PostProcess -->
**`Crucible.Render.PostProcess`** · Rendering · from `Crucible.Engine`

> How a camera's image is finished: exposure, bloom, tonemapping, grading.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Exposure` | Exposure | float | `0` | EV: each +1 doubles the light before tonemapping |
| `Tonemapper` | Tonemapper | enum: PbrNeutral, AgX, Aces | `PbrNeutral` |  |
| `BloomStrength` | Bloom Strength | float | `0` | 0 to 1; How much of the bloom is mixed in; 0.04 is a good start |
| `BloomThreshold` | Bloom Threshold | float | `0` | Only light past this blooms (with a soft knee); 0 for all of it |
| `Contrast` | Contrast | float | `0` | under "Grading"; -1 to 1, around mid-gray |
| `Saturation` | Saturation | float | `0` | -1 to 1; -1 (gray) to 1 |
| `Temperature` | Temperature | float | `0` | -1 to 1; -1 (cooler, bluer) to 1 (warmer) |
| `Tint` | Tint | float | `0` | -1 to 1; -1 (greener) to 1 (more magenta) |
| `Lift` | Lift | Vector3 | `[0,0,0]` | Added to the shadows, per channel |
| `Gamma` | Gamma | Vector3 | `[0,0,0]` | Raises (positive) or lowers the midtones, per channel |
| `Gain` | Gain | Vector3 | `[0,0,0]` | Scales the highlights: 0 is x1, 1 is x2, per channel |
<!-- /reference -->

## Sky

The sky, drawn behind everything wherever nothing else is. For now it's
a gradient: `ZenithColor` straight up, `HorizonColor` at the horizon,
`GroundColor` below, times `Intensity` (in the lights' units, so it
matches the scene's brightness). The **sun's disk** is drawn toward the
first directional light, in that light's colour, `SunSize` across (in
radians; 0 for none) and `SunIntensity` times as bright, which makes it
bloom.

One per world: with several, the one with the lowest entity index is
used. Without one, the background is the clear colour.

<!-- reference: Crucible.Render.Sky -->
**`Crucible.Render.Sky`** · Rendering · from `Crucible.Engine`

> The sky drawn behind everything, and the sun's disk.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `ZenithColor` | Zenith Color | colour (RGB) | `[0.18,0.32,0.7]` |  |
| `HorizonColor` | Horizon Color | colour (RGB) | `[0.95,0.75,0.55]` |  |
| `GroundColor` | Ground Color | colour (RGB) | `[0.3,0.26,0.22]` |  |
| `Intensity` | Intensity | float | `1` |  |
| `SunSize` | Sun Size | float | `0.04` | 0 to 0.5; The disk's angular diameter, in radians; 0 for none |
| `SunIntensity` | Sun Intensity | float | `6` | Times the sun's color with its intensity |
<!-- /reference -->

## Wind

The wind that materials moving their vertices sway by: grass, leaves,
flags. It does nothing by itself; a material has to read it (the manual's
chapter 11, "Materials that move their vertices").

**Why it's on an entity.** A scene is only entities and their components,
so anything saved with one is a component on some entity, `Sky` and
`PostProcess` included. Where that entity stands doesn't matter, and `Wind`
can sit on one that's there for something else, like the sun. Each frame
the engine finds it, works out where the gusts have got to, and gives the
result to every shader, and to the Particles plugin's effects, so smoke
bends in the same gust the grass under it does. Physics and game code don't
feel it; a game that wants wind to push things reads the component.

**It follows the game's time:** while the game is paused the gusts stop
where they are, and what sways holds still. In the editor's Viewport, when
the game isn't playing, it goes by the clock.

`Direction` is where it blows **toward**, in world space. Its length
doesn't matter, and zero is calm. Rotating the entity does nothing.
`Speed` is in meters per second: about 3 is a breeze, 10 a strong wind.

**Gusts** are stronger and weaker patches of wind that travel along with
it, about `GustLength` meters from one to the next, so a field ripples
instead of moving all at once. `Gusts` is how far they rise and fall
around `Speed`: 0 is steady, 1 goes from nothing to twice the speed.
Changing any of it while the game runs is smooth: the wind eases to what
you set over about a second, so nothing jumps. A `Wind` that appears, as
when a scene opens, blows at full strength at once, and one that's removed
stops at once: to calm it smoothly, set `Speed` to 0.

**Several blow as one,** the same everywhere. They push together: a wind
of 3 m/s to the east and one of 3 to the north make one of about 4 to the
northeast, and two against each other cancel. Their `Gusts` and `GustLength`
are averaged, a stronger wind's counting for more. That lets a storm's wind
come up beside the scene's own and go again. Without any, it's calm.

<!-- reference: Crucible.Render.Wind -->
**`Crucible.Render.Wind`** · Rendering · from `Crucible.Engine`

> The wind that grass, leaves, and flags sway in.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Direction` | Direction | Vector3 | `[1,0,0]` | Where it blows toward, any length; zero is calm |
| `Speed` | Speed | float | `3` | Meters per second |
| `Gusts` | Gusts | float | `0.5` | 0 to 1; How far it rises and falls around speed: 0 steady, 1 from none to twice |
| `GustLength` | Gust Length | float | `12` | Meters from one gust to the next |
<!-- /reference -->

## AmbientLight

Light that doesn't come from any light: the sky's and the ground's
bounce. A **hemisphere** light: surfaces facing up get `SkyColor`, facing
down `GroundColor`, blended by how their normal points, times
`Intensity`. It's what keeps shadowed sides from going black. One per
world (the lowest entity index wins); without one, there's no ambient
light, so a world with no lights at all is dark.

<!-- reference: Crucible.Render.AmbientLight -->
**`Crucible.Render.AmbientLight`** · Lights · from `Crucible.Engine`

> Light from everywhere: the sky's color above, the ground's below.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `SkyColor` | Sky Color | colour (RGB) | `[0.35,0.4,0.55]` | From above |
| `GroundColor` | Ground Color | colour (RGB) | `[0.22,0.2,0.16]` | From below |
| `Intensity` | Intensity | float | `0.75` |  |
<!-- /reference -->

## DirectionalLight

Light from infinitely far away along the entity's +Z: the sun or moon.
Its position doesn't matter, only its rotation. Up to 4 directional
lights are used, brightest first.

**Shadows**: the brightest directional light with `CastsShadows` gets
**cascaded shadow maps**: four shadow maps covering slices of the view
from near to `ShadowDistance` meters, finer near the camera, each
blending into the next over its last tenth, and the last fading out, so
there's no visible edge. Shadow edges are filtered with a fixed 5×5 tent
filter: soft, about two texels wide, no noise. Shorter shadow distances
give sharper shadows. The cascade size (default 2048) is the launcher's
`--shadow-map-size`.

<!-- reference: Crucible.Render.DirectionalLight -->
**`Crucible.Render.DirectionalLight`** · Lights · from `Crucible.Engine`

> Light from far away along the entity's direction, as the sun's.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Color` | Color | colour (RGB) | `[1,0.95,0.88]` | Linear |
| `Intensity` | Intensity | float | `1` |  |
| `CastsShadows` | Casts Shadows | bool | `true` | Only the brightest casting directional light does |
| `ShadowDistance` | Shadow Distance | float | `50` | Meters from the camera that shadows reach; 0 for 100 |
<!-- /reference -->

## PointLight

Light from a point in every direction: a lamp, a torch, a spark. It fades
with the inverse square of distance, windowed so it reaches **exactly
zero at `Range`**: `(1/d²) × (1 − (d/range)⁴)²`. The range is a hard
bound, which is what lets the renderer skip a light everywhere outside
it, so keep ranges as small as looks right.

**How many lights**: lighting is clustered: the view is split into 16 × 9
tiles × 24 depth slices, and a compute pass lists the lights touching
each cluster, so each pixel only evaluates the lights near it (at most
64). Up to 1024 point and spot lights can be visible at once.

**Shadows** (`CastsShadows`): each casting light gets tiles in a shared
shadow atlas (4096², the launcher's `--shadow-atlas-size`), redrawn only
when the light or something in its range moves; up to 16 lights cast at
once, most important first.

<!-- reference: Crucible.Render.PointLight -->
**`Crucible.Render.PointLight`** · Lights · from `Crucible.Engine`

> Light from a point, fading out at its range.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Color` | Color | colour (RGB) | `[1,1,1]` | Linear |
| `Intensity` | Intensity | float | `5` |  |
| `Range` | Range | float | `5` | Meters: no light past it |
| `CastsShadows` | Casts Shadows | bool | `false` |  |
<!-- /reference -->

## SpotLight

A cone of light from the entity's position along its +Z: a flashlight, a
street lamp. Full strength inside `InnerConeAngle`, fading to nothing at
`OuterConeAngle`; both are **full** angles (the whole cone's width), in
radians. Falls off and casts shadows like a point light.

<!-- reference: Crucible.Render.SpotLight -->
**`Crucible.Render.SpotLight`** · Lights · from `Crucible.Engine`

> A cone of light, fading out at its range.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Color` | Color | colour (RGB) | `[1,1,1]` | Linear |
| `Intensity` | Intensity | float | `10` |  |
| `Range` | Range | float | `10` |  |
| `InnerConeAngle` | Inner Cone Angle | float | `0.4` | 0 to 3.142; Full strength inside, in radians |
| `OuterConeAngle` | Outer Cone Angle | float | `0.6` | 0 to 3.142; No light outside, in radians |
| `CastsShadows` | Casts Shadows | bool | `false` |  |
<!-- /reference -->
