# 0183 — Foliage

**Status:** Accepted (2026-12-23). Steps 1 (the baseline, "The baseline"
below), 2 (mesh batches, "Mesh batches, as built"), 3 (moving vertices
and wind, "Moving vertices and wind, as built"), and 4 (the plugin's
runtime, "The plugin, as built") are built; the rest isn't.
The owner chose the split
(an official plugin over general hooks in the core), the ground (any mesh
marked as ground, behind an interface a terrain could implement later), and
D1 to D6 below as recommended, and the names (`docs/naming.md`).

## Context

A field holds hundreds of thousands of plants. As entities, each costs a
`WorldTransform` (64 bytes) and a few more components, a cull every frame
against the camera and every shadow view, and a 48-byte upload every frame
(`cullChunk`). Plants never move and nothing refers to one, so none of that
buys anything.

What the renderer has, and lacks:

- `DrawConstants` names the instance list and the transform buffer **per
  draw**, so a draw can already bring its own. Nothing outside
  `buildDrawList` can add one.
- A 3D material can't move vertices. Opaque materials share one
  positions-only depth and shadow pipeline (`positionsPipeline`). Sprite
  materials got a vertex hook in ADR 0171.
- Tilemaps set the pattern (ADR 0138): a source is asked for its content
  once per surface each frame, and the core sorts, lights, and draws it.

This covers **ground cover**: grass, flowers, pebbles, small bushes. Trees
and anything a player touches stay entities; they gain the vertex hook and
the wind.

## The core's part

### 1. Mesh batches (`MeshBatch`, `MeshBatchSource`)

A source, registered as a `SpriteRunSource` is, is asked once per surface
each frame, on the main thread, and adds batches. A batch is:

| Field | |
|---|---|
| mesh, material | a loaded model's mesh, and optionally a material in place of its own |
| block, first, count | a run of instances the source uploaded earlier |
| bounds | the whole batch's, in world space |
| casts shadows | into the sun's cascades, or not at all |
| entity | what picking it selects: the ground |
| data | a few bytes the material can read, the same for the whole batch |

The core culls each **batch** (never each plant) against the camera and the
cascades, picks its level of detail as for an entity (`levelOf`, at the
batch's nearest point), and adds a `DrawBatch`. From there the depth
prepass, shadows, light clusters, MSAA, alpha-to-coverage, toon shading,
and picking are the ones every mesh gets.

**Instances are uploaded once,** in blocks the core owns (`InstanceBlock`), into GPU memory,
and freed once no frame in flight reads them. The plugin never sees Slag.
An instance is 32 bytes against a transform's 48: position (12), up vector
and turn (8), scale and two random numbers (8), color (4).
`instanceTransform()` in `material.slang` rebuilds a transform from it when
the draw's constants say the instances are compact; the core's other
shaders call that function, so they needn't know.

Limits, on purpose:

- **Opaque and alpha-tested materials only.** Blended ones are drawn one
  instance at a time, sorted; a blended batch is refused with a warning.
- **No shadow-atlas shadows** (point and spot lights). Those tiles are kept
  until a caster changes, and a field of grass would fill them.
- **World space.** A ground that moves has its plants placed again, so
  grass on a sailing ship isn't supported.

### 2. Materials that move vertices

A material type that implements `IVertexMaterial` moves its vertices
(`offset`) in world space, given the position at
rest, the height above the instance's origin, UVs, vertex color, the
instance's random numbers, the time, the wind, and the batch's data.

- Such a type compiles its own depth, shadow, and pick vertex shaders; every
  pass must move a vertex identically, or the prepass hides the surface.
  Types without it keep the shared depth pipeline, and pay nothing.
- A `.crmaterial` states the furthest it moves a vertex, which widens
  culling bounds, so a swaying tree doesn't vanish at the screen's edge.
- Shadow-atlas tiles are drawn with time and wind at zero: a kept tile would
  otherwise freeze the sway it happened to catch.

### 3. Wind

`Wind`: direction, strength, and gusts, in `ViewConstants`, from a component on one
entity as `Sky` is. It's in the core so trees, flags, and grass sway
together, with or without the plugin.

### Not needed after all

A **dithered fade by distance** was on the list of core features. Ground
cover doesn't need it: plants shrink into the ground instead (below), in the
vertex shader, without a `discard`. It's still worth having for ordinary
meshes' levels of detail, on its own merits.

## The plugin's part

### The ground

`GroundCover`, a component, marks a mesh instance as ground and names two assets: **what
grows** and **where**. Inside the plugin, everything else asks the ground
four things about a square of it:

1. the surface at a point: height and slope;
2. how dense each kind of plant is there;
3. the ground's color there;
4. whether any of that changed since a given version.

The mesh ground answers from its imported `.crmesh`: level 0's triangles,
binned by tile when it loads, off the main thread. It needs no collider and
no Physics plugin. The interface stays internal until a terrain gives it a
second implementation.

Where a mesh has surfaces above one another, the topmost takes the plants.
Separate objects each have their own map, so a bridge over a meadow is fine
as two objects.

### What grows: a set of layers (`.crfoliage`)

An authored JSON asset shared by any number of grounds, as a tileset is by
tilemaps. A layer has a mesh, an optional material, the most plants per
square meter, a range of sizes, the steepest slope it grows on, whether it
stands upright or follows the slope, two colors it varies between, how far
it's drawn, whether it casts shadows, and how it clumps (added 2026-12-23,
"What we took from Ghost of Tsushima" below).

