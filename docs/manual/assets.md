# 5. Assets

An **asset** is anything a game loads that isn't code: models,
textures, sounds, fonts, materials, shaders, scenes, prefabs, input
maps, styles, tilemaps. This chapter covers how assets are identified,
imported, referenced from components, loaded at run time, and packed
for shipping.

## 5.1 Asset IDs

Every asset has a **GUID**, its `AssetId`, and everything that refers to
an asset stores that ID, never a path. So renaming or moving a file
breaks nothing: the ID goes with it.

Where the ID is kept depends on the kind of file:

- **Crucible's own text files** (scenes, prefabs, materials, input maps,
  styles, tilemaps, tilesets, chains, animation state machines) keep it
  inside, as `"$guid"`. They're files the editor writes and people merge
  in version control, so the ID travels inside them.
- **Files made by other programs** (`.png`, `.gltf`, `.wav`, `.ttf`) get
  a **sidecar** beside them: `brick.png.crmeta`, holding the ID, which
  importer reads the file, and its import settings:

```json
{
  "Guid": "ecb752d4-f94b-4ea5-9fc2-3a12a43f2136",
  "Importer": "Texture",
  "Settings": {
    "Usage": "Sprite",
    "Mipmaps": true,
    "PixelsPerUnit": 16
  }
}
```

Move or rename assets in the editor's Assets panel, which moves the
sidecar too. Outside the editor, move the file and its sidecar together;
a file that turns up without one gets a new ID, and what referred to the
old one no longer finds it.

**Making one.** Right-click a folder, or the empty space beside its files,
and choose **Create**. A tile appears with its name open, and nothing is made
until you've named it: Enter, or clicking elsewhere, makes the file, and
Escape makes nothing. The file's extension is added for you. A name that's
taken, or that a file can't have, stays open to be changed, and the status bar
says why; showing another folder gives it up. A material, a scene, a folder,
and the rest are all named this way, plugins' too; a shader's name must start
with a letter, since its material type is named after it.

To work on an asset's file outside Crucible, right-click it in the Assets
panel: **Open in Default App** opens it in the program the system uses
for its kind (on Windows, the first time for a kind it doesn't know, the
system asks which), and **Show in Folder** opens the file manager at it.
Double-clicking opens only Crucible's own editors.

In C#, `AssetId` is a 16-byte value (`AssetId.None` is unset); in C++ it
is the same 16 bytes, so components holding asset IDs work on both sides.

## 5.2 Importing

Source files aren't loaded as they are. An **importer** turns each into
Crucible's own binary format, ready to load fast. The importers:

| Importer | Reads | Writes | What it does |
|---|---|---|---|
| Texture | `.png`, `.jpg`, `.jpeg`, `.tga`, `.hdr` | `.crtexture` | Decodes (stb_image), makes mipmaps, compresses to BC formats |
| Mesh | `.gltf`, `.glb` | `.crmesh` | Meshes, materials, skins, animations, the node tree (cgltf, meshoptimizer) |
| Fbx | `.fbx` | `.crmesh` | The same from FBX (ufbx) |
| Sound | `.wav`, `.flac`, `.ogg` | `.crsound` | Decodes and stores audio |
| Font | `.ttf`, `.otf` | `.crfont` | Fonts for text rendering |
| Material | `.crmaterial` | `.crmat` | A shader and its parameter values and textures |
| Shader | `.slang` | `.crshader` | Compiles Slang to DXIL and SPIR-V |
| AnimationStateMachine | `.cranimstates` | `.cranimmachine` | States, transitions, and parameters |
| Input | `.crinput` | `.crinp` | Input actions and bindings |
| Style | `.crstyle` | `.crsty` | UI styles |
| Tilemap, Tileset (Tilemaps plugin) | `.crtilemap`, `.crtileset` | | Tile maps and their tile sets |
| Foliage, Density (Foliage plugin) | `.crfoliage`, `.crdensity` | `.crfol`, `.crden` | What grows on the ground, and where |
| Particles (Particles plugin) | `.crparticles` | `.crpar` | A particle effect: its emitters, their curves sampled |
| Particles2D (Particles plugin) | `.crparticles2d` | `.crpar2d` | The same for a 2D effect |
| Chain (Physics2D plugin) | `.crchain` | `.crchn` | 2D chain collider outlines |

glTF is the recommended model format: it's an open standard, and it's
the best supported. FBX is supported because so many tools and stores
use it.

Some choices worth knowing:

- **Mipmaps are Crucible's own**, filtered in linear colour space with a
  sharp filter (Kaiser or Lanczos) rather than the usual box filter, so
  distant textures stay crisp, which matters for the target art style at
  Steam Deck resolution.
- **Textures are compressed** with bc7enc_rdo: BC7 for colour, BC5 for
  normal maps, BC1–BC4 where they fit. HDR textures are stored as
  uncompressed 16-bit floats.
