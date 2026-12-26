# Particles components

The **Particles** official plugin's components: `ParticleEffect`, with the
effects it plays and playing them from code (fire, smoke, sparks, magic,
rain), `ParticleEffect2D`, the same among a 2D game's sprites, and `Ribbon`, a
trail behind something that moves. A project turns
the plugin on in **File > Plugins…**, or with `"Official": ["Particles"]` in
its `.crproject`.

## How particles work

A particle is a small picture that's born, moves, changes, and dies, often
within a second. There are thousands at a time and no game asks for one by
name, so they **aren't entities**: making and destroying entities by the
thousand would cost far more than the particles do.

An **effect** is an asset, a `.crparticles`, of one or more **emitters**
that play together. A campfire has two: flames and smoke. An emitter makes
particles, moves them, and ends them, and all of its particles look alike.
Each frame, after the game has moved its entities:

- **New particles are made** where the effect is, each with a lifetime,
  speed, size, turn, and color of its own from the ranges you give. One made
  partway through a frame starts partway along the effect's path, so a fast
  torch leaves an even trail at any frame rate.
- **The living move** by their speed, gravity, drag, wind, and turbulence.
  Their size, speed, spin, opacity, and color follow curves over their life.
- **They're drawn** as quads, an emitter in one draw call.

This happens on background threads, while the frame's other work goes on.
Particles run on the **game's** time: the editor's Pause holds them, and its
Step moves them one tick.
They collide with nothing, cast no shadows, and give off no light: put a
`PointLight` beside a fire.

A particle's own numbers come from the effect's **seed**, the emitter, and
which particle it is, never from the frame rate. The same seed gives the same
particles. Without one, every play is different.

## An effect: `.crparticles`

A JSON file, made and edited in the editor (*Editing effects*, below) or by
hand. Only `Material` is needed. Everything else is shown here at its default,
and a mistake fails the import with a message naming the emitter and the
setting.

```json
{
    "Emitters": [
        {
            "Name": "Emitter 1",
            "Space": "World",
            "MaxParticles": 1000,
            "Emission": { "Delay": 0, "Duration": 5, "Looping": true, "Rate": 10, "Bursts": [] },
            "Shape": { "Kind": "Cone", "Radius": 0.25, "Angle": 15, "Size": [1, 1, 1], "SurfaceOnly": false },
            "Start": { "Lifetime": 1, "Speed": 1, "Size": 0.25, "Turn": 0, "Spin": 0, "Color": [1, 1, 1] },
            "OverLife": {},
            "Forces": { "Gravity": 0, "Drag": 0, "Wind": 0, "Turbulence": 0, "TurbulenceSize": 1 },
            "Look": {
                "Material": "the material's ID",
                "Facing": "Camera", "Stretch": 0, "Sorted": true,
                "Columns": 1, "Rows": 1, "FrameRate": 0, "RandomFrame": false
            }
        }
    ]
}
```

`Space` is what happens to the living when the effect moves. `World` leaves
them behind: smoke, sparks. `Local` carries them along: a shield, a glow
around a sword. `MaxParticles` is the most alive at once, up to 100,000;
beyond it no more are made until some die.

**`Emission`**: when.

| Key | What it is |
|---|---|
| `Delay` | Seconds before the emitter begins |
| `Duration` | How many seconds it makes particles for; with `Looping`, how long before its bursts come again |
| `Looping` | Goes on until it's stopped |
| `Rate` | Particles a second |
| `Bursts` | `[{ "Time": 0, "Count": 20 }]`: that many at once, that many seconds in |

An explosion has no rate, only a burst: `{ "Looping": false, "Duration": 0,
"Rate": 0, "Bursts": [{ "Count": 40 }] }`.

**`Shape`**: where they start, and which way they go. Up is the effect's own
Y axis, so turning its entity aims it.

| `Kind` | Particles start | And go |
|---|---|---|
| `Point` | At the effect | Up |
| `Sphere` | Within `Radius`; on its surface with `SurfaceOnly` | Outward |
| `Cone` | On a disc of `Radius`; on its rim with `SurfaceOnly` | Up, leaning outward toward the rim, by `Angle` degrees there. Below 0 they lean inward, as flames do |
| `Box` | Within `Size`; on its faces with `SurfaceOnly` | Up |
| `Ring` | On a circle of `Radius` | Outward, raised by `Angle` degrees; 90 is up |

