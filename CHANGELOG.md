# Changelog

What changes for games, plugins, and mods made with Crucible: the public
engine and editor APIs, file formats, and anything an existing project has
to change or will notice. Everything may change until 1.0, and every such
change is listed here (ADR 0117).

It starts on 2026-12-22. Earlier changes are in `docs/decisions/`.

## Unreleased

### Added

- Editor code can ask an asset about itself: `AssetDatabase.LengthOf`
  (animation clips, sprite clips, sounds), `BoundsOf` (models), and
  `PixelSizeOf` (textures) (ADR 0182).
- Native plugins can draw many copies of a mesh without an entity for each:
  mesh batches, `crucible/MeshBatches.h` (ADR 0183).
- Materials can move their vertices: a material type that also implements
  `IVertexMaterial` has an `offset`, and its `.crmaterial` says how far it
  moves them, `MaxOffset` (ADR 0183).
- An official plugin, `Foliage`: a `GroundCover` component grows the layers
  of a `.crfoliage` over a mesh, everywhere or by a `.crdensity` map. In the
  editor, the Paint Foliage tool (B) paints the map, and the Foliage panel
  edits the layers (ADR 0183). Its materials `FoliageToon` and `FoliagePbr`
  sway, catch light from behind, and settle with distance.
- A `Trampler` pushes the Foliage plugin's plants aside as it walks through
  them, and they stand up again behind it (ADR 0183).
- A mesh batch source can add numbers to the frame for its materials to
  read: `addBatchData`, and `batchData()` in shaders (ADR 0183).
- A material that moves its vertices can give their `normal` too, and knows
  its `tangent` and `ground` (ADR 0183).
- Shaders can import the modules of plugins the project uses
  (`import Foliage;`) (ADR 0183).
- Models have an import setting `LodMethod`: `Simplify`, as before, or
  `Thin`, for tufts of grass (ADR 0183).
- A `MeshBatch` can shrink its last copies away as fewer are drawn: `drawn`
  and `shrinkOver` (ADR 0183).
- Native plugins can draw blended quads by the thousand, without an entity
  for each: particle batches, `crucible/ParticleBatches.h`. A blended
  material type can be drawn with them if it's also an `IParticleMaterial`,
  and finds the particle's age, random number, and flipbook frame in its
  `SurfaceInput` (ADR 0185).
- A blended material can add light to what's behind it instead of covering
  it, `SurfaceData`'s `additive`, and fade out where it meets something
  solid, `softEdge(input, distance)` (ADR 0185).
- An official plugin, `Particles`: a `ParticleEffect` component plays a
  `.crparticles`, an effect of one or more emitters, where its entity is, and
  `Effects.Play` plays one from code without an entity (ADR 0185).
- The Particles plugin's materials: `ParticleUnlit`, for fire and magic, and
  `ParticleToon`, for smoke and dust, lit by the scene (ADR 0185). They fade
  where they meet something solid and near the camera, and can blend a
  flipbook's frames or dissolve.
- Effects are made and edited in the editor: `Create > Particle Effect`, a tab
  with a preview, curves, and colors, and the selected effect playing in the
  scene; `View > Play Effects` plays them all (ADR 0185).
- A `Ribbon` component (the Particles plugin) leaves a trail where its entity
  has been: always, while code says so, or while an animation window is open.
  `Ribbons.Clear` removes one at once, for teleports (ADR 0185).
- 2D particle effects: a `ParticleEffect2D` component plays a
  `.crparticles2d` where its entity is, and `Effects.Play2D` plays one from
  code. They're drawn among the sprites, with sprite materials, 2D lights, and
  pixel cameras. `Create > Particle Effect 2D` makes one, in a tab of its own
  (ADR 0185).
- An effect's emitters are put in another order by dragging them in its tab
  (ADR 0185).
