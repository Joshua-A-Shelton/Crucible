# Rendering components

## MeshInstance

<!-- reference: Crucible.Scenes.MeshInstance -->
**`Crucible.Scenes.MeshInstance`** · Rendering · from `Crucible.Engine`

> Draws one mesh of a model.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Model` | Model | asset (.crmesh) | — | The model's asset: its imported MESH file |
| `Mesh` | Mesh | int | `0` | a mesh of `Model`; Which of the model's meshes |
| `NoShadows` | No Shadows | bool | `false` |  |
<!-- /reference -->

## MaterialOverride

<!-- reference: Crucible.Scenes.MaterialOverride -->
**`Crucible.Scenes.MaterialOverride`** · Rendering · from `Crucible.Engine`

> Draws the mesh with another material.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Material` | Material | asset (.crmat) | — | An imported .crmaterial |
<!-- /reference -->

## Camera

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

<!-- reference: Crucible.Render.PostProcess -->
**`Crucible.Render.PostProcess`** · Rendering · from `Crucible.Engine`

> How a camera's image is finished: exposure, bloom, tonemapping, grading.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Exposure` | Exposure | float | `0` | EV: each +1 doubles the light before tonemapping |
| `Tonemapper` | Tonemapper | enum: PbrNeutral, AgX, Aces | `PbrNeutral` |  |
| `BloomStrength` | Bloom Strength | float | `0` | 0 to 1; How much of the bloom is mixed in; 0.04 is a good start |
| `BloomThreshold` | Bloom Threshold | float | `0` | Only light past this blooms (with a soft knee); 0 for all of it |
| `Contrast` | Contrast | float | `0` | under "Grading"; -1 to 1; -1 to 1, around mid-gray |
| `Saturation` | Saturation | float | `0` | -1 to 1; -1 (gray) to 1 |
| `Temperature` | Temperature | float | `0` | -1 to 1; -1 (cooler, bluer) to 1 (warmer) |
| `Tint` | Tint | float | `0` | -1 to 1; -1 (greener) to 1 (more magenta) |
| `Lift` | Lift | Vector3 | `[0,0,0]` | Added to the shadows, per channel |
| `Gamma` | Gamma | Vector3 | `[0,0,0]` | Raises (positive) or lowers the midtones, per channel |
| `Gain` | Gain | Vector3 | `[0,0,0]` | Scales the highlights: 0 is x1, 1 is x2, per channel |
<!-- /reference -->

## Sky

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

## AmbientLight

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

<!-- reference: Crucible.Render.DirectionalLight -->
**`Crucible.Render.DirectionalLight`** · Lights · from `Crucible.Engine`

> Light from far away along the entity's direction, as the sun's.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Color` | Color | colour (RGB) | `[1,0.95,0.88]` | Linear |
| `Intensity` | Intensity | float | `1` |  |
| `CastsShadows` | Casts Shadows | bool | `true` |  |
| `ShadowDistance` | Shadow Distance | float | `50` | Meters from the camera that shadows reach; 0 for 100 |
<!-- /reference -->

## PointLight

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
