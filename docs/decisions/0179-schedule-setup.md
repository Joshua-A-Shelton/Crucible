# 0179 — A game's schedule setup

**Status:** Accepted (2026-12-17), the owner's choices; names settled
(docs/naming.md). Settles ADR 0036's default phase names.

## Context

ADR 0013 lets games and plugins insert, replace, and remove phases, and
ADR 0036 lets a game change the fixed tick's rate and step cap.
`ScheduleBuilder` does all of it, but a game's only way in was its
generated `ISystemRegistration`, which only adds its `[System]` classes
(found writing the manual, 2026-12-12; docs/open-items.md). So a game ran
the default phases at 60 Hz with at most 4 steps. A turn-based game, or
one wanting a 30 Hz simulation, had no way to say so.

Two more things stood in the way:

- **The editor's Play didn't run the game's schedule as the game would.**
  Each default phase of the editor's own frame runs that phase's game
  systems, by name (ADR 0072), and the fixed tick was the editor's, at
  60 Hz. A game's own phase would never run in Play, and its tick rate
  would be ignored.
- **C++ systems couldn't be replaced or removed.** They join the schedule
  in `Build`, from the native registry (ADR 0036), so `ReplaceSystem` and
  `RemoveSystem` didn't find them.

## Decision

Decided with the owner (2026-12-17):

1. **A marked class.** `[ScheduleSetup]` on a class implementing
   `IScheduleSetup`, whose `Configure(ScheduleBuilder builder)` gets the
   builder. Like `[System]` and `[Service]`, the source generator finds
   it, so it needs no reflection and works the same under JIT, hot
   reload, and NativeAOT. The class needs a public or internal
   parameterless constructor.
2. **After every system is in.** The generated registration calls it
   once every assembly's systems are in the builder: each plugin's setup
   in the order they load, then the game's last. So the game's sees, and
   can change, the engine's, plugins', and its own systems.
3. **One per assembly.** Plugins may have one too. Two in one assembly
   are both compile errors (`CRU0008`), and neither runs. So are a
   class that doesn't implement `IScheduleSetup`, is abstract or generic,
   has no parameterless constructor, or can't be reached from generated
   code.
4. **The default phase names are final:** BeginFrame, Input, FixedTick
   (PrePhysics, Physics, PostPhysics), Update, Animation, LateUpdate,
   RenderPrepare, RenderSubmit, EndFrame. A setup names them, which makes
   them public in practice.
5. **The editor's Play honors it.** Play runs the game's fixed tick at
   the game's rate and step cap, and the game's own phases where they
   would run in the game, each with its own sync point. The engine's
   systems in Play are the editor's, as they were. A setup replacing or
   removing one of the engine's systems changes only the packaged game,
   as a loop driver does (ADR 0076).

## How it works

- **The generator** adds a `ConfigureSchedule(builder)` to the assembly's
  generated `SystemRegistration`, calling the setup through
  `IScheduleSetup`, so an explicit implementation works.
  `ISystemRegistration.ConfigureSchedule` has an empty default body, so a
  hand-written registration doesn't need one. An assembly with a setup
  and no systems still gets the class. `LoadedGame.RegisterSystems` calls
  every assembly's `Register`, then every assembly's `ConfigureSchedule`.
- **C++ systems, replaced or removed by name.** The builder records the
  change, and applies it when `Build` adds the native registry's systems.
  A name that's neither a C# system nor a registered C++ one still
  throws.
- **Removing a system no longer breaks the systems ordered around it.**
  Other systems' constraints naming a removed system are ignored, as
  they already were for a C++ system a schedule leaves out (ADR 0079).
  Otherwise, removing a plugin's system that another orders against
  would fail `Build`.
- **The editor's own frame has no fixed tick.** The editor's own
  `[ScheduleSetup]` removes the group: none of its systems need one.
  Its ticks would also use up the game's per-tick input presses (ADR
  0141) before the game's own ticks ran.
- **Play runs the game's schedule.** It's built as before, from the
  default phases, with the editor's builder ignoring replaced or removed
  engine systems it doesn't have. Then each of the editor's phases is
  given the game's phases it runs (`PlayParts.Of`):
  - the game's phase of that name;
  - the game's own phases after it, in order;
  - phases before the first default one run at the start of BeginFrame.
  - The fixed-tick group runs at the start of the default phase after
    it, Update by default. That is where the editor's own group was, after
    the input actions have the frame's input.
  - A default phase the game moved out of order runs as one of its own.
  Every phase but an editor phase's last ends with its own sync point.
  The last one's sync is the editor phase's.
- **The fixed tick in Play** keeps its own clock, at the game's rate and
  up to its cap, as `FrameLoop` does. Each tick is bracketed for the
  input actions' presses (ADR 0141). While the game's systems run, the
  context's fixed step, steps, and alpha are the game's, the native
  context included. Step runs exactly one of the game's ticks (ADR 0088).

## Consequences

- A game's frame is now its own: phases inserted, removed, and replaced,
  the tick rate and cap, and any system replaced or removed, C++ ones
  included.
- In Play, the frame's delta is still capped by the editor's frame (about
  67 ms). At a slower game tick with a higher cap, a long hitch in Play
  drops time the packaged game would have caught up.
- In Play, a setup's changes to the engine's own systems don't apply (5).
- Tests:
  - `Crucible.Generators.Tests`: the generated call, with an explicit
    implementation and no systems; each misuse; two setups.
  - `Crucible.Engine.Tests` (JIT and NativeAOT): the test assembly's own
    setup changes the tick, the cap, and the phases, and removes a system
    that another orders against. C++ systems are replaced and removed by
    name.
  - `Crucible.Editor.Tests`: `PlayParts`, for the default frame, a game's
    own phases, and a moved fixed tick and default phase.
  - `launcher.jit.play-toolbar`: a setup added to the Walker's copy
    (30 Hz, a phase after Update with a system in it). Play's first tick
    and Step are each a thirtieth of a second, and the phase runs once
    per step.
