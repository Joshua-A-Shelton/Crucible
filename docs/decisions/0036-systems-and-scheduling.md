# 0036 — Systems and the schedule

**Status:** Accepted (2026-10-27). Names are placeholders (docs/naming.md);
the default phases' are final, and games reach the builder through a
schedule setup (ADR 0179).

## Context

ADR 0013 made the frame an ordered, editable list of phases. Systems
register into a phase with before/after constraints, sorted once when the
schedule is built. A fixed-tick group runs 0..N times per frame with a step
cap, and every phase ends in a sync point. M2 built the loop as a fixed
array of `FramePhase` objects (ADR 0013's amendment). M3 decision I settles
the phase names, what a system is, how systems are registered from C# and
C++, and the details ADR 0013 left open.

## Options

**What a C# system is:**

- **An abstract class** with a name and `Run(context)`: one virtual call per
  system per frame. State lives in ordinary fields, and the base class can
  hold engine state (enabled, timing).
- **An interface:** the same call, and any base class is allowed. Engine
  state must live in the schedule, not on the system.
- **Structs through generics** (Unity's `ISystem`): the call can be
  devirtualized, but a schedule of different system types needs a generic
  wrapper class per type, which brings the virtual call back. Unity's
  reason for structs (Burst compiles the system) doesn't apply here.
- **Delegates:** the lightest to write. State hides in closures, there are
  no lifecycle hooks, and the name must be passed separately.

A system runs once per frame, so tens to hundreds of calls, each a few
nanoseconds against microseconds of work. Dispatch cost doesn't decide this.
Chunk jobs differ: `IChunkJob` is a struct because it runs per chunk inside
hot loops (ADR 0035).

**Registration:**

- An explicit builder call per system, made at startup.
- Attributes found by reflection: this conflicts with NativeAOT.
- Attributes read by a source generator at build time, which emits the
  builder calls.

**C++ systems:**

- A native registry of function pointers that the C# builder pulls in, so
  C++ and C# systems sort into one order.
- A native block per phase that C# calls at one point: simpler, but C#
  can't order systems around individual C++ systems.

**Sync points:** buffers owned by the loop (one per world), buffers owned by
systems and registered with the loop, or no automatic application.

**A throwing C# system:** report it and disable it; report it and keep
calling it (Unity); or end the loop (ADR 0030's rule for phases).

## Decision

1. **The default phases are ADR 0013's list:** BeginFrame, Input, FixedTick
   (PrePhysics, Physics, PostPhysics), Update, Animation, LateUpdate,
   RenderPrepare, RenderSubmit, EndFrame. Empty phases cost nothing.
2. **Everything in a frame is a system in a phase.** A phase is a named,
   ordered list of systems followed by its sync point. M2's pacing wait,
   input poll, and present become engine systems in BeginFrame, Input, and
   RenderSubmit, so a game can order its own systems around them or replace
   them.
3. **A C# system is an abstract class:** `Run(context)`, an optional
   `Start` and `Stop` for setup and teardown, and a name that defaults to
   the full type name. The base class holds an `Enabled` flag and timing
   for the editor. Only parameterless constructors are allowed.
4. **The schedule is built once, then immutable.** A builder takes phases
   (insert before or after, replace, remove) and systems. Building sorts
   each phase by its constraints; ties break by name, ordinally, so the
   order never depends on registration order. The loop then runs flat
   arrays, with no sorting, lookups, or garbage per frame. A constraint
   naming a system that doesn't exist fails the build, with an error naming
   it.
5. **C# systems register through attributes and a source generator, now.**
   The builder stays the underlying mechanism: the generator writes builder
   calls, and engine systems, C++ systems, and hand-written registration
   use the builder directly.
   - `[System(Phase = "Update", After = new[] { typeof(MoveSystem) })]`
     marks a class: `typeof` constraints catch typos at compile time, and
     strings name C++ systems.
   - Per game assembly, the generator emits a registration method with one
     `AddSystem` call per marked class (`new T()`), which ADR 0011's
     assembly attribute points at (JIT, editor) and its generated bootstrap
     calls (AOT). Plain code, so it's NativeAOT-safe and reloads with the
     game.
   - Misuse is a compile error: the attribute on a class that isn't a
     system, is abstract, or has no parameterless constructor.
   - The generator is a Roslyn incremental generator in
     `tools/Crucible.Generators` (netstandard2.0, as Roslyn requires). Its
     one dependency is `Microsoft.CodeAnalysis.CSharp` (MIT), used at build
     time only and never shipped in a game. Tests drive it with Roslyn's
     own `CSharpGeneratorDriver`, so testing adds no package.
6. **C++ systems register into a native registry:** a name, a phase, a
   function pointer, user data, and before/after names. The C# builder
   pulls them in, sorts them with the C# systems, and calls each through a
   `delegate* unmanaged`. C++ code from outside the engine registers the
   same way, from a native module's start (ADR 0074).
7. **The loop owns one command buffer per world:** the main world by
   default, plus any world registered with the loop. Systems record through
   the context. Every phase end applies them all, and so does every step of
   a fixed-tick sub-phase. The native buffers already take recording from
   every worker at once (ADR 0023's amendment), so one per world is enough.
8. **The fixed tick defaults to 60 Hz, with at most 4 steps per frame;**
   both can be changed per game. Time owed beyond the cap is dropped: the
   game slows briefly instead of spiraling. The context gives systems the
   fixed step and how far the frame is between two ticks, for interpolation
   (ADR 0003).
9. **A C# system that throws is reported and kept running:** each exception
   is caught at the system's boundary (a `try` costs nothing when nothing
   throws), reported with the system's name, and the frame continues with
   the next system. The system runs again next frame, so it recovers on its
   own once the cause is gone, as in Unity. Exceptions from parallel jobs
   inside a system reach it the same way, rethrown on the caller (ADR
   0014's amendment). Engine systems keep ADR 0030's rule: they never throw,
   and they report failure through the context.

## Why

One mechanism for every step of the frame keeps the loop small and lets
games replace any part of it, the hackability goal (ADR 0006). Classes fit
what systems are: objects with state, a lifetime, and fields the editor can
show. Building once keeps the per-frame cost at a loop over arrays.

The generator gives games declarative registration without reflection, so
it works the same under JIT, hot reload, and NativeAOT, and it starts ADR
0011's generated plugin registration. Keeping the builder underneath means
nothing depends on the generator. Sorting C++ and C# systems together is
what lets the M3 demonstration order systems freely across languages.

One buffer per world, applied at every phase end, gives ADR 0013's sync
points without per-system bookkeeping. Keeping a throwing system running
favours an editor where a mistake in one system shouldn't stop the whole
game. The cost is noise: a system failing every frame reports every frame.

Given up, for now: run conditions (predicates deciding whether a system
runs), optional constraints for soft dependencies between plugins,
automatic parallelism between systems (ADR 0013), and systems with
constructor arguments.

## As built (M3 step 8a)

Step 8 is split: 8a is the schedule, and 8b the source generator. Settled
with the project owner in 8a: the variable-rate delta is clamped to the
fixed tick's cap (`MaxFixedSteps` × the step, about 67 ms by default). The
engine creates the main world. A C++ system is a function plus user data.
The generator learned to return strings (ADR 0017's amendment).

- **The C# side (`Crucible.Loop`):**
  - `GameSystem`: `Name` (the full type name by default), `Enabled`,
    `Start`, `Run`, `Stop`, `LastRunTicks`, `ExceptionCount`.
  - `ScheduleBuilder`: `CreateDefault`, `AddPhase`, `AddFixedPhase`,
    `InsertPhaseBefore`/`After` (in the frame or the fixed-tick group),
    `RemovePhase`, `AddSystem(phase, system, before, after)`,
    `ReplaceSystem`, `RemoveSystem`, `FixedTickRate`, `MaxFixedSteps`,
    `IncludeNativeSystems`, `Build`.
  - The result is an immutable `Schedule` of `FramePhase`s, and
    `FrameLoop(schedule)` runs it.
  - M2's three phases became `PacingSystem`, `InputSystem`, and
    `ClearPresentSystem`, and `FailedPhase` became `FailedSystem`.
- **Build-time rules:** editing the phase list badly (a duplicate or
  unknown phase) throws at once. `Build` collects every other problem and
  throws one exception listing them all: unknown phases or systems,
  duplicate names, a system placed in `FixedTick` itself, constraints
  across phases, and cycles (naming the systems in them).
- **Sorting:** each phase is sorted topologically, with the ordinally
  smallest ready name going first, so the order doesn't depend on the order
  systems were added in.
- **Each frame:**
  - The clock is injectable (`FrameLoop.Clock`), for tests and later
    replays.
  - The delta is 0 on the first frame. The fixed group runs
    min(owed ÷ step, cap) steps and drops anything still owed past the cap,
    then sets `FixedAlpha`.
  - Each phase, and each sub-phase at every step, runs its enabled systems
    and then applies every world's command buffer.
  - A system's `Run` is timed with two `Stopwatch` reads. An exception is
    written to stderr (there's no logger yet), counted, and the next system
    runs. `Start` and `Stop` are handled the same way, so one broken system
    doesn't keep the others from starting or stopping. `Stop` runs in
    reverse order, even after a failure.
  - A frame with no world allocates nothing, startup included. With a
    world, starting the loop creates the command buffers, and every frame
    after that allocates nothing.
- **Worlds:** `FrameContext.World` is the main world, which the host now
  creates. `Commands` is its buffer. `AddWorld`, `RemoveWorld`, and
  `CommandsFor` handle other worlds. The buffers exist while the loop runs.
- **C++ systems (`crucible/Systems.h`):** `registerSystem(SystemDesc)`
  copies the description, and registering a name again replaces it;
  `unregisterSystem` removes one. The C# builder reads the registry through
  internal functions and wraps each entry in a `NativeSystem`, which calls
  the function pointer with a `SystemContext` (the world, the command
  buffer, the frame number, and the times). The loop allocates that context
  once in native memory and refreshes it at each phase.
- **Tests:**
  - **C# (JIT and NativeAOT):** order, ties, every build error, phase
    edits, the default schedule, replacing an engine system, fixed-tick
    steps, alpha, the cap and clamp (on a stepped clock), sync points at
    every phase and step, a throwing system that keeps running, disabled
    systems, `Start`/`Stop` order, and C++ and C# systems sorted together,
    where a C++ system's recorded entity is visible in the next phase. Also
    allocation-free frames with and without a world.
  - **Native:** a registry test, under the sanitizers too.
  - **Under NativeAOT,** the latency recorder's no-garbage test now
    measures inside the loop (frames 10 to 1010). Reading the thread's
    allocation counter right after creating the recorder (megabytes of
    arrays) picked up a few stray KB in the full suite. A separate
    1000-frame run showed they weren't the loop's.

## As built (M3 step 8b)

Settled with the project owner in 8b: a `[System]` class can't override
`Name`, the phase constants live in a `Phases` class, the generated code
implements an interface of its own, and the generator builds against
Roslyn 4.14.

- **The attribute** (`Crucible.Loop.SystemAttribute`): the phase is its
  constructor argument, so the compiler requires it:
  `[System(Phases.Update, After = [typeof(MoveSystem)], BeforeNames = ["crucible.probe.Count"])]`.
  `Before` and `After` take types; `BeforeNames` and `AfterNames` take
  names, for C++ systems and systems that rename themselves. This differs
  from decision 5's sketch (`Phase =` and mixed lists): one array type per
  property keeps each one checkable.
- **Names stay type names.** A `typeof` constraint can only become a name
  at compile time, and `GameSystem.Name` is virtual. So a `[System]` class,
  and any base class it has below `GameSystem`, can't override `Name`, and
  a `typeof` constraint can't name a type that does. Hand-registered
  systems can still rename themselves; they're named by string.
- **`Phases`** holds the default phase names as constants, so a typo in one
  fails to compile; custom phases are plain strings.
  `ScheduleBuilder.FixedTick` is now `Phases.FixedTick`.
- **The hook:** the generated `Crucible.Generated.SystemRegistration`
  (internal, so assemblies never clash) implements `ISystemRegistration`,
  and `[assembly: SystemRegistration(typeof(...))]` names it.
  `GameLoader` creates it when loading a game, and
  `LoadedGame.RegisterSystems(builder)` calls it. AOT code calls the class
  directly; the generated bootstrap waits for games to be linked into the
  AOT launcher (docs/open-items.md). After a reload, the schedule is built
  again from the new version, with new system objects (also in open items).
- **The generator** (`tools/Crucible.Generators`, netstandard2.0) is an
  incremental generator. `ForAttributeWithMetadataName` finds the marked
  classes; each becomes a record of strings and its errors, which compare
  by value so Roslyn can cache them; one output stage reports the errors
  and writes one file, sorted by name. Only valid classes get an
  `AddSystem` call, so a broken class gives its own errors and nothing
  else.
- **Compile errors** (IDs are placeholders): `CRU0001` not a `GameSystem`;
  `CRU0002` abstract or generic; `CRU0003` no public or internal
  parameterless constructor; `CRU0004` unreachable from generated code
  (private, protected, or file-local); `CRU0005` overrides `Name`; `CRU0006`
  an empty phase, or `FixedTick` itself; `CRU0007` a bad constraint (not a
  system, abstract or generic, renamed, or an empty name). Whether a phase
  exists is still checked by `Build`: phases are edited at runtime.
- **Build details:** the generator's project overrides `PublishAot` with
  `TreatAsLocalProperty`, because an AOT publish sets it on the command
  line for every project in the build, and it doesn't apply to
  netstandard2.0. RS2008 (release notes for analyzer packages) is off: the
  generator isn't published as a package. `Microsoft.CodeAnalysis.CSharp`
  4.14.0 loads in any compiler from the .NET 9 SDK and Visual Studio 17.14
  up.
- **Tests:**
  - `Crucible.Generators.Tests` (JIT only, since it runs the compiler):
    the generated calls for top-level, nested, and cross-assembly
    constraints, quoting, and order; no output without systems; every
    error, with its file and line; and that an unrelated edit reuses every
    cached stage.
  - `Crucible.Engine.Tests` (JIT and NativeAOT): `[System]` classes,
    registered through the generated class, sorted with the engine's
    systems and a hand-written one; the assembly attribute.
  - Hot reload: each test game version registers its own systems through
    the loader, and still unloads.
