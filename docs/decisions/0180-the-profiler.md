# 0180 — The profiler

**Status:** Accepted (2026-12-17), the owner's choices; names settled
(docs/naming.md), but those marked as added while building.

## Context

Nothing showed where a frame's time went (found writing the manual,
2026-12-14; docs/open-items.md). Each system's last run and each phase's
sync point were timed (`LastRunTicks`, `LastSyncTicks`), but nothing read
them; the GPU's finishing time was stamped per frame for the latency
harness only. ADR 0012 and ADR 0032 already expected a profiler to show
per-system time and per-subsystem memory.

## Decision

Decided with the owner (2026-12-17):

1. **What it records:** each frame; each phase, its systems (C# and
   C++), and its sync point; scopes game and engine code mark; each job,
   on the thread that ran it; each render graph pass's GPU time; and
   memory per subsystem, with .NET's heap.
2. **Where it shows:** a Profiler panel in the editor, during Play and
   out of it. Packaged games come later.
3. **How:** a timeline, a track per thread and per GPU queue, scopes as
   nested bars, over a strip of frame times; the owner chose it over a
   table of averages and over a trace file for an outside viewer.
4. **Recording only while the panel is open,** keeping the last ten
   seconds. Pause stops recording.
5. **Shipping compiles it out,** as it does information messages (ADR
   0103).
6. **Names:** C# `Profiler.Scope("Name")` in `Crucible.Diagnostics`,
   beside `Log`, returning a `ProfilerScope` (settled 2026-12-18); C++
   `CRUCIBLE_PROFILE_SCOPE("Name")`; the panel "Profiler". In Slag,
   `RenderGraphDesc::timePasses` and `RenderGraph::passTimings()` (Slag
   ADR 0075).
7. **Slag by commit** (2026-12-18): no Slag release has pass timing, so
   Crucible pins the commit on Slag's `metal` branch (the 2.0 work) that
   adds it, bd29bf9, instead of a tag, until a release does. The owner
   chose this over releasing a 1.2 with the change cherry-picked onto
   master, and over holding the profiler back. Moved to 1107adb
   (2026-12-22), which adds transparent swapchains (Slag ADR 0076), then
   to 056d0f0 (2026-12-24), which soft edges need (ADR 0185).

## How it works

- **The core** (`crucible/Profiler.h`, `crucible::profiler`) keeps, on
  each thread, a stack of open scopes (64 deep; thread-local, so opening
  and closing cost a push and a pop while nothing records) and a ring of
  32,768 finished ones, written by the thread and read by the main
  thread. A scope is recorded only if it opened while recording, so one
  open across the start isn't recorded from zero. Names are interned
  once, under a lock, into IDs. Events lost to a full ring or too deep a
  stack are counted.
- **The clock** is `std::chrono::steady_clock`, which Slag's GPU times
  are calibrated to, not `platform::timestampNow`, which checks can fix
  (ADR 0105).
- **Jobs** carry the innermost open scope's name of the thread that
  queued them (`profiler::currentName`), and run inside a scope of that
  name; jobs run inline are already inside it. So "Record and submit
  passes" shows on every worker that recorded a pass.
- **Threads** are named as they first record: "Worker N" for job
  workers, "Main" for the thread that marks frames, "Thread N" for the
  rest. The GPU's queues are tracks of their own, "GPU graphics" and
  "GPU compute".
- **The frame loop** marks each frame's start and times each phase,
  system, and sync point; the editor's Play does the same for the game's
  phases and systems inside its own Play systems. Systems and phases
  look their name up once.
- **C#'s `Profiler.Scope`** checks a C# flag first, so it costs one
  check while nothing records; recording, it looks the name up in a
  `ConcurrentDictionary` and calls the core's `begin` and `end`, tens of
  nanoseconds through ordinary P/Invoke. The binding generator has no
  fast-call opt-in (ADR 0017's `SuppressGCTransition` was never built);
  if scopes prove too dear, that's the next step. It returns a
  `ProfilerScope`, a `ref struct`, so it can't be stored or boxed.
- **The renderer** creates each surface's graph with `timePasses` (not
  in Shipping), and, while recording, hands the finished frame's passes
  to the core after `beginFrame`. The renderer's own "Render", each
  render step's pass setup, and "Record and submit passes" are scopes.
- **The panel** turns recording on while attached (a tab moved between
  groups stays recording) and takes every thread's events and the frame
  starts once a frame in `Tick`, which runs whether it's shown or not.
  `ProfilerHistory` keeps them per thread in the order they ended, which
  is time order on one thread, so the timeline binary-searches each
  track; GPU passes arriving a little out of order are inserted in
  place. Ten seconds before the newest frame are kept, trimmed once a
  second. Memory is sampled four times a second.
- **Generated names:** the C# bindings land in the namespace
  `Crucible.Profiler`, which engine code in other `Crucible.*`
  namespaces finds before the `Profiler` class, as with `Crucible.Log`
  and `Log`; there it's written `Diagnostics.Profiler`. Games outside
  `Crucible.*` write `Profiler`.

## Consequences

- A frame's time is visible per thread, phase, system, job, and GPU
  pass, with memory beside it, in the editor.
- Recording costs a few hundred events a frame; nothing records unless
  the panel is open. The GPU's timestamps are written in every
  non-Shipping build (two a pass), so turning recording on needs no
  graph rebuilt.
- Not done: the panel in Development packages, saving or loading a
  capture, per-draw GPU times, copy-queue passes, devices without
  timestamp calibration.
- Crucible builds Slag's unreleased `metal` branch: its Metal work is
  compiled out off Apple platforms, but anything else changed there since
  1.1.2 comes with it. The pin goes back to a tag at the next release.
- Play shows the Game panel in the centre group, hiding the Profiler if
  it's there; it records while hidden.
- Tests:
  - `ProfilerTests` (native): names, scopes only while recording and
    nested, frames naming the main thread, jobs named after the scope
    that queued them, the GPU's tracks, events dropped and counted.
  - `ProfilerTests` (engine, JIT and NativeAOT): `Profiler.Scope` idle,
    and the frame loop timing phases, systems, sync points, and a scope
    in a system, each nested in the last.
  - `ProfilerHistoryTests` (editor): order per thread, frames, trimming.
  - `launcher.jit.profiler`: the panel open during Play of a Walker
    copy; the main thread's phases, sync points, and the game's
    systems; workers recording passes; the GPU's passes and time; a
    frame picked on the strip; Pause; a bar clicked; closing stops
    recording.
  - Slag: `render graph - passes timed on the GPU` on every backend.
