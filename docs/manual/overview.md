# 1. What Crucible is

Crucible is a game engine for making games in C#, with a C++ core
underneath and an editor written in Crucible itself. This chapter
describes its parts, how they fit together, and the decisions that gave
it this shape. The later chapters assume it.

## 1.1 What it's for

Crucible exists to make its owner's games: first a turn-based 3D RPG,
then a more ambitious 3D action RPG. Both are stylized, with soft-banded
toon shading. That purpose sets the engine's scope in three ways:

- **Features are added because a game needs them**, not to match
  another engine's feature list. Crucible doesn't try to be Unity or
  Godot. A genre its games don't touch gets no special support until one
  does.
- **The hardware bar is concrete:** the first game must hold a steady
  60 frames a second on a Steam Deck at its native 1280×800 with MSAA
  on. Performance decisions are measured against that.
- **The art style isn't locked in.** Crucible's own games are stylized,
  but nothing in the engine assumes that; a game can look however it
  likes.

Anyone may use it: Crucible is under the zlib license, like Slag, the
graphics layer it's built on. Commercial and closed-source games are
allowed; a shipped game needs no attribution; copies of the source keep
the notice, and changed source must say it was changed.

Good documentation for the features that exist is one of the project's
goals; this manual is part of it.

## 1.2 Platforms

- **Games** run on Windows and Linux, on x64. Steam Deck (Linux) is an
  explicit target. ARM64 compiles but isn't supported yet, except on
  Macs.
- **macOS** (macOS 26 or later, on Apple silicon) is planned for games
  and the editor alike, and is being ported, but it hasn't run on a Mac
  yet: until it has, treat it as not working (ADR 0181).
- **The editor** runs on Windows and Linux with exact feature parity:
  no editor feature exists on one platform and not the other, and macOS
  joins under the same rule. The only exceptions are integrations with
  outside tools that exist on just one platform.
- **Graphics** go through Slag, which drives Direct3D 12 on Windows,
  Vulkan on Windows and Linux, and Metal on macOS. Consoles are kept
  possible by the design but aren't worked on, and public code never
  names them.

## 1.3 The layers

Crucible is a stack of five layers. Each only calls the ones below it.

```
 ┌───────────────────────────────────────────────────────────────┐
 │ Your game: C# code, assets, scenes          (a project folder)│
 ├───────────────────────────────────────────────────────────────┤
 │ Plugins: official (Physics, Tilemaps, …) and the project's own│
 ├──────────────────────────────┬────────────────────────────────┤
 │ The editor (C#, Crucible.Editor) — only while editing         │
 ├──────────────────────────────┴────────────────────────────────┤
 │ The engine's C# layer (Crucible.Engine, Crucible.Assets)      │
 │   frame loop, ECS access, scenes, assets, UI, bindings        │
 ├───────────────────────────────────────────────────────────────┤
 │ The native core (C++, Crucible.Core)                          │
 │   ECS storage, renderer, animation, audio, platform, jobs     │
 ├───────────────────────────────────────────────────────────────┤
 │ Slag (C++): Direct3D 12 / Vulkan                              │
 └───────────────────────────────────────────────────────────────┘
```

### The native core (C++)

The core is a C++ library (`Crucible.Core`). It holds the things that
must be fast or that talk to the operating system:

- the **entity storage** (archetypes and chunks; chapter 2),
- the **renderer**, built on Slag,
- skeletal **animation** (poses, blending, IK),
- **audio** (the mixer and its voices),
- the **platform layer** (windows, input devices, files, timing),
- the **job system** (worker threads that systems split work across).

Physics lives in the native parts of the Physics and Physics2D plugins,
which wrap Box3D and Box2D.

### The engine's C# layer

`Crucible.Engine` is the C# side of the engine. It runs the frame loop,
gives C# typed access to the entities in native memory, loads and saves
scenes, reads assets, and holds the UI system. `Crucible.Assets` holds
the asset database and importers' C# side. This layer is never unloaded
while the program runs, which matters for hot reload (§1.5).

### The editor

The editor is a C# program on the same engine: its panels are drawn with
Crucible's own UI system, the same one games use for menus and HUDs, and
its viewport uses the game renderer. Because it's built from the engine's
public pieces, an editor extension (chapter 8) uses the same tools the
editor's own panels do.

### Plugins

A plugin is a folder of code and assets that adds to the engine, the
editor, or both. Crucible's own optional features ship as **official
plugins**: Physics, Physics2D, CharacterController,
CharacterController2D, Tilemaps, Foliage, Particles, Lights2D,
SpriteSheets, and Steam. A
project picks which of them it uses, and can have plugins of its own.
Chapter 7 covers them.

