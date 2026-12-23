# ForestBench

A forest to measure rendering with (ADR 0183): gentle hills 200 m square,
800 trees, 300 rocks and bushes, and as much grass as asked for, grown by
the Foliage plugin. With `grass=entities` every tuft is an ordinary entity
instead: the baseline the plugin is measured against.

The trees and bushes sway (`Assets/Materials/Sway.slang`, and the scene's
`Wind`), and the grass by the Foliage plugin's `FoliageToon`. Six figures
pace beside the camera's path and part it (`Trampler`).

`make_forest.py` makes the models, textures, materials, foliage, and scene. Run it again after
changing it, and commit the output.

## Looking at it

Open `Project/ForestBench.crproject` in the editor and press Play: the
camera strolls along its path at a walking pace, stops for a while behind
two of the figures, climbs over the trees, and starts again, with 8 tufts per
square meter.

## Measuring

`tests/packaging/forest_bench.cmake` packages it as a player gets it and
runs it at 1920 x 1080, headless. The release and shipping presets must be
built. From the repository's root, on Linux:

```bash
cmake -DEDITOR=$PWD/build/release/src/native/launcher/CrucibleEditor -DENGINE=$PWD/build/release/artifacts/bin/Crucible.Engine/release -DPROJECT=$PWD/samples/ForestBench/Project/ForestBench.crproject -DRUNTIME=NativeAot -DCONFIGURATION=Shipping -DSHIPPING_TOOLKIT=$PWD/build/shipping/src/native/launcher/CrucibleModule.json -DOUT=$PWD/build/release/forest-bench -P tests/packaging/forest_bench.cmake
```

On Windows, `CrucibleEditor.exe`, and `-DBACKENDS=d3d12,vulkan` to run both.

Each density (0, 1, 2, 4, and 8 tufts per square meter) gets the same 540
frames after 60 to settle: a walk through the trees, a stop, and a climb
over them. The camera follows the frame's number, not the clock, so every
machine draws the same frames. The table gives each row's median, 95th
percentile, and longest, in milliseconds:

| Row | What it is |
|---|---|
| Frame | From one frame's start to the next's |
| CPU | That, less the wait for the GPU to be ready for another frame |
| Transforms | The transform propagation system |
| Render | The render system: culling, uploads, and recording |
| Foliage | Within Render: the plugin choosing what to draw |
| GPU | From when the GPU could start the frame to when it finished |

Frames aren't held to a display's rate. A frame here is about its CPU time
plus its GPU time: with nothing to wait for but the GPU, the next frame
starts when the last is done.

`-DARGS=` takes the game's arguments, separated by commas:
`densities=0/2/8` (0, 1, 2, 4, or 8; anything with `grass=entities`),
`grass=entities`, `wanderers=0` (nobody walking through it, as before they
were added), `frames`, `warmup`, `seed`, and `capture=<folder>`,
which saves pictures of each density (and slows the frames it saves).

CTest's `samples.forest-bench` runs a tiny one, to know it still works.
Nothing fails on time.
