# 0155 — A physics benchmark

**Status:** Accepted (2026-12-08); step B of moving 3D physics into an
official plugin (milestones, after ADR 0154). Built 2026-12-08; tried
by hand by the owner. Names settled as built (2026-12-09;
docs/naming.md).

## Context

Official plugins must not cost a shipped game speed (open items, "Measure
as more moves into plugins"). Step C moves 3D physics, its queries, and the
character controller out of the core, through hooks the core gains. Before
it, the physics systems' time per step needs measuring in a game as a
player gets it, so step C's ADR can set the numbers after the move beside
these. No such benchmark existed: the Particles report (ADR 0037) times
its own systems, run from the build, not a package.

## Options

- **Its scene:** a small authored level, with the bodies spawned by the
  game's code from prefabs; or one generated scene file holding everything.
- **Its work:** physics only (bodies of every shape, static mesh and hull
  colliders, joints, characters, queries); or animated characters with
  root motion and hitboxes too.
- **Its report and when it fails:** printed and saved, with a checksum the
  JIT and NativeAOT runs must agree on, no time limits; or failing past a
  stored baseline per machine.
- **Where it runs:** small in every suite; or only by a label.

## Decision

Decided by the owner (2026-12-08): an authored level with spawned bodies,
physics only, printed and saved with a checksum and no time limits, small in
every suite. Names approved as drafted, with the additions listed below.

1. **`samples/PhysicsBench`**, a project with game code like the
   Walker's, no official plugins, made by `make_bench.py`:
   - `Arena.gltf`, cooked as Mesh: a 40 m floor inside walls 2 m high, two
     ramps, four blocks. `Rock.gltf`, cooked as Convex.
   - Prefabs: `Box`, `Ball`, `Pill` (a capsule), `Rock` (a hull), `Chain`
     (ten capsules, each ball-jointed to the one above, the first to the
     world), `Runner` (a character). Physics only: nothing is drawn.
   - `Arena.crscene`: sky, sun, camera, the arena, a static rock, and
     `BenchPrefabs` naming the prefabs.
2. **Its game code** (`Project/Code`):
   - `BenchSpawner` (BeginFrame): once the scene is there, one chain for
     every 200 bodies, the rest dropped in layers over the arena, turned at
     random, and the characters on four rings, all from a seed
     (xorshift32, so JIT and NativeAOT spawn the same).
   - `BenchRunners` (Update): each character walks round its ring at
     2.5 m/s through `MoveCharacter`, pushing what's in its way.
   - `BenchQueries` (Update): `queries` a frame at places the seed picks,
     seven in ten rays down, two sphere casts down, one sphere overlap.
   - `BenchReport` (EndFrame): after `warmup` steps, samples each physics
     system's `LastRunTicks` and the sync points between them for `steps`
     steps; then prints them, writes the JSON report, and quits.
3. **Game arguments:** `bodies` (2,000), `characters` (50), `queries`
   (1,000 a step), `steps` (600), `warmup` (60), `seed` (155), `report`
   (where the JSON goes).
4. **The report,** `physics-bench.json`: the runtime, the sizes, the
   workers, the checksum, and each timed system's median, 95th percentile,
   and maximum, in whole microseconds. The checksum is FNV-1a (64-bit) over
   every body's pose, each character's feet, and how many things the
   queries found: two runs that agree did the same work.
5. **`tests/packaging/bench_game.cmake`** packages a copy of the warm
   project as a player gets it, runs it headless on a fixed clock
   (`--fixed-clock --frame-rate 60`, one physics step a frame), and prints
   the report as a table. With `REPORTS` it checks that runs' checksums
   match.
6. **CTest**, every suite: `samples.physics-bench-warm`, then
   `samples.physics-bench-jit` and `-aot` (Shipping packages; 300 bodies,
   10 characters, 200 queries, 120 steps after 10), then
   `samples.physics-bench-match`. A Shipping package needs the shipping
   preset's build, as `samples.walker-package-shipping` does; without it
   they're skipped. They fail if the game fails, if any body falls out of
   the arena, or if the checksums differ, never on time.

## How it works

- **Added while building**, approved here with the rest:
  - `BenchPrefabs`, a component in the scene naming the six prefabs: the
    cooker follows asset IDs in scenes, so the prefabs are packed, and the
    code needs no IDs of its own.
  - The static rock ("Boulder") in the scene: its hull loads with the
    scene, so the spawned rocks never wait for it. A wait would start a
    rock's body a frame later on one run than another, and the checksums
    would differ.
  - `"Lost"` in the report: bodies below the floor at the end, which
    fails the test. A body through the floor does no more work, so a
    broken arena would otherwise make the numbers look better.
  - `samples.physics-bench-warm`, the warm copy the three share.
  - Lists given to `bench_game.cmake` are separated by commas: an escaped
    semicolon doesn't survive a test's command line.
- **Times are whole microseconds** because CMake's JSON reader turns
  decimals into seventeen digits; the table divides them back.
- **A Shipping game prints nothing of its own**, so the script prints the
  table from the JSON. A Development package prints it too.
- **What's timed:** `Physics.Sync`, `Physics.Step`, `Physics.WriteBack`,
  `Physics.Interpolate`, the PrePhysics, Physics, and PostPhysics sync
  points, `BenchRunners` (the controller's work) and `BenchQueries`, and
  their total. The hitboxes system isn't: nothing in the scene has one.

## Results: before the move

Shipping packages at the default sizes (2,000 bodies, 50 characters, 1,000
queries a step, 600 steps after 60), medians per step in ms, two runs each
(the second in brackets). Every Linux run's checksum was
`e7d7a680eef30130`, every Windows run's `4dc1c94da437bb87`: the two
runtimes agree on a platform, but the platforms don't. Why wasn't
pinned down: .NET's `MathF.Sin` and `Cos` (used to place the chains and
characters) come from each platform's C runtime, and the compilers may
build Box3D's floating point differently.

**Linux,** Ryzen 9 7900X (24 threads, 23 workers), release engine, RADV:

| System | JIT | NativeAOT |
|---|---|---|
| Physics.Sync | 0.181 (0.180) | 0.180 (0.179) |
| Physics.Step | 1.129 (1.133) | 1.092 (1.108) |
| Physics.WriteBack | 0.137 (0.140) | 0.136 (0.138) |
| Physics.Interpolate | 0.061 (0.063) | 0.060 (0.061) |
| BenchRunners | 0.261 (0.260) | 0.263 (0.263) |
| BenchQueries | 0.766 (0.760) | 0.762 (0.766) |
| Sync points (each) | under 0.001 | under 0.001 |
| Total | 2.540 (2.552) | 2.503 (2.526) |

95th percentiles were 3.0–3.2 ms in total, the maxima 3.6–4.9 ms.

**Windows,** Core i7-9700 (8 threads, 7 workers), RTX 2070 SUPER, MSVC:

| System | JIT | NativeAOT |
|---|---|---|
| Physics.Sync | 0.406 (0.443) | 0.399 (0.407) |
| Physics.Step | 1.128 (1.205) | 1.126 (1.153) |
| Physics.WriteBack | 0.296 (0.318) | 0.289 (0.289) |
| Physics.Interpolate | 0.152 (0.153) | 0.148 (0.150) |
| BenchRunners | 0.474 (0.478) | 0.477 (0.478) |
| BenchQueries | 1.367 (1.403) | 1.363 (1.375) |
| Sync points (each) | under 0.001 | under 0.001 |
| Total | 3.866 (4.050) | 3.847 (3.901) |

95th percentiles were 4.5–4.9 ms in total, the maxima 6.7–9.2 ms.

## Consequences

- Step C's ADR runs the same sizes on the same machines and sets its
  numbers beside these. The physics systems' names may change with the
  move; the report's rows follow them.
- Runs agree within about 2% from one to the next on Linux and 5% on
  Windows, so a smaller change isn't visible in one run.
- `samples.physics-bench-match` compares runs on one machine only: a
  checksum is only meaningful beside another from the same platform.
- The benchmark measures the runtime cost of where the code lives, not
  Box3D: the step is Box3D's own work, the same before and after.
- Tests: `samples.physics-bench-warm`, `-jit`, `-aot`, `-match`.
