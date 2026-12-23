# 0183 — Foliage

**Status:** Accepted (2026-12-23). Steps 1 (the baseline, "The baseline"
below) and 2 (mesh batches, "Mesh batches, as built") are built; the rest isn't. The owner chose the split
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
it's drawn, and whether it casts shadows.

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

Foliage material types (toon and PBR) with sway and pushing built in, their
functions importable from a game's own shader, as SpriteEffects does.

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
cut or burned at run time, plants with collision, blending into the ground's
texture (the ground's vertex colors only), and GPU-driven culling.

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
4. **The plugin's runtime:** ground, layers, tiles, thinning, and a density
   map filled evenly. The baseline is run again.
5. **The brush and its panel.**
6. **The ready materials.**
7. **Pushing it aside,** then the manual and a learning note.

**What counts as success** (agreed 2026-12-23, before step 2), on
ForestBench at 8 tufts per square meter, on the RTX 2070 Super:

- a typical frame under 6 ms (entities take 19 to 21);
- the grass's CPU cost under 0.2 ms a frame while the camera stands still;
- no frame over 16.7 ms while it moves.

The 6 ms is an estimate, since why the GPU's time doubles there isn't known
(below). If step 4's first run shows it's wrong, it goes back to the owner.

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