A negative `Speed` goes the other way: rain is a flat `Box` in the sky at
-10.

**`Start`**: what each begins with. Each is a value, or two, and then every
particle gets its own from between them: `"Lifetime": [0.7, 1.2]`,
`"Color": [[1, 0.8, 0.3], [1, 0.4, 0.1]]`. `Lifetime` is in seconds, `Speed`
in meters a second, `Size` in meters, `Turn` in degrees clockwise, `Spin` in
degrees a second, and `Color` in sRGB.

**`OverLife`**: how that changes. Each is **times what it started with**, as
points of `[when, value]`, from 0 when it's born to 1 when it dies:

```json
"OverLife": {
    "Size": [[0, 0.3], [0.15, 1], [1, 0.2]],
    "Opacity": [[0, 0], [0.1, 1], [1, 0]],
    "Color": [[0, [1, 1, 0.9]], [1, [0.8, 0.2, 0.1]]]
}
```

`Size`, `Speed`, `Spin`, and `Opacity` are **curves**: smooth between the
points, and never beyond them, so a curve ending at 0 doesn't dip below it on
the way. `Color` is a **ramp**, which blends straight from color to color.
Two points make a straight line either way. Fading `Opacity` in and out is
what keeps particles from popping.

**`Forces`**: what else moves them.

| Key | What it is |
|---|---|
| `Gravity` | 1 falls as things do, at 9.81 m/s². Below 0 rises, as hot smoke does |
| `Drag` | How quickly they slow: at 1, about two thirds of their speed is lost in a second |
| `Wind` | How much of the scene's `Wind` they move with; 1 is all of it, gusts included |
| `Turbulence` | How fast they swirl about, in meters a second |
| `TurbulenceSize` | Meters across the swirls. Small ones flicker, large ones drift |

Gravity and drag change a particle's own speed, which `OverLife`'s `Speed`
multiplies. Wind and turbulence are added to that.

**`Look`**: how they're drawn.

| Key | What it is |
|---|---|
| `Material` | A blended material whose type takes particles: the plugin's own (*Materials*, below), or yours |
| `Facing` | `Camera`; `Along`, stretched the way it moves, for sparks and rain; `Flat`, lying across the effect's up, for rings on the ground |
| `Stretch` | For `Along`: how many seconds of its movement are added to its length |
| `Sorted` | Drawn farthest first, which smoke needs. Turn it off where the material adds light: the order doesn't show, and it saves the sorting |
| `Columns`, `Rows` | The flipbook in the material's textures, 256 frames at most |
| `FrameRate` | Frames a second; 0 plays them once over the particle's life |
| `RandomFrame` | Starts on any frame. With a `FrameRate` of 0 it stays on that one, which is how to give each particle one of several pictures |

Emitters of one effect are drawn as a whole each, sorted among the scene's
other blended surfaces.

## Editing effects

**Create > Particle Effect** in the Assets panel makes one: a small fountain of
soft white dots, to change into what you want. It opens in a tab of its own.
Double-clicking an effect opens it again, and so does **Edit Particle Effect**
on a `ParticleEffect` component, which makes an effect if there isn't one.

The effect plays in the middle of the tab. Drag to look around it, drag with
the middle button to move, and scroll to come closer.

- **Emitters**, on the left. Click one to see its settings. Its checkbox
  hides it in this preview only, to see the others alone. Double-click a name
  or press F2 to rename it; right-click for Rename, Duplicate, and Delete.
  Drag one by the grip at its left to put it in another place: a line shows
  where it goes. In a 2D effect those higher up are in front; in a 3D one the
  order is only for you.
- **Properties**, in the Inspector, are the chosen emitter's settings, as in
  the file. Select an entity and the Inspector shows that instead; click in the
  effect's tab to have them back. If the Inspector is closed, open it from the
  Window menu. Those written there as
  a value or a range have two numbers: the same number twice is one value, and
  a larger second one gives each particle its own between them. Settings that
  wouldn't change anything, such as a point's radius, aren't shown.
