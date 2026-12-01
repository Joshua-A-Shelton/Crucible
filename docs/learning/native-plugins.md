# Native plugins

How a plugin brings C++ with it, and how several separately built native
modules end up in one game, loaded or linked (ADR 0137).

## Two ways to put code in a program

- **Loaded:** each module is a shared library (`.so`, `.dll`) the engine
  opens while it starts, finds its start function by name, and calls it.
  Easy to rebuild one module alone; the program finds the libraries
  beside it. A JIT game does this.
- **Linked:** the modules' compiled code is joined into the executable
  itself, before it ever runs. One file, nothing to find, faster start. A
  NativeAOT game does this.

Every module has the same two entry points, `crucibleModuleStart` and
`crucibleModuleStop`. Loaded, that's fine: each library keeps its own
names. Linked into one executable, two functions can't have one name.

## Renaming at compile time

Rather than ask every author to pick unique names, the build renames for
them. When a module is compiled for linking, the compiler is told
`crucibleModuleStart=crucibleModuleStart_Glow_Native`: a preprocessor
definition that rewrites the name everywhere in that module's sources.
A generated file declares each renamed function and registers them, in
the same order they'd have loaded. The author never sees it.

## Order matters

A plugin's components must be registered before the game's code that
uses them, and a plugin before the plugins that build on it. So modules
start in one order everywhere:

1. the project's plugins, each after the ones it uses;
2. the game's.

A JIT package writes that order down (`Data/Modules.txt`). An AOT one
compiles it into the registration file. The editor and Run Standalone
follow it too.

## Bindings live with their code

Generated C# for a plugin's exposed C++ goes into the plugin's own
assembly, not the game's. A game that doesn't use the plugin then
doesn't carry its bindings either.

## Try it

1. Make `Plugins/Glow/Glow.crplugin` (`{ "Name": "Glow" }`) and
   `Plugins/Glow/Native/Glow.cpp` with the two entry points.
2. Open the project: the Log says "Loaded Glow.Native" before the game's
   module.
3. Build a JIT package and look in `Data/Modules.txt`; build a NativeAOT
   one and see there's only the executable.
