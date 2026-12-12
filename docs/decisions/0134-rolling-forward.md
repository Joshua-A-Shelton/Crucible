# 0134 — Rolling forward

**Status:** Accepted (2026-11-26); the first of the owner's additions
(milestones). Amended 2026-12-12: the runtime packs are pinned too. Supersedes ADR 0031's pinning of the exact .NET SDK (its C
runtime decision stands). Names are placeholders until the owner settles
them (docs/naming.md).

## Context

The owner cloned the project onto a machine with a newer .NET 10 SDK, and
it wouldn't build: `global.json` named SDK 10.0.403 with roll-forward
disabled (ADR 0031), so any other SDK was refused.

ADR 0031 pinned the exact SDK for one reason. With NativeAOT, the lock files
record the AOT compiler (`Microsoft.DotNet.ILCompiler`) and the trimmer
(`Microsoft.NET.ILLink.Tasks`) at the versions the SDK picks: the patch it
was released with. Machines on different SDKs wrote different lock files,
and CI's locked restore broke at each .NET patch. Every other package is
pinned by its own reference.

Games' projects aren't involved: the editor builds them outside any
repository (`GameBuilder.RunDotnet`), so no `global.json` applies.

## Options

**The SDK:** any newer SDK, .NET 11 too (`latestMajor`); newer .NET 10 SDKs
only (`latestFeature`); as it was. **The hosted runtime** (the editor, JIT
games, tools, tests) on a machine without .NET 10's: roll to a newer major;
require .NET 10.

## Decision

Decided by the owner (2026-11-26). The other machine had a newer .NET 10 SDK.

1. **Any SDK at or above 10.0.403 builds** (`global.json`: `rollForward`
   `latestMajor`).
2. **The AOT compiler and trimmer are pinned** by an MSBuild property,
   `CrucibleAotPackVersion` (10.0.14, in `Directory.Build.props`), so the
   lock files are the same whichever SDK restores. Moving to a new .NET
   patch is still a deliberate commit: it changes the property and
   regenerates the lock files.
3. **The hosted runtime rolls to a newer major** when .NET 10's isn't
   installed (`RollForward` `Major` for every project). .NET 10 is used
   when it is.
4. **CI builds with exactly 10.0.403:** it installs that SDK and turns
   `global.json`'s roll-forward off before building, so its results don't
   move with the runner image.

## How it works

- **Pinning:** the SDK lists the two packages as `KnownILCompilerPack` and
  `KnownILLinkPack` items, at the versions it was released with. A target in
  `Directory.Build.targets`, `CruciblePinAotPacks`, runs before
  `ProcessFrameworkReferences` and sets their versions for the project's
  target framework. The runtime packs are pinned with them (see the
  amendment): the original belief that they follow the compiler's version
  was wrong.
- **Checked:**
  - restoring with another SDK (10.0.114, another feature band) changed no
    lock file;
  - pinning 10.0.13 for a test changed the lock file to 10.0.13, and
    putting it back restored 10.0.14 exactly.
- **`latestMajor` picks the newest SDK installed**, not the lowest that
  fits. Locally that's the point. CI wants one exact SDK, hence step 4.
- **`RollForward` `Major`:** keeps .NET 10, at its latest patch, when it's
  installed; otherwise uses the lowest newer major. It replaces the
  `LatestMinor` a dynamically loaded library (the engine, ADR 0011) got by
  default. Shipped games are self-contained (JIT, ADR 0100) or have no
  runtime (AOT), so it doesn't touch them.

## Consequences

- A clone builds on any machine with .NET 10.0.403 or newer, including a
  later major's SDK targeting net10.0.
- A newer SDK may still compile slightly differently (its C# compiler and
  analyzers). CI is the reference build.
- Updating .NET is still one commit: `global.json`'s minimum (if wanted),
  `CrucibleAotPackVersion`, CI's `DOTNET_SDK_VERSION`, and the lock files.

## Amendment (2026-12-12): the runtime packs are pinned too

Decided by the owner, found while making the ARM64 Windows build work.

**Context.** The first machine with SDK 10.0.404 couldn't publish anything
with NativeAOT, for x64 or ARM64: "Overriding System.Private.CoreLib.dll
with a newer version is not supported." The AOT compiler was pinned at
10.0.14, but the runtime packs weren't, and the SDK picked them at its own
patch (10.0.15). The compiler carries its own CoreLib and refuses a runtime
pack newer than itself. So "NativeAOT's runtime packs follow the compiler's
version" held only while the SDK and the pin were on the same patch.

**Options.** Pin the runtime packs to `CrucibleAotPackVersion` too; move
the pin to 10.0.15 (fixes this machine, breaks again at the next patch, and
pairs a newer compiler with an older pack on 10.0.403 machines); install
exactly 10.0.403 here (leaves the gap for every other machine, though
`latestMajor` invites newer SDKs).

**Decision.** Pin them. `CruciblePinAotPacks` also sets
`LatestRuntimeFrameworkVersion` to `CrucibleAotPackVersion` on the SDK's
`KnownFrameworkReference` for `Microsoft.NETCore.App` (CoreCLR's runtime
pack, which self-contained publishes use) and on its NativeAOT-labelled
`KnownRuntimePack`. The compiler, trimmer, and runtime are then always one
.NET patch, whichever SDK builds, and moving to a new patch is still the one
property.

**Checked:** with SDK 10.0.404, `Crucible.Engine` publishes with NativeAOT
for win-x64 and win-arm64; no lock file changed (the runtime packs aren't
recorded in them).

**Not covered:** games' projects, which the editor writes outside the
repository (`GameBuilder`), get neither pin. They use the SDK's own
compiler and runtime packs, which always match each other, so they don't
hit this; a game's package just takes the runtime at the SDK's patch.
