# Open items

Everything not yet decided. Resolve each one, record the outcome in an ADR
or in CLAUDE.md, and remove it from this list. Items tagged with a
milestone are decided or checked when that milestone reaches them
(`docs/milestones.md`).

## Recheck before every release (until v1)

Workarounds for other people's bugs. Before each release, check whether
the bug is fixed in current drivers or tools; lift the workaround when it
is, and record which version fixed it.

- **Nested structs in `[GpuShared]` types** are refused because NVIDIA's
  Vulkan driver (621.01, 2026-10) places a nested struct's members at the
  outer struct's offset 0 in buffers reached through descriptor heaps.
  Recheck with the repro in ADR 0047 on current NVIDIA drivers (and report
  it to NVIDIA if no one has); allow nesting once it's fixed. → 0047
- **ThreadSanitizer can't run FreeType's rasterizer:** its
  setjmp/longjmp (`ftgrays.c`) trips TSan's longjmp check ("can't find
  longjmp buf", clang 23.1, 2026-11). TSan runs of the text tests cover only
  the distance-field tests (`-tc="distance fields*"`), which don't
  rasterize. Recheck with current clang; run the whole suite once it
  passes. → 0057
- **The Steam plugin is written against Steamworks SDK 1.65** (2026-07):
  its interfaces' versions (`SteamUserStats_v013`, `SteamFriends_v018`,
  `SteamUtils_v011`, `SteamInput_v007`) and Steam Input's one-byte
  packing. With each new SDK, run `Steam.Tests` with
  `CRUCIBLE_STEAMWORKS_SDK` set to it, check isteaminput.h's packing, and
  try app 480 by hand. → 0145
- **NativeAOT's `RhpContinueOnFatalErrors`** (.NET 10.0.14), which the
  Windows launcher calls so that faults in C++ are reported, is
  undocumented. With each .NET update, run `launcher.aot.crash-*` in a
  release build on Windows; a link error means it's gone. → 0178
- **GCC's `-Warray-bounds` false positive** in HarfBuzz 11.2.1's USE
  shaper (`hb-ot-shaper-use.cc`, release builds, GCC 16.2) is silenced for that
  target. Recheck with each HarfBuzz or GCC update. → 0057

- **SDL's Wayland data device is patched** (`cmake/PatchSdl.cmake`) to
  leave Crucible's window drags alone; without it, its decline cancels
  our drops (the compositor takes the last answer from an app's data
  devices). On each SDL update, check the patch still applies and is
  still needed (an SDL hook for app-defined drag types would replace it),
  and try a tear-off and dock-back on Wayland by hand. → 0066
- **Window moves bypass SDL** on Windows (a posted caption press), Wayland
  (`xdg_toplevel.move`), and X11 (`_NET_WM_MOVERESIZE`), since SDL has
  no call to start one: check on each SDL update whether it has gained
  one (`SDL_StartWindowMove` or the like) and use it. → 0066
- **`xdg-toplevel-drag-v1` is a staging protocol** (wayland-protocols
  1.45, vendored): check for a stable version, and that KWin, GNOME, and
  wlroots compositors still offer it (`CRUCIBLE_TEST_WAYLAND=1` native
  test prints what the desktop has). → 0066

- **Box3D is pinned at a master commit** (f36d061, 2026-10-20), not a
  release: before each release, look for a newer release (or a commit at
  least two weeks old), check its changes, and move the pin with its
  SHA-256 (cmake/CrucibleDependencies.cmake). → 0085
- **Box2D is pinned at v3.2.0** (2026-10-18): before each release, look for
  a newer release, check its changes, and move the pin with its SHA-256
  (cmake/CrucibleDependencies.cmake). → 0093
- **Slag is pinned at a commit on its `metal` branch** (056d0f0,
  2026-12-24), for render graph pass timing, transparent swapchains
  (Crucible doesn't use them yet), and shaders reading an attached depth
  texture on D3D12 (ADR 0185), which no release had: before each
  release, look for a Slag release with them (2.0), and move the pin
  back to a tag with its SHA-256 (cmake/CrucibleDependencies.cmake). → 0180

- **Slang writes `Texture2DMS.Load`'s coordinate as signed for Metal**
  (2026.18.2), which Apple's compiler refuses: the engine's shaders use
  `shaders/crucible/multisample.slang` instead, and a game's shader that
  loads from one won't build for macOS. Fixed in Slang 2026.24
  (shader-slang/slang pull request 14971): moving the pin to it or later
  removes the file. To do once the owner's Mac mini is here (decided
  2026-12-22), testing Slag and Crucible with it together. → 0181
