# 6. Game code

A game's code is C# in its project's `Code/` folder, and optionally C++
in `Native/`. This chapter covers how the editor builds and loads it, hot
reload, code that only runs in the editor, running the game outside the
editor, and native modules.

## 6.1 Where the code goes

```
MyGame/
  MyGame.crproject
  Code/
    Player/
      PlayerMovement.cs        game code
      Editor/
        PlayerGizmos.cs        editor code: any folder named Editor
    Combat/
      Health.cs
  Native/                      optional C++ (§6.6)
    Turrets.h
    Turrets.cpp
```

You write `.cs` files anywhere under `Code/`; there's no project file to
maintain. The editor generates one, `Cache/Build/MyGame.Game.csproj`,
holding:

- every `.cs` file under `Code/` except those in `Editor/` folders;
- a reference to the engine's assemblies (referenced, not copied);
- Crucible's source generators (components, systems, services,
  serializers);
- the engine's settings, including AOT and trimming analyzers as errors
  (chapter 1, §1.5).

It's rewritten only when it would change, so builds stay incremental.
Your IDE can open it for completion and navigation.

The assembly is `MyGame.dll`. Its components, systems, and services are
found through attributes and generated registration (chapters 2 and 3);
the game needs no startup code at all. Opening a scene is the engine's
job (§6.4).

## 6.2 Building

The editor builds the code:

- **when a project opens**, before any scene is opened, because a
  scene's game components must be registered before it loads (unknown
  ones would be kept unregistered, chapter 2, §2.11);
- **when a file under `Code/` is saved**, in the background, a moment
  after changes stop.

It runs `dotnet build` with the same .NET the editor runs on (or
`DOTNET_ROOT`, or the one on the `PATH`), from a temporary folder, with
any `Directory.Build.props` or `global.json` in folders above the project
turned off: a repository the project sits in shouldn't change how the
game builds. Compiler errors appear in the Log with file and line, and
**the game keeps running its last good build** until the code compiles
again. An up-to-date build is skipped: a stamp of every input (sources,
the generated projects, the engine's assemblies) is compared first.

## 6.3 Hot reload

When a build succeeds, the editor reloads the game, playing or not:

1. If playing, the game's systems are stopped (`Stop`).
2. The old `MyGame.dll` is unloaded: it was loaded into a collectible
   load context, which is dropped.
3. The new one is loaded, and its components registered. **Component
   values are migrated** to the new layouts, field by field, by name and
   type (chapter 2, §2.9); what changed is noted in the Log.
4. If playing, the new systems are started (`Start`).
5. The editor checks, through a weak reference, that the old assembly
   really was unloaded, and logs what's holding it if not.

What survives a reload: everything in the world (components) and the
scene. What doesn't: fields of systems, and static fields in game code,
since those belong to the old assembly. Keep state that matters in
components or services.

Hot reload covers C# only. C++ in `Native/` is rebuilt when saved, but
loaded at the next start (§6.6).

## 6.4 Playing and running

**Play** (Ctrl+P) runs the game inside the editor:

- The scene is snapshotted to memory, scene IDs and all.
- A schedule of the game's systems (plus the engine's gameplay systems:
  physics, audio, native modules') is built and run on the scene's world,
  each phase's systems run by an editor system in that phase.
- The **Game panel** draws through the scene's camera with its
  post-processing; the Viewport keeps the editor's camera.
- The game gets input while the Game panel has it: a click on the panel,
  or Play, gives it; Escape or clicking elsewhere takes it back. The
  editor's shortcuts don't fire while the game has the keys.
- **Stop** destroys what was made while playing and loads the snapshot
  back. Selection survives (it goes by scene ID); undo steps recorded
  while playing are dropped with the changes.
- An exception in a game system is logged, and play goes on.

**Run Standalone** starts the game as its own process, in its own window,
with the project's last good build and its imported assets in place,
running the open scene as it is (saved to `Cache/Run/` first). Its output
appears in the Log prefixed `[game]`. One run at a time; closing the
editor stops it. Use it to check what Play can't: the game's own loop
driver, its own window, a real startup.

The game gets the project and scene through the game arguments
`project=` and `scene=` (the launcher's `--project` and `--scene`); the
engine opens the project's imported files read-only and loads the scene
before the game's systems start. Packaged games start the first scene in
their build settings instead.

## 6.5 Editor-only code

Code in any folder named `Editor` under `Code/` is **editor code**: it's
compiled into a second assembly, `MyGame.Editor.dll`, that references the
game's assembly and the editor's, and is never part of a packaged game.
Put it next to the game code it's for:

```
Code/Characters/Character.cs
Code/Characters/Editor/CharacterInspector.cs
```

Editor code uses the public editor API (chapter 8) to add panels,
inspectors, tools, menus, and importers. The two assemblies load,
reload, and unload together, and both share the editor's own loaded
assemblies, so editor code and the editor use the same types.

Game code can also have editor-only parts:

```csharp
#if CRUCIBLE_EDITOR
    Log.Info($"Spawned {count} enemies");   // only in the editor's build of the game
#endif
```

`CRUCIBLE_EDITOR` is defined in the editor's build of the game and in the
editor assembly, never in a package. When game code (outside `Editor/`
folders) uses it, the editor also builds the game without it in the
background after each load, and logs a warning if that build fails
("MyGame doesn't build without CRUCIBLE_EDITOR: …"), so a package build
never breaks by surprise.

## 6.6 Native modules: C++ in a project

A project can have C++ in `Native/`, built into a **native module**: a
shared library, `MyGame.Native.so` (Linux) or `.dll` (Windows), in
`Cache/Build/Native/bin`. Use it for work that has to run at native
speed: a system over many entities, a custom simulation, a library with
a C or C++ API.

```cpp
// Native/Turrets.h
#pragma once
#include <crucible/Expose.h>

namespace mygame {

struct CRUCIBLE_EXPOSE CRUCIBLE_HINT_ICON("crosshair") Turret
{
    CRUCIBLE_HINT_RANGE(0, 50) float range;      // meters
    CRUCIBLE_HINT_RANGE(0, 10) float turnSpeed;  // radians per second
};

// Callable from C#: how many turrets aimed last frame.
CRUCIBLE_EXPOSE uint32_t turretsAimed();

}
```

```cpp
// Native/Turrets.cpp
#include "Turrets.h"
#include <crucible/Module.h>
#include <crucible/Systems.h>

namespace {
uint32_t aimed = 0;

void aim(const crucible::loop::SystemContext& context, void*)
{
    // query Turret + LocalTransform and turn them (see chapter 3, §3.7)
}
}

uint32_t mygame::turretsAimed() { return aimed; }

CRUCIBLE_MODULE_EXPORT bool crucibleModuleStart()
{
    crucible::linkEngineComponents();   // first: the engine's components, by name
    crucible::ecs::registerComponent<mygame::Turret>("MyGame.Turret");
    crucible::loop::registerSystem({.name = "MyGame.Aim", .phase = "Update", .function = aim});
    return true;
}

CRUCIBLE_MODULE_EXPORT void crucibleModuleStop() {}
```

And the C# half, in `Code/`, to register and save the component (chapter
2, §2.10):

```csharp
[Component, Serialized]
public partial struct Turret
{
    public Turret() { Range = 20; TurnSpeed = 2; }
}
```

How it works:

- **The build.** The editor generates a CMake project for `Native/` and
  builds it with the C++ tools on your machine (below), as the engine itself
  was built, which its build recorded in `CrucibleModule.json` beside the
  launchers. The module uses the engine's C++ headers directly; there's no
  stable ABI, so a module is rebuilt for each engine version.
- **The bindings.** Headers with `CRUCIBLE_EXPOSE` declarations go
  through the engine's binding generator (chapter 1, §1.8); the C# it
  writes is compiled into the game's assembly. So `turretsAimed()` is
  callable from C#, and `Turret`'s fields appear in the Inspector with
  their hints.
- **Loading.** The module is loaded after the engine's native side starts
  and before the C# engine builds its schedule, so its systems are sorted
  with the rest. `crucibleModuleStart` registers components and systems;
  `crucibleModuleStop` runs before the process ends.
- **`linkEngineComponents()`** comes first: a module has its own copy of
  the component ID variables, and this fills them in by registering the
  engine's components by name (registering a name again returns the ID it
  already has).
