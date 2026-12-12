# Assets

Everything a game loads lives in the project's `Assets` folder. The editor
imports each source file into a fast-loading form in `Cache/` and imports
it again when the file changes.

## Getting files in

- **Copy them into `Assets/`** with your file manager. The editor notices
  and imports them.
- **Or drag them onto the Assets panel's folder tiles.** A glTF's buffers and
  images come with it ([Dropping files](../learning/dropping-files.md)).

| Kind | Source files | Notes |
|---|---|---|
| Models | `.gltf`, `.glb`, `.fbx` | Meshes, skeletons, skins and animation clips. glTF is the reference format ([Mesh import](../learning/mesh-import.md), [FBX import](../learning/fbx-import.md)). |
| Textures | `.png`, `.jpg`, `.tga`, `.hdr` | Mipmapped and compressed. What a texture is used for (colour, data, UI, sprite) is an import setting ([Texture import](../learning/texture-import.md)). |
| Sounds | `.wav`, `.ogg`, `.flac` | ([Audio codecs](../learning/audio-codecs.md)) |
| Fonts | `.ttf`, `.otf` | For text in the UI and the game. |
| Shaders | `.slang` | Material shaders ([Materials](../learning/materials.md)). |

Crucible's own files are text you can read and diff:

| File | What it is |
|---|---|
| `.crscene` | A scene |
| `.crprefab` | A prefab |
| `.crmaterial` | A material: a shader and the values for its fields |
| `.cranimstates` | An animation state machine |
| `.crinput` | A game's input actions |

Plugins add kinds of their own, such as tilesets and tile maps.

## IDs and sidecars

Each asset has a sidecar beside it (`Grass.png.crmeta`) holding:
- **its ID,** which scenes and prefabs use to refer to it rather than its
  path;
- **its import settings.**

Always keep the two together, and commit both. Renaming or moving a file
in the Assets panel takes the sidecar with it, so nothing that uses the
asset breaks. If you rename it in your file manager without the sidecar,
the editor sees a new asset and a missing one ([Renaming and deleting
assets](../learning/asset-files.md)).

## Import settings

Select an asset in the Assets panel and the Inspector shows its import
settings. For example:
- a texture's **Usage** (colour, UI, sprite and so on), which the editor
  guesses from the image when it first arrives, and whether it has mipmaps;
- a model's **Generate Collision**: off, a triangle mesh for static level
  geometry, or a convex hull for things that move ([Collision
  meshes](../learning/collision-meshes.md)).

Changing a setting reimports the asset. **Reimport** on its menu forces one.

## The Assets panel

- **F2 renames** and **Delete deletes**. Both are undo steps, so Ctrl+Z
  brings a deleted file back, sidecar and all.
- **Right-click > Create** makes folders and new assets, such as an
  Animation State Machine.
- **Drag an asset into the Viewport or the Hierarchy** to place it. A model
  becomes an entity tree, a prefab a linked copy, and a sprite an entity
  that draws it.
- Tiles show thumbnails of models, textures and materials ([Asset
  thumbnails](../learning/asset-thumbnails.md)).

## Materials

A material is a shader plus values for its fields. New projects start on
the built-in toon and physically based materials. A model's material slots
point at `.crmaterial` files, set in its import settings.

To write your own, put a `.slang` file in `Assets/`. Every struct in it
that implements `IMaterial` becomes a material. Importing it compiles one
shader variant per material and writes a matching C# struct, so your code
can set values directly ([Materials](../learning/materials.md)).

## In a shipped game

A build cooks the assets it needs into an archive, `Game.crpak`. Patches,
DLC and mods are archives layered over it, so a later archive's assets
replace or add to the game's ([Cooking](../learning/cooking.md), [Layered
archives](../learning/layered-archives.md)). See [Shipping](shipping.md).