### Your game

A game is a **project**: a folder with a `.crproject` file. Its layout:

| Folder | Holds | In version control |
|---|---|---|
| `<Name>.crproject` | The project's name, which official plugins it uses, its build settings and project settings | Yes |
| `Assets/` | Everything the game loads: scenes, models, textures, sounds, prefabs, each with a `.crmeta` sidecar | Yes |
| `Code/` | The game's C# (and optionally C++) source | Yes |
| `Plugins/` | The project's own plugins | Yes |
| `Cache/` | Imported assets, built code, thumbnails, recovery copies; rebuilt when missing | No |
| `Build/` | Packaged games, per platform | No |

A new project gets a `.gitignore` that keeps `Cache/` and `Build/` out,
and a font and UI theme to start from (`Assets/Fonts/`, `Assets/UI/Theme.crstyle`;
§10.8).

### Project Settings

**File > Project Settings…** opens a tab with what's true of the whole
project rather than of one scene. Its sections are listed on the left:

| Section | Holds |
|---|---|
| Input | **Input Actions**: the game's input asset (§9.2) |
| UI | **UI Theme**: the game's theme, over the engine's own (§10.4) |
| Sorting Layers | The order 2D is drawn in (*Rendering 2D*) |
| Physics Layers | The names of the 32 layers colliders are on (*Physics*) |
| Under PLUGINS | One for each plugin the project uses that has settings, such as Foliage |
| Under the project's name | What the game's own code declares (§7.5) |

Every change is saved into the `.crproject` at once and can be undone, with
the scene's own steps. A plugin's or the game's value that differs from its
starting one has a bar beside it, as in the Inspector, and **Revert** in its
right-click menu. While the game plays in the editor, the window is greyed
out.

**Sorting layers** are drawn from the top row to the bottom, so sprites in a
lower row are in front. Drag a row by its grip to move it, double-click its
name to rename it, and click its bin to delete it; there can be 32. Scenes
and prefabs hold a sorting layer as its place in the list, so moving or
deleting one rewrites every scene and prefab, open or not, so that everything
stays on the layer it was on. What was on a deleted layer goes to the one
named Default, or the first if none is, and undoing brings it back. If a
scene or prefab can't be read or written, nothing changes and the Log says
which. Two things aren't rewritten: saved games, and numbers in code, which
is why code asks for a layer by name,
`RuntimeSettings.Current.SortingLayer("Characters")`.

## 1.4 How a program starts

Every Crucible program, the editor and every game, starts the same way,
and the order is deliberate.

1. **A small C++ launcher owns `main()`.** It sets up crash handling,
   the platform layer, and the graphics device before anything else.
   C++ goes first so that a crash during startup, even inside .NET's own
   startup, is still caught and reported, and so startup order is under
   the engine's control rather than the runtime's.
2. **The launcher parses the command line**, and is the only thing that
   does. It packs the options into one `LaunchOptions` struct. C# can't
   rely on `Environment.GetCommandLineArgs` because, in some modes, .NET
   is never handed the command line at all.
3. **It starts the renderer**, then **.NET**, and calls one entry point
   in the engine's C# layer, passing `LaunchOptions`.
4. **C# runs the frame loop** until the program quits, then returns.
   The launcher shuts down in reverse order: engine, renderer, platform.

The launcher's options include:

| Option | Does |
|---|---|
| `--backend d3d12` / `--backend vulkan` / `--backend metal` | Picks the graphics API (Metal on macOS only) |
| `--gpu <name or vendor:device>` | Picks the GPU to try first (§12.8) |
| `--workers N` | How many job threads |
| `--game <file>` | Loads a game assembly (JIT builds only) |
| `--game-arg key=value` | Passes an option to the game; repeatable |
| `--project <file>`, `--scene <file>` | The project (its assets and built code) and the scene to open |
| `--archive <file>`, `--build <folder>` | Loads assets from a packaged archive, or a cooked build, instead of a project |
| `--module <file>` | Loads a native module (a game's or plugin's C++) |
| `--present-mode fifo\|mailbox` | Overrides the present mode (§1.6) |
| `--msaa 1\|2\|4\|8` | Multisampling |
| `--shadow-map-size N`, `--shadow-atlas-size N` | Shadow resolutions |
| `--no-pacing` | Skips `BeginFrame`'s pacing wait (§1.6) |
| `--frame-rate N`, `--fixed-clock` | Starts frames 1/N s apart; with `--fixed-clock`, time moves exactly 1/N s a frame without waiting, for repeatable runs |
| `--headless` | No window: frames render offscreen (the automated tests run this way) |
| `--no-gpu` | No renderer at all (packaging tools run this way) |
| `--frames N` | Stops after N frames |
| `--latency <file>` | Writes input-to-photon measurements to a CSV |
| `--managed-dir <folder>` | Where the engine's C# assemblies are (JIT builds) |