- **Curves**, along the bottom: size, speed, spin, and opacity over a
  particle's life, from its birth at the left to its death at the right. They
  multiply what the particle started with, so 1 leaves it alone. Click a name
  to edit its curve. Double-click the graph to add a point, drag one to move
  it, and press Delete to remove it. The checkboxes hide curves that are in
  the way.
- **Color**, under them, is the same for its color. Double-click the strip to
  add a color.

Above the preview, from the left:

- **Restart, Pause, and Speed.** Drag the slider, or type in the box. 1 is as
  in the game.
- **Wind** blows along the red X axis as a new `Wind` component does, at the
  speed beside it, which you can set while it's on. It's for this preview
  alone: never saved, and off whenever a tab opens. An effect moves with it as
  far as its emitters' Wind setting says.
- **Frame** moves the camera to where the effect fits.
- **Overdraw** shows what the effect costs, below.

Every change shows at once, in the tab and wherever the effect plays in the
editor, a game being played included, and nothing starts over. Ctrl+Z and
Ctrl+Y undo and redo in the tab alone. Ctrl+S saves the file. Until then, only
this editor has the change, and closing the tab asks.

**What it costs** is in the preview's corner: "142 alive, covers 3.2×" is 142
particles that would fill the view 3.2 times over. Each half second it shows
the most there were in the last one. It changes as you move the
camera, so look from as close as a player will. **Overdraw** shows where: each
pixel's color is how many particles are drawn over it, from near black for none
to pale yellow for 16 or more. Whole quads count, corners and those behind
something too.

**In the scene**, the selected entity's effect plays without pressing Play, and
so do those of entities under it. An effect that ends plays again shortly.
Restart, Pause, and a speed are in the Viewport's corner while it's selected,
and lines show the emitters' shapes and the box its particles are in. **View >
Play Effects** plays every effect in the scene, selected or not. An effect has
nothing to click while it isn't playing, so a sparkles icon marks each one.

## Materials: ParticleUnlit and ParticleToon

The plugin has two material types, and a ready `.crmaterial` of each to start
with. For a color or texture of your own, make a material with
`Particles.slang` as its shader, choose the type, and set `AlphaMode` to
`Blend`.

- **ParticleUnlit** gives off its own light: fire, magic, sparks. It looks
  the same in the dark, and costs less, because no light is worked out for it.
- **ParticleToon** is lit by the scene and receives its shadows: smoke, dust,
  splashes, leaves.

| Setting | Default | What it is |
|---|---|---|
| `color` | white | Times the texture and the particle's own color. Its alpha makes the whole effect fainter |
| `baseColor` | none | The picture, or a flipbook of them. Without one, a soft round dot |
| `brightness` | 1 | ParticleUnlit only: times the color. Above 1 is brighter than white, and glows with Bloom |
| `additive` | 1 | ParticleUnlit only: 1 adds its light to what's behind it, as fire does; 0 covers it |
| `rounding` | 0.6 | ParticleToon only: 0 is shaded flat, 1 as a ball |
| `translucency` | 0.4 | ParticleToon only: how much light glows through from behind |
| `smoothFrames` | off | Blends a flipbook from frame to frame |
| `dissolve` | 0 | How a particle goes as its opacity falls: 0 turns see-through, 1 is eaten away |
| `softDistance` | 0.25, toon 0.5 | Meters over which it fades where it meets something solid |
| `nearDistance` | 0.5 | Meters from the camera within which it fades out |

**A particle is a flat square facing the camera.** Left at that, the toon
light falls on all of it alike and a puff of smoke looks like a paper cutout.
`rounding` tilts its normal outward from the middle, so it has a lit side and
a shaded one. Turn it to 0 for what is flat: a leaf, a scrap of paper.

**Smoke in front of the sun glows.** Lit only from the front, it would be a
dark smudge there. `translucency` lets the light through.

**Where a square cuts the ground** it would end in a hard line. The last
`softDistance` meters before it fade out instead. Turn it to 0 for what's
small, such as sparks and rain: nobody sees the line, and fading makes them
fainter as they land.

**A camera moving through smoke** would have each puff fill the screen and
then vanish at once. `nearDistance` fades it out on the way.

