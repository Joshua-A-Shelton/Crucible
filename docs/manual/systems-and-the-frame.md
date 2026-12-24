# 3. Systems and the frame

A **system** is code that runs once a frame, in a phase. Systems are
where a game's behaviour lives: they query entities (chapter 2) and
change their components. This chapter covers writing systems in C# and
C++, how they're ordered, the fixed tick, services for state that isn't
about entities, the job system, and replacing the loop itself.

## 3.1 Everything in a frame is a system

The frame is a list of phases (chapter 1, §1.6), and a phase is an
ordered list of systems followed by a sync point. There's nothing else
in the frame: even the engine's own work is systems. The pacing wait is
`PacingSystem` in `BeginFrame`; reading input is `InputSystem` in
`Input`; drawing and presenting is `RenderSystem` in `RenderSubmit`;
physics, audio, and animation are systems too. So a game can put its own
systems exactly where it needs them relative to the engine's, and
replace an engine system by name.

Phases with no systems cost nothing.

## 3.2 Writing a system in C#

```csharp
using Crucible.Ecs;
using Crucible.Loop;

[System(Phases.Update)]
public sealed class RegenerationSystem : GameSystem
{
    private Query? _living;

    public override void Start(FrameContext context) =>
        _living = context.World.CreateQuery([Components.Of<Health>()]);

    public override void Run(FrameContext context)
    {
        Heal job = new() { Seconds = (float)context.DeltaSeconds };
        _living?.ForEachChunk(ref job);
    }

    public override void Stop(FrameContext context)
    {
        _living?.Dispose();
        _living = null;
    }

    private struct Heal : IChunkJob
    {
        public float Seconds;

        public readonly void Execute(in ChunkView chunk)
        {
            Span<Health> health = chunk.Write<Health>();
            for (int i = 0; i < health.Length; ++i)
            {
                health[i].Current = MathF.Min(health[i].Max, health[i].Current + health[i].PerSecond * Seconds);
            }
        }
    }
}
```

The rules for a system class, all checked when compiling (a mistake is a
compile error, not a runtime surprise):

- It derives from `GameSystem`, is concrete and not generic.
- It has a public parameterless constructor: the generated registration
  makes it with `new T()`.
- It keeps the default `Name`, its full type name, so other systems'
  `typeof` constraints always match it.

Its life:

| Method | Called |
|---|---|
| `Start(context)` | Once, before its first `Run`: when the game starts, or when Play starts in the editor, or after a hot reload. Make queries and read settings here. |
| `Run(context)` | Every frame (or every fixed step, in a fixed phase), while `Enabled` is true |
| `Stop(context)` | Once, when the game ends, Play stops, or before a hot reload. Dispose queries here. |

Set `Enabled = false` to skip a system without removing it; the editor
uses the same flag. `LastRunTicks` holds how long its last run took, and
`ExceptionCount` how many times it has thrown; the editor shows both.

### How systems are found

Crucible's source generator turns every `[System]` class in an assembly
into one line of a generated registration (`builder.AddSystem(phase, new
T(), …)`), and marks the assembly with an attribute pointing at it. The
game loader finds that attribute and calls the registration. No
reflection is involved, so it works the same under JIT, hot reload, and
NativeAOT, where an AOT game's generated startup code calls each
registration directly. Plugins' systems are registered before the
game's, in the order the plugins load.

### When a system throws

A C# system that throws an exception is caught at its own boundary: the
exception is reported in the Log with the system's name, its
`ExceptionCount` goes up, and the frame carries on with the next system.
It runs again next frame, so it recovers on its own once the cause is
gone, as in Unity. A `try` costs nothing when nothing is thrown, so this
protection is free. Exceptions from a system's parallel jobs reach it
the same way: they're rethrown on the thread that started the jobs.

The engine's own systems follow a stricter rule: they never throw, and
report failure through `context.Fail(status, system)`, which stops the
loop. That's for failures a game can't continue past, such as a lost
graphics device.

## 3.3 Ordering

Within a phase, systems run in an order resolved once, when the schedule
is built:

```csharp
[System(Phases.Update, After = [typeof(MovementSystem)], Before = [typeof(CameraFollowSystem)])]
public sealed class CollisionResponseSystem : GameSystem { … }

[System(Phases.Update, AfterNames = ["Diorama.Bob"])]   // a C++ system, by name
public sealed class LampFlickerSystem : GameSystem { … }
```

- `Before` and `After` name systems by type, so a typo is a compile
  error.