The mesh is one the game brings, normally a **tuft of several blades** rather than one
blade: a tenth of the instances for the same look.

### Where it grows: a density map (`.crdensity`)

One byte per layer per texel, seen from above, in the ground's own space, at
two texels per meter by default. A 200 m square is 160 KB a layer before
compression. It isn't stored in the mesh's UVs or vertices, so exporting the
mesh again keeps it, and a terrain can use the same file.

### Tiles

- The ground is cut into **8 m tiles**. Those within the furthest layer's
  distance are built on the job system, nearest first, and dropped a little
  beyond it.
- A tile's plants come from a jittered grid seeded by the tile and layer.
  Each spot also has a random threshold: a plant stands there if the density
  passes it and the slope allows. So painting adds and removes plants
  without moving their neighbors, and the same map always gives the same
  field, on every machine.
- **Within a tile, plants are in order of a random rank.** Thinning with
  distance is then drawing the first *n* of them, one number per tile and no
  work per plant. The shader shrinks each plant to nothing just before the
  tile stops drawing it, so none pops.

**Plants grow in clumps.** Points are scattered over the ground, a few
meters apart, and each plant belongs to the nearest: it takes some of its
height, color, turn, and lean from its clump and the rest from its own
random numbers. That's worked out when a tile is built, into the placing's
size, color, and up vector, so it costs nothing per frame. The points come
from the ground's own coordinates, not the tile's, so clumps cross tiles
without a seam.

**Far plants have fewer, wider blades.** Eight tufts a square meter to 60 m
puts some 200,000 blades or more in view, most of them thinner than a
pixel. So distance does two things: fewer tufts (the rank order above), and
tufts of fewer, wider blades, so the field keeps its cover. The mesh
simplifier's levels are made for closed surfaces and thin blades out badly;
step 4 finds out whether it can be taught to widen what it keeps, or
whether a tuft brings its own levels.

A layer drawn to 60 m at 8 tufts per square meter is about 90,000 plants,
2.9 MB, in about 180 tiles, of which a camera sees a quarter to a third.
Three layers make roughly 150 draws a pass. These are estimates; the
benchmark decides the tile size.

### Pushing it aside

`Trampler`, a component with a radius, on whatever walks through. The plugin keeps a
small grid around the camera (128 × 128, 32 KB), pressed down by each one
and springing back over a second or two, uploaded each frame as the batches'
data. A vertex reads one place in it, however many characters there are.

### Ready to use

Foliage material types (toon and PBR) with sway and pushing built in,
their functions importable from a game's own shader, as SpriteEffects does. They also:

- **widen a blade seen edge-on,** moving its vertices apart across the view,
  so blades don't vanish and fewer of them look full. The sun's shadow maps
  widen by the camera's view, not the sun's, so a blade and its shadow agree;
- **shade a blade as if it were rounded,** its normals tilted outward to
  either side, with no extra vertices;
- **settle with distance:** normals blend toward the ground's, and color
  toward the ground's color, so far grass doesn't shimmer. Temporal
  anti-aliasing usually hides that, and we don't rely on it (ADR 0004).

### In the editor

A brush in the viewport, a `ViewportTool` as map mode's is: paint, erase,
and smooth a layer, with size, strength, and hardness; a fill; each stroke
one undo step. It paints on the ground under the pointer. A panel lists the
layers.

## How it maps to D3D12 and Vulkan

Nothing new is asked of Slag: instanced `drawIndexed`, structured buffers,
and uploads the renderer already does. Both APIs run the same path. Culling
on the GPU stays an open item (it would need indirect draws); tiles and
blocks are what it would cull, so this doesn't stand in its way.

## Not in the first version

Placement by rules alone without painting (beyond slope), impostors, grass
cut (below) or burned at run time, plants with collision, blades made on the
GPU, blending into the ground's texture (the ground's vertex colors only),
and GPU-driven culling.

### Cutting, for later

