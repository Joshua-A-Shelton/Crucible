# 0185 — Particles

**Status:** Accepted (2026-12-23): the owner took D1 to D8 as recommended.
The names are settled too (`docs/naming.md`), an emitter's settings on
2026-12-24. Steps 1 to 5 are built ("The baseline", "Particle batches, as
built", "The plugin's runtime, as built", "The materials, as built", and "The
editor, as built", below); the rest isn't.

## Context

There's no particle system. `samples/Particles` (ADR 0037) is a test of
entities and jobs: it draws nothing and has nothing to author. The first
game, a turn-based RPG, wants hits, spells, dust, fire, and weather.

What the engine has, and lacks:

- **Blended meshes are drawn one at a time,** sorted, at about 0.1 ms of CPU
  per 1,000 (ADR 0055, which left particles to "bring their own method
  later"). Mesh batches (ADR 0183) refuse blended materials.
- **2D is nearly there.** A sprite run (ADR 0138) is a plugin's block of
  quads, sorted with the sprites, lit, and seen through pixel cameras.
- **A pass can test depth and read it at once** (Slag's render graph), which
  soft particles need. No shader reads the scene's depth yet.
- **There's no value that changes over time** to author: no curve or color
  ramp type outside animation clips and the UI's two-color gradient, and no
  editor for one.

## What an effect is

An **effect** is an authored asset (`.crparticles`, JSON) of one or more
**emitters** that play together: a fireball is a core, sparks, and smoke. An
emitter says:

| Part | |
|---|---|
| when | how many a second, bursts at set times, how long, looping, a delay |
| where | a point, sphere, cone, box, or ring, and which way they start off |
| start | lifetime, speed, size, turn, color, each a value or a range |
| over its life | size, color and opacity, speed, and spin, as curves and a ramp |
| forces | gravity, drag, turbulence, and how far the core's `Wind` moves them |
| look | a material, a flipbook (columns, rows, frames a second), facing the camera, stretched along its movement, or flat on the ground |
| space | left behind in the world, or carried along with the entity |
| limit | the most alive at once |

Two ways to play one:

- **A component** on an entity, for what lasts: a torch, a waterfall, rain.
- **A call,** for what happens once: `Effects.Play(hit, position, rotation)`.
  No entity is made, so a hit costs no structural change. It returns a handle
  to move or stop it.

Stopping lets the living particles finish, and so does destroying the
entity, unless told to clear them. Effects run on the **game's** time, so
they pause and slow with it. (Foliage uses the clock.) A seed makes one play
the same way again.

## Simulating

On the CPU, in C++, on the job system: a job an emitter, large ones split. It
happens in a system of the plugin's, after gameplay moved things.

Curves are sampled into small tables when the effect loads, so an authored
curve costs a lookup however many keys it has.

The **target** is 10,000 living particles in under 0.5 ms of CPU, and none
of it on the main thread but starting and gathering. That's a goal, not a
measurement: the benchmark in step 1 decides.

What usually limits particles isn't their number but **overdraw**: big soft
quads stacked in front of the camera. The Steam Deck feels that first. The
editor shows an effect's cost (particles alive, and how many times over they
cover the screen), and the manual says what to do about it.

## Drawing

### 3D: the core's part

**Particle batches**, a source as `MeshBatchSource` is, asked once a surface
each frame. A batch is a run of quads, a material, bounds, and a depth to
sort by. The core uploads the quads for that frame (32 bytes each), culls the
batch, and the Transparent step draws it **in one draw**, sorted among the
blended meshes as one thing.

So smoke and a window sort correctly as wholes, but a window standing inside
a cloud of smoke is in front of all of it or behind all of it. Within an
emitter, particles are sorted farthest first when its look needs it. Added
light doesn't.

**Materials** are ordinary blended materials (`IMaterial`) that also say they
take particles, so only those compile the extra vertex shader. They get the
particle's color, flipbook frame, age, and random number, and light, shadow,
and shading models as any material does. A shader function, for any blended
material, reads the scene's depth and **fades where it meets something
solid**, so smoke doesn't end in a hard line at the ground.

The plugin brings two material types: unlit (fire, magic, sparks: brighter than white
for bloom) and toon (smoke and dust, lit by the scene). Added or blended is
one setting: a surface says how much of it adds (`SurfaceData`'s
`additive`), which the Transparent step's blending already allowed.

Particles receive shadows and cast none.

### Ribbons

A trail behind a sword, a missile, a dash: a strip through where something
has been. It's drawn by the same batches, with a strip's corners in place of
quads, and with the same materials. Settled by the owner (2026-12-24):

- **One component, `Ribbon`**, its settings its own fields, not an asset's.
  Its `Width` and `Color` are multiplied by curves from the entity to the tail,
  `WidthOverLife`, `OpacityOverLife`, and `ColorOverLife`, as an emitter's are.
- **Each part keeps the `Width` and `Color` it was laid with;** the curves, and
  `Tint`, which multiplies the color, are on the whole trail at once. The owner
  has uses for both. It stays one draw: a trail's places remember theirs.
- **A component holds its curves in place**: `SmallCurve` and `SmallColorRamp`,
  up to 8 points each, in the core so any component can have them. More is an
  error. They're saved as an effect's curves are, `[[time, value], …]`.
- **The Inspector shows them on one graph**, over the colors, with the chosen
  point's fields in a row of their own, which keeps its place. That graph is
  `DrawerContext.Curves`, for any custom card, with a prefab's marks and menu on
  the names. A game's own component gets a graph for each such field without
  one. `[Range]` on a `SmallCurve` is for its points' values: 0 to 1000 for a
  ribbon's width, 0 to 1 for its opacity. A `CurveGraph` too narrow for its
  names and the point's fields together puts the fields under them.
- **It warns** about a ribbon without a material, and one with a window but no
  `Animator` for it.
- **As much wider as its entity is larger,** by the average of its axes, as an
  effect's particles are, and so is a repeat of its texture. A stretched
  texture is stretched over each part of a trail on its own.
- **As long as `Duration` says**, in the game's time: each part goes that long
  after it was laid. There's no longest length.
- **Always smoothed**: a curve through where the entity was seen, so a swing
  is round at any frame rate.
- **`Facing`**: turned to the camera, or with its width along one of the
  entity's own axes, as a blade's is.
- **A texture lies sideways**: its left edge at the tail, its right edge at
  the entity, and its top on the left of the way it moves, or along an axis,
  on that axis' side (settled by the owner, 2026-12-25). It's stretched once
  over the whole trail, or with
  `TextureLength` repeats every so many meters. Repeats stay where they were
  laid, rather than sliding through the world with the entity.
- **`Emitting` and `Window`**: on without a window, always; with one, only
  while the nearest `Animator` at or above it has that window open, from and
  to the moment it does, whatever the frame rate. When it stops, what's there
  fades.
- **`Ribbons.Clear(world, entity)`** takes the trail away at once, for
  teleports.
- Its entity gone, or the component, a trail finishes fading, as particles do.
- **In the editor**, a ribbon shows a sample while its own entity is selected,
  not one above it, which would soon be noisy: a gentle curve away behind it,
  as long as moving at 5 m/s would leave.
- A new one shows at once: `ParticleUnlit`, 0.3 s, 0.2 m narrowing to
  nothing, white fading out. There's no Create menu entry: it's added to
  something that moves.
- **Games without ribbons pay nothing for them**, and ribbons without a
  window nothing for windows: the frame's animation events are asked for only
  if some ribbon has one.

### 2D

2D effects are separate from 3D ones: their own kind of file and their own
component, with only what 2D uses (the owner's choice, 2026-12-25). How
they're simulated and edited shares its code with 3D's. They're drawn with the
sprites, with 2D lights and pixel cameras, and their materials are sprite
materials. Settled by the owner (2026-12-25), all before building:

- **`ParticleEffect2D`** (`Effect`, `PlayOnStart`, `SortingLayer`,
  `OrderInLayer`) plays a `.crparticles2d`; `Effects.Play2D` plays one without
  an entity. `Effects.Play`, `Stop`, and `IsPlaying` work on either component,
  and `PlayingEffect` has a `Move` for 2D. Without a rotation or angle, a
  `Move` keeps the one the effect had, 3D's too (it turned upright before).
- **Played the wrong way** (a 3D effect with `Play2D`, or a 2D one with
  `Play`), an effect shows nothing, and the Log says which call to use.
- **An emitter's texture is its own.** Without one, a particle is a white
  square, one art pixel at Size 1 (by the pixel camera's pixels per unit;
  1/16 m without a pixel camera). `Size` is times the picture's own size. The
  material is a sprite material, or none.
- **Motion is in the 2D plane.** Shapes are `Point`, `Circle`, `Fan` (3D's
  cone seen flat: from a line `Radius` to each side, leaning out to `Angle`),
  and `Rectangle`. `Facing` is `Camera` or `Along`.
- **Pictures turn and flip with their entity,** as a child sprite would; those
  left behind in the world keep how they were made.
- **A `Wind` pushes by its X and Y.** Its gusts roll along X.
- **A pixel camera snaps each particle** to whole pixels.
- **An effect sorts as one,** by its layer, order, and in y-sorted layers its
  entity's height. Emitters higher in the list are in front, and `In Front`
  (`Newest` or `Oldest`) says which of one emitter's particles are. An effect
  played from code is in front of a sprite it ties with, and the later played
  of two in front. So is an entity's effect in front of its own `Sprite`.
- **`Unlit`** is an emitter's own setting.
- **`Material Data`**, a curve from 0 to 1, rising until it's changed, is the
  first number of the material's `materialData`; the second is the particle's
  own random number.
- **The tab** is 3D's, looking straight on at full resolution. It keeps
  Overdraw, which counts sprites there. Emitters are reordered by dragging, in
  3D's tab too, by a grip as Project Settings' layers are. The one
  dragged is then the chosen one. A new effect is 3D's fountain in white squares, Size 1 to 3.
  Its preview has an upright grid, a line a meter; both tabs' lists of
  emitters start at 24% of the width.
- **Emptied, `Material Data` is the rising line again.** With no `FrameRate`, a
  2D flipbook's frames each show for an equal share of the particle's life:
  sprites don't blend between frames, so 3D's last would hardly be seen.
- **2D ribbons** came after: ADR 0189.

This section first said one effect would play in both. The owner hadn't been
asked about that; D3 only settled that there'd be 2D.

### How it maps to D3D12 and Vulkan

Nothing new is asked of Slag: instanced draws, uploads a frame, blending, and
a depth texture in the read-only depth layout, read as a multisampled
texture. Both APIs run the same path.

## In the editor

A tab for an effect: its emitters, their settings, curves, and color ramps.
**Selecting an entity with one plays it in the viewport** without pressing
Play, with restart, pause, and a slider for its speed. Curve and ramp fields
are the editor's own, so plugins can use them too. Shapes and bounds are
drawn as gizmos. Every change is undoable and shows at once.

## Decisions

| | Question | Options | Chosen |
|---|---|---|---|
| D1 | Where it lives | all in the core; or **a plugin over a hook in the core** | The plugin: games without it carry nothing, and other plugins can use the hook |
| D2 | What simulates | **CPU**; GPU compute; both | CPU. It can react to the game, runs in 2D too, and the first game needs thousands, not hundreds of thousands. The asset wouldn't change if a GPU path came later |
| D3 | 2D | **this round**; later; never | This round, as a later step: the sprite runs make it small |
| D4 | Ribbons | **this round**; later | This round: sword swings and projectiles want them |
| D5 | Collision | **none**; a flat floor; the physics world | None yet. A bouncing spark is rarely noticed; a ray for each particle is dear |
| D6 | Playing one | component only; **component and a call** | Both: hits shouldn't need an entity |
| D7 | Particles that are meshes (debris, leaves) | this round; **later** | Later. Mesh batches upload once and keep, so they'd need placings that change each frame |
| D8 | Light from particles | **none**; a light on an emitter | None. Put a point light on the entity |

## Not in the first version

GPU simulation, collision, particles as meshes, particles that start other
emitters when they die, attraction to points, distortion (heat haze), effects
that fire events into the game, and lower resolution drawing for heavy
overdraw. Each waits for a game to want it.

## Steps

Each is built, tested on Linux and Windows, and tried by the owner.

1. **A baseline:** a benchmark scene of fire, smoke, rain, and hits, its
   particles as blended entities.
2. **Particle batches** in the core, and reading the scene's depth.
3. **The plugin's runtime:** the asset, its importer, simulation, the
   component, and the call.
4. **Materials:** unlit and toon, soft edges, flipbooks.
5. **The editor:** the tab, curves, ramps, and playing in the viewport.
6. **Ribbons.**
7. **2D.**

Steam Deck numbers wait for one to test on; until then the RTX 2070 Super and
RX 7900 XT stand in, and overdraw is watched as a number of its own.

## The baseline

Step 1, `samples/EffectsBench` (2026-12-23): campfires, smoke, rain, and
sparks, each particle an entity with a blended square, moved by a parallel
C# job. A NativeAOT Shipping package at 1920 × 1080, the medians of three
runs, in milliseconds a frame. **Far** has everything in view; **Near**
stands in one campfire's smoke.

| | Particles | Far: CPU | Far: GPU | Near: CPU | Near: GPU |
|---|---|---|---|---|---|
| RTX 2070 Super, D3D12 | 0 | 0.27 | 0.67 | 0.30 | 0.55 |
| | 1,000 | 0.62 | 0.71 | 0.51 | 1.26 |
| | 4,000 | 1.57 | 1.12 | 0.96 | 1.63 |
| | 10,000 | 3.30 | 2.44 | 1.76 | 2.02 |
| RTX 2070 Super, Vulkan | 0 | 0.24 | 0.55 | 0.22 | 0.53 |
| | 1,000 | 0.64 | 0.66 | 0.49 | 0.92 |
| | 4,000 | 1.82 | 0.99 | 1.05 | 1.17 |
| | 10,000 | 4.07 | 2.08 | 2.03 | 1.40 |
| RX 7900 XT, Vulkan | 0 | 0.13 | 0.37 | 0.13 | 0.36 |
| | 1,000 | 0.39 | 0.70 | 0.31 | 0.65 |
| | 4,000 | 1.01 | 1.34 | 0.58 | 0.96 |
| | 10,000 | 2.30 | 2.76 | 1.12 | 1.43 |

(The two machines have different processors too.)

- **The CPU's cost is the draws.** Of the 3.0 ms that 10,000 add on D3D12,
  the render system has 2.8. Moving them is 0.14 ms, and their transforms
  0.07. It falls near the campfire, where fewer are in view.
- **The GPU pays for draws as well.** Far away, 10,000 small squares cost it
  more than close ones that cover far more of the screen.
- **Overdraw shows early.** One campfire close up costs the RTX 2070 Super
  0.7 ms on D3D12 with only 1,000 particles in the scene. Batches won't make
  that cheaper.

## Particle batches, as built

Step 2 (2026-12-23): `crucible/ParticleBatches.h`, `ParticleBatches.cpp`,
and the end of `material.slang`.

- **A quad is 32 bytes:** position, width and height, an axis, a turn, a
  flipbook frame with a fraction, age, a random number, and a color.
- **Three ways to face:** the camera, along its axis (sparks, rain), or flat
  with the axis as its normal.
- **The source gives the depth it's sorted by,** not its bounds' center.
  Bounds change as particles move, and the emitters of one effect would
  change places. Equal depths keep the order they were added in.
- **Quads are uploaded only if their batch is in view,** straight from the
  source's memory.
- **Drawn as six vertices a quad,** not instances of four: hardware fills its
  vertex batches badly with instances that small.
- **`IParticleMaterial` has nothing to implement.** `surface()` finds the
  particle in its input, so one function serves particles and meshes. Only
  types that name it compile the extra entry points.
- **`softEdge` counts only the depth samples behind the surface.** Averaging
  a pixel's samples would leave a dark line around whatever stands in front.
- **Particles can't be picked in the viewport yet,** nor can any blended
  surface. Rain would take every click. The editor step decides.

Compared in one program, the baseline's particles as entities and as
batches, one batch a campfire's fire or smoke, or a burst: a development
build, 1920 × 1080, medians, in milliseconds. The CPU's is the renderer's
part of the frame only, and doesn't include moving the particles or making
their quads. **As a game would** adds sorted and turned smoke, soft edges,
and added light.

| Particles, view | Machine | Entities, CPU / GPU | Batches | As a game would |
|---|---|---|---|---|
| 1,000, far | RX 7900 XT, Vulkan | 0.21 / 0.49 | 0.06 / 0.32 | |
| | RTX 2070 Super, D3D12 | 0.47 / 0.49 | 0.21 / 0.56 | 0.21 / 0.59 |
| 4,000, far | RX 7900 XT, Vulkan | 0.77 / 1.26 | 0.08 / 0.41 | 0.08 / 0.46 |
| | RTX 2070 Super, D3D12 | 1.32 / 0.69 | 0.24 / 0.74 | 0.23 / 0.85 |
| 10,000, far | RX 7900 XT, Vulkan | 1.80 / 2.37 | 0.11 / 0.74 | 0.11 / 0.90 |
| | RTX 2070 Super, D3D12 | 3.00 / 1.22 | 0.31 / 1.33 | 0.31 / 1.57 |
| | RTX 2070 Super, Vulkan | 3.84 / 1.56 | 0.30 / 1.47 | 0.30 / 1.53 |
| 10,000, near | RX 7900 XT, Vulkan | 0.83 / 1.21 | 0.09 / 0.69 | 0.10 / 0.80 |
| | RTX 2070 Super, D3D12 | 1.47 / 0.99 | 0.29 / 0.98 | 0.29 / 1.50 |
| | RTX 2070 Super, Vulkan | 1.74 / 1.00 | 0.26 / 0.97 | 0.26 / 1.45 |

The CPU's time falls by 5 to 16 times. The GPU's halves on the RX 7900 XT
and hardly changes on the RTX 2070 Super, which spends it on pixels rather
than draws. Reading the scene's depth costs nothing measurable on either.

**Slag had to change for D3D12.** `softEdge` reads the depth that the same
step tests against. Slag's `DepthStencilRead` layout was documented as
readable by shaders, but its D3D12 layout, `DEPTH_STENCIL_READ`, isn't: the
frame was dropped whenever something wrote depth just before Transparent, as
outlines do without a sky. It's now `DIRECT_QUEUE_GENERIC_READ`, which allows
both, and measured the same in every scene above (Slag 056d0f0, its ADR 0049).

## The plugin's runtime, as built

Step 3 (2026-12-24): `plugins/Particles`, and `Curve` and `ColorRamp` in
`src/managed/Crucible.Engine/Animation/Curve.cs`. The manual's
`reference/particles.md` has the format.

- **Settings are grouped** (`Emission`, `Shape`, `Start`, `OverLife`,
  `Forces`, `Look`), a range is a pair, and curves are points with no
  handles, joined by monotone cubics so they never overshoot. The owner chose
  each of these.
- **Particles are one array of 64-byte structs,** not arrays by field as
  first designed: a step reads and writes nearly all of each. A single loop
  moves a particle, reads its row of the sampled curves, and makes its quad.
- **`Particles.Step` starts the jobs,** a gameplay system in RenderPrepare
  after the transforms. The renderer's gather waits for them, and so does
  any call into the plugin.
- **An effect's place is worked out from its entity's local transforms,** not
  read from `WorldTransform`. In the editor's Play, a game's RenderPrepare
  systems run before the editor brings that up to date. Play also failed to
  build a schedule with a system ordered against one of the engine's own,
  which the editor keeps for itself; it now ignores that order.
- **Time is collected in a gameplay phase** (`Particles.Time`, LateUpdate)
  and spent by the step. While the editor is paused, drawing phases go on
  with the clock's time, so a step using theirs would play on.
- **A C++ system can have a `stop`,** called as its schedule stops, as a C#
  system's `Stop` is. The step has one, which ends the game's effects.
  Without it, the editor's Stop left the last particles standing in the
  scene. Reloading the game's code while it plays stops its systems too, so
  effects start over.
- **Emitters over 2,048 particles are split** between threads.
- **Births are exact.** The nth particle is made at n / rate seconds, moved
  along by what it has already lived, from where the effect was then. A
  particle's random numbers depend on the seed, its emitter, and its number,
  so the frame rate changes neither how many there are nor which.
- **Wind** moves particles with gusts of the plugin's own, along the scene's
  `Wind`. They aren't the waves that materials sway by, so grass and smoke
  don't gust as one.
- **Sorting** is along the last frame's view, in the job, and done again
  while drawing only if the view has turned since.
- **An effect played by call has no world of its own** until the game's next
  step, which takes it in. It goes with that world.
- **A first `Effects.Play` is late** if no entity named the effect, because
  loading starts then (`docs/open-items.md`).

Measured with EffectsBench, packaged for shipping (NativeAOT), 1920 × 1080,
10,000 particles, the plugin and the same number as entities in turn, medians
of three runs in milliseconds. **CPU** is the frame's, without waiting for the
GPU. **Main thread** is what the plugin adds to it: starting the jobs and
waiting for them. **Jobs** is how long those took, one after another.

| Machine, view | CPU, entities → plugin | Main thread | Jobs | GPU, entities → plugin |
|---|---|---|---|---|
| RX 7900 XT, Vulkan, far | 2.22 → 0.28 | 0.06 | 0.92 | 3.72 → 1.06 |
| near | 1.11 → 0.24 | 0.05 | 0.89 | 1.94 → 0.91 |
| RTX 2070 Super, D3D12, far | 3.53 → 1.10 | 0.29 | 1.92 | 2.50 → 3.27 |
| near | 1.88 → 1.03 | 0.30 | 1.92 | 2.10 → 2.70 |
| RTX 2070 Super, Vulkan, far | 4.10 → 0.88 | 0.21 | 1.42 | 2.11 → 2.30 |
| near | 2.11 → 0.82 | 0.21 | 1.42 | 1.70 → 1.95 |

- **The target is met on the main thread** on both machines: under 0.5 ms.
  **All threads together it isn't**, in a game. Timed alone on one thread,
  the same 100 emitters of 100 take 0.19 ms (0.42 with turbulence) on the
  Ryzen 9 7900X, and 0.45 (0.65) on the Windows machine. In a game they're
  many short jobs on threads that must wake first. Fewer jobs, or moving four
  particles at a time, would be the next things to try.
- **The GPU isn't cheaper on the RTX 2070 Super.** The two aren't the same
  picture: the plugin's particles are turned, its smoke is sorted and fades
  where it meets things, and its fire adds light, which step 2 measured as
  dearer there. Pixels cost it more than draws do.

## The materials, as built

Step 4 (2026-12-24): `plugins/Particles/Assets/Particles.slang`, with a ready
material of each type. The manual's `reference/particles.md` has their
settings. The owner chose the settings' names, the two lighting settings, the
dot, the fade near the camera, and dissolving, and accepted the defaults from
pictures.

- **ParticleUnlit has a shading model that ignores light,** rather than a
  black surface that glows.
- **`rounding` tilts the normal from where the pixel is on the quad,** which
  the core now tells a material (`ParticleInput`'s `across`). It isn't worked
  out from the UVs: a flipbook's are a part of the texture. Not all particles
  are round, so it's a setting. A normal map, the usual answer for detailed
  shapes, isn't there yet.
- **The toon light has softer bands here, and no rim.** Puffs lie over one
  another, and each one's hard edge would show through the next.
- **`translucency` follows the angle to the light smoothly,** not in a step
  as foliage's does.
- **Dissolving rescales the texture's alpha** by the opacity: what's under
  1 - opacity is gone, and full alpha stays full.
- **`smoothFrames` is a number, 0 or 1:** a material's parameters can't be a
  `bool`.
- **EffectsBench's effects use them.** Its own shader is the entities' alone
  again, and its fire has a yellower core.

EffectsBench's GPU time with step 3's materials, which its own shader made,
and with these, measured as step 3's was: 10,000 particles, in milliseconds.

| Machine | Far | Near |
|---|---|---|
| RX 7900 XT, Vulkan | 1.09 → 1.11 | 0.96 → 0.97 |
| RTX 2070 Super, D3D12 | 3.28 → 3.50 | 2.72 → 2.80 |
| RTX 2070 Super, Vulkan | 2.30 → 2.58 | 1.95 → 2.20 |

- **They cost the RTX 2070 Super 3 to 13% more,** and the RX 7900 XT nothing
  measurable. They do more: the fire now has a soft edge too, everything
  fades near the camera, and smoke is rounded and lit through. Which of these
  it is wasn't measured apart.
- **Telling the renderer to skip the lights for ParticleUnlit gained nothing**
  on either API, so shading models have no way to say so: the driver already
  drops a loop whose result isn't used.

## The editor, as built

Step 5 (2026-12-24): `plugins/Particles/ParticleEffectWorkspace.cs`, on the
editor's public API alone, and `EffectsEditing.cs` for the scene. The manual's
`reference/particles.md` says how it's used. The owner chose a tab of its own
rather than a panel, one graph with every curve, the selected effect playing in
the scene with a switch for all, an icon where each effect is (first a flame,
then sparkles, since most effects aren't fire), a gentle fountain for a new
effect, and both a number and a heat view for its cost.

- **An edit goes into the playing effect.** Living particles take the new
  curves, forces, and look at once, and keep the start they were born with.
  Starting over on each step of a drag would show an effect's first moment and
  nothing else. The plugin takes the emitters from memory, checked as an
  imported file is (`changeParticles`).
- **The tab's preview plays an effect of its own,** with an ID made up for it,
  so that an emitter hidden there is hidden nowhere else.
- **The chosen emitter's settings are in the Inspector,** and the emitters in
  a narrow column on the left (the owner's choices, 2026-12-24). The preview
  has about half the tab, near the window's middle; it had 28%. The curves
  run across the whole tab under both. The Inspector
  stood empty beside the tab, and picking something to see its details there
  is how the rest of the editor works. Tried first: both in a column on the
  right, which left the preview off to one side. A closed Inspector hides the
  settings, which was accepted.
- **Any tab can do that** (ADR 0119), with `Workspace.InspectorContent`,
  `InspectorTitle`, and `InspectorTitleDetail`: shown while the tab is worked
  in, until something's selected. Keys in it go to the tab.
- **Tabs can nest `SplitPanel`s** for shapes `Arrange`'s fixed places can't
  say. One more fixed place would have been less to build, and would have
  lasted until the next tab with another shape.
- **An emitter is renamed in the list,** by a double-click, F2, or its
  right-click menu, not in its settings.
- **The numbers hold for half a second,** each the highest in the last one:
  they changed too fast to read in rain. The highest is also what costs the
  most. They're over the preview's corner, which makes room in the toolbar for
  Speed's and Wind's names, sliders, and number boxes (the owner, after trying
  it, 2026-12-24).
- **The preview can have a wind,** a `Wind` in its own world, off for each new
  tab. Without it an emitter's Wind setting showed nothing in the tab.
- **Settled by the owner once built** (2026-12-24): hiding an
  emitter is for the preview alone; settings that do nothing are hidden; a
  range is two boxes; one-shots play again after half a second; a parent plays
  what's under it; Play uses the unsaved version; whole quads count as
  overdraw; Duplicate, Delete, Frame, and the shape's outline stay; Pause and
  Speed go back when something else is selected; menus say "Edit UI Theme".
- **Effects outside a running game** play in the world being edited
  (`stepEditedEffects`), on the editor's clock. The game's own effects and
  numbers are apart, and a game starting takes the world clean.
- **The cost is an estimate:** each quad's size as seen, corners included, over
  the view's. What's hidden behind something counts too. **The heat view** is
  counted by the GPU, in a step of the editor's renderer (`Overdraw`) that a
  game never has.
- **Each undo step holds every emitter,** before and after: they're small and
  few. A drag is one step however long it takes.
- **The file is written with only what isn't at its default,** as written by
  hand, and its ID kept.
- **The four curves' colors** are the best four of the editor's palette told
  apart by people who don't see all colors. They're close all the same (the
  nearest pair 7 where 8 is the aim), so the active curve is thicker, with its
  points, and each has its name beside its color.
- **General, for any plugin:** `CurveGraph` and `ColorRampEditor`; icons and
  controls in the Viewport (`AddIcon`, `AddViewportControls`); a workspace's
  own unsaved work (`Unsaved`).

Three older faults showed up on the way, all fixed. `Wind` never reached the
plugin except under NativeAOT: `linkEngineComponents`, which tells a C++ module
the engine's component IDs, had been missing it since it was added (ADR 0183);
the `exports.components` test now checks that list (ADR 0074).
Step 3's measurements were NativeAOT's, so they had wind. A file saved and imported at
once was stored as the import of its **old** contents, so going back to those,
with git say, showed the new ones; tilemaps, chains, and density maps are saved
that way too. And Ctrl+Z right after scrubbing a number did nothing, because
the field kept the key.

## Ribbons, as built

Step 6 (2026-12-24): `Trail.cpp` in `plugins/Particles/Native` (a trail's
places and its strips), `Ribbons.cpp` (the entities), and `stripVertex` in
`material.slang`.

- **A strip's point is the quad's 32 bytes** in the same buffer
  (`particleStripPoint()`, `ParticleBatch::strip`): its width, and where
  across the texture, in place of a size, turn, and frame. Each piece between
  two points is six vertices. The materials are the same, and don't know.
- **Turned to the camera in the vertex shader,** so a strip is made once a
  frame however many views draw it.
- **The newest place only marks where the entity is.** It's kept when the
  path or the width has turned 5 degrees, a rest ended, or a thirty-second of
  `Duration` has passed, so a trail costs about the same at any frame rate.
- **The curve through the places** goes through each as the circle through it
  and its neighbours would, near enough, and its ends carry on the same bend. A
  swing seen every 27 degrees is within 0.6% of round.
- **Windows use the hitboxes' own code** (`HitboxSweeps.h`), so a trail and a
  hit agree on when a window opened. A trail begins and ends partway between
  two places, and a ribbon with a window is followed while it's closed so
  that the first is known.
- **Changing `Facing` leaves what's laid to fade as it was,** and a new part
  goes on from where it ends, turned the new way (the owner, 2026-12-24).
- **A ribbon's own `random`** is the same along it, and its `age` changes
  along it, so `ParticleInput`'s `age` is now blended over a triangle.
- **Building the strips is jobs'** work, 32 trails each. Following the
  entities is the main thread's.

A release build on the Ryzen 9 7900X, 1,000 characters each with a sword
swung in a circle, medians of nine runs, in milliseconds a frame. **Main
thread** is following them and starting the jobs, and **waiting** is for those
when nothing else is done meanwhile.

| | Main thread | Waiting |
|---|---|---|
| No ribbons | 0.0005 | 0 |
| 1,000 without a window | 0.255 | 0.235 |
| The same, `Window` taken out of the code | 0.255 | 0.235 |
| 1,000 with a window | 0.284 | 0.218 |

Curves, `Tint`, and a scale, width, and color for each place came after that
table. Old and new alternating, the same way: 1,000 without a window went from
0.249 to 0.290 on the main thread and from 0.235 to 0.250 waiting; with one,
from 0.292 to 0.330 and from 0.214 to 0.230. No ribbons still cost nothing. A
place grew from 40 bytes to 72, and a `Ribbon` is 340, most of it the curves, so
one is copied only once its chunk has been written to, not each frame.

- **`Window` costs ribbons without one nothing measurable,** as the owner
  asked before agreeing to it, and those with one 0.03 ms a thousand.
- **Particles that aren't ribbons cost what they did.** The vertex shader now
  asks whether it's a strip: 10,000 in EffectsBench take the RX 7900 XT 1.11 ms
  far and 0.98 near with the question, 1.10 and 0.98 without it, medians of four
  runs each. Not measured on the RTX 2070 Super.

## Settled afterwards (2026-12-25)

The owner went through what was built without asking. Changed, and built the
same day: particles feel the same gusts as plants, worked out as the shaders'
`windAt` does (its cost is in ADR 0183), and `smoothFrames` becomes a `bool`
(ADR 0183). Kept: effects start over when code is reloaded during Play; the tab's
labels, tooltips, and messages; the public names in `docs/naming.md`.