**`dissolve` suits cartoon smoke.** A puff stays solid and shrinks away with
a clear edge, instead of growing faint. What goes first is where the
texture's alpha is lowest, so the texture needs an alpha that falls away from
its middle, or a noise in it for holes. Where alpha is full to the end, the
particle stays until it vanishes at once. The edge is as sharp as the
texture: use 256 pixels or more for a large puff.

**`smoothFrames` hides the steps** of a flipbook with few frames, and reads
the texture twice. Leave it off for hand-drawn frames meant to snap.

**In your own shader,** `import Particles;` gives the parts:

| Function | Returns |
|---|---|
| `particleTexture(input, texture, smooth)` | The texture at the particle's frame, or the dot |
| `particleDissolve(shape, opacity, amount)` | The alpha of a texture's alpha at an opacity |
| `particleNearFade(input, distance)` | 0 at the camera, 1 from `distance` on; multiply alpha by it |
| `particleRounding(input, amount)` | The pixel's normal |

`ParticleUnlitShading` and `ParticleToonShading` are the shading models. What
a material learns about its particle is in *Materials for particles*, chapter
11.

## ParticleEffect

For what belongs to something in the scene: a torch, a waterfall, rain.
Add it to an entity and give it an effect. The particles are made where the
entity is, and an entity's scale makes its effect larger.

- With `PlayOnStart` it starts when the entity is first seen. Without, it
  waits for `Effects.Play(world, entity)`.
- Changing `Effect` while it plays goes on with the new one, and the old
  one's living particles finish.
- When the entity is destroyed, or loses the component, the living finish
  where they are.

<!-- reference: Crucible.Particles.ParticleEffect -->
**`Crucible.Particles.ParticleEffect`** · Rendering · from `Particles`

> Plays a particle effect: fire, smoke, sparks, or weather.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Effect` | Effect | asset (.crpar) | — | What it plays |
| `PlayOnStart` | Play On Start | bool | `true` | From when the entity is first seen; else Effects.Play starts it |
<!-- /reference -->

## Playing effects from code

For what happens once, a hit or a spell, there's no need for an entity:

```csharp
using Crucible.Particles;