Wanted, but not on this round (the owner, 2026-12-23); it's in
`docs/open-items.md`. How it would go:

A game would cut plants along a sweep: a sword's, a scythe's, a cart's wheels.
Unlike pressing, a cut stays, so it isn't in the grid around the camera:

- **The ground keeps a cut map** while the game runs: the height plants are
  cut to, seen from above, as the density map is, kept only for the tiles
  something was cut in. It isn't written to the `.crdensity`.
- **A cut changes its tiles' plants once.** Those tiles are built again on
  the job system (about 16 KB each at 8 tufts per square meter) and cost
  nothing more after that. A tile that leaves and comes back reads the map
  again, so it's still cut.
- **The plant is cut off flat** at that height, not shrunk, in the material's
  vertex shader. The placing's 32 bytes have no room for it as they are, so
  bits have to be found.
- **The game hears what was cut,** where and how many of which layer, to
  play a sound, throw blades about, or drop an item.

To settle with the owner first: the names; whether cut plants grow back, and
how fast; whether a saved game remembers it; and which layers can be cut.

## What we took from Ghost of Tsushima

The owner asked for a look at it (2026-12-23). The GDC 2021 talks weren't
read first-hand: this is from write-ups, reimplementations, and the
developers' posts, so the numbers are secondhand.

It makes every blade on the GPU each frame: a compute shader fills tiles
near the camera, skips what's out of view, and draws 15 vertices a blade up
close and 7 far away, keeping one blade in four in the distant tiles. About
83,000 blades are on screen in about 2.5 ms.

| Theirs | Here |
|---|---|
| Tiles, thinning with distance, scrolling-noise wind, characters pressing grass down | Already in the design |
| Clumps sharing height, color, and lean | **Taken,** step 4 |
| Fewer, cheaper blades far away | **Taken,** step 4, as levels of a tuft |
| Edge-on blades widened | **Taken,** step 6 |
| Rounded normals; normals and gloss settling with distance | **Taken,** step 6 |
| Cutting (its sequel, Ghost of Yotei: sweeps drawn into a buffer the grass samples) | Later: wanted, but not on this round ("Cutting, for later") |
| Blades made on the GPU | Not now: indirect draws and compute in the core, and no plant models of a game's own. The first thing to reconsider if step 4 misses its target |
| Raised ground standing in for grass in shadow maps, with screen-space shadows for detail | Not now: noted with lamps' shadows in `docs/open-items.md` |

