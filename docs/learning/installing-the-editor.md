# Installing the editor

`cmake --install build/release` puts the editor in a folder of its own
(ADR 0166), which runs from anywhere with nothing on its command line. This
note is about what it takes to make a build tree's program movable.

## Why a build tree's program can't just be copied

A build puts each piece where it's convenient for building, and links them
by the paths it knows:

- **Libraries find each other by absolute paths.** On Linux, the linker
  writes a *run path* (RUNPATH) into each executable and library: the
  folders to look in for the libraries it needs. CMake fills it with the
  build tree's folders, so a copy elsewhere still loads, or fails to find,
  the build tree's libraries. `$ORIGIN` in a run path means "the folder this
  file is in", so the install rewrites each copy's run path to `$ORIGIN`
  (and `$ORIGIN:$ORIGIN/../..` for a plugin's library, two folders down).
  `readelf -d <file>` shows what a file has. Windows has no run paths: a
  DLL is looked for beside the executable first, so copying the DLLs beside
  it is enough.
- **Data files name paths too.** The module toolkit (`CrucibleModule.json`)
  tells the editor where the headers, libraries, and tools for building a
  game's native code are: about 40 absolute paths into the build tree. The
  install writes its own, with paths *relative to the toolkit's folder*,
  and the editor resolves them against wherever the file is. Relative
  paths are what make a folder movable: nothing in it says where it is.
- **Programs look beside themselves.** The editor finds its assemblies,
  plugins, fonts, and shaders next to its executable, which is already how
  an installed folder is laid out.

## What `install()` runs, and in what order

CMake's `install()` rules are collected from every directory as it
configures, and `cmake --install` runs them in that order. Libraries added
with `FetchContent` bring their own rules (headers, static libraries, CMake
package files), meant for installing the library, not a program built with
it. Crucible's first rule moves the install prefix into the build folder,
so those land there; the editor's rule, last, puts it back and copies the
editor. Most of the copying is an `install(CODE)` that includes a script,
because it needs to read the toolkit's JSON, follow symlink chains, and
rewrite run paths: things plain `install(FILES)` can't do.

## Installing over an install

An install replaces the folder outright, so nothing from an older version
lingers: a file the new version no longer has would otherwise still be
loaded. Because that deletes a folder, it only does so when the folder is
clearly an earlier install (it has `CrucibleModule.json`); any other folder
with files in it is refused.

## Shortcuts

A desktop *entry* (`.desktop` file, the freedesktop.org standard) in
`~/.local/share/applications` puts a program in Linux desktops' menus. A
taskbar matches a window to its entry by the window's app ID (on Wayland)
or class (on X11), which is why the editor's entry is named after it,
`CrucibleEditor.desktop`; `StartupWMClass` says the same thing inside the
file. Desktops also cache their entries, so an install runs
`update-desktop-database` and, for KDE Plasma, `kbuildsycoca6`: without
that, Plasma went on starting what an older entry named. A Windows Start
menu shortcut is a `.lnk` file in the user's Start Menu Programs folder,
made through the `WScript.Shell` COM object. Both point at the installed
executable by its absolute path, so moving the folder means installing
again (or editing the shortcut).

## Deleting to the Trash

The start screen's Delete Project… never deletes a folder outright: it
moves it to the Trash, where the file manager can restore it. On Windows
.NET has a call for the Recycle Bin. On Linux the freedesktop.org Trash
specification is simple enough to follow directly: the folder moves into
`~/.local/share/Trash/files/`, under a name not taken there, and a
`.trashinfo` file of the same name in `info/` records the original path
(percent-encoded, like a URL) and when it was deleted. File managers read
that file to put it back. The `.trashinfo` is made first, created new, so
two programs trashing the same name at once can't both take it. A folder
on another drive than the Trash can't be moved there cheaply (a move
across file systems is a copy), and the specification puts it in that
drive's own trash instead; the editor doesn't, and says so rather than
deleting it.
