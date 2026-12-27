# 0192 — A crowd to measure

**Status:** Accepted (2026-12-26). What it holds, its sizes, the camera, and
the looks are the owner's.

## Context

ForestBench (ADR 0183) measures many still objects and foliage, EffectsBench
(ADR 0185) particles, and PhysicsBench (ADR 0155) physics without anything
drawn. Nothing measured many animated characters, where animation, character
controllers, skinning, and drawing meet, and the review for bugs and speed
needs somewhere to look at them together.

## Decision

`samples/CrowdBench`, a sample of its own on the other benchmarks' pattern
(`tests/packaging/frame_bench.cmake`):

1. **0, 100, 400, and 1600 figures.** 0 is what everything else costs.
2. **A figure like a game's**, made by a script: 6,044 vertices, 10,528
   triangles, and 52 joints, three to a finger.
3. **Half toon with outlines, half realistic**, in one scene, told apart by
   their tunics: red and blue.
4. **Behavior is mixed, with physics.** One in four stands; the rest walk
   loops with stops, a state machine blending Idle and Walk. Each has a
   character controller and collides with the others, sliding past them, or
   turning round when stuck.
5. **The camera goes among them, stops, and rises** until all are in view.
6. **Characters, physics, and animation have rows of their own**, so a slow
   frame can be traced.
7. **An 80 m paved square with a low wall**, and nothing else to draw.
8. **Each crowd walks three seconds before it's measured**, to be in the
   middle of what it does (`settle`, as EffectsBench has).
9. **Nothing see-through in it.** Glass gets a benchmark of its own.

## Measured

Packaged for shipping (NativeAOT), 1920 x 1080, on a Ryzen with 23 workers and
an RX 7900 XT, Vulkan, moving among them; milliseconds, medians:

| Figures | Frame | CPU | Characters | Physics (a step) | Animation | Render | GPU |
|---|---|---|---|---|---|---|---|
| 0 | 0.51 | 0.12 | 0 | 0.01 | 0 | 0.09 | 0.39 |
| 100 | 1.19 | 0.58 | 0.11 | 0.15 | 0.09 | 0.33 | 0.61 |
| 400 | 2.80 | 1.89 | 0.48 | 0.25 | 0.31 | 1.01 | 0.92 |
| 1600 | 10.03 | 7.95 | 2.72 | 0.54 | 1.46 | 3.26 | 2.14 |

The CPU is what limits it. Moving the characters grows faster than their
number (four times the figures, 5.7 times the cost from 400 to 1600): they
meet more often in the same square. It runs on the main thread, one
character after another.

## Consequences

- The crowd walks by the clock, since physics does, so two runs' frames
  differ a little; the camera's and the start don't.
- CTest's `samples.crowd-bench` runs a tiny one. Nothing fails on time.
