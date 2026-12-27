# Benchmarking frames

How the physics benchmark measures a game's frame, and why it's built the
way it is (ADR 0155), and how its 2D half measures 2D physics (ADR 0158).

## Measure what a player runs

An editor, a debug build, or a test harness each costs something a player
never pays: validation, logging, a debugger's hooks, code compiled
without optimizations. So the benchmark is a game, packaged as Shipping
in both runtimes Crucible ships (JIT and NativeAOT), and run as a player
would run it, from its own folder. Moving code into a plugin can change
how a call reaches it (across a shared library, through a hook), and only
a packaged game pays those costs as a player would.

## Time systems, not frames

A frame's total time mixes everything together: rendering, waiting for the
display, the operating system. Each system already records how long its
last run took (`LastRunTicks`), and each phase how long its sync point
took. The benchmark samples the ones physics owns, every step, so a change
shows up in the row it belongs to.

## The median, not the mean

A few steps are always slow: the first ones while the JIT compiles, one
where the operating system takes the core away. One slow step pulls the
mean up; the median, the middle step once they're sorted, ignores it. The
95th percentile shows how bad the slow steps usually get, and the maximum
shows the worst. A warm-up of steps nobody samples keeps the first-time
costs out altogether.

## Same work, every run

To compare two runs, they have to do the same work. Three things make
sure of it:

- **A fixed clock** (`--fixed-clock --frame-rate 60`): every frame is
  exactly one physics step, however long it took, so a slow machine
  simulates the same thing as a fast one.
- **A seed:** where bodies spawn and where queries look come from a small
  random sequence the benchmark writes itself, the same under every
  runtime.
- **A checksum:** at the end, a hash of where every body ended up and what
  the queries found. Box3D is deterministic, so two runs with the same
  checksum did the same work, and their times can be compared. JIT and
  NativeAOT must agree, which the test checks. Linux and Windows don't:
  floating-point functions like sine come from each platform's own
  library and can differ in the last bit, so each platform has its own
  checksum.

## Noise

Back-to-back runs on the same machine differ by 2% to 5%, so smaller
changes need several runs to show. A test that failed on time would fail
whenever the machine was busy, so the test never checks times: it checks
that the benchmark ran, that nothing fell out of the arena, and that the
checksums match. The numbers are read by people, in the ADRs.

## 2D in the same project

The 2D benchmark is a second scene in the same project, `Arena2D`, with
its own prefabs and systems, beside the 3D ones. A packaged game already
takes `scene=<asset ID>` to start in another of its scenes, so nothing new
picks it: the 2D tests pass Arena2D's ID. Each side's systems look for
their own scene's component (`BenchPrefabs` or `BenchPrefabs2D`) and do
nothing without it, so the 2D run pays only for the 3D systems sitting
idle. That's the same before and after the move, so it cancels out.

The 2D arena exercises what a 2D game would use: a tilemap layer's
collision (the Tilemaps plugin), a chain collider, bodies of every 2D
shape, hinged chains, characters, queries, and hitboxes, which the 3D
benchmark doesn't time. Each character swings a hitbox round itself, and
the hits go into the checksum with what the queries found. Box2D is
deterministic like Box3D, so the same checksum means the same work here
too.

## Try it

Run the test, then read its table:

```bash
ctest --preset release -R physics-bench --output-on-failure -V
```

For the full sizes, run the packaged game yourself from the test's folder
(`build/release/src/native/launcher/samples.physics-bench-jit/package`):

```bash
./PhysicsBench --headless --fixed-clock --frame-rate 60 --frames 100000 --game-arg report=bench.json
```

Add `--game-arg scene=b3e4c000-0158-4000-8000-000000000010` for the 2D
benchmark (its test's folder is `samples.physics-bench-2d-jit`).

A Shipping game prints nothing of its own, so the times are in
`bench.json`, in whole microseconds.

## Measuring drawing

`samples/ForestBench` (ADR 0183) measures whole frames instead of systems,
since drawing is shared between the CPU and the GPU. What it does
differently:

- **The camera follows the frame's number, not the clock.** A slow machine
  then draws exactly the frames a fast one does, only later.
- **The frame, CPU, and GPU are separate rows.** A frame that takes 19 ms
  says nothing about what to fix. The CPU's row leaves out waiting for the
  GPU; the GPU's runs from when it could have started (the frame submitted,
  and the last one finished) to when it was done.
- **The same view at rising densities.** One slow measurement is a number;
  five show what the cost grows with. Here the CPU's grew with every tuft
  planted, not those in view, which is what the Foliage plugin is for.
- **Moving and standing still apart.** Work done again when nothing changed
  only shows when nothing changes.

`samples/EffectsBench` (ADR 0185) does the same for particles, from afar and
from close up: many small squares show what each draw costs, and a few large
ones over one another show what covering the screen does.

`samples/CrowdBench` (ADR 0192) does it for characters. Its physics steps by
the clock, not the frame, so its row is a step's cost, not a frame's.

`samples/SponzaBench` (ADR 0193) does it for lights. A lamp's cost is mostly
the pixels it reaches, so its reach matters as much as how many there are.

`samples/GlassBench` (ADR 0195) does it for glass. Each run cuts the same
glass into more panes, so the screen it covers stays put and only the cost of
a pane is left to change.

**Look at the picture before believing the numbers.** The forest's first
grass measured well because it was mostly missing: each blade's two sides
shared their points, which mesh simplification takes for a closed shell with
nothing inside and flattens away, reporting an error of 0.04 mm. Two sides a
millimeter apart have edges of their own, and keep their shape.

Sponza looked too dark, and its numbers would have been believed too. Its
normal maps keep X and Y only, as BC5 has two channels, and the shader read a
third that isn't there: 0, which means −1, a surface facing backward. A
normal's length is 1, so Z is `sqrt(1 - x² - y²)`.