- **No hot reload.** Saving a C++ file rebuilds the module in the
  background. Run Standalone uses the new build at once, since it's a new
  process; the editor says to restart to load it. Native code can't be
  unloaded safely while its components are in a world.
- **Packaging.** A JIT package copies the module and lists it to load; a
  NativeAOT package links it statically into the executable.

### The C++ tools

Building C++ takes four programs. A project with no C++, its own or a
plugin's, needs none of them.

| Tool | What it's for |
|---|---|
| Compiler | Compiles the C++. On Windows it has to be Visual Studio's `cl.exe`, because the engine is built with it and there's no stable ABI between compilers |
| CMake | Works out what to build |
| Ninja | Runs the build |
| Clang | Reads the headers with `CRUCIBLE_EXPOSE` for the binding generator, through its library, libclang. Needed only if there are any |

The editor finds them itself: first on the `PATH`, then where they're usually
installed. On Windows it takes the newest Visual Studio that has the C++
tools, and uses the CMake and Ninja that come with it if there are no others.

**File > Editor Settings…**, under C++ Tools, shows what it found, in grey, and
is where to say otherwise: type a path, or choose one with `…`. Clear the field
to go back to what's found. These are your own settings, kept with the editor
and not in the project, since tools are in different places on different
machines. A change is used by the next build.

If one is missing, the project still opens. A window says which, and what
won't run without it. A path you set that isn't there counts as missing: the
editor doesn't quietly use another. Packages can't be made until it's put
right, as a game without its C++ wouldn't work. NativeAOT packages need the
compiler, CMake, and Ninja even with no C++ in the project, since the whole
game is linked into one program.

## 6.7 Logging and arguments

```csharp
using Crucible.Diagnostics;

Log.Info("Spawned the boss");
Log.Warning($"No spawn point named {name}; using the origin");
Log.Error("The save failed: " + task.Error);
```

C# and C++ log into one stream: printed (information to standard
output, warnings and errors to standard error), written to the log file,
and shown in the editor's Log panel; a standalone run's lines appear
prefixed `[game]`. Anything written with `Console` (by the game or a
library) is caught into the log too, as information (`Console.Error` as
errors).

A packaged game's log file is in the player's data folder:
`~/.local/share/<Game>/<Game>.log` on Linux (`$XDG_DATA_HOME` if set),
`%LOCALAPPDATA%\<Game>\<Game>.log` on Windows, with the run before kept
as `<Game>-previous.log`. Nothing is written until something is logged.
A **Shipping** package compiles information messages out entirely;
warnings and errors stay. A **Development** package keeps every
message.

`context.GameArguments` holds the `--game-arg key=value` options, for
debugging switches and test harnesses:

```csharp
bool godMode = context.GameArguments.TryGetValue("god", out string? on) && on == "1";
```