- **Material parameters can't be arrays** because Slang's Metal output
  loads an array from a byte address buffer with one
  `as_type<array<...>>` cast, which Apple's compiler rejects (Slang
  2026.18.2; the `bool` form is shader-slang/slang#14157, the array form
  isn't reported yet, and Slag's open items hold it for the owner to
  review before it's sent). Before each release, compile a material with
  an array field for Metal with current Slang; once it builds, allow
  arrays again (the rest of their path is kept) and lift the refusal in
  `ShaderCompiler.cpp`'s `describeParameter`. → 0181

- **A `bool` material parameter's load is rewritten for Metal:** Slang
  (2026.18.2) writes `as_type<bool>(uint)`, which Apple's compiler refuses
  (shader-slang/slang#14157), so `ShaderCompiler.cpp`'s `fixBoolLoads` writes
  `bool(uint)`. Remove it once Slang does. Not yet built by Apple's compiler:
  to check on the owner's Mac mini. → 0183

## Measure as more moves into plugins (owner's goal, 2026-12-01)

Official plugins (ADR 0123, 0137, 0138, 0139) are there to strip size and
surface area from a game, and to keep what a game doesn't use out of the
editor. **A shipped game must not pay for that in speed**: work done in a
plugin should cost what it cost in the core. The editor may pay a little
(start-up scanning, a game assembly built for a project with no code).

- **What to keep measured:** a plugin's per-frame cost in a packaged game
  (JIT and NativeAOT) against the same work in the core: the Tilemaps
  plugin's drawing and collision first, then each system moved out
  after it. Measure each time something moves out of the core, and before
  each release.
- **Where a penalty could come from:** a hook called per entity per frame
  rather than per frame or per batch; a call across the shared library
  boundary in a hot loop (JIT games); work done again because a plugin
  can't reach the core's caches. The sprite-run and outline sources
  are per frame and per body built, which is why they cost nothing.
- **The physics benchmark** (ADR 0155): a packaged game timing each
  physics system per step, JIT and NativeAOT, to compare before and after
  3D physics moves out (step C); its 2D half (ADR 0158) for 2D's move,
  the Tilemaps plugin's collision included. → 0138, 0155, 0158
- **3D physics and the character controller moved** (ADR 0156): measured
  before and after at the same sizes on the same machines; the numbers
  are in ADR 0156. Their C# tests now run under the JIT only
  (`Physics.Tests`; they also ran NativeAOT in `Crucible.Engine.Tests`):
  the NativeAOT packages of the Walker and the benchmark still run the
  plugins' code AOT. 2D physics moved too (ADR 0159), measured the same
  way; the numbers are in ADR 0159.
  → 0155, 0156, 0159
- **Compound bodies** (ADR 0157): an entity has one collider; a body
  made of several shapes will come from child entities with colliders,
  the body the parent's. → 0157
- **2D physics moved** (ADR 0159): its C# tests now run under the JIT
  only (`Physics2D.Tests`; they also ran NativeAOT in
  `Crucible.Engine.Tests`); the NativeAOT packages of the Walker and the
  benchmark still run the plugins' code AOT. → 0159
- **Edit Points for polygons** (ADR 0159): a `PolygonCollider2D`'s points
  are edited as numbers in the inspector; the chain's Edit Points handles
  could edit them in the scene view too. The owner chose "not now"
  (2026-12-10). → 0095, 0159
- **What 2D's move still costs** (ADR 0159): Physics2D.Sync is 4–12 µs
  higher than before (under Revisit, for an optimization pass); and
  under the JIT on Linux, the same scene's
  Step was about 20 µs higher in most runs, though NativeAOT and Windows
  were level and turning tiered compilation off didn't change it. Totals
  are level, or faster with the runners. → 0158, 0159
- **Does 3D's pile sleep?** (found 2026-12-11, ADR 0159): after a 600-step
  warm-up 2D's settled scene costs Step 0.11 ms, but 3D's (no runners)
  still 0.44 against 0.55. Making 3D's bodies in entity order, as 2D's
  now are, barely changed it (0.41), so it isn't the order: find what
  keeps part of it awake, and whether it did before ADR 0157. → 0155, 0157

## Needs a decision from the project owner

- Upscaler licenses: DLSS, XeSS (FSR is MIT); SMAA's license. → 0004
  [when each is added]

## Revisit (owner's notes)

- **Next after particles** (the owner, 2026-12-24), two about plugins:
  - **How a plugin shows in the Assets panel.** Its folder came back once
    official plugins had assets, though the owner's rule is that plugins
    don't appear there (2026-12-12). Some have assets others use. Only
    showing "source" plugins doesn't work: C++ ones are always shared as
    source, so that doesn't say one is being worked on.
  - **Build Plugin with C++ code.** From reading it, it neither refuses nor
    includes the native module, so it likely says it worked and makes a
    broken plugin; it also drops the manifest's description. Not tried yet:
    test it first, then bring options.

- The Profiler (ADR 0180) shows only in the editor: none in Development
  packages, no saved captures. Collecting crash reports from players (ADR
  0178 writes them on the player's machine; Linux has no minidump) and
  an in-game console are missing too. The manual
  (debugging-and-profiling.md §14.11) says so.

- Choosing the GPU after ADR 0172: Linux has no software fallback until
  lavapipe (or another software Vulkan driver) supports
  `VK_EXT_descriptor_heap`; re-check with Slag's lavapipe item. A settings
  menu lists only the running backend's GPUs. Hosted CI on WARP
  (rehearsed 2026-12-15 on the Windows machine with
  `CRUCIBLE_TEST_FAIL_GPUS=1`): all 125 GPU tests pass one at a time, the
  real-time checks loosened there (ADR 0172), taking about an hour; six at
  once, editor checks time out. To decide when the job is set up: run the
  GPU tests serially, or with longer timeouts. → 0172

- The installed editor (ADR 0166), once it has been used for a while:
  whether to add Close Project (back to the start screen), versions side
  by side, or an installer or package to hand to others. The Windows Start
  menu shortcut hasn't been tried by hand yet. → 0166

- Physics2D.Sync, in an optimization pass (owner, 2026-12-11): since the
  move it's 4–12 µs higher than before (2–3%; Linux 0.151 → 0.156 ms,
  Windows 0.344 → 0.348, NativeAOT, the same scene). It gathers colliders
  kind by kind over five queries and a plugin's loop colliders, where one
  query found every Collider2D, and looks each body up to sort out the
  new ones. Ideas: one pass over the chunks that hold any collider; or
  keep the gathered list until the world's structure changes. 3D's
  Physics.Sync gathers the same way (ADR 0157). → 0157, 0159

- Physics steps slower on Linux than its hardware suggests (owner,
  2026-12-10): the benchmark's Physics2D.Step is 0.72 ms on the Linux
  machine (Ryzen 9 7900X, 23 workers) and 0.54 ms on the Windows one
  (Core i7-9700, 7 workers), though every other row is faster on Linux
  (ADR 0158); 3D's Physics.Step is about level (1.01 against 1.03,
  ADRs 0157, 0158), where the Linux machine is much the faster. Find
  out why: the workers (try fewer), how Box2D's and Box3D's tasks are
  handed to the job system, the compiler and its flags (GCC against
  MSVC), or the processor's two dies. → 0155, 0158
