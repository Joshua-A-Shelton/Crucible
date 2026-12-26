# 0137 — Native plugins

**Status:** Accepted (2026-11-26, built 2026-11-30); step A of the owner's
fourth addition (milestones). Names settled by the owner as drafted (2026-11-30;
docs/naming.md).

## Context

A game can carry C++ (ADR 0074): Project/Native, built by the editor into
a module the engine loads, its exposed declarations bound to C#. A
NativeAOT game links it in (ADR 0101). Plugins (ADR 0118) carried C# and
assets only.

The owner wants more of the engine in official plugins, removable per
project, starting with Tilemaps' runtime, which is C++. That needs plugins
to carry native code, in JIT and AOT games alike.

## Options

**Who:** official and project plugins; official ones only. **Order and
dependencies:** plugins' modules first, by dependency, a plugin's C++
seeing the headers of the plugins it uses; or none across plugins.
**Phasing:** native plugins, then extension points and Tilemaps' runtime,
then the editor tools as plugins; or native plugins alone for now.

## Decision

Decided by the owner (2026-11-26): official and project plugins, plugins
first by dependency, three steps in order. The layout and the names were
approved as drafted.

1. **A plugin's C++** lives in `Plugins/<Name>/Native`, as a game's in
   `Project/Native`.
   - The editor builds it into `<Name>.Native` (.so, .dll) in the
     project's Cache (`Cache/Build/NativePlugins/<Name>`).
   - Its `CRUCIBLE_EXPOSE` bindings go into the plugin's code assembly. A
     plugin with C++ always has one, even with no C# of its own.
   - Its C# half (`[Component, Serialized]`) registers and saves its
     components, as a game's does.
2. **Load order:** the project's plugins' modules, each after the plugins
   it uses, then the game's. A plugin's C++ may include the headers of the
   plugins it uses.
3. **Entry points stay `crucibleModuleStart` and `crucibleModuleStop`.**
   Linked into a NativeAOT executable beside others, each module's are
   renamed when it's compiled (`crucibleModuleStart_<Library>`, the dots
   underscores). The generated code links them in the order they load.
   An executable links up to 32 modules (was 4).
4. **Official plugins' modules,** built with the engine beside the editor,
   come with step B, whose Tilemaps runtime is the first to need one. A
   placeholder official plugin would have loaded in every project.

## How it works

- **A module, described:** `NativeModule` (its library name, sources,
  build folder, C++ and C# namespaces, and the folders of the plugins it
  uses). `NativeBuilder` builds any module; `NativeBuilder.ModulesOf(project)`
  lists a project's with code, in load order.
- **In the editor:**
  - Opening a project builds and loads each module in order, then the C#.
  - Each module's folder is watched, and a change rebuilds that module.
  - A module loads once per process. If another project's modules are
    loaded, a restart is asked for.
- **Run Standalone** passes every module in order (`--module`, once
  each).
- **A JIT package** has each module in `Data`, and `Data/Modules.txt`
  names them in load order. The launcher loads that list, or a package
  from before it loads `Data/<Game>.Core` as ever.
- **A NativeAOT package:**
  - Each module's sources go in an object library of their own, with its
    entry points renamed.
  - Every module's library is a direct P/Invoke for the game's NativeAOT
    compile.
  - `LinkedModule.cpp` calls `linkModule` for each.
- **Plugins' bindings** are part of the plugin's assembly's up-to-date
  hash, so a changed header rebuilds its C#.

## Consequences

- A project's plugins can bring components and systems in C++, and
  package with the game either way.
- Not yet:
  - a plugin built for sharing (Build Plugin…) carrying its module, as it
    can't be built where it's used (ADR 0191: it's shared as source, and
    built there);
  - calling another plugin's functions (as opposed to its headers' types
    and inline code), which would need each plugin's own export macro;
  - official plugins' modules (step B).
- The checks:
  - `NativeChecks` adds a plugin, Glow, with a C++ component and a log
    line when it starts. Its module is built and loaded before the
    game's, its component is known to C#, and a standalone run starts it.
  - `samples.native-plugin-package` and `-aot` package that copy and
    expect its start line.