Effects.Play(assets.Sparks, position);
```

It plays, finishes, and is gone. To follow something or end it early, keep
what `Play` returns, a `PlayingEffect`:

```csharp
PlayingEffect beam = Effects.Play(assets.Beam, position, rotation, seed: 7);
beam.Move(position, rotation); // the particles it makes from now on
beam.Move(position);           // the same, turned as it was
beam.Stop();                   // no more; the living finish
beam.Stop(clear: true);        // gone at once
bool going = beam.IsPlaying;   // or some still alive
```

One that loops goes on until it's stopped, so don't lose its
`PlayingEffect`. Once an effect has finished, calls on it do nothing.

An entity's own effect is played, stopped, and asked about by its entity:
`Effects.Play(world, entity)`, `Effects.Stop(world, entity)`,
`Effects.IsPlaying(world, entity)`. Playing one that's already playing starts
another over it.

Call these from systems, not from their jobs. Effects that entities in a
scene name are loaded with the scene. One that only code names begins
loading the first time it's played, and appears a moment late that once.

## 2D effects: `.crparticles2d`

A 2D game's effects are their own kind of file, played by their own
component, `ParticleEffect2D`. How particles are born, move, change, and die
is as above. What differs is that they're **drawn as sprites are**: among the
sprites by layer and order, lit by 2D lights, on a pixel camera's grid, and in
their texture's exact colors. A 3D effect can't be played as a 2D one or the
other way around; the Log says which call to use.

**Create > Particle Effect 2D** in the Assets panel makes one, and **Edit
Particle Effect 2D** on the component does too if it hasn't one. Its tab is a
3D effect's, but looks straight on: drag to move, and scroll to come closer.
It shows the effect at full resolution, without your game's pixel camera, over
a grid of one line a meter.

The file is a `.crparticles` but for these. No setting is needed, a `Material`
neither: `{ "Emitters": [{}] }` is an effect of white squares. The values
shown are the defaults.

```json
"Shape": { "Kind": "Fan", "Radius": 0.25, "Angle": 15, "Size": [1, 1], "EdgeOnly": false },
"Start": { "Size": 1 },
"OverLife": { "MaterialData": [[0, 0], [1, 1]] },
"Look": {
    "Texture": "the texture's ID", "Material": "a sprite material's ID",
    "Facing": "Camera", "Stretch": 0, "InFront": "Newest", "Unlit": false,
    "Columns": 1, "Rows": 1, "FrameRate": 0, "RandomFrame": false
}
```

**`Shape`** lies in the 2D plane, and up is the entity's own up:

| `Kind` | Particles start | And go |
|---|---|---|
| `Point` | At the effect | Up |
| `Circle` | Within `Radius`; on its edge with `EdgeOnly` | Outward |
| `Fan` | On a line, `Radius` to each side | Up, leaning outward toward the line's ends, by `Angle` degrees there. With a `Radius` of 0, from one point, anywhere within `Angle` |
| `Rectangle` | Within `Size`; on its edges with `EdgeOnly` | Up |

**`Start`'s `Size`** is times the picture's own size, so 1 is as large as a
`Sprite` of the same texture, by the texture's Pixels Per Unit. Without a
texture a particle is a **white square, one pixel of the art**: a pixel
camera's pixel where there is one, and 1/16 of a meter where there isn't.
Give it colors, and it's a spark or a speck of dust that fits pixel art as it
is. Sizes of whole numbers stay whole pixels.

**`Look`**

| Key | What it is |
|---|---|
| `Texture` | The picture, or a flipbook of `Columns` by `Rows` |
| `Material` | A sprite material (*Materials for sprites*, chapter 11), or none for a plain sprite. The Particles plugin's own materials are for 3D effects |
| `Facing` | `Camera`, as the picture is; `Along`, its top turned the way it moves, and `Stretch` lengthens it by its speed |
| `InFront` | Which of the emitter's particles cover the others: the `Newest` or the `Oldest` |
| `Unlit` | Left as drawn by 2D lights: fire, sparks, magic. Others are lit as sprites are |

Pictures turn and flip with the effect's entity, as a child sprite would: a
character facing left by a scale of -1 has its dust mirrored too. Those a
`World` emitter has left behind keep how they were made.

**`Wind`** pushes by its X and Y alone, and its gusts pass along X.

**`MaterialData`** gives the material something to change over a particle's
life. In a sprite material, `input.data.x` is this curve's value and
`input.data.y` is the particle's own random number, from 0 to 1; the other two
are 0. As it stands the curve rises from 0 to 1, so `input.data.x` is the
particle's age. A dissolve, say, eats the picture away by the first and starts
at a place of its own by the second. In the tab it's the violet line, Material
Data.

### What's in front of what

An effect **sorts as one**, among the sprites, by its sorting layer, then its
order in the layer, and in a layer that sorts by height, its height. So a
torch's flames pass behind a character with the torch, however far the flames
rise.

With **`UseSpriteLayer`**, on to begin with, those are the nearest sprite's, on
its entity or above it: its layer, its height, and its order with the effect's
own `OrderInLayer` added. When the game moves a character to the layer under a
bridge, what burns on them goes along. Without it, or with no such sprite, they
are the component's own `SortingLayer` and `OrderInLayer` and its entity's
height. The Inspector shows `SortingLayer` only when it counts.
 Within the effect, emitters higher in its list are in front.

Where nothing else decides, an entity's effect is in front of its own
`Sprite`, one played from code is in front of any sprite, and the later played
of two is in front.

### ParticleEffect2D

Works as `ParticleEffect` does, with a `Transform2D`.

<!-- reference: Crucible.Particles.ParticleEffect2D -->
**`Crucible.Particles.ParticleEffect2D`** · 2D · from `Particles`

> Plays a 2D particle effect: fire, smoke, sparks, or weather.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Effect` | Effect | asset (.crpar2d) | — | What it plays |
| `PlayOnStart` | Play On Start | bool | `true` | From when the entity is first seen; else Effects.Play starts it |
| `UseSpriteLayer` | Use Sprite Layer | bool | `true` | Drawn in the sorting layer of the nearest sprite, on its entity or above it |
| `SortingLayer` | Sorting Layer | uint | `0` | a sorting layer; Which of the project's sorting layers it's in |
| `OrderInLayer` | Order In Layer | int | `0` | Within the layer, higher draws on top; counted from the sprite's while its layer is used |
<!-- /reference -->