Why C# drives the loop when C++ starts the program: the loop is a few
dozen calls per frame, which costs nothing next to a frame's budget, and
having it in C# makes changing the loop ordinary C# work (§1.6). The heavy
work behind each call stays native.

## 1.5 How C# runs: JIT, NativeAOT, and hot reload

.NET can run code two ways, and Crucible uses both.

- **JIT** (CoreCLR): the .NET runtime ships with the program and compiles
  code as it runs. The editor always runs this way. A game shipped this
  way can load C# **mods** at runtime.
- **NativeAOT**: the game is compiled ahead of time to one native
  executable, with no runtime to ship and no warm-up, but it can't load
  new code. For games that don't need mods.

Each game picks one when it's packaged. The same code must work both
ways, so .NET's AOT and trimming analyzers are **errors** in the engine,
plugins, and game code, even in the editor. That catches "works in the
editor, breaks when shipped" when the code is written, rather than the
day a game first ships with AOT. In practice it means no unbounded
reflection: Crucible uses source generators instead (chapter 2 shows
what they generate). JIT games are precompiled with ReadyToRun by
default, which removes most of the JIT's warm-up stalls while keeping the
JIT for mods.

In an AOT build, the launcher, the native core, and the compiled C# are
linked into one executable that calls native code directly. In JIT
builds the core is a shared library that C# binds to by name.

**Hot reload.** In the editor, changing the game's C# and saving rebuilds
it and reloads it without restarting. The editor does this the simple,
complete way: it saves the scene's state, unloads the game's assemblies
entirely, loads the rebuilt ones, and restores the state. .NET's own
in-place hot reload refuses many kinds of edits (adding fields, changing
signatures); a full reload accepts any change, at the cost of a short
pause.

A full unload only works if nothing still holds the old code. That's
the reason for a strict rule: **native code never holds a reference into
game code.** Native subsystems call into the engine's C# layer, which is
never unloaded, and that layer calls the game. Native code refers to game
objects by ID, never by a .NET handle. After every unload the editor
checks, through a weak reference, that the old assemblies really are
gone, and reports what's holding them if not: silent unload failures are
the most common hot-reload bug in .NET engines.

Changes to C++ (the core, or a plugin's native code) aren't hot-reloaded:
they need an editor restart.

## 1.6 The frame

A frame is an ordered list of **phases**. Systems (chapter 3) register
into a phase. The default list:

| Phase | What happens |
|---|---|
| `BeginFrame` | Waits for the right moment to start the frame (pacing, below) |
| `Input` | Reads and timestamps input |
| `FixedTick` | A group run 0 to N times per frame at a fixed rate: `PrePhysics`, `Physics`, `PostPhysics` |
| `Update` | Gameplay, at the frame's variable rate |
| `Animation` | Poses, blending, IK |
| `LateUpdate` | Final camera placement; physics bodies' drawn positions |
| `RenderPrepare` | Culling; gathering what the renderer needs |
| `RenderSubmit` | Recording and submitting GPU work; presenting |
| `EndFrame` | Deferred destruction, statistics |

Games and plugins can insert phases before or after others, replace them,
or remove them. Within a phase, systems can ask to run before or after
other systems by name; the order is resolved once, when the schedule is
built, and ties break the same way every time, so the order never depends
on which assembly loaded first. Each phase ends at a **sync point** where
deferred structural changes (entities created or destroyed, components
added or removed) are applied, so entity layout never changes in the
middle of a phase.

### Why the loop looks like this: latency

Crucible's games are meant to feel responsive (the action RPG has tight
parry windows), so the loop is built around **input-to-photon latency**:
the time between pressing a button and seeing the result.

- **Frame pacing is just-in-time by default.** Instead of racing ahead
  and queueing frames for the GPU, `BeginFrame` waits until the latest
  moment that still makes the next display refresh, so input read after
  the wait is as fresh as possible.
- **The default present mode is Mailbox**, which shows the newest
  finished frame without tearing and without capping to the refresh rate;
  it falls back to double-buffered FIFO where Mailbox isn't available.
  Triple-buffered FIFO is excluded because it adds a frame of queueing.
  Players may choose tearing (`Immediate`).
