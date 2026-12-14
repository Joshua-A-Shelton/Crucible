# 0140 — Icons

**Status:** Accepted (2026-11-30, built 2026-11-30); the fifth of the
owner's additions (milestones), tried by hand by the owner. Names settled
by the owner as drafted (2026-11-30; docs/naming.md).

## Context

Nothing had an icon:

- the editor's and the games' windows showed the system's default;
- neither Windows executable had an icon resource;
- Linux had no desktop entry.

A game needs its own icon, set with the project.

## Options

- **The art:** concepts drawn to choose from; the owner's own; or a
  placeholder.
- **A game's icon:** picked from its images in Build Settings; or a fixed
  file in the project.
- **Per platform:** the window, the Windows executable, and a Linux desktop
  entry; or the window and the executable only.
- **At run time:** a PNG in the package's Data; or Windows reading its own
  executable's icon.

## Decision

Decided by the owner (2026-11-30): the owner's own art, picked in Build
Settings, all three per platform, and a PNG in Data. The names were
approved as drafted.

1. **The art** is the owner's `CrucibleIcon.png`, a glowing crucible.
   - Its painted-in checkerboard was keyed out, at the owner's request. The
     glow's opacity was worked out from how far its red exceeds its blue
     over the grey, which holds whatever grey is behind. The crucible inside
     its outline was kept solid.
   - The file was replaced with the clean one.
   - Replaced by the owner's new art (2026-12-14, 1024 px, its
     transparency already clean); the icon files were made again from it.
2. **The editor's icon files** come from `scripts/make_icons.py` (Pillow, run
   by hand when the art changes) and are checked in, in
   `src/native/launcher/icons`:
   - `Crucible.ico`: 16 to 256 px, each a PNG. Sizes of 32 px and under are
     cut closer to the crucible, so its glow doesn't cost them their size.
   - `Crucible.png`: 256 px.
   - `CrucibleIcons.rc`: written by hand, it puts the ICO into the editor's
     and the launcher's executables on Windows.

   The build copies `Crucible.png` and `Crucible.ico` beside the launchers.
   On Linux it also wrote `crucible.desktop` there, until ADR 0166 moved
   the desktop entry to the editor's install.
3. **Windows' icons:**
   - `setWindowIcon(window, pixels, width, height)` sets a window's icon
     from RGBA8 pixels.
   - Every window starts with the default. The platform reads it once while
     it starts, from beside the executable: `Data/Icon.png`, else
     `Crucible.png`.
   - It's decoded with stb_image, already the engine's, compiled static in
     the core so it can't clash with the importers' copy.
4. **A game's icon:** `BuildSettings.Icon`, one of the project's images,
   picked in Build Settings (Crucible's when none). Packaging makes its
   files:
   - The image is decoded as a sprite is, centred on a transparent square,
     and scaled with its alpha premultiplied (`IconFiles`).
   - Every package gets `Data/Icon.png` (256 px).
   - On Windows, the ICO is written into the executable
     (`Packager.SetExecutableIcon`, with Windows' resource calls).
     JIT and NativeAOT packages alike, replacing the launcher's own.
   - On Linux, `<Game>.png` and `<Game>.desktop` go beside the executable.
     The desktop entry gives their paths where the package was made.
   - A game whose image can't be read gets Crucible's, and the Log says why.

## Consequences

- Each window, executable, and desktop entry shows the editor's or its
  game's icon.
- **Desktop support varies:** not every desktop lets a window set its own
  icon. Wayland compositors without the toplevel-icon protocol use the
  desktop entry, matched by `StartupWMClass`.
- **A moved package's desktop entry** points where it was made. An
  installer writes the paths again.
- The checks:
  - `IconTests`: premultiplied scaling, PNGs and ICOs read back, the
    desktop entry, and on Windows the icon written into an executable.
  - `BuildSettingsChecks`: the Icon row offers Crucible's and the images,
    saves the pick, and packages it.
  - `package_game` expects the icon files in every package.
