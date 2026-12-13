# Audio components

## AudioSource

<!-- reference: Crucible.Audio.AudioSource -->
**`Crucible.Audio.AudioSource`** · Audio · from `Crucible.Engine`

> Plays a sound, in 3D at the entity or flat.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Clip` | Clip | asset (.crsound) | — |  |
| `Volume` | Volume | float | `1` | 0 to 2 |
| `Pitch` | Pitch | float | `1` | 0.25 to 4 |
| `Loop` | Loop | bool | `false` |  |
| `PlayOnStart` | Play On Start | bool | `false` |  |
| `Bus` | Bus | uint | `0` |  |
| `Spatial` | Spatial | bool | `true` |  |
| `MinDistance` | Min Distance | float | `1` | 0 to 100; Meters |
| `MaxDistance` | Max Distance | float | `50` | 0 to 1000 |
| `Rolloff` | Rolloff | enum: Linear, Inverse, None | `Inverse` |  |
| `Occlusion` | Occlusion | float | `0` | 0 to 1; How much is in the way: 0 none, 1 all; a backend may use it |
<!-- /reference -->

## AudioListener

<!-- reference: Crucible.Audio.AudioListener -->
**`Crucible.Audio.AudioListener`** · Audio · from `Crucible.Engine`

> Where sounds are heard from: usually on the camera.

A tag: it has no properties; being on the entity is what it says.
<!-- /reference -->