- A sprite run's sprites can be placed by the plugin that adds it, instead of
  by an entity: `SpriteRun::ownPlacing` and `SpriteTexture::pixelsPerUnit`,
  `crucible/SpriteRuns.h` (ADR 0185).
- A particle batch can be a strip through points instead of quads:
  `ParticleBatch::strip` and `particleStripPoint()` (ADR 0185).
- For editor code: `CurveGraph` and `ColorRampEditor`, controls for a `Curve`
  and a `ColorRamp`; `EditorScene.AddIcon` and `AddViewportControls`, a
  component's icon and controls in the Viewport; `EditorContext.IsPlaying`;
  `Workspace.Unsaved`, a tab's own unsaved work; `SplitPanel`, to lay out a
  tab in any shape; `Workspace.InspectorContent`, `InspectorTitle`, and
  `InspectorTitleDetail`, a tab's details in the Inspector; `PreviewView`'s `ShowsGrid` and `ShowsOverdraw`
  (ADR 0185).
- A C++ system can be told when its schedule stops, `SystemDesc`'s `stop`,
  as a C# system's `Stop` is (ADR 0185).
- `SmallCurve` and `SmallColorRamp` (`Crucible.Animation`): a `Curve` and a
  `ColorRamp` of up to 8 points that a component can hold, edited in the
  Inspector on a graph and a strip. `[Range]` keeps a curve's values between
  two, and a custom card puts several on one graph with
  `DrawerContext.Curves` (ADR 0185).
- `Curve` and `ColorRamp` (`Crucible.Animation`): a number, and a color, that
  change over time (ADR 0185).
- `Transforms.Teleport`, and C++'s `scenes::teleport`: moves an entity
  somewhere in the world at once, so ribbons break, effects make nothing on
  the way, and tramplers and hitboxes press and hit only where they land
  (ADR 0187).
- A material's parameter can be a `bool`: a checkbox in the Inspector, `true`
  or `false` in the file (ADR 0183).
- `FoliagePbr` has `glare`, how strongly it mirrors a low sun, and both
  foliage materials `lightBySide` (ADR 0183).
- The Hierarchy has a search field, over names and components (ADR 0184).
- A `Wind` component: the direction, speed, and gusts those materials sway
  by (ADR 0183).

- File > Project Settings…: the project's input asset, UI theme, sorting
  layers, and physics layers, and what its plugins and its own code declare
  with `[ProjectSettings("…")]` and read with `ProjectSettings.Get<T>()`. They're
  kept in the `.crproject`'s new `"Settings"`. Moving or deleting a sorting layer
  rewrites the scenes and prefabs so everything stays on its own (ADR 0186).
- Editor code hears of a change there: `EditorContext.SettingsChanged`
  (ADR 0186).
- How far from the camera plants are trampled, and how much at once, are
  settings of the project's: Trample Distance and Trample Patches (ADR 0186).
- An extension's Create item can have its file named first:
  `EditorAssets.AddCreate(path, fileName, create)` (ADR 0188).
- An asset field can say what its material is used for, and its list has only
  the materials that work: `[MaterialFor(MaterialUse.Sprite)]`, or
  `CRUCIBLE_HINT_MATERIAL_FOR(Sprite)` in C++. `EditorAssets.IsMaterialFor`
  asks the same for an extension's own list (ADR 0089).
- `Ribbon2D`: a trail among the sprites, with a texture, a sprite material, or
  neither, lit by 2D lights, and sorted with them (ADR 0189).
- Sprite clips have animation windows, made in the Sprite Sheet Editor.
  `Hitbox2D` and `Ribbon2D` listen to a `SpriteAnimator`'s (ADR 0189).
- `ParticleEffect2D` and `Ribbon2D` can be drawn in the sorting layer of the
  sprite they belong to, `UseSpriteLayer`, on by default, in scenes already
  saved as well (ADR 0189).