- Other systems as official plugins (owner, 2026-11-24): go over the
  engine's systems that could follow Tilemaps (ADR 0123) as swappable
  official plugins, used by default and removable per project. A deeper
  investigation, then a discussion (owner, 2026-12-03; review findings).
  → 0123

- Viewport tool keys (owner's try of ADR 0121, 2026-11-24): W, E, R, P
  and extensions' tool keys work only while a scene view has focus, so
  after selecting in the Hierarchy they need a click in the view first.
  The owner wants to change this after some hands-on time with the
  engine; one option is editor shortcuts that work wherever no control
  uses the key (as Unity's do). → 0121
- Selecting what's drawn only as outlines (owner's try of ADR 0121,
  2026-11-24): a click picks meshes and sprites only, so a scene of
  colliders alone (Chains2D) can't be clicked into. When the pick finds
  nothing, the nearest drawn outline within a few pixels (chain lines,
  colliders, 2D lights) could be selected. → 0121, 0095

- Animation clip storage (M8 step 1): clips are resampled at a fixed rate
  (30 Hz by default) and quantized to 16 bits (smallest-three rotations,
  translations and scales within each track's range). The owner asked to
  revisit it: keyframes as authored, other rates or precisions, and ACL
  (ADR 0026) when clip memory matters.
- 2D blend spaces (M8 step 4, ADR 0081): the owner asked for 1D now and 2D
  later, built so 2D needs no rework. The file already has room for two
  blend parameters and two-number positions; what's left is a weighting
  function (a triangulation or gradient bands) returning up to three
  weighted clips, and lifting the importer's refusal.
- Tilemap imports (M11 step 4): M11 paints tilemaps in the editor; the
  owner asked to come back to importing levels made in other tools (LDtk,
  MIT; Tiled's JSON) afterwards. → M11
- Try `Behind3D` by hand (M11 step 2): the owner tried the pixel camera
  except sorting layers drawn behind the 3D, to try once sorting layers
  can be set from the editor (they're edited in the project file for now,
  like physics layers). → 0106
- The Sprite Sheet Editor's tools (M11 step 3): the owner found it too
  easy to draw a frame by accident when selecting one. It needs a toolbar
  with at least Select and Draw, drawing only with Draw chosen. Not a
  priority; come back to it. → 0107
- Tilemap extras (M11 step 4): 90° turns per cell, animated tiles, and
  culling chunks off screen, each when a game needs it (more than one
  tileset a map came with ADR 0112). → 0108
- Auto-tiling (M11 step 4, after the owner's try of map mode): terrain
  brushes set up per tileset, edges and corners chosen while painting and
  stored as ordinary tiles, so nothing at run time. Its own step. → 0112
- 2D lighting extras (M11 step 5): shadows (light blocked by colliders
  and tilemap outlines), normal-mapped sprites, and lights that light only
  the sorting layers they name, each when a game needs it. → 0113
- A trigger layer (ADR 0112): Box2D's chains can't be sensors, so a
  layer's Tilemap collider can't be a trigger (water). It needs shapes
  that can: the merged outlines cut into convex pieces, or a tile's boxes.
  When a game needs it. → 0112
- Windows on sprite clips (M11 step 3): frame events are there; named
  ranges (a hitbox's active frames) as 3D clips have them come when a game
  needs them. → 0107

## From the engine review (findings noted 2026-11-25)

Findings from the engine review (`docs/review/findings.md`) the owner
noted to come back to, copied here so they're tracked with the rest
(2026-12-14). Each keeps the owner's timing, as the review's Order section
gives it. Findings already listed
elsewhere in this file aren't repeated.

Decide in the turn-based RPG's plan (the owner's order, 2026-12-22),
as its look says which matter: rendering to a texture and sorting layers
in the editor (both below), auto-tiling and importing levels made
elsewhere (above).

Before v1:

- **File watching is timing-sensitive:** watchers wait for quiet, and one
  settled late on Windows during a package run.
- **Intermittent test failures:** the section below.

Before the action RPG (moved from before v1, owner, 2026-12-22: a
turn-based game needs neither):

- **No physics while editing:** the world isn't stepped and queries find
  nothing; a simulate mode, physics only, for level building.
- **No ragdoll workflow:** bodies per bone, joints between them, and
  blending from animation are all by hand.

Come back to:

- **Running a world outside the loop** (a preview's) is hand work:
  animation steps, missing world transforms, the world's version. A way
  to run chosen systems on a world with its own clock.
- **`World.UpdateWorldTransforms`** updates existing world transforms but
  doesn't add missing ones, as the propagation system does.
- **The editor doesn't show the schedule** (phases, systems, order,
  timing), which ADR 0013 says it would.
- **Systems run one at a time;** revisit if a game's frame is CPU-bound
  on the main thread.
- **Typed text and keys are separate streams;** only the UI library joins
  them, so a game not using it would redo that.

Revisit or address at some point:

- **One camera, one image:** no rendering to a texture a game can use
  (portraits, minimaps, mirrors), and no split screen. [revisit]
- **Sorting layers are edited in the project file by hand:** no editor UI
  for adding, ordering, or y-sorting them. [after v1, not critical]

## Revisit once there is a prototype to test against

- **What the scene's animation preview leaves out** (ADR 0161): root
  motion (a walk plays in place), events (no footsteps heard), layers and
  IK set by game code, and state machine parameters other than their
  defaults. Revisit when building a level shows which of these people
  miss; parameters set from the strip would be the likely first. → 0161
- Games bringing assemblies (ADR 0056): the launcher loads a game alone
  into its own load context, and nothing resolves the assemblies beside it
  (the Diorama sample resolves its own). Packages a game uses will need
  the engine to. → 0011
- Sidecar settings at the wrong level are ignored without a word (the
  Diorama's `Outline` was, until it moved under `Settings`): warn on
  unknown keys. → 0040

- Outlines after 9b (ADR 0055), chosen as hulls but marked by the owner to
  come back to:
  - edge-detected outlines (creases and intersections), compared and
    measured in 0055;
  - lines drawn by the material from a painted line map (view-dependent
    strokes like an anime nose's), prototyped in 0055;
  - hull tints by surface color only through the material's surface, not
    vertex colors; blended materials have no outlines.
- Finishing after 9b (ADR 0055): automatic exposure (opt-in, temporal);
  LUT grading (needs 3D texture import); SMAA (ADR 0004's optional
  extra); measure bloom and outlines on Steam Deck once there is one (M10). → 0055

- Shadows after step 8 (ADR 0054): when the atlas is full, a light goes
  without shadows that frame (nothing reports it); bias and normal offset
  are fixed, not per light; the tile cache doesn't notice a material or
  model changing under the same handle (clear it on hot reload, M7); a
  debug view of the cascades and the atlas would help tuning; one-sided
  meshes cast only from their front. Measure the shadow passes on Steam
  Deck once there is one (M10). → 0054

- Lamps' shadows and foliage (ADR 0183), marked by the owner to come back
  to (2026-12-23). Point and spot lights' shadow maps are kept until a
  caster changes, so:
  - **what sways casts a still shadow,** drawn with the wind at zero.
    Choices: a setting on each light, off by default, that redraws its maps
    every frame while something in them sways; only within a distance of
    the camera; or keeping two layers, still casters in one and moving ones
    drawn over a copy of it each frame, which would also make a character
    walking past a lamp cheaper. A big sway may shadow its own surface
    wrongly: look for it first. Measure a point light among trees.
  - **mesh batches (grass) cast none.** Choices: a short distance limit, a
    setting on each light, or screen-space contact shadows, which would do
    for every light and need no maps.
  When: a lantern-lit scene in the vertical slice looks wrong. → 0054, 0183

- Positionless things as entities (`Sky`, `Wind`, the ambient lights):
  kept on entities for now (the owner, 2026-12-23), though it feels a
  little odd. If it keeps bothering: a section of their own in the
  Hierarchy, with a warning when a scene has two of what it uses one of;
  settings in the scene file; or an environment asset scenes point to,
  which day and night or shared moods would want anyway. → 0183

- Foliage's CPU cost standing still (ADR 0183, "The plugin, as built"):
  0.22 to 0.27 ms on the RTX 2070 Super's machine against a goal of 0.2.
  It's recording a draw for each tile and layer in view, twice. Bigger
  tiles far away, or indirect draws, would cut it. When: it shows in a real
  scene, or M10 measures the Steam Deck. → 0183

- Cutting grass (ADR 0183, "Cutting, for later"), marked by the owner to
  come back to (2026-12-23), not in the foliage plugin's first round: a
  sweep cuts plants flat, the ground remembers it, and the game hears what
  was cut. To settle first: names; whether it grows back; whether saved
  games remember it; which layers can be cut. → 0183

- **An effect only code plays loads late** (ADR 0185): the first
  `Effects.Play` of one starts its loading, so it appears some frames after.
  Effects named by a scene's `ParticleEffect`s load with the scene. A way to
  load assets ahead would serve more than effects. → 0185

- **Parts of a tab that the user can rearrange** (the owner, 2026-12-24):
  dragging a tab's preview, curves, or lists to other places, as the main
  window's panels are. To build: parts with a title and a saved name;
  docking inside a tab, with parts kept to their own tab (the docking code
  knows one dock area a window); saving the shape, not only the dividers'
  places; and a reset. `SplitPanel` (ADR 0185) would be the arrangement a tab
  starts with. Suggested: for all the editor's tabs together, and parts that
  move but don't close or float at first. To decide then: how a part is
  grabbed, closing and floating, and whether a kind of tab shares one
  arrangement. When: after particles. → 0119, 0185
- **Pathfinding** (the owner, 2026-12-23): there's none, and it had never
  been written down. A game has ray and shape casts, overlaps, and the
  character controllers to move with; choosing a route is its own work. Two
  separate features, each an official plugin if built:
  - **grids**, for tiles and tactics (with movement costs and what's in
    reach, over `Tilemaps` or a game's own grid): small;
  - **a navigation mesh**, for free movement in 3D: baked from colliders,
    then paths, moving obstacles, and agents avoiding each other. The usual
    library is Recast/Detour (zlib), a new dependency for the owner to
    approve.
  When: after particles (ADR 0185), with the turn-based RPG's plan saying
  which it needs first.

- Lighting after step 7 (ADR 0053): lights past a cluster's 64 are dropped
  silently (count them in debug, or raise the cap if scenes need it);
  spot lights are culled and clustered by their range sphere, not their
  cone; the 1024 visible lights are kept in entity order, not by
  importance. → 0053
- MikkTSpace (third party, tangent generation) shifts a 32-bit value by 32
  at mikktspace.c line 1667 in the importers' tests; UBSan reports it. Found
  in M5 step 6b's sanitizer run; look at whether upstream has fixed it, or
  patch it where it's fetched. → 0043
- Game materials after 6b (ADR 0052): shader hot reload in the editor
  (pipelines and shaders are kept until the renderer stops); material type names share one C# namespace
  (`Crucible.Materials`), so two shaders can't both declare a `Brick`;
  arrays whose elements are padded can't be mirrored in C#. → 0052
- Materials after 6a (ADR 0052): materials choose samplers (the built-in
  ones use linear repeat); ADR 0170 left it for Slag 2.0's sampler
  accessors. → 0052, 0170
- Material editing after A1 (ADR 0170): the Inspector leaves an authored
  material's `Outline` alone (edited in the file); Create > Material can't
  make materials of the engine's `DefaultToon` and `DefaultPbr`, which
  aren't assets. → 0170
- Sprite materials after B2 (ADR 0171): `Multiply` through a pixel
  camera darkens only sprites in its image, not the 3D; the 2D light has
  no direction (no normal-mapped sprites); `offset` doesn't move picking
  or sorting. → 0171
- Transparency after 9a (ADR 0055): one draw per transparent instance
  costs about 0.1 ms of CPU per 1,000 (measured with 4,000); particles
  have their own path (ADR 0185). Objects passing through each other sort as wholes.
  Transparent surfaces cast no shadows. Painted cubemap skies wait for
  cubemap import. → 0055
- First-class relationship queries (flecs-style pairs: "everything related
  to X"), beyond entity IDs in components. → 0033
- Job handles with dependencies (schedule after, without waiting), on top
  of or instead of counters; likely together with automatic scheduling
  between systems. → 0014, 0013
- Changing a component's storage (archetype, sparse, managed) across a hot
  reload: it throws and needs a restart today; migrate it instead if the
  editor makes it common. → 0035
- Textures embedded in glTF files (`.glb` images, `data:` URIs): imported as
  sub-assets with IDs of their own, when a real model needs it; a warning
  until then. → 0043
- Morph targets in imported meshes (skins are imported, ADR 0078); a
  warning until then. → 0026, 0043
- Mesh LODs: Blender's Suzanne (seven materials, UV seams) gets no level
  beyond LOD 0; find out whether seams or the per-submesh stopping rule
  hold simplification back. → 0043, 0046
- Shader toolchain: arrays and int vectors in shared structs, when a
  shader needs them. → 0047
- Prefabs: removing or reordering a prefab's entities in an instance;
  migrating overridden fields when a component's version changes; a
  cached form for spawning at runtime (with cooking); a `Name` component,
  for the editor and for model nodes. → 0045
- FBX: textures embedded in the file (with glTF's), separate metalness and
  roughness textures packed into one, and per-instance materials. → 0044
- FBX from Blender's default export arrives with nodes scaled by 100 and
  vertices by 1/100: an import setting to fold a uniform node scale into
  a mesh only that node uses, if it bothers anyone. → 0044
- Values in a system's fields across a hot reload: the new version's
  systems are new objects, so the old ones' fields are lost. Migrate them
  like component values if games keep much state in systems. → 0036

- Gamepad timestamp accuracy, with the injected-input check
  (`tests/native/InputTimingTests.cpp`), when gamepad input lands; Steam
  Deck input timestamps (gamescope, often XWayland). → 0018 [gamepad
  support; M10 for the Deck] Keyboard and mouse are settled (ADR 0018's
  amendment).
- SDL's X11 input timestamps: keyboard events are stamped when processed,
  and raw mouse motion passes X server milliseconds through as nanoseconds.
  Report or fix upstream; until then Crucible flags X11
  (`eventTimestampsAreArrivals`). → 0018
- Late latching of the camera: decided to measure first (owner,
  2026-12-02). With pacing on both backends, input waits about half a
  frame to be read (8 ms median at 60 Hz, measured 2026-12-02); latching
  the camera could win that back. Decide with a game's camera to measure.
  → 0003
- No AOT-analyzer opt-out for game code: expected to stay, but confirm
  with real game code. → 0001 [M10]
- SDL3 audio output latency per platform (miniaudio if it falls short).
  → 0028 [M8]
- Steam Deck: no test device yet; check that SteamOS ships Mesa 26.2+
  (Slag's RADV minimum). → 0008 [M10, when a device is available]
- Hosted CI: turn the workflow's automatic triggers back on when Actions
  minutes allow, and check whether GitHub's Windows runners have LLVM
  (CLAUDE.md §6).
- EXR input and BC6H compression for HDR textures, when needed. → 0022
- ACL for clip compression, when clip memory matters. → 0026
- Root motion from a clip that turns isn't tested: the Walker walks
  straight. Test it with the first turning clip. → 0081
- Audio output latency is estimated from buffer sizes, not measured (ADR
  0028 asks for it per platform): measure it with a loopback cable (output
  to input, a click timed both ways) on Linux and Windows. → 0082
- Vorbis streams from memory (the whole file loaded); streaming from disk
  needs ranged reads in the asset source (ADR 0076), with pack files. → 0083
- Audio dropouts are estimated from late callbacks; SDL doesn't report
  them. → 0082
- The AudioSource `occlusion` field is ignored by Crucible's mixer (a
  low-pass per voice would honour it). → 0075, 0082
- Foot IK leaves the foot turned with the shin; flattening it to the ground
  (a third bone) when foot planting needs it. → 0081
- **Box3D checkpoint, before the action RPG starts:** ragdoll-capable
  joints, character mover maturity, stability and release cadence. Switch
  to Jolt if any fall short. → 0027

## Intermittent test failures [before v1]

Tests that failed now and then and passed when run again, gathered here to
work through together (owner, 2026-12-22). Add new ones here, with the log.

- Flaky `samples.walker` (Windows debug, 2026-12-10 and 11): in full
  parallel runs its footstep check failed twice at 30 fps, one of four
  steps 19 frames late ("every step starts within a frame of its time",
  "no step starts late"); alone it passes, and at 144 fps every step was
  on time. Likely a hitch under load on the 7-worker machine; find what
  stalls the frame, or make the check tell a hitch from a late step.
- **`samples.walker` footstep timing failed twice on Windows** (release,
  in full parallel runs, 2026-11-23): at 144 fps one of four steps was
  heard 437 frames late. Passed three times alone after the first, and in
  the next full run after the second. Once on Linux too (debug, full run,
  2026-11-24), passing three times alone after. Again on Windows in both
  debug and release full runs (2026-11-30, ADR 0138's step): the 30 fps
  run had 7 frames clamped ("the machine is busy") and its steps fell
  39.9 ms from the 144 fps run's; it passed alone after (three times in
  release, once in debug). Investigate under load.
  → 0037
- `launcher.jit.editor-code` failed once on Windows (release, full parallel
  run, 2026-12-23): its script couldn't rewrite `WalkerTools.cs`, "being
  used by another process", just after a build had read it. Eight passes
  alone after. What held the file wasn't found.
  Failed again there on 2026-12-24 in another way: game code using
  `CRUCIBLE_EDITOR` was expected not to build for a package, and did
  ("but not without it"). Three passes alone after.
- `launcher.jit.foliage` failed once on Windows (debug, full parallel run,
  2026-12-24): a painted map brought back by Redo had grown no plants yet.
  The check gives the import a fixed number of frames, so probably only
  slow under load (not confirmed). Four passes alone after.
- Flaky Crucible.Engine.Tests (Linux debug, 2026-11-25): in full parallel
  runs, `SettingsComeFromAProjectFileAndTellTheRendererWhichLayersYSort`
  and `ADefaultIsInstalledWhenNothingElseIs` each failed once and passed
  on rerun (the earlier unnamed engine-tests failure is likely the same).
  Again in the full run after ADR 0140 (Linux debug, 2026-11-30; the
  test wasn't recorded), passing three times alone after.
  Both read state the engine keeps per process; look for a test changing
  it in parallel. Also once each in the first full runs after ADR 0129
  (Linux, 2026-11-25): `launcher.jit.editor` (debug) and
  `launcher.jit.sprite-sheet` (release), both passing alone and in four
  full reruns of each preset; their output wasn't kept. And
  `Crucible.Engine.Tests.aot` (Linux release, 2026-11-26), once in a full
  run, passing alone (likely the same engine tests, in their AOT build).
  And `launcher.jit.assets` (Linux debug, 2026-11-30), once in a full
  run, passing alone and in a full rerun; its output wasn't kept.
  Again (Windows release, 2026-12-22), once in a full run: "a drop on a
  row places it under the row" failed; then 8 passes alone, 5 beside
  other editor tests, and a full rerun.
  And `Crucible.Editor.Tests` (Windows debug, 2026-12-16, after ADR
  0177), once in a full run, passing alone, twice in parallel with the
  other managed tests, and in a full rerun; its output wasn't kept.
  → testing
- **`Crucible.Engine.Tests.aot` failed once on Linux** (release, full
  parallel run, 2026-12-11, ADR 0161's step): its
  `SettingsComeFromAProjectFileAndTellTheRendererWhichLayersYSort` read
  `YSortLayers()` as 0, not 0b1010; it passed 3 times alone. Likely the
  review's per-process state finding (registries shared by tests running
  at once). → findings, Core
- **`launcher.jit.particles` failed twice on Windows** (debug, in full
  parallel runs, 2026-11-03: during M6 steps 3 and 8), each time with its
  output lost, and passed in every rerun since (dozens alone and in full
  runs). A third time on 2026-11-23 (release, full parallel run): its
  expected line "Crucible.Particles: 5000 particles, 60 fixed steps" was
  missing, the rest of the output again lost; it passed 5 times alone and
  in a full rerun. Again on 2026-11-30 (release, full parallel run, ADR
  0141's step), the same line missing; it passed 3 times alone. Run
  Windows suites with `--output-on-failure` and keep the log; investigate
  from the first one caught. → 0037
- An intermittent failure of `EventClockMovesForward` in
  `Crucible.Engine.Tests` (2026-12-22, once, NativeAOT, Windows release;
  8 of 8 repeats passed): the clock went back about a millisecond. SDL
  starts its clock on first use without a lock, so two tests asking first at
  once can start it twice. Only the tests can: the launcher starts SDL before
  any thread asks. Starting the clock before the suite's tests would fix it.
- An intermittent allocation-test failure ("Expected to be 0"): first seen
  once under NativeAOT (2026-10-28, M4 step 2), name lost. Caught again on
  2026-10-28 (M5 step 1) under the JIT, release:
  `EcsTests.IteratingMakesNoGarbageOnceWarm` saw 7,600 bytes allocated on
  its own thread across 50 `ForEachChunk`/`ParallelForEachChunk` passes, in
  1 run of 5 (and once in a full ctest run). Ruled out: garbage collections
  on other threads (a probe saw no counter drift in 348 GC windows). Next:
  find what the waiting thread allocates (tiered JIT, job helping). → 0036,
  0038
- **Stray KB in NativeAOT's allocation counter:** the "allocates nothing"
  tests (frames, ECS iteration, `ParallelFor`, the latency recorder) saw
  about 8 KB (8112 bytes) more on their own thread in some NativeAOT
  release runs (6 in 25), when `ControlsTests` ran beside them: never
  with those classes alone (0 in 25), not under the JIT, not from any
  frame-loop system (a per-system probe found none), and not a
  collection moving the counter (probed, idle and busy). They now measure
  several windows and pass if one allocated nothing (`AllocationWindows`),
  which still fails code that allocates every frame (tested). Find what
  lands on that thread, then measure in one window again. → 0063

## After v1

- Revisit the "not state of the art" non-goal (CLAUDE.md §2).
- Automatic parallel scheduling between systems. → 0013
- GPU-driven culling and draw generation, if needed. → 0015
- Non-Latin text: CJK, complex scripts, right-to-left, IME. → 0019
- Distance-field text for large, scaled, or animated text. → 0020
- Accessibility (screen readers); low priority. → 0020
- Node-graph shader editor. → 0025
- Shipping the Slang compiler for mod shaders in JIT games. → 0025
- Steam Audio (HRTF, occlusion) as an optional plugin. → 0028

## Parked

- Mod API stability across game updates. → 0001
- Deterministic physics, if networking ever comes up. → 0027
