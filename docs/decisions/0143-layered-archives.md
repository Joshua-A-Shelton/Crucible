# 0143 — Layered archives: patches and DLC

**Status:** Accepted (2026-12-01, built 2026-12-01); the review's findings,
order 1: layered archives. Names drafted before building, placeholders
until the owner settles them (docs/naming.md).

## Context

A game reads one archive, Game.crpak (ADR 0098, 0099), installed as the
only asset source. The review made layering "most important" for
shipping (findings, Shipping): updates and DLC, and later mods, which
share it.

How others do it: Unreal layers pak files by priority, a patch's winning;
Godot loads more PCK files over the base. Stores send updates as diffs of
a game's files (Steam in chunks of about 1 MB), so rebuilding Game.crpak
for an update, every offset moved, makes a large download. A small patch
archive beside the unchanged release is the usual answer.

## Options

- **Patches:** a patch archive of what changed since the release; or a
  whole new Game.crpak each update, left to the store's diffing.
- **Which archives open:** the patch opens itself and the game mounts
  DLC; or every archive in Data opens itself.
- **DLC code:** assets only; or assemblies too (JIT only).
- **DLC contents:** entries in Build Settings; or a folder per DLC.
- **The release patched against:** its record kept in the project; or
  the shipped Game.crpak pointed at.
- **A patch holds:** everything since the release (cumulative); or since
  the last patch.
- **Checks:** a patch names its base and a DLC the game version it
  needs; or patches only.
- **The released Game.crpak** (raised while drafting: an update must ship
  it byte for byte, and a record of hashes can't rebuild it): kept with
  the record; or brought by the developer.

## Decision

Decided by the owner (2026-12-01): every first option.

1. **Pack format 3.** `PackHeader` grows to 96 bytes: `role`
   (`PackRole`: `Game`, `Patch`, `Dlc`), `gameVersion` (major, minor,
   patch), `buildId` (new each cook), and `baseBuildId` (a patch's: the
   game archive it was built against). Older archives are refused
   (Unsupported): cook again.
2. **Layers in the core.** `mountArchive` puts an archive over those
   mounted and `unmountArchive` takes it off; the newest layer with an
   asset serves it. Both run on the main thread; jobs read through an
   immutable snapshot of the layers, swapped atomically, so a read under
   way never sees a half-made change and takes no lock. Old snapshots are
   freed when nothing is mounted. Up to 32 layers. `installArchiveSource`
   still installs one archive alone.
3. **A packaged game's archives** (`GameArchives`): at start, Game.crpak
   is mounted, then `Data/Patch.crpak` over it if there is one and it
   names this Game.crpak's build ID; otherwise it's refused with an error
   in the log and the game runs as released. The patch's start scene wins
   if it names one. DLC (`Data/DLC/<Name>.crpak`) is mounted by the game:
   `MountDlc(name)` returns a `MountResult`, refusing a missing or damaged
   file, one that isn't a DLC, or one needing a newer game than
   `GameVersion` (the patch's, or the release's). `AvailableDlc` lists the
   DLC beside the game; `UnmountDlc` takes one off between levels. Run
   from a project, nothing is mounted and every asset is there, so
   `MountDlc` succeeds and changes nothing.
4. **The game's version** is `BuildSettings.Version` (major.minor.patch,
   1.0.0 by default), written into every archive.
5. **Releases.** Build > Mark as Release keeps the last full build's
   Game.crpak, as it shipped, in `Releases/<Version>/` with
   `Release.crrelease` (`ReleaseRecord`: the version, the build ID, and
   each asset's SHA-256 over the bytes stored). It refuses an update's
   build and a version already kept. Releases go in the project (Git LFS
   suggested): any machine can build an update. One archive serves both
   platforms: cooking doesn't depend on the OS.
6. **Updates.** With `BuildSettings.PatchFrom` set to a kept release, a
   build copies that release's Game.crpak into the package unchanged and
   writes Patch.crpak: every asset whose stored bytes differ from the
   record's, or that's new, and every scene's asset list. Each update's
   patch holds everything since the release, so a player who skipped one
   loses nothing and only two layers are ever loaded. The version must be
   newer than the release's.
7. **DLC.** `BuildSettings.Dlc` lists `DlcBuild`s (`Name`, `Scenes`,
   `Include`). A DLC's archive holds what its roots reach that the game's
   don't; the game's leaves out what only a DLC reaches. Its scene lists
   name what it needs from the game too. Its `gameVersion` is the version
   it was built with. Code a DLC needs ships in the game's own update, so
   JIT and NativeAOT games work the same.
8. **Build Settings** gains a Release card (Version, Patch From, Mark as
   Release) and a DLC card (each DLC's name, scenes, and Always Include,
   added from drop-downs or dropped from the Assets panel; Add DLC,
   Remove DLC). The window's changes now keep every setting (the icon was
   lost before when another setting changed).

## Consequences

- A game ships an update as Patch.crpak beside its untouched Game.crpak,
  and DLC as archives the store delivers and the game mounts once the
  store says the player has them (store integration, next).
- Mods can be layered the same way (findings, Mods).
- Not yet:
  - deleting an asset in a patch (an asset nothing reaches isn't loaded,
    so none is needed);
  - DLC with its own code;
  - a game argument to mount DLC for testing a package by hand.
- An archive is read into memory whole to hash it when marking a
  release, which is fine below 2 GB; a streamed hash can come with games
  that large.
- The checks:
  - native `ArchiveLayerTests`: the newest layer wins, header fields,
    reads on four threads while a DLC is mounted and unmounted 2,000
    times, the 32-layer limit, closing a mounted archive, and older and
    damaged archives refused;
  - `LayeredArchiveTests` (Crucible.Assets): a release marked once, an
    update's patch holding exactly the changed and new assets, its
    header, version errors, and a DLC holding only what the game doesn't;
  - `GameArchivesTests` (JIT and NativeAOT): the patch over its release,
    one for another release refused, DLC refused by an older game,
    mounted, winning, and unmounted;
  - `launcher.jit.releases` (`ReleaseChecks`): a package built, run, and
    marked; the version and Patch From set in the window; an update built
    and run patched with the Level's new entity; a patch for another
    release refused; an update not marked; a DLC added and cooked.
