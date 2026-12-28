# CrowdBench

A crowd to measure animation, characters, and physics with (ADR 0192): a
paved square 80 m across with a low wall round it, and as many figures in it
as asked for. Each has about 6,000 vertices and 52 joints, fingers included.
Half are shaded as toons, with outlines, in red; half realistically, in blue.

One in four stands where it is. The rest walk loops of their own, stopping
now and then, their state machine blending between Idle and Walk. Every one
is moved by the CharacterController plugin and collides with the others: they
slide past one another, and one that hardly moves for a second turns round.

`make_crowd.py` makes the models, animations, state machines, prefabs, and
scene. Run it again after changing it, and commit the output.

## Looking at it

Open `Project/CrowdBench.crproject` in the editor and press Play: the camera
strolls among 400 figures for half a minute, stops, rises until the whole
square is in view, and starts again.

## Measuring

`tests/packaging/frame_bench.cmake` packages it as a player gets it and
runs it at 1920 x 1080, headless. The release and shipping presets must be
built. From the repository's root, on Linux:

```bash
cmake -DEDITOR=$PWD/build/release/src/native/launcher/CrucibleEditor -DENGINE=$PWD/build/release/artifacts/bin/Crucible.Engine/release -DPROJECT=$PWD/samples/CrowdBench/Project/CrowdBench.crproject -DRUNTIME=NativeAot -DCONFIGURATION=Shipping -DSHIPPING_TOOLKIT=$PWD/build/shipping/src/native/launcher/CrucibleModule.json -DOUT=$PWD/build/release/crowd-bench -P tests/packaging/frame_bench.cmake
```

On Windows, `CrucibleEditor.exe`, and `-DBACKENDS=d3d12,vulkan` to run both.

Each crowd (0, 100, 400, and 1600 figures; 0 is what the rest cost) walks for
three seconds, then gets the same 540 frames after 60 more: 300 among them, a
stop of 60, and 180 rising over them. The camera follows the frame's number,
and the crowd starts the same everywhere, but it walks by the clock, so
frames differ a little from run to run. The table gives each row's median,
95th percentile, and longest, in milliseconds:

| Row | What it is |
|---|---|
| Frame | From one frame's start to the next's |
| CPU | That, less the wait for the GPU to be ready for another frame |
| Characters | The game's system that walks them, nearly all of it `CharacterController.MoveAll` |
| Physics | The Physics plugin's three systems: taking in what moved, the step, and writing back |
| Animation | The two animation systems: state machines and clips, then the skeletons' poses |
| Transforms | The transform propagation system |
| Render | The render system: culling, uploads, and recording |
| GPU | From when the GPU could start the frame to when it finished |

Physics steps 60 times a second, however many frames are drawn, and its row
is what the latest step cost. At 10 ms a frame, six frames in ten have a step
in them, so less than the row says goes into the median frame.

`-DARGS=` takes the game's arguments, separated by commas:
`crowds=0/400`, `frames`, `warmup`, `settle` (the seconds walked first),
`seed`, and `capture=<folder>`, which saves pictures of each crowd (and slows
the frames it saves).

CTest's `samples.crowd-bench` runs a tiny one, to know it still works.
Nothing fails on time.