### From code

`Effects.Play2D` plays one with no entity, at an angle in radians if you give
one:

```csharp
Effects.Play2D(assets.Hit, position, sortingLayer: 2);

PlayingEffect dust = Effects.Play2D(assets.Dust, position);
dust.Move(position);        // keeps its angle
dust.Move(position, angle);
```

The `PlayingEffect` is the same as a 3D effect's, and `Effects.Play`, `Stop`,
and `IsPlaying` with an entity work on either component.

## Ribbon

A trail through where an entity has been: a sword's swing, a missile, a
dash. Add it to something that moves, or to an empty entity under it: at a
sword's tip, under the bone attachment that holds the sword. It isn't made of
particles and needs no effect; its settings are its own.

While the game plays, the ribbon remembers where its entity was, and draws a
strip through those places. Each part of it lasts `Duration` seconds of the
game's time and then goes, so the trail's length is how far the entity moved
in that time: a fast swing leaves a long one, and one that stops has none left
soon after. The strip is **curved between the places**, not straight, so a
swing is round even where the game shows few frames of it.

**`Width` and `Color`** are what each part of the trail is laid with, and it
keeps them. Change them while the game runs and only what's laid from then on
is different, blending into the old over a short way: a missile whose trail
reddens as it heats. `Color`'s alpha is its opacity. An entity's scale makes
its ribbon wider, as it makes an effect larger: by the average of its three
axes, as it was when each part was laid.

**`Tint`** multiplies the color and opacity of the whole trail at once, what's
laid too. Use it to fade a trail out, or flash it:

```csharp
world.Get<Ribbon>(blade).Tint = new Vector4(1, 1, 1, 0.5f); // all of it, half as strong
```

**The curves under *Over life*** say how the trail changes from the entity, 0,
to its tail, 1. A part of the trail is at 0 when it's laid and reaches 1 after
`Duration`:

| Curve | Multiplies | A new ribbon's |
|---|---|---|
| `WidthOverLife` | `Width` | 1 to 0, so it narrows to a point |
| `OpacityOverLife` | `Color`'s opacity | 1 to 0, so it fades out |
| `ColorOverLife` | `Color`, without its opacity | White: no change |

In the Inspector, width and opacity are two lines on one graph, with the
colors under it. Click a line's name to edit it. Double-click the graph to add
a point, drag a point to move it, and press Delete to remove the chosen one, or
type its time and value above. A line without points is 1 throughout. Each
holds up to 8 points; a ninth isn't added. With several ribbons selected, each
curve has a graph of its own, and changing it changes them all. On a prefab
instance a changed curve's name is marked, and right-clicking it offers Revert
and Apply to Prefab, as a field's does.

In code a curve is a `SmallCurve`, and the colors a `SmallColorRamp`
(*Animation components*). Unlike `Width` and `Color`, changing one changes the
whole trail at once:

```csharp
ribbon.WidthOverLife = new SmallCurve(new(0, 0.2f), new(0.3f, 1), new(1, 0)); // a bulge behind the entity
```

**`Facing`** is how its width lies:

| `Facing` | Its width | For |
|---|---|---|
| `Camera` | Turned to the camera, so it's as wide from anywhere | Missiles, magic, light |
| `AxisX`, `AxisY`, `AxisZ` | Along that axis of the entity, turning with it | A blade: the axis that runs along it, with `Width` its length and the entity halfway up it |

Seen from its edge, a ribbon along an axis is a thin line, as a sheet of paper
is. Change `Facing` while a trail is showing, and what's there fades as it was,
while a new part goes on from where it ends.

**Its material** is a particle material, ParticleUnlit or ParticleToon
(above), or your own. Without a texture it's soft along both sides.
`dissolve` eats it away as its opacity falls, where the texture is thinnest
first.

