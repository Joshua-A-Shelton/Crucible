# Getting started

This guide is for making games with Crucible. The design records
(`docs/decisions/`) say why things are the way they are, and the learning
notes (`docs/learning/`) explain how they work. This guide covers how to
use them. Each page links the notes that go deeper.

## What you need

- **A GPU and driver Slag supports.** On Windows that's D3D12. On Linux it's
  Vulkan 1.4 with `VK_EXT_descriptor_heap`: Mesa 26.2+ (RADV, ANV) or NVIDIA
  610+.
- **CMake 3.25+ and Ninja.**
- **A C++20 compiler:** Clang 17+ or GCC 13+ on Linux, current Visual Studio
  on Windows.
- **Clang** even if you build with GCC or MSVC. The binding generator uses
  its libclang.
- **The .NET SDK** named in `global.json` (10.0) or newer. The editor and
  your game's code run on .NET.

Everything else (Slag, SDL, the shader compiler, the physics and audio
libraries) is fetched pinned when you configure. The first configure needs
a network connection.

## Building

```bash
cmake --preset release && cmake --build --preset release
```

There are three presets, each building into `build/<preset>/`:

| Preset | What it's for |
|---|---|
| `debug` | Working on the engine itself: checks on, slow. |
| `release` | Using the editor and making games. |
| `shipping` | What a packaged game runs on (see [Shipping](shipping.md)). |

On Windows, build from a Visual Studio developer prompt. From a plain
terminal, wrap each command in `scripts\msvc.cmd`, as in
`scripts\msvc.cmd cmake --preset release`.

## Starting the editor

The editor is `build/release/src/native/launcher/CrucibleEditor`
(`CrucibleEditor.exe` on Windows). On Linux the build also writes a desktop
entry beside it. To get Crucible in your desktop's application menu, copy
it once:

```bash
cp build/release/src/native/launcher/crucible.desktop ~/.local/share/applications/
```

The entry runs that build's editor, so rebuilding `release` updates what it
opens.

## Your first project

1. **File > New Project…** asks for:
   - **A name.** Use letters, digits and underscores, not starting with a
     digit, because it also names your game's code.
   - **A folder.** Keep it outside any other project.
   - **The official plugins** to use (tilemaps, chains and the like). Every
     box starts ticked; untick what you won't need. You can change them later.
2. The project opens with an empty scene. Save it into `Assets/Scenes/`.
3. Next time, the editor reopens the project and the scene you had open
   last ([Reopening the last scene](../learning/reopening-the-last-scene.md)).
   **File > Open Project…** and the Recent list open others.

A project is a folder:

| Path | What it holds |
|---|---|
| `<Name>.crproject` | The project file: its name, its official plugins, and the scenes a build starts with. |
| `Assets/` | Everything the game loads: scenes, prefabs, models, textures, sounds. Each file has a `.crmeta` sidecar beside it holding its ID and import settings. Commit both. |
| `Code/` | Your game's C# files. There's no `.csproj` to keep up: the editor writes and builds one itself. |
| `Plugins/` | The project's own plugins (see [Plugins](plugins.md)). |
| `Cache/`, `Build/` | Imported assets and builds. They are rebuilt when needed; don't commit them. |

## Trying the samples

The samples under `samples/` are projects you can open with File > Open
Project…:

| Sample | What it shows |
|---|---|
| `Walker/Project` | A skinned character walking a level with root motion and IK, a state machine, footstep sounds, 2D characters, and a character editor plugin. |
| `Crossing/Project` | A 2D game: tilemaps, sorting layers, floors and bridges, 2D lighting and physics. |
| `Diorama/Project` | A small 3D village: lighting, shadows, materials, prefabs. |
| `PhysicsBench/Project` | 3D and 2D physics: shapes, joints, chains, a character controller. |
| `UiShowcase/Project` | The UI library's controls and styling in a game. |

## Play

Press **Play** in the toolbar to run the scene in the editor. Your code is
built first. Stop puts the scene back exactly as it was before Play, so
nothing you change while playing is kept. Change a `.cs` file while the
editor is open and the game is rebuilt and reloaded in place
([Play mode and reloading](../learning/play-mode-and-reloading.md)).

## Where to next

- [The editor](the-editor.md): panels, scenes, the Inspector, undo.
- [Assets](assets.md): getting models, textures and sounds in.
- [Game code](game-code.md): components and systems.
