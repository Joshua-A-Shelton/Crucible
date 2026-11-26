# SDKs, runtimes, and rolling forward

Why a clone failed on a machine with a newer .NET, and how the project now
builds on any newer SDK while staying reproducible (ADR 0134).

## Two things called ".NET"

- **The SDK** builds: the compiler, MSBuild, NuGet. Its version, such as
  10.0.403, says which runtime patch it was released with, and so which
  versions of some tools it picks.
- **The runtime** runs the built code. A machine can have several of each.

## global.json picks the SDK

A `global.json` at the repository's root says which SDK `dotnet` uses inside
it. `rollForward` says how far it may stray from the version named:

| Value | Uses |
|---|---|
| `disable` | exactly that SDK, or fails |
| `latestPatch` | the newest patch in the same feature band (10.0.4xx) |
| `latestFeature` | the newest .NET 10 SDK at or above it |
| `latestMajor` | the newest SDK at or above it, any major |

Note that "latest" means the newest installed, not the lowest that fits.

## Why it was pinned exactly

NuGet lock files record every package's exact version, so a restore can be
checked. Two packages aren't referenced by the project, though: the
NativeAOT compiler and the trimmer come from the SDK, at its own patch.
A newer SDK meant different versions, different lock files, and a CI
restore that refused them. Pinning the SDK made that go away, and made
every other machine fail instead.

## Pinning the packages, not the SDK

The SDK keeps a list of the tool packages it would use (`KnownILCompilerPack`,
`KnownILLinkPack`). A small MSBuild target sets their versions from one
property before the SDK reads the list. Any SDK then restores the same
packages, and the lock files stop depending on the SDK at all.

## The runtime rolls forward too

A program's `runtimeconfig.json` says which runtime it wants and a
`rollForward` policy for when that exact one isn't there. `Major` means:
use .NET 10 if it's installed, else the next major that is. The editor
then starts on a machine with only a newer .NET, instead of refusing.

## Try it

1. `dotnet --list-sdks`: the SDKs this machine has.
2. In the repository, `dotnet --version`: the one `global.json` chose.
3. Look in any `packages.lock.json` for `Microsoft.DotNet.ILCompiler`: its
   version is `CrucibleAotPackVersion`, whichever SDK you have.