Sources: [the grass talk](https://www.youtube.com/watch?v=Ibe1JBF5i5Y),
notes on it [one](https://tigerabrodi.blog/grass-in-ghost-of-tsushima) and
[two](https://tigerabrodi.blog/what-we-can-learn-from-grass-in-ghost-of-tsushima-renders),
[a Unity version](https://cainrademan.github.io/Unity-Grass/),
[on its wind](https://gamedeveloper.com/design/using-vorticles-to-simulate-wind-in-i-ghost-of-tsushima-i-),
and [on Yotei](https://blog.playstation.com/?p=411201).

## Decisions

| | Question | Options | Decided (owner, 2026-12-23) |
|---|---|---|---|
| D1 | How a material says it moves vertices | **a.** a second interface, found by the importer as `ISpriteMaterial` is; **b.** an optional method on `IMaterial`, as sprites have | **a.** The importer can tell at once which types need their own depth shaders. With b, every type would get them, or the compiler has to find out whether the method was replaced |
| D2 | Where wind lives | **a.** the core; **b.** the plugin | **a.** Trees and flags are entities, and should sway with the grass |
| D3 | Shadows cast by plants | **a.** a choice per layer, off by default, to a set distance; **b.** none; **c.** always | **a.** Grass receives shadows either way |
| D4 | What a layer offers | The list under "What grows" | As listed. Height ranges and following paths can come when a level wants them |
| D5 | Pushing it aside | **a.** in the first version; **b.** later | **a.**, as the last step: it's separate, and the RPG's characters walk in grass |
| D6 | Saving the density map | **a.** its own file beside the scene, shareable; **b.** inside the scene | **a.** Scenes are JSON, and this is binary |
| D7 | Names | `docs/naming.md`, "Foliage" | Settled |
| D8 | Ideas from Ghost of Tsushima | Clumps; far tufts of fewer, wider blades; blades widened edge-on; normals and color settling with distance; cutting | The first four, in steps 4 and 6. Cutting later (2026-12-23) |

## Steps

Each is built, tested on Linux and Windows, and tried by the owner before
the next.

1. **The baseline.** `ForestBench`: a forest scene made by a script, its grass as ordinary
   entities, at several densities, over a fixed camera path: where that
   breaks down, on both machines. It's the forest benchmark, and every later
   step is measured on it.
2. **Mesh batches** in the core, tested by a source in the native tests:
   the image matches the same meshes drawn as entities.
3. **Moving vertices, and wind.** The forest's trees sway; a scene without a
   moving material costs what it did.
4. **The plugin's runtime:** ground, layers, tiles, clumps, thinning, far
   tufts of fewer and wider blades, and a density map filled evenly. The
   baseline is run again.
5. **The brush and its panel.**
6. **The ready materials,** with blades widened edge-on and settling with
   distance.
7. **Pushing it aside,** then the manual and a learning note.

**What counts as success** (agreed 2026-12-23, before step 2), on
ForestBench at 8 tufts per square meter, on the RTX 2070 Super:

- a typical frame under 6 ms (entities take 19 to 21);
- the grass's CPU cost under 0.2 ms a frame while the camera stands still;
- no frame over 16.7 ms while it moves.

The 6 ms is an estimate, since why the GPU's time doubles there isn't known
(below). If step 4's first run shows it's wrong, it goes back to the owner.
(It didn't: "What it costs now".)

## The baseline

`samples/ForestBench` (its README says how to run it), 2026-12-23: Shipping
packages, NativeAOT, 1920 × 1080, 540 frames a density, every tuft an
entity that casts no shadow. Medians while the camera moves, in ms, with the
95th percentile of the frame in brackets.

**RTX 2070 Super, 7 workers, D3D12** (Vulkan's frame beside it):

| Tufts per m² | Tufts | Frame | Vulkan's frame | CPU | of it, transforms | of it, render | GPU |
|---|---|---|---|---|---|---|---|
| 0 | 0 | 1.62 (1.85) | 1.37 (1.64) | 0.42 | 0.04 | 0.36 | 1.21 |
| 1 | 40,000 | 3.21 (3.47) | 2.74 (3.23) | 1.80 | 0.35 | 1.43 | 1.41 |
| 2 | 80,000 | 5.05 (5.40) | 4.94 (5.37) | 3.30 | 0.77 | 2.50 | 1.75 |
| 4 | 160,000 | 9.62 (10.15) | 10.18 (11.84) | 6.47 | 1.82 | 4.62 | 3.11 |
| 8 | 320,000 | **18.91 (22.94)** | **20.80 (23.61)** | 12.82 | 3.86 | 8.86 | 6.36 |

**RX 7900 XT, 23 workers, Vulkan** (Linux):

| Tufts per m² | Frame | CPU | of it, transforms | of it, render | GPU |
|---|---|---|---|---|---|
| 0 | 1.00 (1.08) | 0.20 | 0.03 | 0.16 | 0.79 |
| 1 | 2.09 (2.26) | 1.12 | 0.22 | 0.89 | 0.97 |
| 2 | 3.07 (3.33) | 2.01 | 0.39 | 1.60 | 1.04 |
| 4 | 5.35 (5.91) | 4.14 | 0.72 | 3.38 | 1.21 |
| 8 | 10.34 (11.29) | 8.75 | 1.41 | 7.27 | 1.55 |

What it says:

- **Entities hold 60 frames a second to 4 tufts per square meter on the RTX
  2070 Super, and miss it at 8.** The Linux machine holds it throughout.
- **The CPU is most of it,** and grows with the tufts planted, not those in
  view, since every entity is culled and uploaded every frame.
- **Standing still costs the same as moving** (within 5% on Linux; within
  8% on Windows), though nothing has changed.
- **Planting stalls a frame:** adding the last 160,000 tufts made one of
  about 155 ms on the RTX 2070 Super's machine, besides the 50 ms of
  creating them. Streaming grass in as entities would stutter.
- On the RTX 2070 Super the GPU's time doubles from 4 to 8 per square meter
  and hardly rises on the RX 7900 XT. Why isn't pinned down; a guess is
  reading 15 MB of transforms a frame across the bus, which uploading each
  tile once would end. Step 4's run will tell.
- Under the JIT (Linux) the median frames are within 3% of NativeAOT's.

## Mesh batches, as built

`crucible/MeshBatches.h`; `MeshBatches.cpp` asks the sources,
`RenderAssets.cpp` keeps the blocks, and `DrawList.cpp`'s `addPlaced` culls
the batches and adds them after each view's instances.

- **A batch's draw carries its block's slot** as its instance list, with no
  transform buffer: that's how `instanceTransform()` knows (`isPlaced()`).
  `DrawConstants` grew by one number, the entity picking selects.
- **`largestScale`** was added to a batch: a level's error grows with the
  copies' scale, and the core never looks at the placings.
- **`data` waits for step 3.** Nothing can read it until a material can move
  its vertices; the same goes for the two random numbers, which are stored.
- **A copy's color** multiplies the vertex color, so ready-made materials
  tint without knowing about batches.
- **The up vector is 16 bits a component,** so the image isn't bit for bit
  the entities': the test allows one pixel in a thousand to differ by more
  than 2 of 255.
- **A block is one buffer and one upload.** With resizable BAR it's written
  straight into GPU memory; otherwise a copy is submitted ahead of the frame
  that draws it, which the queue's order keeps correct without waiting.
- **Selecting the ground outlines its plants too,** since they draw as it.

Two mistakes the tests caught: hiding an entity from picking did nothing
while only batches were in view, and a block freed as the renderer stopped
waited for a next frame that never came.

**Existing scenes cost the same.** ForestBench run again with this in place
(its grass still entities): every median within about 2% of the baseline on
both APIs and both machines' GPUs, except a few CPU times, up to 6% either
way between runs.

## Moving vertices and wind, as built

`material.slang` has `IVertexMaterial`, `VertexInput`, and `windAt`;
`ShaderCompiler.cpp` makes such a type's own vertex shaders;
`crucible/Wind.h` is the component, gathered in `Lights.cpp`.

- **One vertex shader for every pass** of a type that moves its vertices:
  prepass, shadows, color, transparency. They can't disagree, since they're
  the same one. Its outline and picking have theirs, calling the same
  `offset`. Types without it keep the shared, positions-only depth pipeline.
- **`IVertexMaterial` without `IMaterial` fails the import,** saying so.
- **`MaxOffset`** (0.5 m if left out) widens bounds for culling only, not
  for choosing a level of detail. It's refused on types that don't move.
  Only when some loaded material moves are the models looked through for it.
- **The wind's direction is a field,** not the entity's rotation (the
  owner's choice): rotating the entity does nothing.
- **Gusts are smooth noise carried along by the wind.** How far they've
  travelled is added up each frame rather than multiplied from the time, so
  a new speed doesn't make them jump. The wind itself eases to a change over
  about a second: at first a new speed snapped the trees' lean, which the
  owner saw on trying it. The travel wraps every 256 gust lengths, where
  the noise repeats.
- **An entity's random numbers** come from its index, so they stay the same
  while it lives but not between runs. A batch's placings store theirs.
- **A batch's `data`** made `DrawConstants` 112 bytes of the 128 there are.
- **Lamps' shadows are drawn at rest,** as decided above. Swaying ones, and
  batches in them, are in `docs/open-items.md`, marked by the owner.
- **Normals don't follow the movement** (step 6 lets a type say otherwise),
  and physics doesn't see it.
- Imported shaders, materials, and models gained fields, so a project's are
  imported again once.

ForestBench's trees and bushes sway by `Assets/Materials/Sway.slang`, trunk
and crown with the same bend. Its grass is still entities that stand still,
so step 4 compares with the baseline.

**What it costs.** One build ran the forest as step 2 left it, with nothing
that moves, and the swaying one. Median frame, and GPU time, in ms, moving
camera:

| Tufts per m² | RX 7900 XT, Vulkan: still | swaying | RTX 2070 Super, D3D12: still | swaying | Vulkan: still | swaying |
|---|---|---|---|---|---|---|
| 0 | 0.96, 0.77 | 0.93, 0.75 | 1.68, 1.25 | 1.60, 1.17 | 1.44, 1.06 | 1.40, 1.03 |
| 2 | 2.93, 1.07 | 2.95, 1.07 | 5.26, 1.78 | 5.14, 1.76 | 5.12, 1.71 | 4.98, 1.67 |
| 8 | 9.47, 1.62 | 9.22, 1.61 | 20.00, 5.87 | 19.47, 5.96 | 20.99, 7.60 | 20.57, 7.79 |

- **Swaying trees cost nothing measurable:** the differences are within what
  runs vary by, and most are the wrong way round.
- **A scene with nothing that moves costs what it did.** On the RTX 2070
  Super these were up to 9% over the baseline, so step 2's code was built
  again and both run alternately, five times each, on D3D12: 1.65 against
  1.65 ms with no tufts, 4.98 (step 2) against 5.06 at 2 per square meter,
  and 19.57 against 19.85 at 8. That's at most 1.5% apart, where runs of the
  same code vary by about 7%. The machine had drifted, not the code: only
  runs made side by side compare to a few percent.

## The plugin, as built

`plugins/Foliage`: `Ground.cpp` answers for a mesh, `Plants.cpp` places a
tile (arithmetic only, tested without a GPU), `FoliageDrawing.cpp` keeps
tiles and adds the batches, and the importers are C#.

- **The keys of a `.crfoliage`** are in `docs/naming.md`. Without a density
  map everything grows everywhere (the owner's choice).
- **A map's layers match by name,** so reordering a `.crfoliage` doesn't
  swap what was painted. The name also seeds a layer's places.
- **Tiles lie on the ground's own plan,** scaled to meters but not rotated
  with the world, so plants keep their places when the ground is moved or
  turned.
- **A ground first seen is placed whole, at once;** after that, background
  jobs place up to 24 tiles at a time and up to 6 are uploaded a frame.
- **Thinning** keeps all to a third of `ViewDistance`, then falls evenly to
  none. The last eighth of a tile's drawn plants are the ones shrinking.
  The core does that (`MeshBatch`'s `drawn` and `shrinkOver`), so it works
  with any material.
- **Far tufts are the importer's,** by a setting on the model (the owner's
  choice): `LodMethod` `Thin`. A level keeps some of the pieces, joined
  triangles, and widens them to cover what all did. How far that moved a
  vertex is the level's error, and `LodMaxError` doesn't apply.
- **A density map** can be read and written (`DensityData`), but only code
  made one until step 5's brush.
- **Changing the forest's tufts** went with it: a blade's front and back now
  share their points, being separate pieces otherwise.

**What it costs now.** ForestBench as in "The baseline", grass by the
plugin instead of entities. It also has step 3's swaying trees, and ground
cover ends at 60 m, where the entities were drawn as far as they could be
seen. Medians while the camera moves, in ms, with the 95th percentile in
brackets.

| Tufts per m² | RTX 2070 Super, D3D12: frame | CPU | GPU | Vulkan: frame | CPU | GPU | RX 7900 XT, Vulkan: frame | CPU | GPU |
|---|---|---|---|---|---|---|---|---|---|
| 0 | 1.63 (2.00) | 0.43 | 1.22 | 1.45 (1.67) | 0.39 | 1.06 | 0.98 (1.04) | 0.20 | 0.79 |
| 1 | 2.13 (2.67) | 0.84 | 1.29 | 1.72 (2.01) | 0.63 | 1.08 | 1.16 (1.35) | 0.30 | 0.86 |
| 2 | 2.06 (2.40) | 0.69 | 1.37 | 1.82 (1.96) | 0.63 | 1.18 | 1.25 (1.45) | 0.33 | 0.91 |
| 4 | 2.18 (2.52) | 0.70 | 1.47 | 1.98 (2.27) | 0.67 | 1.30 | 1.28 (1.52) | 0.33 | 0.96 |
| 8 | **2.39 (2.72)** | 0.69 | 1.68 | **2.13 (2.34)** | 0.66 | 1.47 | 1.43 (1.65) | 0.33 | 1.10 |

Against what counts as success:

- **A typical frame at 8 per square meter: met.** 2.4 and 2.1 ms, where
  entities took 18.9 and 20.8 and the goal was 6.
- **No frame over 16.7 ms while moving: met.** The longest at 8 was 3.7 ms.
  At other densities D3D12 had a single frame near 14 ms in some runs, not
  explained; one at 1 per square meter, standing still, took 16.9.
- **Grass's CPU cost under 0.2 ms standing still: just missed.** 0.22 ms on
  D3D12 and 0.27 on Vulkan (0.13 on the RX 7900 XT's machine). Choosing
  what to draw is 0.06 of it; the rest is recording a draw per tile and
  layer in view, in the prepass and again in color. It's the same at 1 and
  8 per square meter. Grouping the draws by model to bind its indices once
  made no difference. Left in `docs/open-items.md`.

Planting is no longer an entity each: changing the whole field's density
makes one frame of 18 to 86 ms on D3D12, 13 to 19 on Vulkan, against about
155 (and 50 ms before it) at the most tufts. That's all the tiles in view
at once, as when a scene loads; walking brings a few at a time.

## The brush, as built

Step 5, in the plugin's editor half, on the editor's public API alone. The
owner chose (2026-12-23): the names in `docs/naming.md`; a stroke changes
**every ticked layer**; a ground without a map is **asked about** (Start
Full or Start Empty) rather than given one silently; and the panel **edits
the `.crfoliage`** too, which this step hadn't included.

- **A stroke doesn't depend on speed or frame rate.** It keeps the map as it
  was and, for each texel, the strongest the brush has been over it; the
  result is worked out from those two. One stroke goes Strength of the way
  however often it crosses itself, and another goes that much of what's left.
- **Seen as it's painted.** Each move writes its rectangle into the map the
  runtime has loaded, and the tiles under it are placed again on background
  jobs, the longest-unchanged first, their old plants drawn until the new
  are uploaded. The file is written once, when the button is let go; the
  runtime already has it, so nothing is loaded again.
- **An undo step holds the rectangle it changed,** before and after, for each
  layer, not the map.
- **The ground is hit by a ray against its mesh** (`groundUnder`), not by the
  viewport's picking, which would hit the plants.
- **A stroke stays on the ground it began on.** Pressing on another ground
  selects it, and paints straight away only if it grows the same
  `.crfoliage`: otherwise the panel shows its layers first.
- **A new map** has two texels a meter over the mesh's bounds, in meters
  whatever the ground's scale, and at most 4096 a side. It's saved beside the
  scene, named after the ground's entity.
- **Layer edits change only the keys they mean to** in the JSON, are checked
  by the importer's own reader before they're written, and are an undo step
  each. A dragged number is saved when it's let go, since each save places
  the field again.
- **Renaming a layer renames it in the maps** of this scene's grounds that
  grow it, in the same undo step. Other scenes' maps keep the old name.
  Deleting a layer leaves its painting in the maps.

## The materials, as built

Step 6: `plugins/Foliage/Assets/Foliage.slang`. The owner chose
(2026-12-23) the names, that plants are **shaded like their ground**, and to
add **light through the blades**, which the design hadn't.

- **The core gained what they need,** nothing specific to grass:
  `VertexInput`'s `tangent` and `ground`, and an optional `normal` on
  `IVertexMaterial` with the mesh's own as its default. A placing's ground
  normal is 24 bits that were spare (a turn is 16 bits now, and the color's
  top byte was unused), so placings are still 32 bytes.
- **A shader can import a plugin's modules.** The design took this for
  granted and it wasn't so: imports were looked for only in the shader's own
  `Assets/` and the library. Now in the used plugins' too.
- **The normal is blended in the vertex shader:** 60% the ground's near, all
  of it once settled. Rounding is per pixel, as it varies across a blade.
- **Widening is by the tangent,** which UVs running across the blade give, so
  the model says nothing extra. The sign flips where a blade passes edge-on;
  the two sides mirror each other there, so nothing jumps.
- **Lamps' shadow tiles are drawn with the camera at the light.** They're
  kept, so a blade widened toward the camera would be frozen as it was.
- **A leaf always shades as facing up,** whichever side is seen, so plants are
  modelled with one side and drawn double-sided.
- **FoliagePbr's gloss is worked out as if seen from higher up.** With normals
  up, a field seen level is all glancing angles, where Fresnel makes anything
  a mirror: toward a low sun it came out nearly white.
- **Light through** is the sun behind the leaf seen from in front, by the
  view and light directions alone. It ignores thickness.
- **`farColor` is set by hand,** not read from the ground.

**Measured** in ForestBench, as step 5 left it against the new materials, the
same engine, packaged (NativeAOT, Shipping), walking at 8 tufts per square
meter, runs alternated, the median of three. The GPU's time a frame:

| | Before | With the materials |
|---|---|---|
| RTX 2070 Super, D3D12 | 1.68 ms | 1.75 ms |
| RTX 2070 Super, Vulkan | 1.45 ms | 1.49 ms |
| RX 7900 XT, Vulkan | 1.10 ms | 1.13 ms |

The CPU's didn't change beyond the noise. It isn't the shader's cost alone:
the blades were remodelled with one side for it, so half the triangles, and
before they didn't sway.

## Pushing it aside, as built

Step 7. The owner settled the names, a `Recovery` for each `Trampler`, and an
addition to the core (2026-12-23).

- **The map isn't a grid around the camera** but patches of 4 m (16 × 16
  cells of 25 cm) kept only where something walked, for each world
  (`Trampling.cpp`). The editor's two viewports share it, a walker out of
  sight still leaves its trail, and an untouched world costs nothing. Each
  frame the patches near the camera are written for the shader behind a table
  of 16 × 16: 2 KB each, at most 64, rather than the design's 32 KB grid.
- **A cell holds** how far it's pressed, which way its plants lie, and the
  bottom and top of what pressed it, so a walker on a bridge doesn't press
  the meadow below. How fast it recovers stays on the CPU.
- **Plants keep turning to lie away from the walker** while it's among them,
  so they spread on every side of it, and its trail is parted and leans back.
  They turn by the angle, most of the way in 0.08 s, rather than snap over
  underfoot. First built the other way, a cell keeping its direction once
  down, which laid nearly everything forward along a walk; the owner chose
  the spread on trying it (2026-12-23). Laying plants flat along a path, as a
  roller would, could come back as an option if a game wants it.
- **The core's part** is `addBatchData`: numbers a source adds in its gather,
  copied into a buffer a frame in flight, whose slot is in `ViewConstants`.
  Nothing in it is about grass.
- **Only batches near a pressed patch read it:** the rest have a zero in
  their `data`, and their vertices stop there.
- **By the clock,** as the wind is. A system of the plugin's would have used
  the game's time, but the editor runs a plugin's systems only while playing,
  and there'd be no seeing a Trampler's reach while placing it.
- **A fast walker leaves gaps:** each frame presses where it is, not the way
  it came. Sweeping needs each one's last place. Left until a game wants it.

**Measured** as step 6 was, at 8 tufts per square meter, medians of three or
four runs, in milliseconds a frame:

| | GPU, nobody walking | GPU, six walkers | Plugin's CPU, nobody | Plugin's CPU, six |
|---|---|---|---|---|
| RTX 2070 Super, D3D12 | 1.74 | 1.76 | 0.06 | 0.11 |
| RTX 2070 Super, Vulkan | 1.49 | 1.50 | 0.06 | 0.11 |
| RX 7900 XT, Vulkan | 1.16 | 1.25 | 0.03 | 0.05 |

With nobody walking, it's step 6's within the noise. The six's own models
are in the GPU time too.

## Settled afterwards (2026-12-25)

Several behaviours above were built without asking the owner. They went
through them all; what they changed wins over what's written above. Built the
same day, but for the project settings.

- **Wind, swaying plants, and trampled grass follow the game's time** while a
  game plays: they stop when it's paused and slow down with it. The time every
  material shader reads, 3D and sprite, does too. In the editor's scene view
  outside Play they still move.
- **Several `Wind`s blend into one,** once a frame on the CPU: their
  velocities add, so crosswinds go diagonal and opposite ones cancel; gusts'
  strength and spacing are averaged, stronger winds counting for more. Easing
  stays, and shaders still see one wind.
- **A fast `Trampler` presses its whole path,** from where it last was. A
  teleport (ADR 0187) presses only where it lands, and a jump faster than
  300 m/s counts as one without being told.
- **`Trampler.Radius` loses its 16 m limit.** How far away and how many patches
  are pressed become project settings (ADR 0186).
- **`FoliagePbr` gains `glare`,** 0 to 1, starting at 0: today's toned-down
  reflections of a low sun, up to the untouched ones at 1. "How strongly it
  mirrors a low sun: at 1 a field can turn white toward it".
- **Both materials gain `lightBySide`,** off at first: "Lit by the side you
  see, so undersides are darker; otherwise both sides are lit as if facing up".
- **A material's parameter can be a plain `bool`,** shown as a checkbox, `true`
  or `false` in the file (0 and 1 still load) and a `bool` in C#. To check
  first: that Slang lays it out as 4 bytes for Vulkan and D3D12; if not, ask
  the owner again.
- **The brush:** renaming a layer renames it in every scene's density maps, in
  one undo step; deleting one takes its painting too, and undo brings both back
  ("Delete Layer and what was painted of it").
- **`Trampler`'s icon is `wheat-off`.**
- **Kept as built:** thinning from a third of `ViewDistance`; one stroke up to
  Strength once; pressing another ground choosing its `.crfoliage`; the
  materials' starting values; the icons `wind` and `sprout`; the panel's texts.

### As built

- **A world has a time of its own,** `crucible/WorldTime.h`: a system,
  `Render.WorldTime`, moves the playing world's on by the frame's
  `DeltaSeconds` as it begins. A world no game runs goes by the clock, and an
  effect's preview by the preview's own pause and speed. The view constants,
  the wind, and trampling all read it, so they stop together.
- **The wind belongs to the world, not to each view of it,** so two views,
  and the particles, agree on where a gust is.
- **`windStrength()` is the shaders' `windAt()` in C++,** to the same hash; a
  test moves a cube by each and compares the pictures. It costs a particle in
  a gusting wind 14 ns more than the waves it replaced: 32 ns a step against 18
  in a steady wind, where it isn't worked out (one core, best of 20,000 steps).
- **A path is pressed in steps of half the radius,** so walking costs what it
  did. Past 16 m from its middle, a trampler presses only the plants the
  materials could read about around the camera.
- **A `bool` parameter is 4 bytes in the shader** on Vulkan and D3D12. For
  Metal, Slang writes `as_type<bool>(uint)`, which Apple's compiler refuses;
  the importer writes `bool(uint)` in its place (rechecked before every
  release). C#'s struct keeps the number and shows a `bool` property.
- **To find a layer's maps in other scenes,** those that name the
  `.crfoliage`, or a prefab that does, are loaded and their grounds read, so a
  prefab's instances count with what they change.
- **Settled by the owner afterwards:** a density map two `.crfoliage` files
  share changes for both when either renames or deletes a layer; C#'s `bool`
  parameters are properties; `foliageRounding` takes `lightBySide`, off if
  left out.
