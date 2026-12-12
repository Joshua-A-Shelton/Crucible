# Game code

A game is C# in the project's `Code/` folder. Crucible is built around an
entity component system:
- **entities** are IDs;
- **components** are plain structs of data attached to them;
- **systems** are classes that run every frame over the entities with the
  components they care about.

You write `.cs` files and nothing else: no project file, no registration
code. Source generators find your components and systems
([Source generators](../learning/source-generators.md)).

## Components

```csharp
using Crucible.Ecs;
using Crucible.Serialization;

/// <summary>Walks back and forth.</summary>
[Component, Serialized]
public partial struct Patroller
{
    [Range(0, 10), Tooltip("Meters a second.")]
    public float Speed;

    public float Distance;

    public Patroller()
    {
        Speed = 1.5f;
        Distance = 6;
    }
}
```

- **`[Component]`** makes it a component. It must be a `partial struct` of
  plain data, with no references to managed objects.
- **`[Serialized]`** generates the code that saves it in scenes and
  prefabs. `[NotSerialized]` leaves a field out ([Generated
  serializers](../learning/generated-serializers.md)).
- **The constructor** sets the defaults a new component starts with.
- **The `<summary>`** and attributes such as `[Range]` and `[Tooltip]`
  become the Inspector's tooltips and sliders ([Editor field
  hints](../learning/editor-field-hints.md)).
- **`Entity` fields** refer to other entities. They survive saving, loading
  and prefab copies ([Scenes](../learning/scenes.md)).

## Systems

```csharp
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Scenes;

[System(Phases.Update)]
public sealed class PatrolSystem : GameSystem
{
    private Query? _patrols;

    public override void Start(FrameContext context) =>
        _patrols = context.World.CreateQuery([Components.Of<Patroller>(), Components.Of<LocalTransform>()]);

    public override void Run(FrameContext context)
    {
        var job = new Move { Seconds = (float)context.DeltaSeconds };
        _patrols?.ForEachChunk(ref job);
    }

    public override void Stop(FrameContext context) => _patrols?.Dispose();

    private struct Move : IChunkJob
    {
        public float Seconds;

        public readonly void Execute(in ChunkView chunk)
        {
            ReadOnlySpan<Patroller> patrols = chunk.Read<Patroller>();
            Span<LocalTransform> transforms = chunk.Write<LocalTransform>();
            for (int i = 0; i < chunk.Count; i++)
            {
                transforms[i].Position.X += patrols[i].Speed * Seconds;
            }
        }
    }
}
```

- **`[System(phase)]`** places the system in the frame. `Before` and `After`
  order it against other systems in the same phase.
- **`Start`** runs once when the game starts, `Run` every frame, and `Stop`
  when it ends. Release what you made in `Start`.
- **A query** finds every entity with the components you name, stored
  together in chunks. `ForEachChunk` hands each chunk to your job as
  spans, which is the fast way through many entities.
  `ParallelForEachChunk` spreads chunks over threads.
- **`LocalTransform`** is an entity's place relative to its parent:
  `Position`, `Rotation` and `Scale`, left-handed with Y up, in meters.
  2D entities use `Transform2D` ([Transforms and
  cameras](../learning/transforms-and-cameras.md)).
- **For one entity at a time,** use `World`: `Read<T>`, `Get<T>` (a `ref` to
  change in place), `Set`, `Has`, `Add` and `Remove`.

## The frame

Phases run in this order every frame ([Subsystem
contracts](../learning/subsystem-contracts.md)):

| Phase | For |
|---|---|
| `BeginFrame`, `Input` | The engine's: pacing and reading devices |
| `FixedTick`: `PrePhysics`, `Physics`, `PostPhysics` | Fixed-rate gameplay and physics. Runs zero or more times a frame ([Fixed-step physics](../learning/fixed-step-physics.md)) |
| `Update` | Most gameplay |
| `Animation` | Poses, state machines and IK |
| `LateUpdate` | What follows animation: cameras, attachments |
| `RenderPrepare`, `RenderSubmit`, `EndFrame` | The engine's: drawing |

`FrameContext` carries what a system needs:
- `World`;
- `DeltaSeconds`, and `FixedStepSeconds` in the fixed phases;
- `Commands`;
- `Services`;
- `QuitRequested`, set it to end the game.

Multiply by `DeltaSeconds` so movement doesn't depend on the frame rate
([Frame-rate independence](../learning/frame-rate-independence.md)).

## Creating and destroying entities

Creating, destroying, adding and removing components while a query is
running would move entities out from under it. So during a phase you
record those changes, and they're applied at the phase's end:

```csharp
CommandBuffer commands = context.Commands;
Entity spark = commands.RecordCreate([Components.Of<LocalTransform>(), Components.Of<Spark>()]);
commands.RecordSet(spark, new Spark { Life = 0.5f });
commands.RecordDestroy(oldSpark);
```

`Prefab.Instantiate` places a prefab, as the editor does when you drag one in.

## Services

Plain C# objects that aren't per-entity, such as game rules, score and
flow, are services: mark the class `[Service]` and find it with
`context.Services.Get<T>()`. Use them for state that has no place on an entity.

## Messages and logging

- **`Log.Info`** writes to the editor's Log panel, and to the console in a
  standalone game.
- **Warnings from the engine's native code** reach the same Log, so a
  problem such as a collider whose model has no collision data is never
  only printed to a terminal ([Engine
  messages](../learning/engine-messages.md)).
- **Collisions, triggers and animation events** are read with calls, not
  messages: see [Physics](physics.md) and [Animation](animation.md).

## Reloading

Save a `.cs` file while the editor is open and the game is rebuilt and
reloaded, keeping the world's data. Two things break unloading the old
code:
- static fields holding onto objects;
- event handlers left subscribed.

If the old code can't be let go, the Log says so ([Play mode and
reloading](../learning/play-mode-and-reloading.md)).

## Pausing

The editor's Pause stops the game's simulation phases but keeps its
drawing phases running, so HUDs and debug lines stay on screen. Time
doesn't jump when it resumes ([Pausing a
game](../learning/pausing-a-game.md)).

## Native code

Hot paths can be written in C++ as a native module beside the C#
([Native modules](../learning/native-modules.md)).
