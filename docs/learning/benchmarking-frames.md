# Benchmarking frames

How the physics benchmark measures a game's frame, and why it's built the
way it is (ADR 0155).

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

A Shipping game prints nothing of its own, so the times are in
`bench.json`, in whole microseconds.