- A component's fields can be grouped into sections that fold in the Inspector:
  `[Section]`, `CRUCIBLE_HINT_SECTION`, and `DrawerContext.Section`
  (ADR 0189).
- C++ components' fields can be renamed without losing what's saved:
  `CRUCIBLE_FORMERLY_NAMED` (ADR 0189).
- Native 2D sources can draw strips: `SpriteRun::strip`, with
  `spriteStripPoint`, and `SpriteRun::behindSprite`. `animatorOf2D` finds whose
  animation windows a 2D entity listens to (ADR 0189).
- Plugins with C++ can be shared built: their C# compiled, their C++ as
  source, built by each project using them (ADR 0191).
- File > Editor Settings…, with where the C++ tools are (ADR 0191).
- A UI control, `ProgressBar`: filled from the left by its `Value`, 0 to 1
  (ADR 0194).
- `CharacterController.MoveAll` moves many characters at once, on every core:
  1,600 in CrowdBench take 1.2 ms rather than 5.1 on Windows. Each ends up
  where `Move` would have put it (ADR 0196).

### Changed

- Scenes with many animated characters take less CPU time: their skinning is
  prepared on every core. 1,600 figures in CrowdBench on D3D12: 18.5 to
  12.8 ms.
- Lamps that don't reach a pixel are no longer passed to its shading model:
  a game's own `IShadingModel` gets no `light` call for them. Only one that
  adds light without multiplying by the light's color will notice.
- `LightData` in shaders is 64 bytes, filled out by `padding0`, `padding1`,
  and `padding2`: D3D12 on NVIDIA read it far slower at 52.
- File > Build Plugin… is File > Build Plugins…, and builds several at once;
  its command is `File.BuildPlugins`, not `File.BuildPlugin`. A built plugin
  keeps its description (ADR 0191).
- The editor builds C++ with the tools it finds on your machine, not where
  they were when the engine was built, and a project opens without them
  (ADR 0191).
- A menu bar's menu gives focus back as it closes, to what had it before the
  menu's title was clicked (ADR 0191).
- Plugins no longer show in the editor's Assets panel. Show in Assets, in
  File > Plugins…, shows one of the project's own, only for you. A plugin made
  for others to use its assets lists the folders in its `.crplugin`:
  `"SharedAssets": ["Models"]` (ADR 0190).
- An animation's windows are called animation windows (ADR 0189). Scenes,
  prefabs, and models' import settings with the old names are still read. Code
  has to change: `Window` of `Hitbox`, `Hitbox2D`, and `Ribbon` is
  `AnimationWindow`; `Animator.OpenWindows` and `OpenWindow` are
  `ActiveAnimationWindows` and `ActiveAnimationWindow`;
  `AnimationEventKind.WindowOpen` and `WindowClose` are `AnimationWindowOpen`
  and `AnimationWindowClose`; `[WindowName]` is `[AnimationWindowName]`;
  `ClipImportSettings.Windows` and `ClipWindowSettings` are `AnimationWindows`
  and `ClipAnimationWindowSettings`. In C++, `openWindows` is
  `activeAnimationWindows`, `CRUCIBLE_HINT_WINDOW` is
  `CRUCIBLE_HINT_ANIMATION_WINDOW`, and `ClipWindow` is `ClipAnimationWindow`.
- The ribbon's Inspector is folded into sections, and the column of names is
  wider (ADR 0189).
- What the Assets panel's Create menu makes is named before it's made, and
  Escape makes nothing (ADR 0188).
- Every list of materials has only the ones that work there: sprite materials
  for sprites, tilemaps, and 2D effects; blended ones that particles can use
  for effects and ribbons; 3D ones for models and plants (ADR 0089).
- UI Theme is chosen in Project Settings, no longer in Build Settings
  (ADR 0186).
- The time that material and sprite shaders read, the wind, and trampled
  plants follow the game's time while it plays: they stop when it's paused.
  They went by the clock (ADR 0183).
