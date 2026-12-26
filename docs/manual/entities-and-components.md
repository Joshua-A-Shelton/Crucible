# 2. Entities and components

Everything in a Crucible scene is an **entity** with **components** on
it. This chapter explains what those are, how they're stored, how to
declare your own (in C# or C++), and how to read and change them from
code. Systems, the code that runs every frame, are chapter 3.

## 2.1 Entities

An entity is only an ID: a 64-bit `Entity` value. It has no behaviour
and no data of its own. Everything about it lives in its components.

The ID packs two numbers:

- the low 32 bits are the entity's **index**, a slot in the world's
  entity table;
- the high 32 bits are its **generation**, which goes up each time the
  slot is reused.

When an entity is destroyed, its index goes back to be reused, but with
the next generation. An old ID kept somewhere (in a component, say) then
no longer matches, so `world.IsAlive(entity)` returns false for it,
rather than silently pointing at whatever entity reused the slot.
`Entity.Null` (the value 0) is never a live entity.

Entities live in a **`World`**. The game has one main world, which every
system reaches through `context.World` (chapter 3). The editor and tools
make extra worlds of their own (a prefab being edited, a preview), and
code may make its own with `new World()` and `Dispose()` it after.

```csharp
World world = context.World;
Entity crate = world.CreateEntity(Components.Of<LocalTransform>(), Components.Of<MeshInstance>());
bool alive = world.IsAlive(crate);   // true
world.Destroy(crate);                // destroys its children too (§2.7)
```

## 2.2 Components

A component is a piece of plain data: a C# `struct` or `class`, or a C++
`struct`. An entity has at most one of each component type.

Each component type is registered with the world's type table at
runtime, which gives it a `ComponentId`. Code passes those IDs to the
world, and asks for them with `Components.Of<T>()`:

```csharp
ComponentId transform = Components.Of<LocalTransform>();
if (world.Has(entity, transform)) { ... }
```

Registration happens at runtime, rather than being fixed when the engine
is compiled, because components come from many places: the engine's C++
and C#, plugins, and the game, which is loaded and reloaded while the
editor runs. A rebuilt game can even change a component's fields (§2.9).

### Declaring a component in C#

Mark a type with `[Component]`. Crucible's source generator finds every
such type in an assembly and writes the code that registers it, so you
never list them by hand.

```csharp
using Crucible.Ecs;
using Crucible.Serialization;

namespace MyGame;

/// <summary>Hurts whatever touches it.</summary>
[Component, Serialized]
public partial struct Hazard
{
    [Range(0, 100), Tooltip("Damage per second.")]
    public float DamagePerSecond;

    public Hazard()
    {
        DamagePerSecond = 10;   // what a new Hazard starts with
    }
}
```

- **`[Serialized]`** makes it saved in scenes and prefabs, and so shown
  in the editor's Add Component list and Inspector. Without it, the
  component exists only at runtime: code can add it, but scenes don't
  store it and the editor doesn't offer it. The type must be `partial`
  because the serializer generator adds the code that reads and writes
  it (chapter 4).
- **The parameterless constructor sets the defaults.** When the editor
  adds the component, it reads an empty value, and reading starts from
  `new Hazard()`. A component whose all-zero value makes no sense (a
  camera with no field of view, a body on no physics layer) needs one.
- The **attributes on fields** shape how the Inspector shows them (§2.4).
- Two attributes from `System.ComponentModel` describe it in Add
  Component: `[Category("Combat")]` groups it (otherwise it's under its
  assembly's name), and `[Description("…")]` is the line shown under its
  name. `[ComponentIcon("flame")]` (from `Crucible.Scenes`) picks its
  icon, by the name of a [Lucide](https://lucide.dev) icon.

### Storage kinds

How a component is stored follows from its type; you don't choose it
except for the sparse option.

| Kind | Declared as | Stored | Use for |
|---|---|---|---|
| **Blittable** | a `struct` of plain values only (numbers, `bool`, vectors, `Entity`, `AssetId`, fixed-size arrays) | in chunks, in native memory (§2.3) | almost everything: it's the fastest kind, and C++ can read it |
| **Sparse** | a blittable struct with `[Component(Sparse = true)]` | in a sparse set beside the chunks | components added and removed very often, such as a one-frame "was hit" marker |
| **Tag** | an empty `struct` | only as membership: no bytes per entity | marking entities: `Saved`, `Player` |
| **Managed** | a `class`, or a `struct` holding references (`string`, `List<T>`, arrays, other classes) | in a C# pool per type; the chunk holds an index into it | data that needs references: names, lists, dictionaries |

Why not make everything managed and simple? Blittable components sit in
native memory that C++ systems read directly, and that C# reads as spans
without copying. A managed component is invisible to C++ and costs a
pool lookup to reach. Crucible allows managed components because some
data needs references, but you only pay for them where you use them: a
type that's never used costs nothing.

Why sparse sets for components that come and go? Adding or removing a
chunked component moves the entity's whole row to another chunk (§2.3).
Doing that every frame for a short-lived marker is wasteful; a sparse
set just adds or removes one entry.

## 2.3 How the data is laid out: archetypes and chunks

The set of component types an entity has is its **archetype**. Every
entity with exactly `LocalTransform`, `MeshInstance`, and `RigidBody`
shares one archetype; add a `Hazard` to one of them and it moves to the
archetype `LocalTransform + MeshInstance + RigidBody + Hazard`.

Each archetype stores its entities in **chunks** of 16 KB. A chunk is
laid out by column: all the entities' `LocalTransform` values one after
another, then all their `MeshInstance` values, and so on, plus a column
of the entity IDs themselves.

```
Archetype: LocalTransform + MeshInstance + RigidBody
 chunk 0 ┌─ Entity ──────── e12  e40  e41  e77  …
         ├─ LocalTransform  ▢    ▢    ▢    ▢    …
         ├─ MeshInstance    ▢    ▢    ▢    ▢    …
         └─ RigidBody       ▢    ▢    ▢    ▢    …
 chunk 1 …
```

This is why the layout is fast: a system that moves things reads the
`LocalTransform` column front to back, which is exactly what CPU caches
and prefetchers are best at, and never touches the columns it doesn't
need. It's also what lets C# see a column as a `Span<T>` straight into
native memory.

The cost is structural changes: adding or removing a chunked component
(or creating or destroying an entity) moves rows between chunks. That's
why those changes are deferred while systems are iterating (§2.6).

Crucible's ECS is its own, written for this engine, using the design of
the open-source flecs library as its reference: flecs already supports
component types registered at runtime, which Crucible needs.

## 2.4 What the editor sees: field attributes

The Inspector draws a component's fields from metadata the generators
write, never by reflecting over the type at runtime (which NativeAOT
builds can't rely on). A vector's numbers are labelled by axis (X, Y,
Z, W), and a rotation's three angles X, Y, Z unless it's hinted as
yaw, pitch, and roll. These attributes shape it:

| C# attribute | C++ hint | Effect |
|---|---|---|
| `[Range(min, max)]` | `CRUCIBLE_HINT_RANGE(min, max)` | A slider beside the number, and the Inspector keeps typed values between the two. On a `SmallCurve`, its points' values are kept there. Code and scene files aren't limited by it |
| `[Limits(min, max)]` | `CRUCIBLE_HINT_LIMITS(min, max)` | The same bounds, without the slider: for bounds that only keep a value sensible (a mass, a distance), not a span to pick from |
| `[YawPitchRoll]` | `CRUCIBLE_HINT_YAW_PITCH_ROLL` | A `Quaternion`'s angles labelled P, Y, R (pitch, yaw, roll) instead of X, Y, Z, a tooltip saying which way each turns. Only for rotations in an entity's own space, where those names are true |
| `[Tooltip("…")]` | `CRUCIBLE_HINT_TOOLTIP("…")` | Shown on hover |
| `[Header("…")]` | `CRUCIBLE_HINT_HEADER("…")` | A heading above the field, grouping those after it |
| `[Section("…")]` | `CRUCIBLE_HINT_SECTION("…")` | A section that folds, holding the fields from this one to the next section. It starts closed; click its row to open it. On a component's own fields only |
| `[Label("…")]` | — | Replaces the shown name (normally the field's name spaced out: `FieldOfViewY` shows as "Field Of View Y") |
| `[Color]` | `CRUCIBLE_HINT_COLOR` | A `Vector3`/`Vector4` edited as a colour |
| `[Layers]` | `CRUCIBLE_HINT_LAYERS` | An integer edited as a set of layer checkboxes |
| `[SortingLayer]` | `CRUCIBLE_HINT_SORTING_LAYER` | A 2D sorting layer's name, picked from the project's list |
| `[AssetKind(".crsound")]` | `CRUCIBLE_HINT_ASSET(".crsound")` | An `AssetId` that only accepts those kinds of asset |
| `[Skinned]` | `CRUCIBLE_HINT_ASSET_SKINNED` | Only models with a skeleton |
| `[MaterialFor(MaterialUse.Sprite)]` | `CRUCIBLE_HINT_MATERIAL_FOR(Sprite)` | Only materials that work for a use: `Mesh`, `Sprite`, or `Particle` (a 3D material that blends and that particles can use). One whose shader has an error isn't listed until it's fixed |
| `[MeshOf("Model")]` | `CRUCIBLE_HINT_MESH_OF(model)` | An index picked from the meshes in another field's model |
| `[EntityWith(typeof(Camera))]` | `CRUCIBLE_HINT_ENTITY_WITH(Camera)` | An `Entity` field that only accepts entities with those components |
| `[BoneName]` | `CRUCIBLE_HINT_BONE` | A bone's name, picked from the entity's skeleton |
| `[AnimationWindowName]` | `CRUCIBLE_HINT_ANIMATION_WINDOW` | An animation window's name |
| `[ShownWhen("Kind", BodyKind.Dynamic)]` | `CRUCIBLE_HINT_SHOWN_WHEN(kind, Dynamic)` | Shown only while another field holds one of the values |
| `[Drawer("name")]` | — | Drawn by a custom field drawer an editor extension registered (chapter 8) |
| `[NotSerialized]` | — | Not saved, not shown |
| `[FormerlyNamed("Old")]` | `CRUCIBLE_FORMERLY_NAMED("Old")` | On a field (in C#, a type too): old scenes using the old name still load (chapter 4) |

On the component type itself:

| C# attribute | C++ hint | Effect |
|---|---|---|
| `[RequiresComponents(typeof(RigidBody))]` | `CRUCIBLE_HINT_REQUIRES(RigidBody)` | Adding it in the editor adds those too, in the same undo step; they can't be removed while it's there |
| `[HoldsField(typeof(RigidBody), "Kind", BodyKind.Kinematic)]` | `CRUCIBLE_HINT_HOLDS(RigidBody, kind, Kinematic)` | Sets another component's field when added, and locks it in the Inspector |
| `[ComponentIcon("name")]` | `CRUCIBLE_HINT_ICON(name)` | Its icon |

Required components are an editor rule: they keep authored entities
complete. Code that adds a component at runtime adds what it requires
itself.

## 2.5 Reading and writing components from code

The world gives direct access to one entity's components:

```csharp
// Blittable components: by reference, straight into the chunk.
ref LocalTransform t = ref world.Get<LocalTransform>(entity);
t.Position += new Vector3(0, 1, 0);

// Read-only: doesn't count as a change (§2.8).
ref readonly RigidBody body = ref world.Read<RigidBody>(entity);

// Set adds it if missing (a structural change), or overwrites it.
world.Set(entity, new Hazard { DamagePerSecond = 25 });

// Managed components.
world.SetManaged(entity, new EntityName { Value = "Crate" });
ref EntityName name = ref world.GetManaged<EntityName>(entity);

// Membership: add with its default (zeroed) value, remove, test.
world.Add(entity, Components.Of<Saved>());
world.Remove(entity, Components.Of<Hazard>());
bool hazardous = world.Has(entity, Components.Of<Hazard>());
```

A `ref` from `Get` points into the chunk. It stays valid only until the
next structural change to that entity's archetype, which can move the
row; don't keep it past one.

Per-entity access is right for a handful of entities. For many, use a
query.

### Queries

A query finds every chunk whose archetype has all of the required
components and none of the excluded ones, and lets you work on each
chunk's columns as spans:

```csharp
[System(Phases.Update)]
public sealed class HazardSystem : GameSystem
{
    private Query? _hazards;

    public override void Start(FrameContext context) =>
        _hazards = context.World.CreateQuery(
            [Components.Of<Hazard>(), Components.Of<LocalTransform>()],
            excluded: [Components.Of<Defused>()]);   // a tag of the game's own

    public override void Run(FrameContext context)
    {
        Pulse job = new() { Time = (float)context.DeltaSeconds };
        _hazards?.ForEachChunk(ref job);
    }

    public override void Stop(FrameContext context) => _hazards?.Dispose();

    private struct Pulse : IChunkJob
    {
        public float Time;

        public readonly void Execute(in ChunkView chunk)
        {
            ReadOnlySpan<Hazard> hazards = chunk.Read<Hazard>();
            Span<LocalTransform> transforms = chunk.Write<LocalTransform>();
            ReadOnlySpan<Entity> entities = chunk.Entities;
            for (int i = 0; i < chunk.Count; ++i)
            {
                transforms[i].Scale = Vector3.One * (1 + 0.01f * hazards[i].DamagePerSecond * Time);
            }
        }
    }
}
```

- **Make a query once** (in `Start`) and keep it; it remembers the
  archetypes that match, and new archetypes are matched as they appear.
  Dispose it in `Stop`.
- **The work is a struct implementing `IChunkJob`.** That's so the call
  costs nothing: `ForEachChunk<TJob>` is generic over the struct, so .NET
  compiles a copy specialized for your job, with no delegate, allocation,
  or virtual call per chunk.
- **`ParallelForEachChunk`** runs the same job on the job system's worker
  threads, chunks spread across them. The job must then be safe to run
  on several chunks at once: write only to the chunk it's given, and
  make no structural changes except through a command buffer.
- **`chunk.Read<T>()` vs `chunk.Write<T>()`**: asking to write a column
  marks it changed (§2.8); ask for read-only access when you only read.
- `chunk.Has(id)` tells whether this chunk's archetype has an optional
  component.

## 2.6 Structural changes during a frame: command buffers

Creating, destroying, adding, or removing (structural changes) move rows
between chunks. Doing that while a query is walking those chunks would
pull the data out from under it. So inside systems, structural changes
are **recorded** into a command buffer and applied later:

```csharp
CommandBuffer commands = context.Commands;   // the main world's
commands.RecordDestroy(enemy);
Entity spark = commands.RecordCreate(Components.Of<LocalTransform>(), Components.Of<Spark>());
commands.RecordSet(spark, new LocalTransform { Position = at, Rotation = Quaternion.Identity, Scale = Vector3.One });
commands.RecordSetParent(spark, parent);
```

The engine applies `context.Commands` at the **sync point that ends each
phase** (chapter 1, §1.6), so within a phase every system sees the same
entity layout, and the next phase sees the changes. `RecordCreate`
returns an `Entity` you can use in later recorded commands straight
away, before it's really created.

Direct calls (`world.Set`, `world.Destroy`) are fine outside iteration:
in `Start`, in services, in tools. A world you make yourself has no sync
point; use `world.CreateCommandBuffer()` and call `Apply()` yourself, or
register it with `context.AddWorld(world)` so the engine applies its
buffer at every sync point too.

## 2.7 Parents and children

Entities form a tree. A child has a `Parent` component holding its
parent's ID, stored in its chunk like any component, so queries can see
it; the parent's ordered list of children lives in side storage the ECS
keeps in step (the order is what the Hierarchy panel and UI layout show).

```csharp
world.SetParent(wheel, car);            // appended last
world.SetParent(wheel, car, index: 0);  // or placed first
Entity parent = world.ParentOf(wheel);
Span<Entity> children = stackalloc Entity[16];
int count = world.ChildrenOf(car, children);
```

- **Destroying an entity destroys its descendants**, as in every scene
  editor. To keep a child, reparent it first.
- **Transforms follow the tree.** `LocalTransform` (3D) and `Transform2D`
  are relative to the parent; the engine computes each entity's
  `WorldTransform` once a frame, visiting parents before children.
  `world.ComputeWorldTransform(entity)` computes one on demand.
- **Other relationships are entity IDs in your components**
  (`public Entity Target;`). The generation in the ID makes a stale one
  detectable with `IsAlive`. There are no relationship queries ("all
  entities targeting X") yet.

## 2.8 Knowing what changed

Every chunk column carries a **change version**: the world's version
number when that column was last asked for with write access. The
version moves on after every system runs: the engine notes the version
each system ran at (its `LastRunVersion`), then advances it, so anything
written afterwards (by later systems, at sync points, or by the editor
between frames) is newer than that system's last look. A system can then skip
chunks nobody wrote since it last ran:

```csharp
public readonly void Execute(in ChunkView chunk)
{
    if (!chunk.ChangedSince(Components.Of<Hazard>(), LastRun))
    {
        return;   // no Hazard in this chunk changed since we looked
    }
    ...
}
```

with `LastRun = context.LastRunVersion` (the version when this system
last ran) passed into the job. For one entity, `world.ChangedSince(entity,
id, version)`.

**Asking for write access counts as the change**, whether or not you
then write anything. Checking every value would cost more than the
version saves. That's the reason to use `Read<T>()` (and `world.Read`)
whenever you only read: otherwise you make everything look changed.

## 2.9 Components and hot reload

When the editor reloads rebuilt game code, a component's fields may have
changed. Crucible migrates every existing value by matching fields **by
name and type**:

- fields in both are copied;
- new fields start at zero;
- removed fields are dropped;
- a field whose type changed is reset, and the Log says so.

Managed pools migrate the same way. To rename a field without losing
values saved in scenes, mark it `[FormerlyNamed("OldName")]`; hot reload
itself only matches by name.

## 2.10 Components declared in C++

A project, or a plugin, can declare a component in C++ so that C++
systems can work on it at native speed. The binding generator (chapter 1,
§1.8) makes the C# side.

```cpp
// Native/Bob.h
#include <crucible/Expose.h>

namespace mygame {

struct CRUCIBLE_EXPOSE CRUCIBLE_HINT_ICON("arrow-up-down") Bob
{
    CRUCIBLE_HINT_RANGE(0, 1) float height; // how far above and below, in meters
    CRUCIBLE_HINT_RANGE(0, 4) float speed;  // bobs per second
};

}
```

The generator writes a C# mirror, `partial struct Bob`, with
`PascalCase` properties (`Height`, `Speed`) laid out exactly as the C++
struct. You add the other half in C#, to register and save it, and set
defaults:

```csharp
[Component, Serialized]
public partial struct Bob
{
    public Bob()
    {
        Height = 0.25f;
        Speed = 1;
    }
}
```

From then on it's an ordinary component: C# systems query it, the
Inspector shows it, scenes save it. Only blittable types can be C++
components; a C++ struct can't hold managed data.

## 2.11 Components nothing registers

A scene may contain components whose type isn't loaded: the plugin that
defines them was turned off, or the game's code failed to build. The
editor **keeps** them rather than dropping them: each shows in the
Inspector as a read-only card, "Not registered: kept as it is", with
Remove, and **Turn On *plugin*** when an official plugin the project
doesn't use defines it. Saving writes them back unchanged, so opening a
scene with a plugin missing never loses data. A running game, by
contrast, skips them and names them in the Log.

## 2.12 Component reference

Every component the engine and the official plugins provide, with every
property, is listed in the reference pages (`reference/`), grouped by
area: scene, rendering, animation, audio, physics, 2D physics, 2D
rendering, and tilemaps.
