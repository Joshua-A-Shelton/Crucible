# 0166 — Installing the editor

**Status:** Accepted (2026-12-12), the owner's request while trying the
editor. Built, and tried by the owner; names settled as built (2026-12-12;
docs/naming.md).

## Context

The editor ran only from the build tree. The desktop entry the build wrote
beside it (ADR 0140) opened an editor whose libraries, assemblies, and
module toolkit all pointed into that tree by absolute paths, and the
editor started without a project showed empty panels. The owner wanted a
build that runs with no folders or projects given, and a start screen of
recent projects when the editor is opened without one.

## Decision

Decided with the owner (2026-12-12):

- **`cmake --install`** copies the editor into a folder of its own:
  `~/.local/share/Crucible/Editor` on Linux, `%LOCALAPPDATA%\Crucible\Editor`
  on Windows, or wherever `--prefix` says: in a folder of its own because
  on Linux the editor's settings (`editor.json`, SDL's preferences folder)
  are in `~/.local/share/Crucible`, and an install replaces its folder. One install at a time, no versions side by
  side; installing again replaces the folder. A folder that holds other
  files is refused, never emptied.
- **It can build every package.** It carries what native modules and
  NativeAOT packages need (`include/`, and `lib/` with the static
  libraries, the AOT launcher's objects, and BindGen), and the shipping
  preset's build in `Shipping/`, laid out the same way, for Shipping
  packages. The install refuses until the shipping build is there
  (`CRUCIBLE_SHIPPING_DIR`, which already named it) and was built from the
  same sources (its build ID matches).
- **Relocatable.** Each `CrucibleModule.json` it writes has paths relative
  to its own folder, which the editor resolves when it reads one; on Linux
  the copied libraries find their neighbours through `$ORIGIN`. The folder
  can be moved, as long as the shortcut follows.
- **Shortcuts:** on Linux, `~/.local/share/applications/CrucibleEditor.desktop`,
  named as the editor's windows name their app so taskbars match them to
  it (an older `crucible.desktop` is removed), with the desktop's caches
  refreshed after (Plasma kept starting the build tree's editor from its
  cached old entry);
  on Windows, a Start menu `Crucible.lnk`. The build no longer writes a
  desktop entry. `CRUCIBLE_INSTALL_NO_SHORTCUT` in the environment, or a
  `DESTDIR` on Linux, leaves them alone.
- **The dependencies' own install rules** (SDL, zstd, box2d, box3d,
  FreeType, doctest, Slag) install into the build folder
  (`install-dependencies/`), so the editor's folder holds only the editor.
- **The start screen, a small window.** Started without a project, the
  main window is like a dialog box: 720×480 in the middle of the display,
  with only the icon, title, minimize, and close; no menus, Play bar,
  status bar, maximizing, or resizing (the owner, after seeing it first
  built in the full editor). It shows "New Project…", "Open Project…", and "Recent
  Projects", newest first, each with its name and folder, opened by a
  click (with its last scene, as the Recent menu does). A project whose
  file is gone is marked "Missing", with "Remove" to take it off the list.
  The list scrolls when it's long. Added after the owner tried it
  (2026-12-12): each project shows its icon (its Build Settings' Icon,
  read from the image without opening the project), else Crucible's; a
  "⋯" beside each, and a right-click on it, opens "Show in Folder",
  "Remove from List", and "Delete Project…", which asks first ("Delete
  Diorama? Its folder … goes to the Trash.") and moves the folder to the
  system's Trash, never deleting it: the freedesktop.org Trash on Linux
  (not across drives; the Log says why), the Recycle Bin on Windows. New
  Project…'s plugin list scrolls, so the dialog fits the small window. It's shown only at start; once a
  project opens, the window grows back to the size it started at, with its
  panels, menus, and bars, for the rest of the session (there's no Close
  Project). Floating panel windows wait until then, and quitting from
  the start screen leaves the saved layout as it was. The platform gains `windowSize`, `setWindowSize`, and
  `centerWindow` for it; Wayland doesn't let apps place windows, so there
  the compositor decides where it goes.

## Consequences

- The editor in the build tree stays as it was, for working on the engine;
  the installed one is for using it. Installing again after a rebuild
  picks up the changes.
- An install needs both the `release` and the `shipping` presets built
  from the same sources.
- `install.editor` installs into the build tree and runs the installed
  editor's start screen check, so the install is tested on both platforms.
- Close Project, versions side by side, and an installer or package for
  others are left for later.

## Names

Settled as built (2026-12-12; docs/naming.md):

- ADR 0166 "Installing the editor"; `docs/learning/installing-the-editor.md`;
- `CrucibleEditor.desktop` (added while trying it), replacing `crucible.desktop`;
- the default prefixes `~/.local/share/Crucible/Editor` and
  `%LOCALAPPDATA%\Crucible\Editor`; the folders `include/`, `lib/`,
  `lib/BindGen/`, `Shipping/`; the Start menu `Crucible.lnk`;
- `StartScreen`; "Recent Projects", "Missing", "Remove";
- `StartScreenChecks`, `launcher.jit.start-screen`, `install.editor`;

Added while building:

- `cmake/CrucibleInstall.cmake`, `crucible_install_editor()`,
  `cmake/InstallEditor.cmake`, `install-dependencies/`,
  `CRUCIBLE_INSTALL_NO_SHORTCUT`; `tests/packaging/install_editor.cmake`;
- native `windowSize`, `setWindowSize`, `centerWindow`;
- added after trying it: "⋯", "Show in Folder", "Remove from List",
  "Delete Project…", "Delete {Name}? Its folder {path} goes to the
  Trash.", "Move to Trash" ("Recycle Bin" on Windows); `ProjectTrash`
  (`MoveToTrash`, `ShowInFolder`, `TrashName`), `IconFiles.ProjectTexture`;
  `StartScreen.LastMenu`, `DeleteQuestion`, `Dispose`; the style classes
  `start-row`, `start-icon`;
- `EditorWindow.Instead`, `InsteadSize`; `Shell.ShowStartScreen`, `Shell.StartScreen`,
  `OpenProjectAndScene`, `RemoveRecentProject`; `StartScreen.Page`, `Rows`,
  `Refresh`; the style classes `start-screen`, `start-title`,
  `start-project`, `start-missing`; `start-screen.png`.
