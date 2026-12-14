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

- Final names of the default phases (the list is ADR 0036's). → 0013, 0036 [M3]
- The pixel-art 2D path details. → 0005 [M11]
- Upscaler licenses: DLSS, XeSS (FSR is MIT); SMAA's license. → 0004
  [when each is added]
- A changelog for Crucible, starting with the public editor API's
  changes (free to change until 1.0, every change listed). Where it lives
  and what else it records. → 0117 [before the editor API's first change]

## Revisit (owner's notes)

- A game can't change its frame's phases or fixed tick (found writing the
  manual, 2026-12-12): ADR 0013 says games and plugins insert, replace,
  and remove phases, and ADR 0036 that the tick rate and step cap change
  per game, and `ScheduleBuilder` supports all of it, but a game's only
  way in is its generated `ISystemRegistration`, which only adds its
  systems. Needs a hook (an attribute or a generated partial method) and
  names; the manual (systems-and-the-frame.md §3.5) says it's missing.

- Game UI has no default font (found building ADR 0167, 2026-12-14):
  `GameUI.Root` draws text only if the project's UI theme sets `Font` or
  game code sets `DefaultFont`; the engine ships no font for games. The
  layout editor's preview falls back to the editor's font, so a layout
  can look right there and show no text in the game. Ship a default
  (which font, its licence) or make the theme name one. Needs the owner.

- UI layout reloads leave some values (ADR 0167, 2026-12-14): an element
  kept on reload has its styled values cleared, but properties from the
  layout table that the new file no longer sets (a label's `Text`, a
  slider's range) keep their old values until restarted; and textures a
  layout's images acquire are released only when it's built again, not
  when the layout is dropped.

- The style importer doesn't record a theme's `Font` as a reference (found
  building ADR 0167, 2026-12-14), so cooking may leave out a font only a
  theme names; layouts record theirs.

- No profiler (found writing the manual, 2026-12-14): nothing shows
  per-system or per-pass CPU or GPU timings, or frame times, in the
  editor or a game; the GPU's finishing time is stamped per frame only
  for the latency harness. Crash collection from players and an in-game
  console are missing too. The manual (debugging-and-profiling.md §14.9)
  says so.

- Choosing the GPU and backend, and a software fallback (owner,
  2026-12-12; before the game's vertical slice): a player or developer
  can pick which GPU and which backend Crucible runs on, and with no
  hardware GPU that qualifies it falls back to a software one rather than
  failing. Today `render::initialize` takes Slag's first device (high
  performance first), never sets `InstanceDesc::allowSoftwareDevices`, so
  software devices are filtered out, and the backend is chosen only by the
  launcher's `--backend` option. To decide: where the choice lives
  (launcher options, editor settings, a packaged game's settings), whether
  the fallback is logged or shown, and whether the tests run on WARP in
  hosted Windows CI. Software means WARP on D3D12 for now; lavapipe lacks
  `VK_EXT_descriptor_heap` (Slag's CLAUDE.md §12). → 0008 (Slag)

- Hide friction and restitution on triggers (owner, 2026-12-12; to do
  when the week's budget refreshes): a trigger makes no contacts, so both
  fields do nothing there. Mark them `CRUCIBLE_HINT_SHOWN_WHEN(isTrigger,
  false)` on every collider that has `isTrigger` (the 3D and 2D shapes;
  check chains and the tilemap collider), and check that `ShownWhen`
  matches a bool. Decided against a separate trigger component: it would
  duplicate every shape and everything that handles colliders, and make
  switching between solid and trigger an archetype change. Regions that
  do more than detect (water, gravity, reverb zones) get components of
  their own that require a trigger collider, as `CharacterController`
  requires its capsule (ADR 0157). → 0157, 0159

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
- Flaky `samples.walker` (Windows debug, 2026-12-10 and 11): in full
  parallel runs its footstep check failed twice at 30 fps, one of four
  steps 19 frames late ("every step starts within a frame of its time",
  "no step starts late"); alone it passes, and at 144 fps every step was
  on time. Likely a hitch under load on the 7-worker machine; find what
  stalls the frame, or make the check tell a hitch from a late step.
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
  → testing

- Other systems as official plugins (owner, 2026-11-24): go over the
  engine's systems that could follow Tilemaps (ADR 0123) as swappable
  official plugins, used by default and removable per project.
  Tilemaps' own runtime (drawing, collision, components) and importers
  join it once plugins can carry native code. → 0123; a deeper
  investigation, then a discussion (owner, 2026-12-03; review findings)
- A Plugins window (ADR 0123): the project's official plugins are listed
  in its file by hand for now; a window to see and change them (and the
  project's own) would replace that. → 0123; built as File > Plugins…
  (ADR 0153)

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

Before v1 or the first game:

- **UI composition bugs found late:** the tests cover controls one at a
  time, not combined (a menu in a scroll view, a list in a dialog).
  [revisit before v1]
- **Joints have no motors, springs, or breaking,** though both physics
  libraries support them. [sooner rather than later]
- **Editor code can't ask an asset about itself** (a clip's length, a
  mesh's bounds, a texture's size): an asset info API. [before the first
  game]
- **File watching is timing-sensitive:** watchers wait for quiet, and one
  settled late on Windows during a package run. [before v1]
- **No physics while editing:** the world isn't stepped and queries find
  nothing; a simulate mode, physics only, for level building. [before v1]
- **No ragdoll workflow:** bodies per bone, joints between them, and
  blending from animation are all by hand. [before v1]
- **No crash reporting:** no crash handler, minidump, or note in the log
  (see also the profiler item above). [before the first game]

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
- **`Crucible.Engine.Tests.aot` failed once on Linux** (release, full
  parallel run, 2026-12-11, ADR 0161's step): its
  `SettingsComeFromAProjectFileAndTellTheRendererWhichLayersYSort` read
  `YSortLayers()` as 0, not 0b1010; it passed 3 times alone. Likely the
  review's per-process state finding (registries shared by tests running
  at once). → findings, Core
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
  ones use linear repeat). → 0052
- Transparency after 9a (ADR 0055): one draw per transparent instance
  costs about 0.1 ms of CPU per 1,000 (measured with 4,000); particle
  systems will want their own path (GPU-sorted, or weighted blended OIT
  just for them). Objects passing through each other sort as wholes.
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
- An intermittent allocation-test failure ("Expected to be 0"): first seen
  once under NativeAOT (2026-10-28, M4 step 2), name lost. Caught again on
  2026-10-28 (M5 step 1) under the JIT, release:
  `EcsTests.IteratingMakesNoGarbageOnceWarm` saw 7,600 bytes allocated on
  its own thread across 50 `ForEachChunk`/`ParallelForEachChunk` passes, in
  1 run of 5 (and once in a full ctest run). Ruled out: garbage collections
  on other threads (a probe saw no counter drift in 348 GC windows). Next:
  find what the waiting thread allocates (tiered JIT, job helping). → 0036,
  0038
- Textures embedded in glTF files (`.glb` images, `data:` URIs): imported as
  sub-assets with IDs of their own, when a real model needs it; a warning
  until then. → 0043
- Skins and morph targets in imported meshes, with animation. → 0026, 0043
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
- JSON as the authored text format. → 0021 [M4]
- No AOT-analyzer opt-out for game code: expected to stay, but confirm
  with real game code. → 0001 [M10]
- Native modules (ADR 0074) in plugins: a plugin's C++, per platform when compiled. → 0118
- The save-data format. → 0021 [first game]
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