- `BeforeNames` and `AfterNames` name them by string, for C++ systems
  (which have no C# type) and checked when the schedule is built. A name
  that matches no system fails the build of the schedule with an error
  naming it, rather than being silently ignored.
- Systems without constraints between them are ordered by name,
  compared ordinally. So the order never depends on which assembly loaded
  first or the order of files, and the same code always runs in the same
  order.

Once built, the schedule is fixed: the loop runs flat arrays of systems,
with no sorting, lookups, or allocations per frame.

Constraints only order systems within one phase. To run before or after
a whole stage of the frame, pick the phase.

## 3.4 The frame context

Every system method gets the `FrameContext`, the frame's shared state:

| Member | What it is |
|---|---|
| `World` | The main world |
| `Commands` | The main world's command buffer (chapter 2, §2.6) |
| `CommandsFor(world)`, `AddWorld(world)`, `RemoveWorld(world)` | Command buffers for other worlds, applied at the same sync points |
| `DeltaSeconds` | Seconds since the last frame, capped (§3.5) |
| `FixedStepSeconds` | The fixed tick's step (1/60 s by default) |
| `FixedAlpha` | How far this frame is between the last two fixed ticks, 0 to 1 |
| `FixedSteps` | How many fixed steps ran this frame |
| `FrameNumber`, `FrameStartNs` | The frame's number, and when it started (nanoseconds) |
| `LastRunVersion` | The world's version at this system's previous run (chapter 2, §2.8) |
| `Services` | The game's services (§3.6) |
| `GameArguments` | The `--game-arg key=value` options |
| `Events`, `PolledText` | This frame's input events and typed text |
| `Window`, `Surface` | The main window and what it's drawn into |
| `Schedule` | The schedule being run |
| `QuitRequested` | Set it to end the game after this frame |
| `Fail(status, system)`, `Failure`, `FailedSystem` | Stopping the loop on an unrecoverable failure |

## 3.5 Fixed tick and variable rate

Most phases run once a frame, at whatever rate frames come. The
`FixedTick` group (`PrePhysics`, `Physics`, `PostPhysics`) runs **0 or
more times a frame**, a fixed amount of time each, so physics stays
stable and repeatable whatever the frame rate.

How it works each frame:

1. The time since the last frame is added to an **accumulator**.
2. The fixed phases run once for every whole step in the accumulator,
   and the step's time is taken off each time.
3. Whatever is left over, as a fraction of a step, is `FixedAlpha`:
   how far between the last tick and the next this frame falls. Physics
   uses it to interpolate bodies' drawn positions between their last two
   ticks.

The defaults are **60 steps a second**, and **at most 4 steps per
frame**. If a frame takes so long that more than 4 steps are owed (a
hitch, a breakpoint, loading), the extra time is **dropped**: the game
slows down for a moment instead of trying to catch up. Catching up would
make the next frame slower still, which owes more steps, and the game
would spiral. For the same reason `DeltaSeconds` is capped at 4 steps'
worth (about 67 ms at 60 Hz).

Each fixed step ends with its own sync point, so a structural change
recorded in `Physics` is applied before `PostPhysics` runs.

Which phase to use:

| Work | Phase |
|---|---|
| Reacting to input, moving the player and camera | `Update` (every frame, from the latest input; never waits for a tick) |
| Forces, impulses, anything physics must see every step | `PrePhysics` |
| Reading contacts and physics results | `PostPhysics` |
| Gameplay that only needs the latest state | `Update` |
| Following something animation moved | `LateUpdate` |
| Gathering what's drawn (custom rendering) | `RenderPrepare` |

### Changing the phases and the tick rate

A game changes its frame with a **schedule setup**: a class marked
`[ScheduleSetup]` implementing `IScheduleSetup`, which gets the
schedule's builder (`ScheduleBuilder`) once every system is in it.

```csharp
[ScheduleSetup]
public sealed class GameFrame : IScheduleSetup
{
    public void Configure(ScheduleBuilder builder)
    {
        builder.FixedTickRate = 30;   // ticks a second
        builder.MaxFixedSteps = 8;    // the most a frame runs
        builder.InsertPhaseAfter(Phases.Update, "Turns");
        builder.RemoveSystem("Physics2D.Step");
    }
}

[System("Turns")]
public sealed class TakeTurns : GameSystem { … }
```

What the builder can do:

| Call | What it does |
|---|---|
| `FixedTickRate`, `MaxFixedSteps` | The fixed tick's rate and step cap (60 and 4 by default) |
| `InsertPhaseBefore`, `InsertPhaseAfter` | A new phase, in the frame or in the fixed-tick group; its systems name it in `[System("…")]` |
| `AddFixedPhase` | A new sub-phase at the end of the fixed-tick group |
| `RemovePhase` | Takes a phase out; systems still placed in it fail the build |
| `ReplaceSystem`, `RemoveSystem` | An engine's, a plugin's, or the game's system, by name; C++ systems by the name they registered (`"Physics2D.Step"`) |

How it runs:

- **After every system is added**: the engine's, then each plugin's, then
  the game's. Plugins may have a setup too; theirs run in the order they
  load, and the game's runs last, so it has the final word.
- **One per assembly.** Two are a compile error (`CRU0008`), as is a class
  that doesn't implement `IScheduleSetup` or has no parameterless
  constructor.
- **Removing a system** leaves the systems ordered around it working:
  their constraints naming it are ignored.
- **Problems are reported at startup.** A phase that doesn't exist,
  or one inserted twice, throws as soon as the setup names it. Systems
  left in a removed phase are reported when the schedule is built,
  together with every other problem (§3.3).
- **The editor's Play honors it** (§3.10): the game's tick rate and cap,
  and its own phases, where they'd run in the game. The engine's systems
  in Play are the editor's, so replacing or removing one of them only
  changes the packaged game.

## 3.6 Services: state that isn't about entities

Game rules, bookkeeping, and flow (a quest log, an inventory, turn
order) don't belong on entities (chapter 1, §1.7). They go in
**services**: plain C# classes, one per type, that systems find by type.

```csharp
[Service, Serialized]
public sealed partial class QuestLog
{
    public List<string> Completed { get; set; } = [];

    public bool IsDone(string quest) => Completed.Contains(quest);
}

[System(Phases.Update)]
public sealed class QuestSystem : GameSystem
{
    public override void Run(FrameContext context)
    {
        QuestLog quests = context.Services.Get<QuestLog>();
        …
    }
}
```

- `[Service]` makes the generated registration create one with its
  parameterless constructor when the game starts.
- `Get<T>()` costs a bounds check and a cast: each service type gets a
  fixed index into an array the first time it's used, so there's no
  dictionary lookup and no allocation. `TryGet<T>(out …)` for one that
  may not be there. `Add(service)` adds or replaces one by hand.
- A service that is also `[Serialized]` is saved with the game's state
  (chapter 4). The rest are rebuilt fresh.

## 3.7 Writing a system in C++

A project or plugin's native module (chapter 6) can register C++ systems,
which run in the same schedule, sorted with the C# ones:

```cpp
#include <crucible/Module.h>
#include <crucible/Systems.h>

namespace {

void bob(const crucible::loop::SystemContext& context, void* userData)
{
    // context.world, context.commands, context.deltaSeconds,
    // context.fixedStepSeconds, context.fixedAlpha, context.lastRunVersion
    …
}

}

CRUCIBLE_MODULE_EXPORT bool crucibleModuleStart()
{
    crucible::linkEngineComponents();
    crucible::ecs::registerComponent<diorama::Bob>("Diorama.Bob");
    crucible::loop::registerSystem({.name = "Diorama.Bob", .phase = "Update", .function = bob});
    return true;
}
```

`registerSystem` takes a name, a phase, the function, user data passed
back to it, and before/after names. The registry is read by the C#
schedule builder, which sorts the C++ systems with the C# ones and calls
each through an unmanaged function pointer: there's no wrapper object
and no marshalling per call. `registerDefaultSystem` registers one only
if nothing of that name is registered yet, which is how a replacement
registered first keeps an engine default out. `unregisterSystem(name)`
removes one. A system's `stop` function, if it has one, runs once as the
game ends or the editor's Play stops, as a C# system's `Stop` does.

C++ systems see the same `SystemContext` numbers as C#'s `FrameContext`.

## 3.8 The job system

Systems run one after another on the main thread. To use more cores, a
system splits its own work into **jobs** on the job system:
`ParallelForEachChunk` (chapter 2, §2.5) is the usual way from C#.

How it works:

- **One job system for everything**, native, with a fixed set of worker
  threads, about one per core with room left for the main thread
  (`--workers N` overrides it). C++ uses it directly; third-party
  libraries are plugged into it rather than starting threads of their
  own, so the engine never has more busy threads than cores.
- **Work-stealing:** each worker has its own queue and takes work from
  others when it runs out. A thread waiting for jobs, the main thread
  included, runs other jobs while it waits instead of sleeping.
- **Two priorities:** frame jobs always run before background jobs
  (such as asset loading), so background work never delays a frame.
- **C# jobs go through the engine's dispatcher**: a worker calls the
  engine's C# trampoline with a job ID, and the engine calls the game's
  code. Native code never holds a pointer into game code, which keeps hot
  reload safe (chapter 1, §1.5).
- **Audio is the exception:** mixing runs on its own real-time thread,
  because audio deadlines can't wait behind frame jobs.

.NET's own thread pool is kept small, for `async` file and network work,
never for frame work.

Systems don't yet run in parallel with each other automatically; that's
deferred until there's a game that needs it.

## 3.9 Replacing the loop

The engine's loop (`FrameLoop`) runs the schedule frame after frame until
a system asks to quit or fails. A game that needs a different loop, for
example to record rendering on another thread for throughput at the cost
of a frame of latency, names its own:

```csharp
[assembly: Crucible.Loop.LoopDriver(typeof(MyGame.PipelinedLoop))]

public sealed class PipelinedLoop(Schedule schedule) : ILoopDriver { … }
```

The class implements `ILoopDriver` and has a public constructor taking
the `Schedule`. This is an escape hatch, not a common need. The editor's
Play runs the game's systems in the editor's own loop, not the game's
driver; a custom loop only runs in the standalone game.

## 3.10 In the editor

The editor has its own schedule for its panels. When you press Play, it
builds a schedule of the game's systems (with the engine's gameplay
systems: physics, audio, native modules') and runs it on the scene, then
stops them and restores the scene when Play ends. The game's schedule
setup applies (§3.5): Play ticks at the game's rate and runs its own
phases. The engine's systems are the editor's: replacing or removing one
of them changes only the packaged game. Step runs one of the game's
ticks. After a hot reload,
systems are new objects made from the rebuilt code, so values in the old
ones' fields are gone: keep state that must survive a reload in
components or services, which are saved and restored around it.
