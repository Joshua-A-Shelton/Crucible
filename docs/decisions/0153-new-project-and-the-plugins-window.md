# 0153 — New Project and the Plugins window

**Status:** Accepted (2026-12-03); the owner's additions of 2026-12-03
(review findings, order 3). Built 2026-12-03; tried by hand by the owner.
Names settled as drafted (2026-12-03; docs/naming.md).

## Context

The editor could make a mod project but not a project: `Project.Create`
was only used by the checks. And a project's official plugins (ADR 0123)
were chosen by editing its file's `"Official"` list by hand (open items:
"A Plugins window"). The owner asked for a checklist when a project is
made, and the same checklist for changing one's mind mid-project.

## Options

- **New Project:** one editor dialog (name, folder, checklist); the
  system's save dialog, then a checklist.
- **When every box is ticked:** `"*"` (official plugins added later turn
  on with an engine update); always the names.
- **The Plugins window:** a dialog listing the official plugins and the
  project's own; a dockable panel; the official ones only.
- **Applying a change:** reopen the project; start and stop plugins live.
- **Turning off one a scene uses** (decided with the findings): ask, then
  strip its components; keep them as data and warn; refuse while used.

## Decision

Decided by the owner (2026-12-03): one dialog, always the names, a
dialog with both lists, reopening, and ask then strip.

1. **File > New Project…** (`NewProjectDialog`): Name ("MyGame"), Folder
   (with Browse…, always starting in the user's home: beside the open
   project, a sample's folder, a new project landed inside another
   project's code and broke its build), and the official plugins, each with its description and every
   one ticked to start with. A name names the game's code, so it follows
   the plugin and mod name rule; a folder already there and not empty is
   refused, Create staying disabled while either is wrong. Create makes
   `<folder>/<name>` (`Project.Create(folder, name, official)`), asks
   about unsaved changes, and opens it on a new scene.
2. **Always the names.** The checklist writes `"Official"` as the names
   ticked, never `"*"`: an engine update never turns on a plugin the
   project didn't choose. Projects already using `"*"` keep it until
   their plugins are changed.
3. **File > Plugins…** (`PluginsDialog`, not for mod projects, which use
   their game's): the same checklist ticked as the project uses them,
   then "This project's plugins" (its own, from `Plugins/`, with their
   versions and any problems; "None"). OK applies a change; Cancel
   doesn't.
4. **A change reopens the project:** unsaved changes asked about first,
   then `Project.SetOfficial(names)` writes the list and the project
   opens again on its last scene (ADR 0152), with the new set.
5. **Turning off a plugin whose components are used asks first:** its
   components are those its runtime assembly defines, by saved name; the
   project's scenes and prefabs using any are listed ("Turn off Tilemaps?
   Its components are removed from 2 files: … This can't be undone in
   the editor: keep a copy in version control.": Turn Off and Remove,
   Cancel). Turned off, they're removed from each file wherever they are:
   an entity's components, an instance's overrides, and the components an
   override removed.
6. **A plugin's description:** `"Description"` in its `.crplugin`
   (`Plugin.Description`), one line, shown in both lists. The official
   plugins have one each.

## Consequences

- Unsaved changes are asked about after the dialogs, before anything is
  written, so the scene saved is the one the strip then sees on disk.
- Both dialogs lift the theme's 440-pixel cap on a dialog's width (it's
  for messages), so the descriptions and folder fit.
- The project's own plugins are listed, not changed: they're folders
  under `Plugins/`, added and removed as files.
- Checked by `launcher.jit.new-project` (`NewProjectChecks`),
  `AProjectIsMadeWithTheOfficialPluginsNamedAndChangesThem`,
  `AManifestsDescriptionIsRead`, and
  `StrippingAPluginsComponentsLeavesTheRest`.
