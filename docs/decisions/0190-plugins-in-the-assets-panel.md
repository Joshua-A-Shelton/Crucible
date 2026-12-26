# 0190 — Plugins in the Assets panel

**Status:** Accepted (2026-12-26). Each choice below was the owner's, all but
a few before building.

## Context

A plugin with assets had a folder of its own in the Assets panel (ADR 0118).
While official plugins had none it hardly showed. Once Particles, Foliage, and
SpriteEffects had some, every project got their folders, though most plugins'
assets are their own business. Some plugins are made of assets for others to
use, though, and someone working on a plugin needs to see all of it. Whether a
plugin is source or compiled doesn't say which: ones with C++ are always shared
as source.

## Decision

1. **Plugins don't show in the Assets panel**, official, compiled, or source.
   Their assets still work, and asset fields still list them.
2. **Show in Assets**, a tick for each of the project's own plugins in
   File > Plugins, shows all of one, for working on it. Official plugins have
   no tick. It takes effect on OK.
3. **The tick is only for the person who made it**: it's in their editor
   settings (`ShownPlugins`), by project, not in the project.
4. **One ticked with no `Assets` folder** gets the folder, and an empty row.
   If it can't be made, the Log says why, and the tick stays.
5. **A plugin's author can share folders**: `SharedAssets` in the `.crplugin`
   lists folders of its `Assets`, which show for everyone who uses it, with
   everything in them. There's no way to list "all". A folder inside another
   can be listed (`Models/Trees`), and `Models` then shows holding only that.
   They're under the plugin's name. `\` and a slash at the end are accepted.
   No official plugin shares any.
6. **A listed folder that isn't there is a warning in the Log** when the
   project opens, and the plugin still works. Capitals must match, on every
   system. A plugin, or a folder in it, with only missing ones to show has no
   row.
7. **Outside its shared folders, nothing can be made.** Create is greyed out,
   and files dropped aren't imported: the note says "MedievalProps shows only
   its shared folders: drop into one of them". The same goes for the viewport
   and the Hierarchy while the panel is at such a folder, since they import
   into the panel's folder.
8. **A shared folder, or one holding one, can't be renamed or deleted**: the
   manifest names it, and what's hidden in it would go too. What's inside can.
   Show in Assets lifts this and 7.
9. **Show Prefab in Assets is greyed out** for a prefab that doesn't show.
10. **Mod projects have File > Plugins too**, with their own plugins only: the
    official ones are the game's choice.

A compiled plugin stays read-only, as before (ADR 0118).

## As built

- `AssetsPanel.Visible` answers for a folder, or for the files in it, and
  `CanMakeIn` is the second: what's made somewhere has to show there.
- Build Plugin keeps `SharedAssets` in the manifest it writes.