- **Models are optimized** with meshoptimizer, which also makes their
  levels of detail. That suits closed surfaces; for tufts of grass and
  other meshes of many thin pieces, the import setting `LodMethod` =
  `Thin` makes each level of fewer, wider pieces instead.

### The cache

Imported files are kept in the project's `Cache/Imported`, never in
version control, and rebuilt whenever they're missing. Each import is
keyed by a hash (XXH128) of:

- the source file's contents,
- its import settings,
- and the importer's version,

so an import is redone exactly when one of those changes. An import is
also redone when an asset it read while importing changes (a model
whose textures it looked up), because the database records those as its
dependencies. Raising an
importer's version reimports everything it made, which is how a fixed
importer reaches old projects.

**The asset database** indexes every asset: its ID, path, importer,
settings, what it depends on, and what it references. It's rebuilt by
scanning `Assets/` every time a project opens, because the sidecars and
text files are the truth and an index kept separately could drift from
them. A stamp file in `Cache/` (each file's size, time, and hash) lets
unchanged files skip hashing, so opening stays fast.

While the editor runs, it watches `Assets/` (inotify on Linux,
`ReadDirectoryChangesW` on Windows) and reimports files a moment after
they stop changing, since a program saving a file often writes it in
several pieces. A changed model updates every instance of it in open
scenes.

Opening a project, the files watched or dropped in, **Refresh**,
**Reimport**, and applied import settings are imported on a thread of their
own, so the editor's window goes on drawing. When that takes more than half a
second, the *Importing assets* window shows how many files are done and which
one it's at, and the editor can't be used until it closes. A project's first
opening is the usual case: nothing of it is imported yet, and it opens once
everything is. Closing the editor meanwhile finishes the file it's at, and
the rest are imported the next time.

### The binary format

Every imported file uses one container: a header, a table of sections,
and each section's bytes. It's designed to be loaded with almost no
work:

- Section contents are plain fixed-size data, little-endian, with
  offsets instead of pointers, so they're used in place once read.
- Each section is compressed separately with zstd, so each decompresses
  straight into where it's going, and sections decompress in parallel as
  jobs. A section that doesn't shrink is stored raw.
- Each section carries a CRC32C checksum of its uncompressed bytes,
  checked when loading, so a damaged cache file is found and reimported
  instead of loading garbage. Sizes and offsets are always validated.
- Old versions are refused, never migrated: imported data is a cache,
  and the database reimports from source.

The cache uses a fast compression level; shipped archives use zstd's
highest levels. Both decompress at the same speed.

## 5.3 Referring to assets from components

A component refers to an asset with an `AssetId` field. `[AssetKind]`
limits which kinds the Inspector accepts, and gives it a picker that
offers only those:

```csharp
[Component, Serialized]
public partial struct Footsteps
{
    [AssetKind(".crsound")]
    public AssetId Sound;

    [Range(0, 2)]
    public float Volume;
}
```

The kind is the imported file's extension (`.crsound`, `.crmesh`,
`.crtexture`, `.crmaterial`), since that's what the game loads. Dragging
a file from the Assets panel onto the field works too.

Because the reference is an ID, cooking (§5.5) can follow it: importers
record which other assets their output names (a material's textures and
shader), and scenes and prefabs name theirs in their components, so the
build packs exactly what's reachable.

## 5.4 Loading at run time

Assets load **asynchronously**, on background jobs, so loading never
stalls a frame:

- Asking for an asset (a mesh, texture, material, sound, collision
  shape, or animation clip) returns a handle at once. A background job
  reads the bytes, decompresses, parses, and creates it; GPU uploads are
  recorded on the worker and submitted on the copy queue.
- Once a frame, the `Assets.Publish` system makes finished loads
  available on the main thread. Handles say whether they're ready.
- **Until something is ready, it waits, then appears:** a mesh instance
  is drawn once its mesh, materials, and textures all are; a sound starts
  when it's loaded; a physics body is made once its shape is; an
  animator holds its bind pose.
- Loads are counted: each user acquires and releases, and an asset is
  unloaded after its last user lets go. Nothing still in use by a frame
  on the GPU is freed; GPU resources wait until frames already submitted
  have finished.

For most games this is invisible: putting a `MeshInstance` on an entity
is what loads its model. For a whole level, `Scene.LoadAsync` (chapter
4, §4.2) acquires everything the scene lists first, then adds all its
entities in one frame, so a level never appears half-loaded.
`SceneLoadRequest.Progress` drives a loading screen.

Where the bytes come from is the **asset source**: in the editor, the
asset database's cache; in a shipped game, its archives. Game code
reads raw bytes with `AssetSource.Read(id)` (for its own formats); most
code never needs to.