- **Gameplay runs at the variable frame rate; only physics runs on a
  fixed tick.** The camera and the player's input path update every frame
  from the latest state and never wait for a physics tick. Most perceived
  latency is the player's own camera and input, so that path gets the
  strictest treatment.
- **Physics bodies are interpolated** between their last two ticks by
  default, so they're drawn up to one tick behind (8.3 ms at 120 Hz),
  which is far less visible than extrapolation's overshoot and snap-back.
  Each body can choose to extrapolate or be drawn raw instead.
- **Frame generation is never on by default**: invented frames add
  latency by construction.

Parallelism is inside systems: systems run one after another, and each
can split its own work across cores with the job system. Running systems
in parallel with each other automatically is deferred.

## 1.7 How the world is modeled

Everything that exists in a scene is an **entity**: an ID with a set of
**components** (plain data) on it. **Systems** are code that runs each
frame over the entities that have certain components. This is an ECS
(entity component system). Chapter 2 explains it in depth; the essentials
and the reasons are here.

- **Components that are plain data live in native memory**, shared by C++
  and C# with no copying. C# reads and writes them through generated
  typed views, so the C#/C++ boundary is crossed once per query or batch,
  not once per entity.
- **Components may also be ordinary C# classes** (managed components)
  when they need references, strings, or lists. Native memory then holds
  an index into a C# pool for that type. You pay for them only where you
  use them.
- **The editor shows the world as a tree.** Entities have parents and
  children, so authoring feels like a scene graph even though the data
  underneath is an ECS.
- **Not everything is an entity.** If it has a place in the world (a
  position, is drawn, or is simulated every frame), it's an entity. Game
  rules, bookkeeping, and flow (turn order, inventories, quests,
  dialogue) are ordinary C# that refers to entities by ID. Crucible
  doesn't force those into the ECS.

Why an ECS: it keeps data in tight arrays that the CPU reads quickly, it
lets C++ and C# share the same data without copies, and it makes saving,
loading, undo, and the editor's Inspector work the same way for every
component, because every component is plain, describable data.

## 1.8 C++ exposed to C#: the binding generator

Native types and functions reach C# through a generator, not hand-written
bindings. You mark a C++ declaration with `CRUCIBLE_EXPOSE` (and editor
hints such as `CRUCIBLE_HINT_RANGE(0, 10)`), and at build time the
generator reads the headers with libclang and writes:

- C-callable wrappers for the functions, compiled into the core;
- a C# layer: a raw internal layer of imports, and a public layer with
  C#-style names (`PascalCase`), spans, and methods on handle types;
- C# mirrors of the structs, with checks on both sides that the sizes and
  field offsets match (a `static_assert` in C++, and a startup check in
  C#), so a mismatch is caught rather than silently corrupting memory;
- C# attributes from the editor hints, so a C++ component shows in the
  Inspector exactly like a C# one.

Only C-shaped signatures can cross: plain values and structs, IDs and
handles, spans (as pointer and length), and strings (as UTF-8 pointer and
length). No templates, exceptions, or virtual calls; the generator refuses
them with an error. Code behind the boundary can use anything.

Why: the editor should see anything exposed to C#, and exposing a C++
type should be cheap. With one generator producing both the bindings and
the editor's metadata, a C++ component needs one annotation to appear in
the editor, and the two sides can't drift apart.

## 1.9 What you can change, and how deep

Crucible is meant to be changed by the people making games with it, at
four depths:

1. **Settings and data**: scenes, assets, project settings.
2. **Game code**: components, systems, and services in C#.
3. **Plugins and editor extensions**: new features and tools, packaged
   to share between projects.
4. **The engine's source**: a team can build Crucible from source and
   change anything, with no promise that their changes merge easily with
   later engine versions.

Big subsystems (the renderer's pipeline, physics, audio, input, the asset
pipeline) can be replaced as a whole. Their boundaries are crossed once
per frame or per batch, never per object, so replacing one doesn't
multiply calls. Every default can be overridden where it lives, and a new
project runs without configuration.

## 1.10 Where decisions are recorded

Every design decision has a short record in `docs/decisions/`, numbered
in the order it was made (an *ADR*, architecture decision record). Each
gives the options considered, what was chosen, why, and what was given
up. This manual explains each decision it depends on in full, so you
don't need to read the records; where it names one ("ADR 0011"), that's
for anyone who wants the history.