**A texture lies sideways** along it: its left edge at the tail, its right
edge at the entity, and its top on the left of the way it moves (for one
along an axis, on that axis' side). `TextureLength` says how much of the trail
it covers:

- **0** stretches it once over the whole trail, and it moves with the entity.
  A painted slash wants this.
- **Above 0** it repeats every so many meters, times the entity's scale, and
  each repeat stays where it was laid, as a tire's mark does. The texture must
  meet itself at its left and right edges.

**`Emitting`** is whether it leaves a trail now. Turn it off and what's there
fades; turn it on and it begins where the entity is:

```csharp
world.Get<Ribbon>(blade).Emitting = false;
```

**`AnimationWindow` ties it to an animation**, with no code. Choose one of the
animation windows marked in the model's clips (*Animation components*, *Events
and animation windows*), and the ribbon leaves a trail only while the nearest `Animator`, on
its entity or above it, has it open. It begins and ends where the
entity was at the very moment it opened and closed, though that falls
between frames. A `Hitbox` can name the same one, so the trail is there
exactly while the sword can hit.

| `Emitting` | `AnimationWindow` | Leaves a trail |
|---|---|---|
| On | None | Always |
| On | `Swing` | While `Swing` is open |
| Off | Any | Never |

The Inspector warns about a ribbon with an `AnimationWindow` but no `Animator`, and
about one without a `Material`, which can't show.

**Moving an entity somewhere else at once** would draw a streak across the
whole way. Move it with `Transforms.Teleport` (*Scenes and transforms*) and it
doesn't: what's laid stays where it is and fades, and a new piece begins where
the entity lands. To have no trail left behind at all, clear it:

```csharp
Ribbons.Clear(world, player);
```

When the entity is destroyed, or loses the component, its trail finishes
fading.

**In the editor** nothing moves, so while its own entity is selected a ribbon
shows a **sample**: a gentle curve behind the entity, as long as moving at 5
meters a second would leave. Its colors, widths, and texture are as they'll be
in the game. The path isn't. Selecting an entity above it doesn't show it.

<!-- reference: Crucible.Particles.Ribbon -->
**`Crucible.Particles.Ribbon`** · Rendering · from `Particles`

