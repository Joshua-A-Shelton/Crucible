# 0158 — A 2D physics benchmark

**Status:** Accepted (2026-12-10); step A of moving 2D physics into an
official plugin (milestones, after ADRs 0154–0157). Built 2026-12-10;
tried by hand by the owner. Names settled as built (2026-12-10;
docs/naming.md).

## Context

2D physics moves into an official plugin next, as 3D's did (ADRs
0156, 0157), and official plugins must not cost a shipped game speed.
ADR 0155's benchmark measured 3D only; nothing measured Box2D, the
2D character controller, 2D hitboxes, or the Tilemaps plugin's
collision. The move needs numbers from before it to set beside its own.

Decided for the move itself (2026-12-10), recorded in the milestones:
two plugins as 3D's, Tilemaps using 2D physics and owning a
`TilemapCollider2D`, Chains' editing folded into the 2D physics
plugin, `Collider2D` split per shape.

## Options

- **Where:** a second scene in samples/PhysicsBench, reusing its report
  and tests; or a project of its own, with only Tilemaps on.
- **Its work:** 3D's in 2D, plus a tilemap's collision and a chain; or
  that and hitboxes.
- **Its runs:** as 3D's (the same sizes, report, and tests); or larger
  sizes, since Box2D costs less per body.

## Decision

Decided by the owner (2026-12-10): a second scene in the same project,
hitboxes included, runs as 3D's. Names approved as drafted; those added
or changed while building are listed below.

1. **`Arena2D.crscene`** in samples/PhysicsBench, written by
   `make_bench.py`:
   - `Ground.crtilemap` (one tileset, `Ground.crtileset`, of one solid
     tile): one colliding layer, a 100 m floor two tiles deep inside
     walls 40 m high, and four platforms of eight tiles.
   - `Hills.crchn`: low hills along the floor, a point a meter.
   - `BenchPrefabs2D` naming the prefabs `Box2D`, `Ball2D`, `Pill2D`,
     `Gem2D` (a hexagon), `Chain2D` (ten capsules, each hinged to the
     one above, the first to the world), and `Runner2D` (a character with
     a child, "Swing", holding a circle `Hitbox2D`).
2. **Its game code:**
   - `BenchSpawner2D` (BeginFrame): once Arena2D is there, one chain for
     every 200 bodies, hung across the middle; the rest dropped in rows
     of 80, turned at random; the characters spread along the floor. All
     from the seed, as 3D's.
   - `BenchRunners2D` (Update): each character walks at 2.5 m/s, half
     one way and half the other, turning every 240 frames, pushing what's
     in its way, and swings its hitbox round itself; it counts the
     hitboxes' hits.
   - `BenchQueries2D` (Update): `queries` a frame, seven in ten rays
     down, two circle casts down, one circle overlap.
   - `BenchReport` times 2D's systems when Arena2D was spawned:
     `Physics2D.Sync`, `Step`, `WriteBack`, `Interpolate`, `Hitboxes`,
     the sync points, `BenchRunners2D`, `BenchQueries2D`.
3. **The report,** `physics-bench-2d.json`, has 3D's fields; its
   checksum is over every 2D body's pose, each character's feet, what the
   queries found, and how many hits the hitboxes made.
4. **CTest,** every suite: `samples.physics-bench-2d-jit`, `-2d-aot`,
   `-2d-match`, sharing `samples.physics-bench-warm`, at the 3D tests'
   small sizes. They fail if the game fails, if a body falls out, or if
   the checksums differ, never on time.
5. **PhysicsBench** turns on the Tilemaps plugin and packs both scenes.

## How it works

- **Which scene:** a packaged game already starts in the scene a
  `scene=<asset ID>` game argument names (ADR 0099), so the 2D tests
  pass Arena2D's ID. The draft's new `scene` argument (`3d` or `2d`)
  would have met it. Each benchmark's systems look for their own
  scene's component and do nothing without it, so a 2D run carries 3D's
  systems idle, as it will after the move too.
- **Added while building** (settled with the rest):
  - `scene=<Arena2D's ID>`, above;
  - `bench_game.cmake`'s `REPORT_NAME`, and `crucible_add_bench_test`'s
    `SCENE` and `REPORT_NAME`;
  - `BenchSpawner2D.Swings`, `BenchRunners2D.Hits`;
  - the texture `Ground.png`; the folders `Art/`, `Maps/`, `Chains/`;
    the entities "Ground", "Ground Layer", "Hills", "Bench", "Swing"; the
    map's layer "Ground";
  - Arena2D in the project's `Build.Scenes`.
- A body counts as lost below y −3 (the floor is two tiles deep).

## Results: before the move

Shipping packages at the default sizes (2,000 bodies, 50 characters,
1,000 queries a step, 600 steps after 60), medians per step in ms, two
runs each (the second in brackets). Sync points were under 0.001 ms.

**Linux,** Ryzen 9 7900X (23 workers), release engine. Every run's
checksum was `01bd6d0beb715a80`, with 2,000 bodies, none lost:

| System | JIT | NativeAOT |
|---|---|---|
| Physics2D.Sync | 0.157 (0.157) | 0.155 (0.154) |
| Physics2D.Step | 0.715 (0.718) | 0.738 (0.718) |
| Physics2D.WriteBack | 0.135 (0.135) | 0.132 (0.133) |
| Physics2D.Interpolate | 0.060 (0.059) | 0.060 (0.060) |
| Physics2D.Hitboxes | 0.053 (0.054) | 0.055 (0.053) |
| BenchRunners2D | 0.316 (0.317) | 0.317 (0.322) |
| BenchQueries2D | 0.809 (0.816) | 0.815 (0.826) |
| Total | 2.258 (2.270) | 2.281 (2.277) |

The 3D benchmark, run beside it with Tilemaps now on, kept ADR 0157's
checksum (`3ecebedf60722ac7`) and times (Physics.Sync 0.174–0.178,
Total 2.395–2.429).

**Windows,** Core i7-9700 (7 workers), RTX 2070 SUPER, MSVC, release
engine. Every run's checksum was `78a7ed19d27293c2` (the platforms
differ, as in ADR 0155), with 2,000 bodies, none lost:

| System | JIT | NativeAOT |
|---|---|---|
| Physics2D.Sync | 0.358 (0.348) | 0.347 (0.351) |
| Physics2D.Step | 0.540 (0.541) | 0.538 (0.537) |
| Physics2D.WriteBack | 0.255 (0.254) | 0.254 (0.257) |
| Physics2D.Interpolate | 0.132 (0.132) | 0.139 (0.138) |
| Physics2D.Hitboxes | 0.085 (0.085) | 0.082 (0.084) |
| BenchRunners2D | 0.430 (0.428) | 0.428 (0.428) |
| BenchQueries2D | 1.295 (1.332) | 1.295 (1.295) |
| Total | 3.109 (3.134) | 3.097 (3.098) |

The 3D benchmark kept ADR 0157's checksum there too
(`019fd6a5fd6dd402`), its times within that ADR's spread
(Physics.Sync 0.378–0.388, Total 3.654–3.700).

Physics2D.Step is faster on Windows than on Linux (0.54 ms against
0.72) though everything else is slower; why wasn't looked into (the
machines differ in workers, compiler, and processor). The numbers to
compare are each machine's own, before and after. Why Linux is slower
here is an open item (Revisit).

## Consequences

- The move (step B) sets its numbers beside these, as ADR 0156 did.
- PhysicsBench now needs the Tilemaps plugin, as it needs Physics and
  CharacterController.
