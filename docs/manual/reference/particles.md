# Particles components

The **Particles** official plugin's component, the effects it plays, and
playing them from code: fire, smoke, sparks, magic, rain. A project turns
the plugin on in Project Settings, or with `"Official": ["Particles"]` in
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

A JSON file, edited by hand for now. Only `Material` is needed. Everything
else is shown here at its default, and a mistake fails the import with a
message naming the emitter and the setting.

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
| `Material` | A blended material whose type takes particles (*Materials for particles*, chapter 11) |
| `Facing` | `Camera`; `Along`, stretched the way it moves, for sparks and rain; `Flat`, lying across the effect's up, for rings on the ground |
| `Stretch` | For `Along`: how many seconds of its movement are added to its length |
| `Sorted` | Drawn farthest first, which smoke needs. Turn it off where the material adds light: the order doesn't show, and it saves the sorting |
| `Columns`, `Rows` | The flipbook in the material's textures, 256 frames at most |
| `FrameRate` | Frames a second; 0 plays them once over the particle's life |
| `RandomFrame` | Starts on any frame. With a `FrameRate` of 0 it stays on that one, which is how to give each particle one of several pictures |

Emitters of one effect are drawn as a whole each, sorted among the scene's
other blended surfaces.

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
- **Prefer more particles in one emitter** to more effects: an emitter is a
  job and a draw call, however many particles it has.