> Leaves a trail where its entity has been: sword swings, missiles, dashes.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Material` | Material | asset (.crmat, `MaterialUse.Particle`) | `9a871c1e-0185-4000-8000-000000000002` | What it's drawn with; one that particles can use |
| `Color` | Color | colour (RGBA) | `[1,1,1,1]` | Its color and opacity; each part keeps the one it was laid with |
| `Width` | Width | float | `0.2` | How wide it is, in meters, times the entity's scale |
| `Duration` | Duration | float | `0.3` | How long each part of the trail lasts, in seconds |
| `Emitting` | Emitting | bool | `true` | Whether it leaves a trail now; off, what's there fades |
| `AnimationWindow` | Animation Window | uint | `0` | an animation window's name; The animation window it leaves a trail in; none: whenever emitting |
| `WidthOverLife` | Width Over Life | curve, up to 8 points | `[[0,1],[1,0]]` | under "Over life"; 0 to 1000; Times Width, from the entity to the tail |
| `OpacityOverLife` | Opacity Over Life | curve, up to 8 points | `[[0,1],[1,0]]` | 0 to 1; Times Color's opacity, from the entity to the tail |
| `ColorOverLife` | Color Over Life | color ramp, up to 8 stops | empty | Times Color, from the entity to the tail |
| `Tint` | Tint | colour (RGBA) | `[1,1,1,1]` | under "Look"; Times the color of the whole trail at once |
| `Facing` | Facing | enum: Camera, AxisX, AxisY, AxisZ | `Camera` | Turned to the camera, or its width along one of the entity's own axes |
| `TextureLength` | Texture Length | float | `0` | Meters of trail to each repeat of the texture, times the entity's scale; 0 stretches it once over the whole trail |
<!-- /reference -->

## Ribbon2D

A trail among the sprites. It works as `Ribbon` does, `Emitting`, `Duration`,
teleports, `Ribbons.Clear`, and the sample in the editor included. This is what
differs:

- **Its look is a `Texture`**, or a solid band without one. It needs no
  material. `Material` takes a sprite material, for one that glows or dissolves.
- **`Width` is in pixels of its texture**, times the entity's scale, and
  `TextureLength` too. Without a texture, a pixel is the pixel camera's, or a
  16th of a meter with no pixel camera.
- **`Facing`** is `Path`, its width across the way it moves, or `AxisX` or
  `AxisY`, along that axis of the entity. A sword swung in a circle wants the
  axis along its blade, with `Width` its length and the entity halfway up it.
- **2D lights fall on it** unless it's `Unlit`.
- **`MaterialDataOverLife`** is the number a sprite material reads as its
  `input.data.x`, from the entity to the tail. `input.data.y` is a random
  one for each ribbon.
- **`AnimationWindow`** listens to the nearest `SpriteAnimator` or `Animator`,
  on its entity or above it.

A pixel camera draws it along its exact path, not moved to whole pixels as
sprites are.

**It sorts** as a 2D effect does (above), its sprite's layer to begin with, but
where nothing else decides it's *behind* its own entity's sprite. Each part
stays in the layer it was laid in: when a character comes out from under a
bridge, the trail still under it stays under it.

In the Inspector, what's used most is on top. The curves, the look, and the
sorting are in sections under it, closed until you click them.

<!-- reference: Crucible.Particles.Ribbon2D -->
**`Crucible.Particles.Ribbon2D`** · 2D · from `Particles`

> Leaves a trail among the sprites where its entity has been: sword swings, arrows, dashes.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Texture` | Texture | asset (.crtexture) | — | Its picture; none is a solid band |
| `Color` | Color | colour (RGBA) | `[1,1,1,1]` | Its color and opacity; each part keeps the one it was laid with |
| `Width` | Width | float | `4` | How wide it is, in pixels of its texture, times the entity's scale |
| `Duration` | Duration | float | `0.3` | How long each part of the trail lasts, in seconds |
| `Emitting` | Emitting | bool | `true` | Whether it leaves a trail now; off, what's there fades |
| `AnimationWindow` | Animation Window | uint | `0` | an animation window's name; The animation window it leaves a trail in; none: whenever emitting |
| `WidthOverLife` | Width Over Life | curve, up to 8 points | `[[0,1],[1,0]]` | under "Over life"; 0 to 1000; Times Width, from the entity to the tail |
| `OpacityOverLife` | Opacity Over Life | curve, up to 8 points | `[[0,1],[1,0]]` | 0 to 1; Times Color's opacity, from the entity to the tail |
| `MaterialDataOverLife` | Material Data Over Life | curve, up to 8 points | `[[0,0],[1,1]]` | 0 to 1; The material's own value, from the entity to the tail |
| `ColorOverLife` | Color Over Life | color ramp, up to 8 stops | empty | Times Color, from the entity to the tail |
| `Material` | Material | asset (.crmat, `MaterialUse.Sprite`) | — | under "Look"; A sprite material, or none for a plain one |
| `Tint` | Tint | colour (RGBA) | `[1,1,1,1]` | Times the color of the whole trail at once |
| `Facing` | Facing | enum: Path, AxisX, AxisY | `Path` | Its width across the way it moves, or along one of the entity's own axes |
| `TextureLength` | Texture Length | float | `0` | Pixels of trail to each repeat of the texture, times the entity's scale; 0 stretches it once over the whole trail |
| `Unlit` | Unlit | bool | `false` | Left as drawn by 2D lights |
| `UseSpriteLayer` | Use Sprite Layer | bool | `true` | under "Sorting"; Drawn in the sorting layer of the nearest sprite, on its entity or above it |
| `SortingLayer` | Sorting Layer | uint | `0` | a sorting layer; Which of the project's sorting layers it's in |
| `OrderInLayer` | Order In Layer | int | `0` | Within the layer, higher draws on top; counted from the sprite's while its layer is used |
<!-- /reference -->

## What particles cost

Moving them is cheap: 10,000 take the main thread 0.1 to 0.3 ms on a
desktop, and the background threads 1 to 2 ms between them. Turbulence is the
dearest force. What to watch is the GPU, and how many times over
particles cover the screen (chapter 11): a few puffs of smoke in front of
the camera can cost more than a storm of rain.

- **Prefer fewer, denser particles.** Twenty faint puffs over one another
  cost twenty times what one strong one does.
- **Keep them small in the picture.** A quad's empty corners cost as much as
  its middle, so fill the texture to its edges.
- **Ribbons are cheap:** 1,000 moving at once take the main thread about a
  quarter of a millisecond. Each is a draw call, and the screen it covers costs
  as particles do.
- **Prefer more particles in one emitter** to more effects: an emitter is a
  job and a draw call, however many particles it has.
