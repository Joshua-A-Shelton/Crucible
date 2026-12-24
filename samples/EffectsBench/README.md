# EffectsBench

Particles to measure (ADR 0185): campfires, their smoke, rain, and bursts of
sparks, among pillars at dusk. The Particles plugin plays them: campfires and
rain are entities with a `ParticleEffect`, and the sparks are played by call
(`EffectParticles.cs`).

It can also make every particle an entity with a blended square, moved by
the game's code (`EntityParticles.cs`): what a game without the plugin would
do, and the baseline it's measured against. An entity can't have a color of
its own, so those particles shrink away rather than fade, and the fire can't
add light.

More particles are more campfires, bursts, and rain, not thicker ones: a
campfire is always about 60 squares of fire and 40 of smoke.

The effects' materials are the plugin's types, ParticleUnlit and
ParticleToon. The entities have a shader of their own,
`Assets/Materials/Particle.slang`, written by hand.

`make_effects.py` makes the models, textures, materials, effects, and scene.
Run it again after changing it, and commit the output.

## Looking at it

Open `Project/EffectsBench.crproject` in the editor and press Play: 2,000
particles, the camera going between the whole field and one campfire.

## Measuring

`tests/packaging/frame_bench.cmake` packages it as a player gets it and runs
it at 1920 x 1080, headless. The release and shipping presets must be built.
From the repository's root, on Linux:

```bash
cmake -DEDITOR=$PWD/build/release/src/native/launcher/CrucibleEditor -DENGINE=$PWD/build/release/artifacts/bin/Crucible.Engine/release -DPROJECT=$PWD/samples/EffectsBench/Project/EffectsBench.crproject -DRUNTIME=NativeAot -DCONFIGURATION=Shipping -DSHIPPING_TOOLKIT=$PWD/build/shipping/src/native/launcher/CrucibleModule.json -DOUT=$PWD/build/release/effects-bench -P tests/packaging/frame_bench.cmake
```

On Windows, `CrucibleEditor.exe`, and `-DBACKENDS=d3d12,vulkan` to run both.

Each number of particles (0, 1,000, 4,000, and 10,000) runs for 7 seconds,
until as many particles die as are born, then 60 frames, then the 480 that
are measured. In the first half (**Far**) everything is in view, and most
particles cover few pixels: what each one costs. In the second (**Near**) the
camera is beside a campfire and the smoke fills much of the picture: what
covering the screen costs.

`-DARGS=as=entities` measures the entities instead. They need no time to
settle, and move a sixtieth of a second a frame whatever the clock says.

The table's rows are ForestBench's (`samples/ForestBench/README.md`), with
these in place of Foliage:

- **Simulate**: moving the entities, or the plugin starting the jobs that
  move its particles;
- **Wait**: how long the renderer then waited for those jobs (part of
  Render);
- **Jobs**: how long the jobs took, one after another. Most of it is on other
  threads, beside the frame's work.

`-DARGS=` takes the game's arguments, separated by commas:
`particles=0/1000`, `as=entities`, `frames`, `warmup`, `settle` (seconds),
and `capture=<folder>`, which saves pictures of each number from both places
(and slows the frames it saves).

CTest's `samples.effects-bench` runs a tiny one, to know it still works.
