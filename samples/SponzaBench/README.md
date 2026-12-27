# SponzaBench

A building to measure lights with (ADR 0193): Sponza, the courtyard renderers
have been tried on for years, shaded realistically, with 0, 64, 256, and 1024
lamps in it. The lamps stand still, in three warm colors, spread evenly over
both floors, and cast no shadows. The sun does.

## Fetching the building

The building isn't in the repository: it's Crytek's, under the Cryengine
Limited License Agreement, and not Crucible's to pass on. A script fetches
Khronos's glTF of it (71 files, 53 MB) from the glTF Sample Assets into
`Project/Assets/Sponza`, which git ignores:

```bash
python3 samples/SponzaBench/fetch_sponza.py
```

Do this first, once. Every file is checked against `sponza.sha256`, and one
that's already there and right isn't fetched again. Read the
[model's page](https://github.com/KhronosGroup/glTF-Sample-Assets/tree/main/Models/Sponza)
for its licence before using it for anything else.

`make_sponza.py` makes the scene: the building, the sun, the sky, and the
camera. Run it again after changing it, and commit the output.

## Looking at it

Open `Project/SponzaBench.crproject` in the editor and press Play: among 64
lamps, the camera walks down the courtyard, stops, rises to the upper floor
while turning to look back, and starts again. The first time it opens, its
70 assets are imported, which takes a while.

## Measuring

`tests/packaging/frame_bench.cmake` packages it as a player gets it and
runs it at 1920 x 1080, headless. The release and shipping presets must be
built. From the repository's root, on Linux:

```bash
cmake -DEDITOR=$PWD/build/release/src/native/launcher/CrucibleEditor -DENGINE=$PWD/build/release/artifacts/bin/Crucible.Engine/release -DPROJECT=$PWD/samples/SponzaBench/Project/SponzaBench.crproject -DRUNTIME=NativeAot -DCONFIGURATION=Shipping -DSHIPPING_TOOLKIT=$PWD/build/shipping/src/native/launcher/CrucibleModule.json -DOUT=$PWD/build/release/sponza-bench -P tests/packaging/frame_bench.cmake
```

On Windows, `CrucibleEditor.exe`, and `-DBACKENDS=d3d12,vulkan` to run both.

Each number of lamps gets the same 540 frames after 60 more: 300 walking, a
stop of 60, and 180 rising. The camera follows the frame's number, so every
run draws the same pictures. The table gives each row's median, 95th
percentile, and longest, in milliseconds:

| Row | What it is |
|---|---|
| Frame | From one frame's start to the next's |
| CPU | That, less the wait for the GPU to be ready for another frame |
| Transforms | The transform propagation system |
| Render | The render system: culling, uploads, and recording |
| GPU | From when the GPU could start the frame to when it finished |

A lamp reaches 4 m, but 2 m in the run of 1024. At 4 m, more than 64 of them
would reach the same part of the view, and the engine lights each part by at
most 64. So 256 and 1024 don't compare lamp for lamp.

`-DARGS=` takes the game's arguments, separated by commas:
`lights=0/256`, `frames`, `warmup`, and `capture=<folder>`, which saves
pictures of each run (and slows the frames it saves).
