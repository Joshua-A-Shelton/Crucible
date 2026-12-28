# 0196 — Moving many characters at once

**Status:** Accepted (2026-12-27). The names and what it refuses are the
owner's.

## Context

`CharacterController.Move` (ADR 0091) moves one character, on the main
thread. With 1,600 in CrowdBench on a Core i7-9700 that took 5.1 ms of the
frame's 12.8, nearly all of it asking the physics what's around each one.

## Decision

1. **`CharacterController.MoveAll`** takes every character, a displacement
   for each, and optionally somewhere to put how each move went. `Move` stays.
2. **It gives what `Move` on each in turn gives.** Each character's collisions
   and ground are worked out on every core, which only reads the physics
   world: Box3D's queries may run on many threads at once. Then, in order on
   the main thread, each pushes the bodies it walked into and its position is
   written. Characters don't meet each other's moves until the physics steps,
   with `Move` or `MoveAll`.
3. **Lists that don't match are refused** with an `ArgumentException`, before
   anything moves: a displacement short or over, fewer results than
   characters, or a character listed twice.
4. **An entity without a controller or its body just moves**, as with `Move`.
5. **3D only.** The 2D controller is measured first.

## Consequences

- 1,600 characters take 1.2 ms rather than 5.1 on that machine, and 0.5
  rather than 2.6 on a Ryzen 9 7900X. For 100 it's 0.07 rather than 0.10.
- `Move` and `MoveAll` share their code: prepare, work out, finish.
- While the editor records physics queries to draw them, `MoveAll`'s are
  recorded in no particular order.
