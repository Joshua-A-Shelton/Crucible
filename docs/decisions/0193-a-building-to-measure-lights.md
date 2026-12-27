# 0193 — A building to measure lights

**Status:** Accepted (2026-12-26). The model and how it's fetched, the
shading, what varies, the lamps' numbers, places, and reach, and the camera
are the owner's.

## Context

None of the benchmarks measures many lights on a real building's materials
(ADRs 0183, 0185, 0192). The review for bugs and speed needs one that does.

## Decision

`samples/SponzaBench`, on the other benchmarks' pattern
(`tests/packaging/frame_bench.cmake`):

1. **Khronos's glTF of Crytek's Sponza**, from the glTF Sample Assets at a
   fixed commit.
2. **Fetched by a script** into a folder git ignores, each file checked by
   SHA-256. Its licence, the Cryengine Limited License Agreement, is why it
   isn't in the repository.
3. **Shaded realistically**, from its own textures.
4. **0, 64, 256, and 1024 lamps**: point lights that stand still, spread
   evenly over both floors, without shadows, in warm colors.
5. **A lamp reaches 4 m, and 2 m in the run of 1024**, since at 4 m more than
   the 64 lights the engine keeps for a cluster would reach some of them, and
   the rest are dropped, in blocks one can see.
6. **The camera walks down the courtyard, stops, and rises** to the upper
   floor, looking back. Play shows 64 lamps.

## Measured

Packaged for shipping (NativeAOT), 1920 x 1080, on an RX 7900 XT, Vulkan,
moving; milliseconds, medians:

| Lamps | Frame | CPU | Render | GPU |
|---|---|---|---|---|
| 0 | 0.83 | 0.15 | 0.12 | 0.68 |
| 64 | 0.85 | 0.15 | 0.12 | 0.70 |
| 256 | 1.60 | 0.18 | 0.14 | 1.42 |
| 1024 | 1.65 | 0.21 | 0.16 | 1.46 |

The GPU is what limits it. 1024 lamps cost hardly more than 256, because each
reaches half as far; the two don't compare lamp for lamp.

## Consequences

- It found a bug before it measured anything: the surface shader read a
  normal map's Z from its texture, which keeps only X and Y (BC5), so every
  normal-mapped surface was lit as if it faced away. Z is rebuilt now, and a
  test (`MaterialTests.cpp`) checks the light follows the map.
- Someone without the building fetched can't run it. No test in CTest does.
