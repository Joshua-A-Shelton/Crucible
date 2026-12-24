# 0185 — Particles

**Status:** Accepted (2026-12-23): the owner took D1 to D8 as recommended.
The names are settled too (`docs/naming.md`), but for an emitter's settings,
which step 3 names. Step 1 is built ("The baseline", below); the rest isn't.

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

On the CPU, in C++, on the job system: each emitter's particles in arrays by
field, a job an emitter, large ones split. It happens in a system of the
plugin's, after gameplay moved things.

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
one setting. The Transparent step's blending already allows it, but
`materialTransparent` multiplies a surface's color by its alpha, so nothing
can add light yet: a surface needs a way to say how much of it adds.

Particles receive shadows and cast none.

### Ribbons

A trail behind a sword, a missile, a dash: a strip of quads through where
something has been, widths and colors over its length. It's drawn by the same
batches, with a strip's corners in place of quads.

### 2D

The same effect on an entity with a sorting layer is given to the sprite
drawing as a sprite run, with 2D lights and pixel cameras. Its materials are
sprite materials.

### How it maps to D3D12 and Vulkan

Nothing new is asked of Slag: instanced draws, uploads a frame, blending, and
a depth texture in the read-only depth layout, read as a multisampled
texture. Both APIs run the same path.

## In the editor

A panel for an effect: its emitters, their settings, curves, and color ramps.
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
5. **The editor:** the panel, curves, ramps, and playing in the viewport.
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
