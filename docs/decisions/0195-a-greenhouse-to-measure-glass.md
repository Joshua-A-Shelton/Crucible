# 0195 — A greenhouse to measure glass

**Status:** Accepted (2026-12-26). The scene, its sizes and looks, what
varies, and the camera are the owner's.

## Context

Glass was left out of the crowd (ADR 0192), to have a benchmark of its own.
Blended surfaces are sorted and drawn one by one (ADR 0055), so what they
cost depends on how many there are, as well as on what they cover.

## Decision

`samples/GlassBench`, on the other benchmarks' pattern
(`tests/packaging/frame_bench.cmake`):

1. **A greenhouse** of 12 m by 6 m, with a frame, benches, and pots in it to
   see through the glass.
2. **0, 250, 1000, and 4000 panes over the same area.** Each step cuts every
   pane in four, so what the glass covers stays the same, and what changes is
   the cost of each piece. The frame is the same in all.
3. **Realistic glass**: one flat rectangle seen from both sides, a quarter
   solid.
4. **The camera goes once round, never stopping**, so the order from back to
   front keeps changing.

## Measured

Packaged for shipping (NativeAOT), 1920 x 1080, on an RX 7900 XT, Vulkan;
milliseconds, medians:

| Panes | Frame | CPU | Render | GPU |
|---|---|---|---|---|
| 0 | 0.56 | 0.13 | 0.10 | 0.44 |
| 250 | 0.69 | 0.19 | 0.16 | 0.49 |
| 1000 | 0.90 | 0.34 | 0.30 | 0.55 |
| 4000 | 1.60 | 0.75 | 0.70 | 0.85 |

A pane costs the CPU less as there are more of them: 0.2 ms for the first
1,000, 0.14 ms for each 1,000 after.

## Consequences

- Panes meet only at their edges, so it says nothing about surfaces passing
  through each other, which are drawn whole, one over the other (ADR 0055).
- CTest's `samples.glass-bench` runs a tiny one. Nothing fails on time.
