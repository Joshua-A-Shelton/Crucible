# Rendering

Crucible's renderer is a clustered forward renderer with MSAA, built so
each frame is sharp on its own. Nothing smears across frames unless you
turn it on. It runs on D3D12 or Vulkan through Slag.

## A scene that draws

A 3D scene needs three things:
- **a camera** (`Camera`);
- **something to draw:** a model dragged in from the Assets panel. Each of
  its meshes becomes a `MeshInstance`;
- **light:** a `DirectionalLight` for the sun, an `AmbientLight` for fill,
  and usually a `Sky`.

The Hierarchy's right-click **Create** menu has Camera, Directional Light,
Point Light, Spot Light and Sky ready-made.

## Cameras

A `Camera` is perspective or orthographic, with near and far planes. When
there are several, the one with the highest **priority** renders the game.
The camera's entity places it, so parenting it to a character makes it
follow.

Depth uses reverse-Z with an infinite far plane for a perspective camera,
so precision holds at every distance ([Transforms and
cameras](../learning/transforms-and-cameras.md)).

## Lights and shadows

| Component | What it is |
|---|---|
| `DirectionalLight` | The sun: one direction, lights everything |
| `PointLight` | A bulb: lights a sphere, falling off to zero at its `range` |
| `SpotLight` | A cone, with a `range` |
| `AmbientLight` | Even light everywhere, so shadows aren't black |

- **Lights cast shadows only when you ask** (`castsShadows`). The brightest
  casting directional light gets four cascades out to its `shadowDistance`.
  Point and spot lights share a shadow atlas.
- **A mesh opts out** of casting with `MeshInstance.noShadows`.
- **Light counts are limited.** At most 64 lights reach any one part of the
  screen. Past that, the rest are dropped for now, without a warning.

See [Lighting](../learning/lighting.md) and
[Shadows](../learning/shadows.md).

## Materials

The built-in materials are a soft-banded **toon** model and a
**physically based** one. A model's material slots point at `.crmaterial`
files. You can write your own material shaders in Slang; see
[Assets](assets.md#materials) and [Materials](../learning/materials.md).

## Finishing the image

A `PostProcess` component on the camera finishes the image:
- **exposure;**
- **a tonemapper:** PBR Neutral by default, AgX or ACES;
- **bloom,** with a threshold;
- **grading:** lift, gamma and gain;
- **hull outlines.**

Anything temporal is opt-in ([Finishing the
image](../learning/finishing-the-image.md)). The `Sky` is a gradient with a
sun disk. It's a backdrop only: the ambient light does the filling.
Transparent meshes are sorted back to front ([Sky, transparency, and
antialiasing in the shader](../learning/sky-and-transparency.md)).

## Changing the frame

The frame is a `RenderSchedule`: a list of named steps (depth prepass,
light clustering, shadows, opaque, sky, transparent, post, 2D and UI).
Games can insert, replace or remove steps, and write their own in C#
([The render graph and the render
schedule](../learning/render-graph.md)).

## 2D

Sprites, tilemaps, the pixel-perfect camera and 2D lights are on the
[2D](2d.md) page.