### Plugins' assets

A plugin's assets are named by the plugin and a colon:
`Dialogue:Icons/Talk.png`. (A colon can't appear in a Windows file name,
so these never clash with the game's own paths.) They show in the Assets
panel as a folder of their own, keep their IDs in their sidecars wherever
the plugin's folder goes, and are packed like the game's.

## 5.5 Cooking and shipping

Building a game **cooks** its assets into one archive, `Game.crpak`:

1. **The roots** are the project's build settings (Build > Build
   Settings…): its **scenes**, the first being the one the game starts
   with, and an **Always Include** list of assets or folders, for things
   game code loads by ID that no scene names.
2. Starting from the roots, the cooker follows every reference (§5.3)
   and packs only what's reachable. Unused assets in the project cost
   nothing in the shipped game.
3. Each imported file is stored whole, its sections recompressed at
   zstd's highest level (19); scenes and prefabs as they are. Entries
   start on 4 KiB boundaries, and an index sorted by ID allows a binary
   search.
4. For each scene, the archive also lists every asset it reaches, which
   is what `Scene.LoadAsync` acquires before adding the scene.

Cooking doesn't depend on the operating system, except for shaders: an
archive holds the shader formats its editor imports (SPIR-V on Linux,
DXIL and SPIR-V on Windows, metallibs on macOS), so each platform's
package is cooked on a machine of that platform (§12.4). The editor's `--cook <folder>` cooks without a window,
for build machines.

### Patches and DLC

Archives can be layered: a later layer's copy of an asset replaces an
earlier one's, without the earlier archive being rewritten.

- **A patch** (`Data/Patch.crpak`) holds only the assets that changed
  since a release, and is only used over the exact `Game.crpak` it was
  built against (by build ID); otherwise it's refused with an error in
  the log, and the game runs as released.
- **Releases are kept:** Build > Mark as Release stores the shipped
  `Game.crpak` and a record of each asset's checksum in the project's
  `Releases/<version>/`, so any machine can build an update against it.
- **DLC** (`Data/DLC/<Name>.crpak`) is mounted by the game when it
  chooses (`GameArchives.MountDlc(name)`), and refused if it's missing,
  damaged, or needs a newer game version. `AvailableDlc` lists what's
  installed.

Layers swap atomically: background loads read through a fixed snapshot
of the layers, so mounting DLC between levels never disturbs a load in
progress, and reading takes no lock.

## 5.6 Writing an importer

A plugin can add importers for new kinds of file. An importer is a class
deriving from `Importer<TSettings>`, where `TSettings` is a
`[Serialized]` class of its settings (shown in the Inspector when the
file is selected):

```csharp
[Serialized]
public partial class DialogueImportSettings
{
    public bool TrimWhitespace = true;
}

public sealed class DialogueImporter : Importer<DialogueImportSettings>
{
    public static readonly uint Kind = Tag.Of("DLOG");

    public override string Name => "Dialogue";          // stored in sidecars: never change it
    public override int Version => 1;                    // raise it to reimport everything
    public override IReadOnlyList<string> Extensions => [".dialogue"];
    public override string OutputExtension => ".crdlg";

    public override void Import(ImportContext context, DialogueImportSettings settings)
    {
        string text = Encoding.UTF8.GetString(context.ReadSource());
        if (settings.TrimWhitespace) text = text.Trim();

        ImportedFileWriter output = context.CreateOutput(Kind, kindVersion: 1);
        output.Add(Tag.Of("TEXT"), 1, Encoding.UTF8.GetBytes(text));
    }
}
```

The editor finds importers by type: when a project opens, it makes every
concrete `Importer` with a parameterless constructor in the editor
assemblies of the plugins the project uses. Throwing from `Import` fails
the import, with the message shown on the asset; `context.Warn(…)`
notes a problem without failing it.

What `ImportContext` offers:

| Member | Does |
|---|---|
| `ReadSource()`, `SourcePath`, `AssetPath`, `Asset` | The file being imported, and its ID |
| `CreateOutput(kind, version)` | The imported file; add sections to it |
| `AddSubAsset(name, kind, version, extension)` | Another output with its own ID (a model's animation clips) |
| `ReadDependency(assetPath)` | Reads another source file and makes this import depend on it |
| `ReadImported(id)` | Reads another asset's imported output (importing it first if needed), as a dependency |
| `IdOf(assetPath)`, `PathOf(id)`, `Resolve(relative)` | Finding other assets |
| `Reference(id)` | Records that the output names an asset, so cooking packs it |
| `Warn(message)` | A warning shown on the asset |

Set `IsText => true` for a format the editor writes and people merge:
such files keep their ID inside (`"$guid"`) and have no sidecar.
Chapter 7 shows a complete plugin with an importer, and how the
runtime side reads the output.
