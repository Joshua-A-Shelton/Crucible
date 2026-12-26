# 0191 — Sharing plugins with C++, and finding the C++ tools

**Status:** Accepted (2026-12-26). Each choice under Decision is the owner's;
a few were asked about after a first version was built.

## Context

Build Plugin (ADR 0118) knew nothing of a plugin's C++ (ADR 0137). Tried with
some: it said it had worked, and left the C++ out. The plugin's components
came into the other project with no fields, and a game was packaged without
them, with no word. A plugin whose C# called its C++ didn't build at all. The
manifest's description was dropped too.

A compiled module fits one system, compiler, and engine build. A plugin should
work wherever its user's game does, on systems nobody has thought of yet
included, and cost the game nothing.

Sharing C++ as source needs each user to have the tools, and the editor used
those of the machine the engine was built on, by their paths there. Without
CMake, it failed as it started.

## Decision

**Plugins with C++**

1. **The C# is compiled, once, by the author; the C++ goes along as source**,
   and each project using the plugin builds it, for the systems it's for.
   Official plugins stay compiled with the engine.
2. **Everything in `Native/` is copied** but hidden files and folders (a name
   starting with a dot), as for assets.
3. **The description is kept** in the manifest.
4. The Log says so: "Built Glow into …, with its C++ as source".
5. **Broken C++ stops the plugin's build**: its C# needs the bindings.
6. **Changing a built plugin's C++** in a project using it is as changing its
   assemblies: nothing is rebuilt while it's open, a warning says to open it
   again, and then it's built.

**The Build Plugins window**

7. File > Build Plugins… (was Build Plugin…) lists the plugins that can be
   built, with their versions, in a list that scrolls. Several can be ticked,
   and are built into one folder. None is ticked at first, and Build… is
   greyed out until one is. With only one plugin, there's no window.
8. No folder chosen: back to the window, the ticks kept.
9. One that fails doesn't stop the rest. The status bar counts them: "Built 2
   plugins, Glow didn't build".

**The C++ tools**

10. **The compiler, CMake, Ninja, and Clang are looked for** where Editor
    Settings says, then on the PATH, then where they're usually installed.
    Never where the engine's build had them.
11. On Windows the compiler has to be Visual Studio's `cl.exe`: the newest
    Visual Studio with the C++ tools, and the newest compiler in it. Its own
    CMake and Ninja are used if there are no others.
    On Linux and macOS it's the system's own choice, `c++`, then `g++`, then
    `clang++`. On macOS, Xcode is asked for its Clang before the PATH, whose
    Clang has no libclang beside it (not tried on a Mac yet).
12. **A path that's set and isn't there counts as missing.** Another isn't
    used in its place silently.
13. Clang only counts when it's needed: for C++ that exposes something to C#.
    One with no libclang is passed over for one that has it.
14. **A project opens without them.** A window says what's missing, what won't
    run for it, and what to do, each time it opens, but never while working.
    Its buttons are Editor Settings… and OK. The Log says it too, as a file
    changes as well.
15. **Packaging stops**, and says why, rather than leave something out. So
    does Build Plugins.

**Editor Settings**

16. File > Editor Settings… is a tab like Project Settings, for the person's
    own settings. Its one section so far is C++ Tools. A change is saved at
    once and used by the next build. There's no undo.
17. An empty field shows, in grey, the tool that was found. A path that won't
    do stays in the field, with a line under it saying why.

**Found while trying it**

18. **A menu bar gives focus back.** However a menu closes, what had focus
    before its title was clicked has it again. The title used to keep it, so
    it looked pressed, and got the keys.
19. The editor's main (orange) buttons are greyed out when they can't be
    pressed, by the theme. They looked no different.

## As built

- A build folder keeps the tools it was configured with (`Tools.txt`), and is
  cleared when they change: CMake can't change a folder's compiler.
- On Windows the compiler's environment is asked for by the compiler's
  version, since Visual Studio may have several.
- The search is done once, and again when a project opens, a package or a
  plugin with C++ is built, or Editor Settings shows.
- .NET isn't one of them: the editor finds it as before.

## Consequences

- Someone using a plugin with C++ needs the tools, and can read its C++.
- A project's build still makes its C++ for the machine it runs on. Building
  for another kind needs a compiler for it; nothing here stands in the way.
- Mod kits still leave C++ out (ADR 0144).
