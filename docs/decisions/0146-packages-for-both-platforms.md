# 0146 — Packages for both platforms

**Status:** Accepted (2026-12-01); the review's findings, order 1:
packages for both platforms. Built 2026-12-01; tried by the owner, the
Other Machine settings then moved under the Platforms row. Amended by
ADR 0181 (2026-12-18): macOS is a third platform, with a machine for each
other platform in place of the one Other Machine. Names settled
by the owner 2026-12-02 (docs/naming.md).

## Context

Build makes a package only for the platform the editor runs on (ADR 0100,
0101; findings, Shipping). A game on Steam ships for Windows and Linux.
NativeAOT can't compile for another OS (.NET 10's documentation: cross-OS
native compilation isn't supported); JIT packages could be cross-built,
but a game's C++ and Crucible's own native pieces need that OS's
compiler, and DXIL on Linux needs DXC's Linux build.

## Options

- **Approach:** a remote build on a second machine; cross-built JIT
  packages with remote for the rest; a CI workflow.
- **Directions:** both ways; Windows from Linux only.
- **The other machine's settings:** per machine, in the editor's
  settings; or in the project.
- **A GPU-less build:** yes, so WSL and servers build; or the other
  machine needs a GPU.
- **Sending:** only what changed, the other machine keeping its Cache; or
  everything each time.
- **Its Crucible:** the same build; or the same version line.
- **SSH:** the system's OpenSSH and the user's keys; or an SSH library.

## Decision

Decided by the owner (2026-12-01): every first option.

1. **Platforms:** `BuildSettings.Platforms` (`PackagePlatform`: `Linux`,
   `Windows`; Build Settings' Platforms row), empty for this machine's
   alone. Build makes each: this machine's here, the other's there, each
   into `Project.PackageFolderFor(platform)` (`Build/<Platform>/…`).
2. **The other machine** (`EditorSettings.RemoteMachine`, set in Build
   Settings' Other Machine section, under the Platforms row, with Check Connection): its `Host`, an
   SSH host as the user's OpenSSH knows it, or `wsl` (WSL on this Windows
   PC, through wsl.exe), or `local` (this machine, for the checks); its
   `Editor`, the Crucible editor there with any options it needs; and its
   `Folder` for projects (`crucible-builds`, from its home).
3. **The same build:** `CrucibleVersion.Build`, a hash of the engine's
   sources (`src/`, `plugins/`, `cmake/`, the top CMakeLists.txt; text
   with LF endings), made at every build (`cmake/CrucibleBuildId.cmake`).
   The other machine's must match. As built, not the git commit drafted:
   the samples' edits mark a tree modified, and a tree synced by archive
   has no commit of its own, yet both build the same engine.
4. **A remote build** (`RemoteBuild`): the other machine says its build
   and platform (`--no-gpu --game-arg identify=1`); the project's folder
   there is `<Folder>/<Name>-<hash of its path here>`; what changed since
   the last send (by content hash; `Sync.json` there lists what was
   sent; never Cache or Build) goes as a tar stream, with the new list
   and what was deleted, which the editor there applies; Build runs there
   without a GPU; the package comes back as a tar stream into a staging
   folder, then replaces the last. Only `tar` is needed there besides
   Crucible: Linux and Windows 10+ both have it. Its output joins the
   Log, each line marked with the host.
5. **Without a GPU:** the launcher's `--no-gpu` starts no renderer and
   runs no frames (SDL's offscreen video driver unless one is chosen); the
   engine runs the game assembly's `NoGpuEntry` instead
   (`INoGpuEntry`, `NoGpuEntryAttribute`). The editor's (`NoGpuBuild`)
   loads its plugins' importers, imports, builds the code, cooks, and
   packages, as Build does.

## Consequences

- Either platform's packages from either machine, NativeAOT and a game's
  C++ included, given a machine of the other platform (WSL is one on any
  Windows PC) with the same Crucible build.
- The other machine's Steamworks SDK (ADR 0145) is its own editor
  settings'.
- A Linux package brought to Windows loses its files' executable bits:
  ship it from Linux, or set them in SteamPipe's depot.
- Tried: Linux to Windows over SSH (the Walker's Windows package built on
  the owner's Windows PC from Linux, and run there on D3D12). Not tried
  yet: Windows to Linux, over SSH or WSL.
- Not yet: both platforms built at once (they run one after the other);
  a CI workflow.
- The checks: `RemoteBuildTests`, what's sent of a project and a send's
  deletions kept inside it; `launcher.jit.remote` (`RemoteChecks`), the
  Platforms row and Other Machine section, a build refused with no other
  machine, another build refused, a machine of the wrong platform
  refused, this platform's package built on `local` without a GPU,
  brought back, and run, then sending nothing, then a deletion sent; with
  `other-host=` and `other-editor=` (by hand), the other platform's
  package built on a real machine.
