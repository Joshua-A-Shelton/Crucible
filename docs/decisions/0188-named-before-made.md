# 0188 — New assets are named before they're made

**Status:** Accepted (2026-12-26). Each choice below was the owner's.

## Context

The Assets panel's Create menu made its files at once, as "New Shader.slang"
and the like. A folder, a scene, and a material then had their name open to
change; everything else had to be renamed afterwards, and a shader's material
type kept the old name.

## Decision

1. **A tile appears with its name open, and nothing is made yet.** Enter, or
   clicking elsewhere, makes the file with that name. Escape makes nothing.
2. **Everything in the menu works this way:** Folder, Scene, Animation State
   Machine, UI Layout, UI Theme, Shader, Material, Particle Effect, Particle
   Effect 2D, Foliage, and Chain. Tileset still opens its own window. What
   opened in a tab once made still does.
3. **The file's extension isn't shown** and is always added; one typed anyway
   isn't added twice.
4. **A name it can't have stays open,** the status bar saying why, whether
   Enter was pressed or something else clicked. Escape, or showing another
   folder, gives it up.
5. **A shader's name must start with a letter:** its material type is named
   after it.
6. **Extensions have it too:** a second `AddCreate`, given the suggested file
   name, whose code is given the finished path. The first one stays, for an
   item that opens its own window.

## As built

- `AssetsPanel.NameNew` shows the tile; it's kept through the panel's
  refreshes, and made by `AssetsPanel.Create`. Each `Shell.Create…` takes the
  whole path.
- Tests: `launcher.jit.asset-files` clicks through every item of the menu.
