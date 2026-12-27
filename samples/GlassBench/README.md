# GlassBench

A greenhouse to measure glass with (ADR 0195): 12 m by 6 m, all of its walls
and its roof glazed, with 0, 250, 1000, or 4000 panes. The glass covers the
same in each; more panes are smaller ones. Each pane is an entity of its own,
so each is sorted and drawn on its own, farthest first.

`make_glass.py` makes the models and the scene. Run it again after changing
it, and commit the output.

## Looking at it

Open `Project/GlassBench.crproject` in the editor and press Play: the camera
goes round 1000 panes every half a minute, looking at the middle, so what's
in front of what keeps changing.

## Measuring

`tests/packaging/frame_bench.cmake` packages it as a player gets it and
runs it at 1920 x 1080, headless. The release and shipping presets must be
built. From the repository's root, on Linux:

```bash
cmake -DEDITOR=$PWD/build/release/src/native/launcher/CrucibleEditor -DENGINE=$PWD/build/release/artifacts/bin/Crucible.Engine/release -DPROJECT=$PWD/samples/GlassBench/Project/GlassBench.crproject -DRUNTIME=NativeAot -DCONFIGURATION=Shipping -DSHIPPING_TOOLKIT=$PWD/build/shipping/src/native/launcher/CrucibleModule.json -DOUT=$PWD/build/release/glass-bench -P tests/packaging/frame_bench.cmake
```

On Windows, `CrucibleEditor.exe`, and `-DBACKENDS=d3d12,vulkan` to run both.

Each number of panes gets the same 540 frames, once round, after 60 more. The
camera follows the frame's number, so every run draws the same pictures. The
table gives each row's median, 95th percentile, and longest, in milliseconds:

| Row | What it is |
|---|---|
| Frame | From one frame's start to the next's |
| CPU | That, less the wait for the GPU to be ready for another frame |
| Transforms | The transform propagation system |
| Render | The render system: culling, sorting, uploads, and recording |
| GPU | From when the GPU could start the frame to when it finished |

`-DARGS=` takes the game's arguments, separated by commas:
`panes=0/1000` (only 0, 250, 1000, and 4000), `frames`, `warmup`, and
`capture=<folder>`, which saves a picture at each quarter of the way round
(and slows the frames it saves).

CTest's `samples.glass-bench` runs a tiny one, to know it still works.
Nothing fails on time.