- Several `Wind`s in a scene blow as one, blended; only one of them did. Effects
  feel the same gusts as plants (ADR 0183).
- A fast `Trampler` presses its whole path, and its `Radius` has no limit; it
  was cut to 16 m (ADR 0183).
- `PlayingEffect.Move` without a rotation keeps the one the effect has. It
  turned it upright (ADR 0185).
- The particle materials' `smoothFrames` is a `bool`. Files with 0 or 1 still
  load; C# code sets `true` or `false`.
- Renaming or deleting a foliage layer changes the density maps of every
  scene, and deleting one takes its painting too (ADR 0183).

- Shaders, materials, and models are imported again the first time a
  project is opened: their imported files gained fields (ADRs 0183, 0185).

UI (ADR 0063, controls together):

- A modal popup or dialog keeps hover, tooltips, and the wheel from what's
  behind it, not presses alone, and `UIRoot.HitTest` finds nothing there.
  The wheel counts as used while one is open.
- A `ListBox` whose focused item goes from its end focuses its new last item.
- A `Popup` (a `ComboBox`'s list among them) closes when its `Anchor`
  leaves the tree, is hidden, or is scrolled wholly out of view.
- A `Dialog`'s message scrolls when it's too long for the window; its label
  is now inside a `ScrollView`, for themes that name it by its parent.
- A row being renamed in a `TreeView` stays open when it's scrolled away,
  rather than keeping the text typed so far.

### Fixed

- Models no longer change shading abruptly as they switch levels of detail:
  simplifying counts their normals as well as their shape, and simpler levels
  wait until both are close. Models import again once (ADR 0043).
- Scenes with instances of prefab files (`.crprefab`) load in Run Standalone,
  and when a game loads them while playing in the editor. They had failed
  with "the prefab can't be found".
- Normal maps light surfaces the way they lean. Surfaces with one had been
  lit as if they faced away, too dark.
- The editor no longer freezes while it imports a project's assets: a window
  tells how it's going (ADR 0194).
- A `Sprite`'s and a `Tilemap`'s Material list was always empty in the
  Inspector (ADR 0089).
- An asset saved and imported by editor code (`EditorAssets.Reimport`) and
  then put back as it was, by git say, shows what's in the file again. It kept
  showing the newer version.
- `Wind` moves particles in the editor and in packages without NativeAOT, as
  it did with it.
- C++ modules can use every engine component. `linkEngineComponents` had left
  out `Wind`, `Sprite`, `PixelCamera`, `SpriteAnimator`, the 2D lights,
  `BoneAttachment`, the animation sources, and `MaterialOverride`, whose
  queries found nothing except under NativeAOT.
- Ctrl+Z after scrubbing a number undoes that, rather than nothing.
- The Assets menu's item for a UI theme or layout reads "Edit UI Theme", not
  "Open in Edit UI Theme".
- The editor's Viewport and Game panels, and its previews, show scenes in the
  game's own colors. They were too pale, dark colors most of all: 104 showed
  as 170.
- Play in the editor works with a game or plugin system ordered against one
  of the engine's own, `crucible.TransformPropagation` for one. It refused to
  start, though the built game ran.
- With nothing in a dialog focused (after a press on its message), Escape,
  Tab, and the gamepad act on the dialog, not on the page behind it.
- A `ListBox` with no height of its own in a `ScrollView` makes only the
  rows in view; it made every row.
- Focus moving to something inside nested scroll views always scrolls it
  into view.
- A press that closes the menus open over a dialog no longer also clicks in
  the dialog.
- A `TreeView` drag goes on when the pressed row is scrolled away or its
  place in the list is, and ends when its node goes.
- Builds without a GPU (`--no-gpu`, remote builds) find the engine's
  shader library, so plugins' shaders import on a fresh project (ADRs 0146,
  0181).
- Ground cover no longer makes a frame 12 ms longer now and then on D3D12, as
  the camera moves through it.
