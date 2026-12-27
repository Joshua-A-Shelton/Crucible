# Milestones to v1.0

**Status:** Accepted (2026-10-26).

Each milestone ends in something that runs and is covered by tests.
**Done when** is the concrete proof. **Settles** lists open checks from
`docs/open-items.md` that the milestone answers by testing; **Decides**
lists deferred design items that get their ADR when the milestone reaches
them, with something concrete to test against.

The order puts the riskiest assumptions first: the C#↔C++ boundary (ADRs
0001, 0011, 0017) is proven before the first pixel, and latency is
measurable from the first frame (goal 4).

**v1.0** is M0–M11 plus whatever the turn-based RPG's first vertical slice
turns up (ADR 0009).

## M0 — Tooling

- Repository skeleton, CMake presets (`debug`, `release`), clang-format.
- **Slag as a dependency:** FetchContent with a pinned tag by default; during
  development, the local `~/Claude/Slag` checkout through
  `FETCHCONTENT_SOURCE_DIR_SLAG`, so Crucible and Slag can be changed side
  by side (ADR 0015).
- .NET SDK detection and C# projects built from CMake.
- C++ and C# test frameworks, hooked into CTest.
- A CI workflow describing the verification matrix (Linux and Windows).
  Hosted CI is off for now; the matrix runs by hand on the owner's machines
  (CLAUDE.md §6).

**Done when:** CMake builds a C++ library and a C# project, and both test
suites run in the verification matrix.

**Decides:** the C# test framework (third-party, with its license).

**Status (2026-10-26):** done locally. Debug and release presets build with
GCC and Clang on Linux; both suites pass (doctest: 2 tests, TUnit: 1);
clang-format and `dotnet format` checks pass. TUnit and doctest chosen in
ADR 0029. Windows was verified with M1 step 8 (below): the matrix has run
on both machines.

## M1 — Risk spike: the boundary

The smallest program that exercises the boundary's riskiest assumptions.

- A thin C++ launcher that hosts CoreCLR through `hostfxr` and calls one
  `[UnmanagedCallersOnly]` entry point in the engine's C# layer
  (ADR 0011).
- C# calling into the C++ core library through `LibraryImport`.
- A NativeAOT build with the launcher, core, and C# statically linked into
  one executable, with direct P/Invoke.
- One hot-reload cycle: a game assembly in a collectible
  `AssemblyLoadContext`, unloaded and reloaded, with the weak-reference
  unload check (ADR 0001, 0011).
- A minimal binding generator: one annotated function and one annotated
  struct, with shims, both C# layers, and layout checks on both sides
  (ADR 0017), run from CMake with a depfile.

**Done when:** the same test passes under JIT and AOT on Windows and Linux,
and a reload cycle unloads cleanly.

**Settles:** whether ADRs 0001, 0011, and 0017 hold up as written; NativeAOT
static linking on both platforms; the ClangSharp pipeline.

**Status (2026-10-26):** steps 1–7 done on Linux (GCC and Clang, debug and
release; 11 CTest entries pass). ADRs 0001 and 0011 hold as written; static
NativeAOT linking works, so its shared-library fallback isn't needed. ADR
0017 was amended: the generator binds the system's libclang itself instead
of using ClangSharp (about 470 MB of packages, and no built-in headers).
Step 8, Windows (MSVC, AOT on Windows, finding libclang.dll), remains.

**Status (2026-10-26, step 8):** done on Windows 11 with MSVC 19.44: all 13
CTest entries pass, JIT and AOT, including a non-ASCII path test. Windows
uses the static C runtime and the exact SDK is pinned (ADR 0031). Verified
by hand on both machines; M1 is done.

## M2 — Platform and first pixels

- SDL3 window and input events with timestamps, behind Crucible's platform
  API (ADR 0018).
- Slag device and swapchain; clearing the screen.
- Frame pacing through `waitForNextFrame`; `Mailbox` with the
  double-buffered `Fifo` fallback (ADR 0003).
- A minimal C# loop driver with BeginFrame and Input phases first
  (ADR 0013).
- **A latency-measurement harness** for input-to-photon latency and
  displayed-state lag (ADR 0003).

**Done when:** a paced window clears every frame, and input-to-photon
latency can be measured.

**Settles:** SDL timestamp accuracy (first pass); swapchain image counts
when switching `Mailbox` ↔ `Fifo`; pacing under `Mailbox`; how Slag maps
Vulkan's clip-space Y.

**Status (2026-10-26):** steps 1–6 done and verified on Linux (GCC and
Clang, debug and release) and Windows (MSVC, debug and release; windowed
runs on D3D12 and Vulkan): 28 CTest entries, the C# suites under JIT and
NativeAOT. The binding generator handles enums, spans, strings, and
`Result`; the launcher owns a Slag device; C# drives BeginFrame, Input, and
RenderSubmit over a window or an offscreen surface; the latency harness
measures input to present completion. Settled: swapchain image counts (ADR
0003's amendment). Measured, decision open: pacing under `Mailbox`
(`docs/open-items.md`). Then settled before sign-off: SDL timestamp
accuracy, measured with injected OS input on Wayland, X11, and Windows (ADR
0018's amendment; raw keyboard on Windows by default, X11 flagged), and
Vulkan's clip-space Y (ADR 0024's amendment). Gamepads and the Steam Deck
are carried forward. Signed off by the owner on 2026-10-26; M2 is done.

## M3 — Foundations

- Job system: worker threads, frame and background priorities, waiting
  threads run jobs; locked queues first (ADR 0014).
- Math library: storage types and scalar math first, tested against
  `System.Numerics`; then register and wide SIMD types (ADR 0024).
- ECS core: chunked archetypes, opt-in sparse storage, runtime-registered
  components from C#, typed spans, managed component pools, deferred
  command buffers (ADR 0012, 0023).
- Full frame phases: editable list, before/after constraints, fixed-tick
  group with a step cap, sync points (ADR 0013).

**Done when:** thousands of entities are updated by both a C# system and a
C++ system, in parallel through the job system, with structural changes
applied at phase ends; math tests pass against `System.Numerics`.

**Decides:** phase names; whether x64 requires AVX2; ECS hierarchy,
relationships, and change detection (transforms need them; decided here,
built as far as the demonstration needs, full transform propagation in
M5).

**Steps** (agreed 2026-10-26; one commit each, verified on both machines;
the decision each one needs comes first):

1. C++ memory and containers. Decides A: allocator hooks, and Crucible's
   own containers vs. the standard library's.
2. Math storage types and scalar math in C++ (`Vec2/3/4`, `Quat`, `Mat4`),
   tested against `System.Numerics` through the bindings. Decides B: how
   the generator maps C++ math types onto `System.Numerics`.
3. Math compute types: a register vector and 4- and 8-lane wide types, with
   SSE/AVX2, NEON, and scalar paths, tested against the scalar math and
   benchmarked. Decides C: whether x64 requires AVX2.
4. Job system in C++: workers, per-worker queues (locked first) with
   stealing, frame and background priorities, waiting threads run jobs.
   Decides D: the job API (handles and dependencies, counters, or
   parent/child jobs) and the worker count.
5. Jobs from C#: managed job bodies through the engine's trampoline (ADR
   0014), a parallel-for, under JIT, AOT, and hot reload.
6. ECS core in C++: entity IDs, runtime component registration, chunked
   archetypes, opt-in sparse storage, queries, deferred command buffers.
   Decides E (entity ID layout, chunk size, query API), F (hierarchy and
   relationships), and G (change detection), each in its own ADR.
7. ECS from C#: components registered from C# types, typed span views per
   chunk, managed component pools, C# systems in parallel chunk loops.
   Decides H: source generator or runtime reflection for registration,
   managed "struct with references" pools, layout migration across hot
   reload.
8. Full frame phases: editable list, constraints, the fixed-tick group with
   a step cap, sync points applying deferred ECS changes; C++ and C#
   systems registered into phases. Decides I: phase names and the system
   registration API.
9. The demonstration: thousands of entities updated by a C# and a C++
   system in parallel, structural changes applied at phase ends, timed.

**Status (2026-10-27):** steps 1–9 done and verified on Linux (GCC, debug
and release, sanitizers) and Windows (MSVC, debug and release), JIT and
NativeAOT. The demonstration is `samples/Particles` (ADR 0037): 100,000
particles moved by C++ and C# systems in parallel, with creations and
destroys applied at sync points, in about 0.5 ms per fixed step (release).
It found and fixed two ECS problems: quadratic record growth and recorded
creations never reusing indices (ADR 0023's second amendment). Decided:
phase list (names still placeholders), AVX2 (ADR 0024), hierarchy (0033),
change detection (0034). Signed off by the owner on 2026-10-27; M3 is done.

## M4 — Assets and serialization

- GUIDs, the asset database, and the content-hash import cache (ADR 0021).
- Model import: glTF through cgltf, FBX through ufbx, meshoptimizer,
  mirroring into left-handed space (ADR 0022, 0024).
- Texture import: stb_image, linear-space sharp-filtered mipmaps, BC7 and
  BC5 through bc7enc_rdo.
- Source-generated serializers: JSON for scenes and prefabs, Crucible's
  binary format for imported data; versioning and migration.
- Prefabs with outermost-level overrides.

**Done when:** importing a glTF, saving the scene as JSON, and reloading it
gives an identical scene; mirroring tests show no inside-out faces and
correct left and right.

**Decides:** exact file layouts; how plain C# services are registered,
found, and saved (moved from M3 on 2026-10-26: saving them needs this
milestone's serialization).

**Steps** (agreed 2026-10-27; one commit each, verified on both machines;
the decision each one needs comes first):

1. The serializer generator, JSON first: reading and writing code for
   components and plain C# types, with defaults, skipped removed fields,
   "formerly named", and versioned migrations. Decides J: our own generator
   over `Utf8JsonWriter`/`Utf8JsonReader`, or `System.Text.Json` source
   generation underneath; the attribute model.
2. Crucible's binary format for imported data, read directly by C++.
   Decides K: the container layout (header, sections, alignment,
   versioning), and whether it is memory-mapped.
3. GUIDs, the asset database, and the content-hash import cache. Decides L:
   the project folder layout, the sidecar format, the content hash, and
   where the asset pipeline lives (editor-side, not the shipped engine).
4. Scenes: a world to JSON and back, with the hierarchy and entity
   references in components. Decides M: how plain C# services are
   registered, found, and saved.
5. Texture import: stb_image, linear-space sharp mipmaps, BC7 and BC5
   through bc7enc_rdo, into the binary format.
6. glTF import: cgltf and meshoptimizer, mirrored into left-handed space,
   the node hierarchy as a prefab-like asset, and the mirroring tests.
   Decides N: vertex layouts and the mesh format.
7. FBX import through ufbx, into the same mesh format.
8. Prefabs: instantiation, nesting, and outermost-level overrides.
9. The demonstration: import a glTF, save the scene as JSON, reload it,
   and compare.

Cooking and asynchronous loading (ADR 0021) wait for a later milestone.

**Status (2026-10-28):** steps 1–9 done and verified on Linux (GCC, debug
and release; ASan/UBSan and TSan for the importers) and Windows (MSVC,
debug and release). The demonstration is `samples/SceneRoundTrip` (ADR
0046): a lopsided glTF model and its texture imported, placed in a scene
as plain and nested prefab instances with overrides, saved as JSON,
reloaded into an identical world (compared entity by entity and as bytes),
with no inside-out faces and the model's right arm on +X. Decided: J
(0038), K (0039), L (0040), M (0041), N (0043), plus FBX (0044) and prefabs
(0045). Signed off by the owner on 2026-10-28; M4 is done.

## M5 — Renderer

- `slag::rendergraph` integration and the extensible pass list (ADR 0015).
- Slang materials: shading-model interfaces, toon and PBR, surface
  functions, the variant policy, pipelines created while loading
  (ADR 0025).
- Bindless material buffer laid out from Slang reflection.
- Depth prepass, light clustering, forward MSAA, specular AA,
  alpha-to-coverage, tonemapping (ADR 0004).
- CPU culling with instancing on the job system.

**Done when:** an imported, lit scene renders the same on D3D12 and Vulkan
(image comparison), with no temporal techniques.

**Decides:** shadows; lighting and ambient light; post-processing and the
post-tonemap MSAA resolve; outlines.

**Steps** (agreed 2026-10-28; one commit each, verified on both machines;
the decision each one needs comes first):

1. Shader toolchain: Slang compiled to DXIL and SPIR-V, compiled shaders
   loaded at run time, and C++/C# layout checks from Slang reflection.
   Decides O: where Slang runs (a build-time tool, a library in the
   importers, or both) and the compiled-shader file format.
2. The render graph and the pass list: the frame on `slag::rendergraph`,
   an ordered pass list with named insertion points, a first pass drawing
   a triangle. Decides P: the C++ pass API and how passes declare
   resources.
3. GPU assets: imported MESH and texture files loaded into Slag buffers
   and textures, with descriptor slots and delayed destruction; loading is
   synchronous for now. Decides Q: runtime asset handles and the loading
   API, and how mesh data sits in GPU memory.
4. Transforms and cameras: world-transform propagation and a camera
   component. Decides R: reverse-Z and an infinite far plane, late
   latching of the camera, and whether `LocalTransform` becomes a C++
   struct mirrored into C#.
5. Drawing meshes: CPU frustum culling on the job system, instanced
   batches, the depth prepass, and an unlit forward pass with MSAA, front
   faces clockwise. Measures whether incremental transform propagation
   pays off (docs/open-items.md).
6. Materials: Slang shading-model interfaces, surface functions, the
   bindless material buffer laid out from reflection, the variant policy,
   pipelines created while loading, PBR and toon. Decides S: the material
   asset format and how imported materials become materials. Split in two
   (owner, 2026-11-02):
   - 6a: the material system on the engine's built-in materials: the
     interfaces with hooks, toon and PBR, the material buffer, pipelines
     per material, and each model's generated materials (inside its
     .crmesh), lit by a temporary sun and ambient.
   - 6b: game material shaders (the Shader importer, .slang to .crshader),
     .crmaterial assets imported to .crmat, model slots remapped to them,
     and generated C# types written into the project.
7. Lighting: light components, clustered light lists (compute), and
   ambient light. Decides T: the lighting and ambient model.
8. Shadows: cascaded sun shadows snapped to texels, and an atlas for local
   lights. Decides U: shadow techniques and filtering.
9. The rest of the frame: sky, the sorted transparent pass, specular AA,
   alpha-to-coverage, tonemapping, the post-tonemap MSAA resolve, and
   outlines. Decides V: the post-processing chain, the resolve, and
   outlines. Split in two (owner, 2026-11-02):
   - 9a: the gradient sky, transparency (sorted, chosen over weighted
     blended OIT after comparing both), specular AA, toon band AA, and
     alpha-to-coverage.
   - 9b: tonemapping, the post-tonemap resolve, bloom, color grading, and
     outlines (inverted hulls, chosen over edge detection after comparing
     both).
10. The demonstration: an imported, lit scene rendered offscreen on D3D12
    and Vulkan, the images compared within a tolerance. Re-measures the
    incremental transform paths on it (docs/open-items.md).

The batched C# command API stays in M6; in M5, C# provides components
(cameras, lights, transforms) that C++ render systems read.

**Status (2026-11-03):** steps 1–10 done and verified on Linux (GCC, debug
and release; ASan/UBSan, TSan; Vulkan on RADV) and Windows (MSVC, debug and
release; D3D12 and Vulkan on NVIDIA). The demonstration is `samples/Diorama`
(ADR 0056): our own glTF village imported through the asset pipeline, lit
by a shadowed sun, shadowed lamps and a spot light, with a sky, alpha-tested
trees, glass, an outlined toon hero, bloom, and grading. It renders headless
on D3D12 and Vulkan on the same GPU within 0.035/255 on average (0.11% of
pixels off by more than 8/255, the alpha-to-coverage edges), with no
temporal techniques. The incremental transform paths saved nothing there
and were dropped. Decided: O (0047), P (0048), Q (0049), R (0050), S (0052),
T (0053), U (0054), V (0055). Signed off by the owner on 2026-11-03; M5 is done.

## M6 — UI system

- Text: HarfBuzz shaping; FreeType exact-size glyph atlases by default,
  MSDF (msdfgen) for large, scaled, turned or animated text (ADR 0020,
  amended).
- Retained element tree, custom-draw element, panels (ADR 0019).
- Themes and style classes; transitions and tweens.
- Event routing, focus, tab order, gamepad directional navigation, focus
  scopes; DPI scaling with pixel snapping.
- Rendering through the batched command API.

**Done when:** a sample menu is navigable by mouse, keyboard, and gamepad,
with crisp text at several DPI scales.

**Decides:** the C# rendering (batched command) API, which the UI is the
first user of.

**Steps** (agreed with the owner, 2026-11-03; one commit each, each step's
decision made at its start):

1. Fonts and text: HarfBuzz, FreeType and msdfgen, a Font importer, the
   shaping interface, Latin line breaking, exact-size glyph atlases per
   font, size and DPI, and MSDF atlases per font. Decides W: the font
   asset, atlas management, and the text API between C# and native code.
   Preceded by a comparison of exact-size against MSDF text (ADR 0020,
   amended): both kept.
2. The batched command API: C# render steps writing compact commands into
   native memory, replayed as Slag calls once per step. Decides X: the
   command set and how C# steps declare resources.
3. UI drawing: a UI step after Tonemap on the backbuffer, drawing
   rectangles (rounded corners, borders, antialiased in the shader),
   images, text and clipping, through step 2's API; the custom-draw
   element's drawing API. Decides Y: the 2D drawing primitives.
4. The element tree and layout: elements, measure and arrange, the
   panels, DPI scaling and pixel snapping, hit testing. Decides Z: the
   element and panel API.
5. Styling and animation: themes, style classes, selectors, transitions
   and tweens, a theme file format. Decides the style format.
6. Input: pointer, keyboard and gamepad from SDL; routing, capture, focus,
   tab order, directional navigation, focus scopes.
7. Controls: label, button, toggle, slider, list or selector, image,
   scroll view.
8. The demonstration: a sample menu run headless and checked by scripted
   mouse, keyboard and gamepad input, with captures at several DPI scales
   checked for crisp, snapped text.

Text editing (cursor, selection, IME) is left to M7, which needs it.

**Status (2026-11-03):** steps 1–8 done and verified on Linux (GCC, debug
and release; Vulkan on RADV) and Windows (MSVC, debug and release; D3D12
and Vulkan on NVIDIA). The demonstration is `samples/UiShowcase` (ADR
0064): a menu whose font and theme come through the asset pipeline, driven
through the same journey by scripted mouse, keyboard, and gamepad input
with every step checked, and captured at 1, 1.25, 1.5, and 2, where text
moved between pixels must land pixel-identical and panel edges unblended;
D3D12's captures equal Vulkan's exactly. Decided: W (0057), X (0058), Y
(0059), Z (0060), the style format (0061), input (0062), the controls
(0063). Tried by hand by the owner in a window on Linux (`input=none`,
ADR 0064) with mouse, keyboard, and a real gamepad, which first showed SDL
had been built without gamepad support (fixed); everything looked and felt
right. Signed off by the owner on 2026-11-03; M6 is done.

## M7 — Editor v0

- Editor launcher (ADR 0016), docking, a scene viewport, hierarchy, an
  inspector driven by generated metadata, an asset browser.
- Play in the editor's process; hot reload; Run standalone.
- Shader hot reload (ADR 0025).

**Done when:** open a project, place an imported model, edit a property,
press Play, edit C# and see it hot-reload, and launch a standalone run.

**Decides:** the C++ runtime extension mechanism, if needed by then;
interfaces for the replaceable subsystems built so far.

**Steps** (agreed with the owner, 2026-11-04; one commit each, each step's
decision made at its start):

1. Text editing: single- and multi-line text boxes (caret, selection,
   clipboard, undo, SDL text input) and numeric fields; Latin text, no IME
   composition (with non-Latin text after v1, ADR 0019). Decides the text
   input model.
2. The editor shell: the editor launcher, opening a project, the main
   window, a menu bar and context menus, docking (tabbed panels,
   splitters, a saved layout), and floating windows: panels torn off into
   their own OS windows (owner, 2026-11-04). Decides the docking and
   windowing model.
3. The scene viewport: the world rendered into a texture inside the UI,
   an editor camera (orbit, fly), picking, and move, rotate, and scale
   handles. Decides viewport rendering and picking.
4. Hierarchy and inspector: a tree view, selection, property editors from
   the generated metadata, undo and redo across the editor, saving the
   scene. Decides the editor metadata and undo model.
5. The asset browser: folders and assets with icons by kind (textures
   show themselves; rendered thumbnails later), reimport when files
   change, and dragging a model into the viewport or hierarchy to place
   it. Decides drag and drop, and file watching.
6. Play and hot reload: Play and Stop on a copy of the world, C# edits
   rebuilt and hot-reloaded while playing, shader hot reload, render
   caches cleared on reload. Decides play-mode world handling and how the
   editor builds games.
7. Run standalone (the game as its own process) and the deferred
   decisions: the C++ runtime extension mechanism if needed, interfaces
   for the replaceable subsystems. Split in three (owner, 2026-11-09):
   - 7a: Run standalone.
   - 7b: the C++ runtime extension mechanism (designed now, not left open).
   - 7c: interfaces for the replaceable subsystems, physics and audio
     included. Split again (owner, 2026-11-09): 7c, the physics and audio
     contracts; 7d, input, runtime assets, the renderer, and the loop
     driver.
8. The demonstration: the "done when" session scripted and checked
   headless, then tried by hand.

**Status (2026-11-04):** step 1 done (ADR 0065): `TextField` and
`NumberField`, with SDL text input, the clipboard, grouped undo, and
scrubbing. Step 2 built (ADR 0066): `crucible_editor`, menus and
commands, docking, floating windows dragged between windows on every
platform (Wayland through `xdg-toplevel-drag`), per-surface render
schedules, and keycodes for shortcuts; amended so the editor draws its
own window frames. Tried by hand by the owner on KWin and Windows. Step 3
built (ADR 0067): the scene viewport (an offscreen surface drawn by the UI,
an editor camera, picking from a GPU ID buffer, the selection outlined,
move, rotate, and scale handles, a grid) and opening projects' assets and
scenes; tried by hand by the owner on KWin and Windows. Step 4a built
(ADR 0068): undo and redo from edit records by scene ID, saving scenes
(New, Save, Save As, the unsaved-changes dialog), `EntityName`, and the
hierarchy panel on a new `TreeView` (selection both ways, F2 renaming,
Create Empty, Duplicate, Delete, dragging to reparent); tried by hand by
the owner on KWin. Step 4b built (ADR 0069): the inspector, from field
tables the serializer generator writes (`SerializedFields`), editing
components through their JSON, with Range, Tooltip, Color, and Header
hints, a color picker, editable lists, asset and entity drop-downs,
adding and removing components, and prefab overrides marked with Revert;
tried by hand by the owner on KWin. Step 4 is done. Step 5 built (ADR
0071): the asset browser (folders and tiles, textures showing themselves),
a file watcher that imports changes, drag and drop in Crucible.UI carried
between windows, and models placed by dragging them into the viewport
(a live preview landing on the picked surface) or onto the hierarchy;
tried by hand by the owner on KWin. Step 6a built (ADR 0072): a project's
own code (Project/Code) built through a generated project and loaded when
the project opens, hot-reloaded on save; Play and Stop by snapshot; a Game
panel through the world's camera, with the input. The Diorama's gameplay
moved into its project. Step 6b built: textures, models, materials, and
game shaders reloaded on the GPU in place after a reimport, waiting for
the GPU first; a failed reload keeps the old version; tried by hand by
the owner on KWin. Step 6 is done. Step 7a built (ADR 0073): Run
Standalone runs the open scene in the game launcher, which opens the
project's imported files through the engine's `AssetCache`; tried by hand
by the owner on KWin. Step 7b built (ADR 0074): native modules, a
project's Project/Native built into a shared library on the engine's
shared core (every public header now exported), loaded by the launcher
and editor, with generated C# bindings; the Diorama's lamp lights bob
from C++; tried by hand by the owner on KWin. Step 7c built (ADR 0075):
the physics and audio contracts (components, gameplay systems under fixed
names, and services, in C++ bound to C#) with null defaults, replaceable by
a native module; layers became two masks per body, shown by name; tried by
hand by the owner on KWin. Step 7d built (ADR 0076): an input source the
platform's is the default of, one asset source every runtime read goes
through, the renderer's step names as constants, and a loop driver a game
can name; tried by hand by the owner on KWin. Step 7 is done. Step 8 built
(ADR 0077): the "done when" as one headless session from a brand-new
project (create, open with its C# and C++, drag a model in, edit it in the
inspector, save and reopen, play, hot-reload C#, reload a texture, stop,
run standalone), with undo along the way, captured, and on Windows compared
between D3D12 and Vulkan; done by hand by the owner on KWin, which found
that lights and cameras added with Add Component started at zeros (fixed).
Signed off by the owner on 2026-11-09; M7 is done.

## M8 — Animation and audio

- Skeletal runtime: sampling, blending, hierarchy pass, IK; compute
  pre-skinning; native pose buffers; data-asset state machines; exact-time
  events and windows; root motion (ADR 0026).
- Audio: SDL3 output, Crucible's mixer on a real-time thread, the lock-free
  command queue, sample-accurate scheduling, PCM/ADPCM and streamed Vorbis
  (ADR 0028).

**Done when:** an animated character's footstep sounds stay in sync at 30
and 144 fps.

**Settles:** SDL3 audio output latency per platform (miniaudio if it falls
short).

**Steps** (agreed with the owner, 2026-11-09; one commit each, each step's
decision made at its start):

1. Skinned import: glTF and FBX skins and animation clips; skeletons,
   inverse bind matrices, 4 bone weights per vertex (8 as an import
   option); clips sampled and simply quantized into a clip asset. Decides
   the skeleton and clip formats.
2. The pose runtime: native pose buffers outside the ECS columns, by index
   from a component; sampling, blending, the hierarchy pass; one job per
   character in the Animation phase; a component playing a clip. Decides
   the pose API.
3. Compute pre-skinning: one compute pass per frame skins every character
   into a buffer that later passes draw like a static mesh, shadows
   included.
4. State machines, events, and root motion: state machines as data assets
   with a C# API; events at exact clip times; time windows; root motion
   extracted (handed to a character controller once physics has one, M9);
   two-bone and look-at IK. Decides the state machine format.
5. Audio output and the mixer: an SDL3 device, Crucible's mixer on a
   real-time thread, the lock-free command queue, sample-accurate
   scheduling; ADR 0075's audio contract implemented in place of the null
   audio; output latency measured per platform.
6. Audio assets: WAV, FLAC, and OGG imported (dr_wav, dr_flac,
   stb_vorbis, ADR 0028), stored as PCM or ADPCM; Vorbis streamed on
   background jobs.
7. The demonstration: a character walking with footstep events scheduling
   sounds, at 30 and 144 fps; headless, the mixer renders to a buffer and
   each footstep's onset is checked against its event time; then tried by
   hand.

The animated character and the footstep sound are generated by scripts
(owner, 2026-11-09), like the Diorama's models: a simple skinned figure
with a walk cycle, and a synthesized footstep with a sharp onset.

**Status (2026-11-09):** step 1 built (ADR 0078): glTF and FBX skins
(16-bit bones, 8-bit weights, 4 or 8 per vertex) and the skeleton in the
MESH file; animations as .crclip files, resampled and quantized, each a
sub-asset of its model with an ID kept by name in the sidecar; model
prefabs without their bones; samples/Walker generated by make_walker.py.
Tried by hand by the owner on KWin. Step 1 is done. Step 2 built (ADR 0079):
the pose runtime, an Animator naming its skeleton and clip, poses in a
native pool sampled and blended with the wide types (crossfades, override
and additive layers with bone masks), "Animation.Update" while playing and
"Animation.Pose" always; debug lines and the editor's View > Skeletons.
Tried by hand by the owner on KWin. Step 2 is done. Step 3 built (ADR 0080):
compute pre-skinning, a Skinning step per view deforming every skinned
instance with a pose into the frame's skinned vertices, which every pass
(shadows included) draws like a static mesh; posed bounds from each bone's
reach; a draw per skinned instance.
Tried by hand by the owner on KWin. Step 3 is done. Step 4 built (ADR
0081): state machines as imported JSON (.cranimstates) with Float, Bool and
Trigger parameters, exit times, and 1D blend spaces kept in phase; events
and windows from the model's sidecar, timestamped where the clip passed
them; root motion through moveCharacter; two-bone and look-at IK slots.
Tried by hand by the owner on KWin. Step 4 is done. Step 5 built (ADR
0082): Crucible's mixer in the core, mixing in SDL3's stream callback;
lock-free command and feedback rings; sounds scheduled at their timestamp
plus a fixed 50 ms delay, to the frame; buses with low-pass, ducking, and a
Freeverb send; constant-power 3D panning; music switching on a beat or
bar; .crsound and sounds made in code; samples/Metronome and its headless
check.
Listened to by the owner on KWin. Step 5 is done. Step 6 built (ADR
0083): WAV, FLAC, and OGG imported into .crsound (dr_wav, dr_flac,
stb_vorbis); PCM, IMA ADPCM, and Vorbis kept from .ogg and streamed from
memory on background jobs; mono, trim, and normalize at import.
Tried by hand by the owner on KWin. Step 6 is done. Step 7 built (ADR
0084): the Walker project's Walk.crscene and game code, footsteps scheduled
at each planted foot as it circles; `--frame-rate`; samples.walker running it
standalone at 30 and 144 fps, every step on its time to the frame, the two
runs agreeing; a transition-timing leak it found, fixed.
Tried by hand by the owner on KWin: the Walker idles, walks its circle, and
thumps on each foot, panned; Stop puts it back. Step 7 is done. Signed off
by the owner on 2026-11-11; M8 is done.

## M9 — Physics

- Box3D and Box2D v3 behind Crucible's physics API, on the job system,
  stepped in the fixed tick with batched ECS sync (ADR 0027).
- Character mover driven by root motion; ray casts, shape casts, overlaps,
  sensors.
- Swept, query-based hitboxes with exact hit times.

**Done when:** a character walks a mesh level, and a test hit registers
identically at 30 and 240 fps.

**Steps** (agreed with the owner, 2026-11-11; one commit each, each step's
decision made at its start):

1. Box3D in the core: fetched and built (a recent master commit, at least
   two weeks old, pinned by commit and SHA-256; rechecked before every
   release), its tasks on the job system, a physics world per ECS world;
   bodies made, updated, and removed from `RigidBody` and `Collider` (box,
   sphere, capsule) by "Physics.Sync", stepped by "Physics.Step", written
   back by "Physics.WriteBack" with interpolated transforms for rendering;
   gravity, layers and masks, contacts and sensor events; collider debug
   lines (View > Colliders). Replaces the null physics.
2. Mesh and convex colliders from imported models: static triangle meshes
   for levels, convex hulls for props.
3. Queries: `raycast`, `shapeCast`, `overlap` on Box3D, and their C# side.
4. The character controller: `CharacterController` on Box3D's character
   mover; `moveCharacter` collides and slides, follows the ground, takes
   slopes and steps; root motion drives it.
5. Joints: fixed (weld), hinge (revolute), and distance on Box3D;
   ball-and-socket and swing-twist reported as unsupported (the contract
   keeps them; recorded for the Jolt checkpoint).
6. Box2D v3: 2D bodies, colliders, and queries behind a 2D contract of the
   same shape, on the job system. Widened and split by the owner
   (2026-11-11; Box2D v3.2.0, MIT, approved): 2D entities have their own
   Transform2D (position, angle, scale, depth), and 2D gets everything 3D
   has, plus chains:
   - 6a: Transform2D, Box2D in the core, RigidBody2D and Collider2D (box,
     circle, capsule, polygon), queries, contacts, editor drawing.
   - 6b: Joint2D and CharacterController2D on Box2D's joints and mover.
   - 6c: chain colliders from a JSON asset (.crchain).

   Step 6a built (ADR 0093): Box2D v3.2.0 in the core; Transform2D in the
   transform system and the editor's handles; RigidBody2D and Collider2D
   (box, circle, capsule, polygon) synced, stepped, written back, and
   interpolated; 2D queries and contacts; drawn with View > Colliders and
   Queries; the Walker's Physics2D scene. Tried by hand by the owner on
   KWin; names settled as drafted. Step 6a is done.

   Step 6b built (ADR 0094): Joint2D (Fixed, Hinge, Distance, Slider) and
   CharacterController2D on Box2D's joints and mover, the same rules as
   3D; hinge and slider limits as the entity's own movement (3D's hinge
   fixed to match); the Walker's Characters2D scene. Tried by hand by the
   owner (2026-11-16).

   Step 6c designed (2026-11-16, names settled before building): a Chain
   shape (`ShapeKind2D::Chain`, Collider2D's `chain` asset) on Box2D's
   chain shape, from an authored `.crchain` (JSON: `$guid`, `Points`,
   `Loop`) imported into `.crchn` (kind `CHAN`) by the "Chain" importer.
   Box2D's winding (solid on the right of the points' direction, so
   counterclockwise is solid inside, like polygons); ghost points made by
   extending the end segments; one material; a chain on a dynamic body or
   marked as a trigger is a validation warning and skipped. Point handles
   in the editor: an "Edit Points" toggle (key P) under Collider2D hides
   the transform gizmo; drag points, drag a segment's midpoint dot to
   insert, Delete removes the selected point (at least 2, or 3 for a
   loop); each edit is a step in the undo history ("Move Point", "Insert
   Point", "Delete Point") and writes and reimports the file at once,
   without marking the scene modified. Assets > Create > Chain makes
   "New Chain.crchain". ADR 0095 "Chain colliders"; the Walker's
   Chains2D scene (Hills.crchain, Cave.crchain).

   Step 6c built (ADR 0095): Chain colliders on Box2D's chains from
   `.crchain` assets, drawn with their solid side, reloaded on reimport;
   Edit Points in the editor; Create > Chain; mirrored 2D entities fixed
   for every shape; the Walker's Chains2D scene. Tried by hand by the
   owner (2026-11-16); names settled as drafted. Step 6 is done.
7. Swept hitboxes: a hitbox shape on a bone, active during an animation
   window (ADR 0081), swept each frame by shape cast; hits reported with
   exact times, interpolated between frame timestamps.

   Step 7 designed (2026-11-16, names settled before building), widened by
   the owner to 2D and to bone attachments:
   - `BoneAttachment` (`Socket` until the owner's try; animation module;
     `Bone` name, `Position`, `Rotation` offset): a child entity follows
     a bone of its parent's skeleton, so weapons, lights, and colliders
     can ride bones too. Its system "Animation.BoneAttachments" runs
     after "Animation.Pose".
   - `Hitbox` (`Shape` Box, Sphere, Capsule; `Size`; `Mask`; `Window`;
     `Enabled`) and `Hitbox2D` (Box, Circle, Capsule): a shape on its own
     entity, wherever that is (on a bone attachment, or a projectile).
     Active while the nearest animated ancestor has its `Window` open;
     with no window, whenever it's enabled. Swept by "Physics.Hitboxes"
     (and 2D's) from last frame's place to this one's in interpolated
     pieces (position in a line, rotation turned smoothly), split so no
     piece turns more than about 15 degrees or moves more than the shape's
     own size.
   - Hits: every collider a sweep touches, triggers included, each entity
     once per activation, never the owner (the nearest animated ancestor,
     or the root) or anything under it. `HitboxHit` (`Hitbox`, `Owner`,
     `Target`, `Point`, `Normal`, `Timestamp`) from `physics::hitboxHits`,
     `HitboxHit2D` from `physics2d::hitboxHits`; C# `Physics.HitboxHits`,
     `Physics2D.HitboxHits`. A hit's share of the way along the sweep is
     that share of the way between the two frame starts, on the input
     clock, as animation events are. The service gains `shapeCastAll`
     (both namespaces). View > Colliders draws hitboxes, brighter while
     active.
   - ADR 0096 "Swept hitboxes"; tests `BoneAttachmentTests`,
     `HitboxTests`, `Hitbox2DTests`; the Walker's Hitboxes.crscene: the
     Walker walks its circle with "Foot Attachment" and "Kick Hitbox" on a
     foot, active in a "Kick" window around each step, knocking over
     "Crate 1" onward; Code/Kicks.cs logs each hit's time.

   Step 7 built (ADR 0096): BoneAttachment on
   "Animation.BoneAttachments"; Hitbox and Hitbox2D swept by their
   systems as screws (a swing's arc followed) in pieces of at most 15
   degrees; hits once per activation, timed on the input clock (30 and 240
   fps 15 µs apart); `shapeCastAll` in both services; the bone and window
   pickers; the Walker's Hitboxes scene. Tried by hand by the owner;
   Socket renamed BoneAttachment after the try, and the skeleton's joints
   bones across the animation module (MESH version 4). Step 7 is done.
8. The demonstration: the Walker walks a mesh level; a scripted swing's hit
   lands at the same moment at 30 and 240 fps.

   Step 8 designed (2026-11-16, names settled before building):
   - **The level:** `make_level.py` writes Assets/Models/Level.gltf: a
     floor, a ramp, a flight of stairs, a slope too steep to climb, walls,
     and a raised platform. It's imported with Collision: Mesh, so one
     static Mesh Collider ("Level") is the whole level.
   - **The swing:** `make_walker.py` gains a "Swing" clip (the right leg
     kicking forward) with a "Strike" window in the sidecar. The Walker
     starts standing at a "Post". Idle runs 1 s, then Swing at Idle's exit
     time, then Walk at Swing's exit time. Exit times start states at
     exact times, so the swing, and its hit, land at the same moment from
     Play at any frame rate. A bone attachment on the right foot carries a
     hitbox on the Strike window. The scene gets its own state machine, so
     the other scenes keep theirs.
   - **The route:** Code/Route.cs. `Waypoint` entities (`Next`, an entity
     picker) placed with the gizmo, from "Waypoint 1" onward, and a
     `RouteFollower` on the Walker (`First`, `Reach`, `TurnRate`).
     `RouteSystem` turns the walking Walker toward its waypoint, at most
     TurnRate, and takes the next one within Reach; root motion drives its
     CharacterController up the ramp, down the stairs, and along the
     platform. At the last waypoint it stops.
   - **The check:** `LevelChecks` (CTest `samples.walker-level`, game arg
     `check-level`), as samples.walker: Level.crscene run standalone,
     headless, at 30 and then 240 fps. The Walker reaches every waypoint in
     order without falling or sticking; the post is hit once per run,
     inside the Strike window; and the two runs' hits agree within 50 µs.
   - ADR 0097 "The M9 demonstration"; docs/learning/walking-a-level.md.
     Then the owner tries it by hand.

   Step 8 built (ADR 0097): the level (154 triangles, one Mesh Collider),
   the Swing clip and Strike window, Level.cranimstates, Code/Route.cs, and
   Level.crscene; KickSystem reports a hit's time into its window. At 30
   fps the hit lands 0.14 ms earlier than at 60 to 240 fps (which agree
   within 10 µs): the sweep's screw between frames isn't the kick's curve
   (ADR 0096's known limitation). The owner loosened the check from 50 µs
   to 0.5 ms. samples.walker-level passes. Tried by hand by the owner;
   names settled as drafted. Step 8 is done.

**Status (2026-11-11):** step 1 built (ADR 0085): Box3D (f36d061) in the
core, its tasks on the job system and its memory through Crucible's
allocator; bodies synced by kind, written back, and interpolated between
ticks; contacts and sensors over the frame's ticks; the contract's layers
through a custom filter; View > Colliders.
Tried by hand by the owner on KWin. Step 1 is done. Step 2 built (ADR
0086): mesh and convex colliders, cooked at import by a model's Collision
setting (COLM, COLH) or built at run time; hulls of at most 32 vertices by
default; meshes on static bodies only; outlines from the data.
Tried by hand by the owner, who found testing in the editor too obtuse:
editor usability came next (below), then step 2's try, through it. Step 2
is done. Step 3 built (ADR 0090): raycast, shapeCast, and overlap on
Box3D with a QueryFilter (layers, an entity left out, triggers when asked),
seeing the last tick's world; their C# side; View > Queries. Tried by hand
by the owner on KWin in the Walker's Queries scene. Step 3 is done. Step 4
built (ADR 0091): characters on Box3D's mover, colliding and sliding,
riding over steps, walls for slopes too steep, falling under gravity times
their scale, jumps by launchCharacter, a kinematic capsule for bodies to
meet; the Walker's Characters scene; Step Smoothing easing them up steps.
Tried by hand by the owner on KWin. Step 4 is done. Step 5 built (ADR
0092): all five joint kinds on Box3D (BallSocket and SwingTwist on its
spherical joint), joints to the world, limits off unless set, drawn with
the colliders; the Walker's Joints scene. Tried by hand by the owner on
KWin. Step 5 is done. Steps 6 to 8 are done (their notes are with the
steps above): 2D on Box2D, swept hitboxes with bone attachments, and the
demonstration (ADR 0097). Signed off by the owner on 2026-11-17; M9 is
done.

**Editor usability** (agreed with the owner, 2026-11-11, between M9 steps 2
and 3; one commit each, tried by hand like a milestone's steps):

1. Engine messages and import settings: one message sink in the core
   (crucible/Log.h), its warnings in the editor's Log as well as the
   terminal; a selected asset's import settings in the inspector, held
   until Apply (or Revert), which saves the sidecar and reimports; a Mesh or
   Convex Collider whose model lacks the cooked data says so, with a button
   that sets the model's Collision and reimports it.
2. A play toolbar under the menu bar: Play/Stop, Pause (gameplay systems
   and their clock stop; the editor keeps drawing), and Step (one frame
   while paused).
3. Pickers offering only valid choices: asset fields by the kinds they
   accept (a hint in C++, an attribute in C#), entity fields by the
   components they need, and a Collider's mesh index as the chosen model's
   meshes by name.

Step 1 built (ADR 0087): the core's messages through one sink
(crucible/Log.h) and into the editor's Log; a selected asset's import
settings in the inspector, held until Apply or Revert; the Collider's notice
and its cook button; checked by launcher.jit.import-settings (now the
Physics plugin's launcher.jit.physics, ADR 0156). Amended after
the owner's try (ADRs 0086, 0087): no "cook" in the editor; a Collider's
Generate If Missing builds data at load when the model wasn't imported with
it; the asset browser's right-click has Import Settings… and Collision.
Amended again: "generate", not "import" (the setting shown as Generate
Collision), and the notice right under the Collider's Mesh fields, marked.
Tried by hand by the owner on KWin. Step 1 is done. Step 2 built (ADR
0088): the play toolbar under the menu bar (Play/Stop, Pause, Step);
paused, gameplay holds and drawing runs, the mixer holds its sounds in
place; Step runs one fixed tick; Pause works before Play; checked by
launcher.jit.play-toolbar. Tried by hand by the owner on KWin. Step 2 is
done. Step 3 built (ADR 0089): asset pickers by the kinds they accept,
Animator.Skeleton by skinned models, Joint.Other by entities with a
Collider, and mesh indices as their model's meshes by name; lists read
again on opening; checked by launcher.jit.pickers. Tried by hand by the
owner on KWin. Step 3 is done, and with it the editor usability work: M9
step 2's try by hand comes next.

## M10 — Shipping

- Cooking: dependency walk from root scenes, archives, async loading on
  background jobs (ADR 0021).
- JIT shipping builds (ReadyToRun on by default) and AOT shipping builds
  (ADR 0001).
- Plugin registration in both shipping modes (ADR 0011).

**Done when:** a packaged sample runs from its archives in both shipping
modes.

**Settles:** the Steam Deck check, when a device is available (ADR 0008).

**First** (agreed with the owner, 2026-11-17): easing characters down
steps, in 3D and 2D (open items; ADR 0091's and 0094's step smoothing),
tried by hand like a step.
Built (ADR 0091's second amendment): Step Smoothing eases the feet down
as well as up, slopes included, in 3D and 2D. Tried by hand by the owner;
names settled as drafted. Done.

**Steps** (agreed with the owner, 2026-11-17; one commit each, each step's
decision made at its start):

1. Cooking: a dependency walk from the root scenes packs only what they
   reach into archives, indexed by asset ID, compressed.

   Step 1 designed (2026-11-17, names settled before building):
   - **References:** each importer reports the asset IDs it embeds
     (`ImportContext.Reference(id)`), kept in the import record's
     `References` beside its source dependencies. The cooker walks scenes
     and prefabs (their AssetId fields and prefab instances, generically)
     and follows the recorded references.
   - **Roots:** the project file's "Build" section: `Scenes` (the first is
     the start scene) and `Include` (assets or folders always packed, for
     what game code loads by ID). Scenes are packed by their asset ID.
   - **The archive:** one `Game.crpak` (kind tag PACK), Crucible's own
     format: a header, an index sorted by asset ID, and each imported file
     stored whole with its sections recompressed at zstd's high setting;
     entries aligned to 4 KiB for ranged reads later. Room for more
     archives (patches, DLC) later.
   - **Running it:** a Build menu with "Build Settings…" (a Build Settings
     window for the scenes and include list) and "Cook"; headless, the
     editor's `--cook <folder>`. The default output is Build/Cooked in the
     project. C# `Cooker` and `ArchiveWriter`; tests `CookerTests`.
   - ADR 0098 "Cooking"; docs/learning/cooking.md.

   Step 1 built (ADR 0098): importers record references (material, mesh,
   FBX, state machine; their versions raised); BuildSettings in the
   project file; Game.crpak written by ArchiveWriter (crucible/PackFile.h
   for the reader); the Cooker's walk; the Build menu, the Build Settings
   window, and --cook. The Walker's Level scene cooks to 8 assets (about
   60 KB). The owner's first try found the Build Settings window hard to
   read and to add to; it was redesigned (cards, drop-downs of the
   project's scenes and assets, drops from the Assets panel). Tried by hand
   by the owner; step 1 is done, its names settled as drafted.
2. Loading from archives: the runtime reads assets from archives instead
   of the project's Cache, asynchronously on background jobs.

   Step 2 designed (2026-11-17, names settled before building), in three
   commits, each tried by hand:
   - **2a, reading archives:** a C++ reader in the core
     (crucible/ArchiveReader.h: `ArchiveReader` with `open`, `read`,
     `startScene`, `sceneAssets`; `installArchiveSource`), wrapped in C#
     as `Archive` (`Open`, `StartScene`, `SceneAssets`). The cooker records
     each archived scene's asset list (pack file version 2). The launcher's
     `--archive <file>` (game argument `archive=`) reads assets from it and
     starts the scene its header names (`--scene` by ID overrides); with
     no `--project` or `--archive`, it looks for Game.crpak beside itself.
     `AssetSource` gains a `threadSafe` flag (the archive's is; the
     editor's database isn't). Loading still synchronous; CTest
     `samples.walker-archive` runs the Walker's Level from its archive.
   - **2b, asynchronous creation:** acquiring a mesh, texture, material,
     sound, collision shape, or clip returns at once; a Background job
     reads, decompresses, parses, and creates it (GPU uploads recorded on
     the worker and submitted to the copy queue under one lock; sounds
     decoded; collision meshes built). Each frame the system
     `"Assets.Publish"` publishes finished loads on the main thread
     (tables, the mixer, the physics world). Handles answer `isReady`
     (C# `IsReady`). A source without `threadSafe` is read on the main
     thread, the rest on jobs. Until ready, each waits then appears: a
     mesh instance isn't drawn until its mesh, materials, and textures
     are all ready; a sound starts when ready; a body is created once its
     shape is; an Animator holds the bind pose. Tests `AsyncLoadTests`.
   - **2c, loading scenes:** C# `Scene.LoadAsync(world, sceneId)` returns
     a `SceneLoadRequest` (`Progress`, `IsDone`, `Result`): every asset in
     the scene's list is acquired, and once all are ready its entities are
     added to the world in one frame. Replacing a scene is the game's to
     do; there's no scene manager. CTest `launcher.jit.scene-loading`:
     frames keep running while a scene loads.
   - ADR 0099 "Loading from archives";
     docs/learning/loading-from-archives.md.

   Step 2a built (ADR 0099): the core's ArchiveReader installed as the
   asset source; each scene's asset list in the archive (version 2);
   --archive, --scene by ID, and Game.crpak beside the launcher. The
   Walker's Level runs from its archive exactly as from the Cache
   (samples.walker-archive). Tried by hand by the owner; 2a is done, its
   names settled as drafted.

   Step 2b built (ADR 0099): models, textures, sounds, collision data,
   skeletons, state machines, and clips load on Background jobs and are
   published by "Assets.Publish"; uploads on the graphics queue under one
   lock (the owner's change: the copy queue can't transition textures);
   things wait, then appear; startup and Open Scene wait for a scene's
   loads. Tried by hand by the owner; 2b is done, its names settled as
   drafted.

   Step 2c built (ADR 0099): `Scene.LoadAsync` reads the scene into a
   practice world that never runs, and the load starters go over it each
   frame, now also counting what still waits; at 0 the scene is read into
   the real world in one frame (`SceneLoadSystem`). Scenes are served by ID
   from the editor and the Cache too. Startup and Open Scene still wait;
   assets only game components name load on first use (the owner's
   choices). CTest launcher.jit.scene-loading. Tried by hand by the owner;
   2c is done, its names settled as drafted.
3. JIT shipping builds: a package folder with the launcher, the core, the
   .NET runtime, ReadyToRun engine and game assemblies, any native module,
   and the archives; plugins registered by their generated entry points.

   Step 3 designed (2026-11-18, names settled before building):
   - **The package:** Build/<Platform> in the project (Build/Linux,
     Build/Windows; only the machine's own platform). The top level holds
     the executable, named after the game (Walker, Walker.exe), and the
     engine's core library; Data/ holds Walker.dll, Walker.Core (if the
     game has a C++ module), Game.crpak, the .NET runtime (self-contained),
     and the engine's assemblies. The executable finds its game from its
     own name, with no launch file.
   - **Made by** a project the editor writes and `dotnet publish`es,
     self-contained, ReadyToRun unless the project's Build section says
     `ReadyToRun: false` (Build Settings' "Precompile (ReadyToRun)"
     checkbox). The runtime and ReadyToRun compiler come from NuGet on
     first use (Microsoft's, MIT).
   - **Build replaces Cook:** the Build menu's "Build" builds the code,
     cooks, and packages; headless, the editor's `--build <folder>` (game
     argument `build=`), replacing `--cook`. Build/Cooked goes away.
   - **Files renamed everywhere** (the owner's change): a game's C#
     assembly <Project>.Game.dll becomes <Project>.dll; its C++ module
     <Project>.Native becomes <Project>.Core (.dll, .so); the engine's
     crucible_core becomes Crucible.Core, crucible_importers
     Crucible.Importers, and the executables crucible_launcher,
     crucible_editor, and crucible_launcher_aot CrucibleLauncher,
     CrucibleEditor, and CrucibleLauncherAot. CMake target names stay.
   - Plugins are compiled into the game's assembly in v1, so they register
     through the existing generated entry points; no mod loading yet.
   - Checked by a CTest that builds the Walker's package, copies it
     elsewhere, and runs it headless with no options and nothing from the
     build tree.

   Step 3 built (ADR 0100): the editor's Build publishes the game
   self-contained and ReadyToRun into Build/<Platform>/Data beside its
   archive and the engine, with the launcher renamed after the game and
   the core at the top; the launcher finds its game by its own name and
   starts the package's runtime for the game's assembly (.NET won't start a
   self-contained runtime for a library); a package's game loads into the
   default load context, where ReadyToRun code runs. Files renamed as
   designed. CTest samples.walker-package runs a copy of the Walker's
   package from elsewhere with no .NET to find. Tried by hand by the owner
   (Build Settings… now brings an open window to the front); step 3 is
   done, its names settled as drafted.
4. AOT shipping builds: NativeAOT, the launcher, core, and game statically
   linked into one executable with a generated bootstrap.

   Step 4 designed (2026-11-18, names settled before building):
   - **The choice:** the project file's Build section gains `Runtime`,
     `Jit` (the default) or `NativeAot`; Build Settings shows it as a
     "Runtime" drop-down, "JIT (allows mods)" and "NativeAOT (one
     executable, no mods)", with the ReadyToRun checkbox greyed out under
     NativeAOT. Build makes the chosen one; headless `--build` follows the
     setting, with no override.
   - **Folders per mode** (the owner's addition, so both can exist):
     Build/<Platform>/JIT and Build/<Platform>/AOT, replacing step 3's
     Build/<Platform>.
   - **One executable:** the editor writes a project and `dotnet publish`es
     it with NativeAOT, which links the launcher's `main` (a static library,
     through NativeAOT's custom-main option), the core's static libraries,
     the engine, and the game into `Walker` (`Walker.exe`). A generated
     bootstrap in that project hands the engine the game's registrations
     (ADR 0011, 0036's open item). The ILCompiler comes from NuGet; the C++
     linker is the one native modules already need.
   - **A game's C++ module is linked in:** compiled as a static library and
     linked into the executable, its start and stop called directly.
   - **Layout as in step 3:** the executable, Data/Game.crpak (on Windows
     also D3D12/D3D12Core.dll). NativeAOT's separate debug symbols stay out
     of the package, kept beside it for crash reports.
   - Checked by a CTest that builds the Walker as NativeAOT, copies it
     elsewhere, and runs it headless with no options.

   Step 4 built (ADR 0101): the Build settings' Runtime chooses JIT or
   NativeAOT, packaged into Build/<Platform>/JIT or AOT. NativeAOT compiles
   the game and engine into a static library, which a CMake project the
   editor writes links with the AOT launcher's objects, the core's static
   libraries, and the game's C++ module into one executable (a change from
   the design's custom-main link: the path `CrucibleLauncherAot` already
   used). A module initializer the editor writes hands the engine the
   compiled-in game. CTests samples.walker-package-aot and
   samples.diorama-package-aot (its C++ module linked in) run copies from
   elsewhere. Tried by hand by the owner; step 4 is done, its names
   settled as drafted.
5. The demonstration: the Walker (its Level scene the root) packaged in
   both modes, run from its archives, checked headless, then tried by
   hand.

   Step 5 designed (2026-11-18, names settled before building):
   - **The check:** LevelChecks gains a mode (game argument
     `check-packaged=<folder>`, CTest `samples.walker-packaged`): on a copy
     of the project, the Level run standalone from the Cache at 30 fps for
     45 s, then the Walker's JIT and NativeAOT packages built and each run
     the same way from its archive. Each run as M9's: the post hit once
     inside the Strike window, every waypoint reached, never below the
     floor, a clean exit; and each package's hit within 0.5 ms of the
     Cache run's and its arrival within a frame.
   - **Tried by hand** on Linux (Vulkan) and Windows (D3D12): both
     packages, windowed, as a player runs them.
   - **No Steam Deck yet:** its check stays an open item; M10 is done
     without it.
   - ADR 0102 "The M10 demonstration".

   Step 5 built (ADR 0102): LevelChecks' packaged mode, CTest
   samples.walker-packaged. From the Cache, the JIT package, and the
   NativeAOT package, the post is hit 116.457 ms into the Strike window and
   the Walker arrives at 34.900 s in each. Tried by hand by the owner on
   Linux and Windows; the try found a console window opening beside
   packaged games on Windows, fixed (ADR 0100), and that their output went
   nowhere, which step 6 answers. Step 5 is done, its names settled as
   drafted.
6. Logging and shipping builds (added 2026-11-18, after the owner's try of
   step 5 found packaged games' output went nowhere).

   Step 6 designed (2026-11-18, names settled before building):
   - **A Shipping configuration,** like Unreal's: a CMake preset
     `shipping` (option `CRUCIBLE_SHIPPING`, symbol `CRUCIBLE_SHIPPING` in
     C++ and C#) builds what packages contain (the core, the launcher and
     its AOT objects, the engine's assemblies) with Info messages compiled
     out; warnings and errors stay. The editor finds it in build/shipping
     beside its own build folder (`CRUCIBLE_SHIPPING_DIR` points
     elsewhere); Build says which folder to build if it's missing.
   - **Shipping or Development packages:** the project file's Build
     section `Configuration`, `Shipping` (the default) or `Development`
     (every message, from the editor's own build, as packages were);
     Build Settings' "Configuration" drop-down, "Shipping" and
     "Development (every message)". Development packages go to
     Build/<Platform>/JIT-Development and AOT-Development. Game code is
     compiled with `CRUCIBLE_SHIPPING` in Shipping packages, so its Info
     calls go too.
   - **C# logs into the core's log:** `Log.Info`, `Log.Warning`,
     `Log.Error` in `Crucible.Diagnostics`, one stream with C++'s (levels,
     sinks, the editor's Log panel). `Console` output is caught into it as
     Info (and `Console.Error` as Error); the engine's and the Walker's own
     Console calls move to the API.
   - **Where messages go:** standard error (and output) as now, and in a
     package a log file in the player's data folder (~/.local/share/<Game>/,
     %LOCALAPPDATA%\<Game>\): `<Game>.log`, the run before kept as
     `<Game>-previous.log`, written only once something is logged.
   - ADR 0103 "Logging and shipping builds".

   Step 6 built (ADR 0103): the shipping preset (`CRUCIBLE_SHIPPING`)
   compiles information out of the core, launchers, and engine; C#'s
   `Log` writes into the core's log, and games' Console output is caught
   into it; a package's launcher sets its log file in the player's data
   folder. Build Settings' Configuration makes Shipping packages from the
   shipping preset's build, Development ones from the editor's. CTests
   check Development packages log everything to their file, the run before
   kept, and Shipping ones print no information and leave no file after a
   clean run. Tried by hand by the owner on Linux and Windows; step 6 is
   done, its names settled as drafted.

M10's "done when" is met: the Walker, packaged as JIT and as NativeAOT,
Shipping and Development, runs from its archive on Linux and Windows. The
Steam Deck check stays open (no device). Signed off by the owner on
2026-11-18; M10 is done.

## M11 — Pixel-art 2D path

Before the first game: UI tricks may need it, and it is less likely to be
built if it waits.

- Dedicated 2D renderer: sprite batching, draw-order sorting, 2D lighting
  (ADR 0005).
- Pixel-perfect camera: virtual resolution, integer scaling with a sharp
  scaler for other sizes, nearest filtering, pixel snapping.
- Compositing with 3D in one frame; tilemaps and frame animation, usable
  by any game.

**Done when:** a pixel-art sample is pixel-exact at several window sizes and
composites over a 3D scene.

**Decides:** the pixel-art path details.

**Steps** (agreed with the owner, 2026-11-18; one commit each, each step's
decisions made at its start):

1. Sprites: a sprite component (texture, the region shown, pivot, tint,
   flip) and a 2D render step drawing them in batches, sorted by layer,
   order in layer, and optionally y; a 2D camera.
2. Pixel-perfect camera: drawing at a virtual resolution, scaling up by
   whole pixels or with a sharp scaler, pixel snapping, and compositing
   over (or under) the 3D frame.
3. Frame animation: sprite sheets cut into frames, clips of frames with
   their timing, and a component that plays them.
4. Tilemaps: tilesets, a tilemap component drawn in chunks, collision
   built from tiles (Box2D chains), and painting in the editor (a tile
   palette and brushes: paint, erase, fill). Importing levels made
   elsewhere (LDtk) comes later (open items).
5. 2D lighting: lights for sprites and tiles within the pixel-art look.
6. The demonstration: a small playable scene, a pixel-art character moved
   around a tilemap with Box2D physics, animated and lit, over a 3D
   background, with a bridge the character walks under and over
   (switching floors at its ends: sorting, tile, and physics layers
   together); pixel-exact at several window sizes; checked headless, then
   tried by hand.

Step 1 designed (2026-11-18, names settled before building):
- **The sprite:** `Sprite` (C++ `crucible::render2d`, C#
  `Crucible.Render2D`): `texture`, `region` (the pixel rectangle shown;
  all of it when zero), `pivot` ((0, 0) bottom-left to (1, 1) top-right;
  (0.5, 0.5) by default), `tint`, `flipX`, `flipY`, `sortingLayer`,
  `orderInLayer`. Drawn at the entity's Transform2D; selectable in the
  scene view, shown in the Inspector.
- **Sorting:** the project file's `SortingLayers`, an ordered list (first
  draws first; "Default" when none), each with `Name` and `YSort`. Within a
  layer, `orderInLayer`, then y (lower on screen in front) where the layer
  y-sorts. A sprite's layer is a plain field gameplay changes at any time:
  floors (a bridge walked under and over) are layer bands switched at
  triggers, with the physics layer. Edited in the project file, like
  physics layers. `Transform2D.depth` doesn't order sprites.
- **Size:** each texture's import setting `PixelsPerUnit` (16 by default)
  says how many of its pixels make a meter. A texture usage `Sprite`
  imports it uncompressed, without mipmaps or wrapping (compression shifts
  pixel art's colors, mips blur it); sprites always filter nearest.
- **Drawing:** the render step `Sprites`, after `Tonemap`, so colors are
  exactly the texture's: batched quads from a buffer filled each frame,
  one draw per run of a texture. The camera is the existing Camera,
  orthographic; step 2 adds the virtual resolution.
- Files crucible/Sprite.h, Sprites.cpp, sprite.slang; ADR 0104 "Sprites";
  docs/learning/sprites.md.
- Asked while building: the runtime settings (`RuntimeSettings`, packed
  into the archive under `RuntimeSettings.Id`; `Current`;
  `SortingLayer(name)`; `SortingLayer`'s `Name` and `YSort`), and
  `render2d::setYSortLayers(mask)`, names settled.

Step 1 built (ADR 0104): the Sprite component, the Sprites step (every
sprite in one instanced draw, sorted, after Tonemap, colors exact), the
texture usage Sprite and pixels per unit, named sorting layers in the
project packed as runtime settings, the Inspector's sorting-layer picker,
and sprites picked in the editor. Native tests on every backend; C# tests
for import, the cook, and the settings. Tried by hand by the owner; step 1
is done, its names settled as drafted (and the failed-import message now
suggests usage Sprite for pixel art).

Between steps 1 and 2 (asked for by the owner, 2026-11-18): the slow
Walker checks run on a fixed-step clock (ADR 0105), about 340 s down to
about 48 per configuration.

Step 2 designed (2026-11-19, names settled before building):
- **Draw small, scale up:** sprites are drawn into a texture at a virtual
  resolution, then scaled up to the window, so everything is truly on the
  art's grid (rotated or scaled sprites stay chunky, no mixels, no
  shimmer). The 2D camera and every sprite snap to the grid.
- **The 2D camera:** `PixelCamera` (C++ `crucible::render2d`, C#
  `Crucible.Render2D`): `width`, `height` (320x180 by default),
  `pixelsPerUnit` (16), `fit` (`PixelFit`: `Sharp`, the default, fills
  the window, scaling by the largest whole number and blending only pixel
  edges for the rest; `Exact` scales by whole numbers with black bars).
  Placed by its entity's transform; not a `Camera`, so the 3D keeps its
  own. Without one, sprites draw with the main camera as in step 1.
- **Over and under the 3D:** a sorting layer's `Behind3D` (project file)
  draws it under the 3D: scaled up into the finished image where the 3D
  drew nothing (the sky counts as nothing), judged per pixel from depth;
  the other layers over everything. Both after Tonemap, so colors stay
  exact.
- The editor's scene view draws sprites directly at its own resolution;
  the Game panel and games go through the 2D camera. All in the `Sprites`
  step.
- ADR 0106 "The pixel camera"; docs/learning/pixel-perfect.md.

Step 2 built (ADR 0106): through a `PixelCamera`, sprites are drawn into
images at its resolution (behind the 3D and in front), snapped, and scaled
up over the finished image, Sharp or Exact; behind-layers show where the
3D's depth is empty. A surface with its own camera draws directly. Native
tests on every backend; C# tests. Tried by hand by the owner, all but
`Behind3D`, which waits until sorting layers can be set from the editor
(open items).

Step 3 designed (2026-11-19, names settled before building):
- **The Sprite Sheet Editor** (an editor window): the texture zoomed with
  crisp pixels, its frames outlined. `Slicing`: `Grid` (the default:
  `CellWidth`, `CellHeight`, `Margin`, `Spacing`; frames numbered left to
  right, top to bottom) or `Rectangles` (`Frames`, each `X`, `Y`,
  `Width`, `Height`, drawn by dragging; a grid can become rectangles to
  adjust). Animations: `Clips`, each a `Name`, `Frames` (each a `Frame`,
  a `Duration` in seconds, its default from a frames-a-second setting, and
  `Events`), and `Loop`, with a preview playing it. Saved into the
  texture's import settings, which reimports. Opens when a texture's
  usage becomes Sprite (or a new image imports as one), from the
  Inspector's "Edit Sprite Sheet…", or a double-click.
- **Clips are sub-assets** of the sheet (`.crspriteclip`, "Hero.png /
  Walk"), baked by the importer, so state machines can name them; frame
  events go through the AnimationEvent system 3D clips use.
- **`SpriteAnimator`** (`clip`, `speed`, `stateMachine`; C++
  `crucible::render2d`, C# `Crucible.Render2D`), the 2D counterpart of
  `Animator`: plays a clip on its entity's Sprite (setting its region),
  or lets a `.cranimmachine` choose (the owner's choice: in step 3, a
  frame-based path through the state machine runtime; parameters,
  transitions, and exit times as for 3D, blend times meaningless for
  frames).
- ADR 0107 "Frame animation"; docs/learning/frame-animation.md.

Step 3 built (ADR 0107): the Sprite Sheet Editor slices a sheet into a grid
or rectangles and makes clips of its frames, with a preview; the texture
importer bakes each clip into a `.crspriteclip` sub-asset; a
`SpriteAnimator` plays one on its Sprite, or a state machine chooses them
on parameters, triggers, and exit times, through the same calls and event
list as 3D. Native tests, C# importer tests, and the editor's
`launcher.jit.sprite-sheet` check.

Step 4 designed (2026-11-19, names settled before building):
- **Tilesets** are assets of their own: an authored `.crtileset`
  (`TilesetImporter`) naming a `Texture` cut by `TileWidth`, `TileHeight`,
  `Margin`, `Spacing`, with per-tile data in `Tiles`: collision `Shapes`,
  each a list of `Points` in the tile's pixels, any outline, several per
  tile (the owner's choice: custom polygons). Edited in the **Tileset
  Editor** panel with an explicit toolbar (Select, Draw Shape; Full,
  Clear), points snapped to pixels.
- **Maps** are assets of their own: an authored `.crtilemap`
  (`TilemapImporter`) naming its `Tileset` and its `Cells` (position, tile,
  flip X and Y). One layer, one tileset; more layers are more entities.
  "New Tileset" and "New Tilemap" in the asset browser, as "New Chain".
- **`Tilemap`** (C++ `crucible::render2d`, C# `Crucible.Render2D`): `map`,
  `tint`, `sortingLayer`, `orderInLayer`. Drawn in chunks of 16x16 tiles,
  each built once into tile quads (rebuilt when painted), through the
  Sprites step and the pixel camera; in a y-sorting layer each chunk row
  sorts by its bottom.
- **Collision:** a static `RigidBody2D` and a `Collider2D` of the new shape
  `ShapeKind2D::Tilemap`, built from the map on the same entity. Painted
  cells' shapes (mirrored with their cell) are placed on the map, edges
  shared exactly cancel, the rest link into outlines as Box2D chains, so
  nothing catches on seams; shapes only partly touching keep inner edges.
- **Painting:** Edit Tiles (T) on the selected tilemap in the scene view,
  as Edit Points; the **Tile Palette** panel picks a tile or a rectangle of
  them as the brush, with tools Paint (B), Erase (E), Fill (G), Pick (I);
  a stroke is one undo step, saving the map and importing it.
- Later (open items): animated tiles, auto-tiling rules, importing LDtk or
  Tiled levels.
- ADR 0108 "Tilemaps"; docs/learning/tilemaps.md.

Step 4 built (ADR 0108): tilesets and tilemaps as authored assets
(`TilesetImporter`, `TilemapImporter`), each map baked with its cells'
places in the texture and its collision merged into outlines; the
`Tilemap` component drawn through the Sprites step (whole, or row by row
where its layer y-sorts); `ShapeKind2D::Tilemap` colliding as Box2D chains;
the Tileset Editor, the Tile Palette, and Edit Tiles in the scene view.
`SpriteAnimator`, missed in step 3, is registered for scenes now. C#
importer tests, native collision and drawing tests, and the editor's
`launcher.jit.tilemaps` check.

Step 4 redesigned (2026-11-19, after the owner's try found the editing
unintuitive): nine steps in five places became one entry point and one
panel. **Create > 2D > Tilemap** in the hierarchy makes the entity (a
Tilemap and a static Tilemap collider) and its map file, in a folder
beside the scene ("Level Tilemaps"); the file follows its entity:
duplicated with it, renamed with it unless shared, deleted with it if
chosen, all undoable. The **Tiles** panel replaces the Tileset Editor, the
Tile Palette, and Edit Tiles: shown when a tilemap is selected, with the
map (Use Another Map), the tileset (a texture dropped makes one, cut like
its sprite sheet), and two tabs, **Paint** (Paint, Rectangle, Erase, Fill,
Pick with symbols and keys, flips; choosing a tile starts painting, Escape
stops; the brush shown faintly under the pointer, and the grid) and
**Collision** (presets Full, Half, Slope, Shallow Low, Shallow High, plus
Custom, Clear, and Flip X and Y, saved at once with undo). Fill reaches a
cell beyond the painted ones. The file formats, collision, and drawing are
unchanged; scenes aren't affected. ADR 0108 amended.

Step 4 redesigned again (2026-11-20, ADR 0112, after the owner's try
found a bug and the editing still built around the engine): **map mode**,
a layout of its own like a map editor's (the Palette, the viewport with
the map tools, Layers and the Inspector), entered with Edit Map or Create >
2D > Tilemap and left with Done. A map is an entity with a child per
**layer** (`TilemapLayers`; each child's `Tilemap` draws one layer, its
own collider if it collides), listed top first with Visible, Collides,
rename, Add Layer, Up, Down, Delete, and missing entities offered back.
A map has **several tilesets** of one tile size, mixed on any layer at no
cost. **New Tileset** is the one way to make a tileset, making its image
a sprite. Tools Stamp, Rectangle, Fill, Eraser, Select (copy, cut,
delete, move), flips, and right-drag to pick up; collision set in the
Palette with a click, and Show Collision over the map. Auto-tiling is its
own step after the owner's try.

Step 5 built (2026-11-20, ADR 0113): 2D lighting. Each frame the Sprites
step draws the point and spot lights into a light buffer the size of the
sprites' image (a pixel camera's virtual resolution), starting from the
ambient light; lit sprites and tiles are multiplied by it at their pixel,
up to twice the art's color. `PointLight2D`, `SpotLight2D` (a cone along
its entity's local down), `AmbientLight2D` (white without one, so scenes
without lights look as before); `bands` steps a light's fade into rings;
a sorting layer's `Unlit` and a sprite's or tilemap's `unlit` leave them
as drawn. Create > 2D makes the lights; a selected one's range and cone
show in the viewport. Shadows, normal maps, and per-light layers wait
(open items). Native tests on every backend and the editor's
`launcher.jit.lights-2d`.

Step 6 built (2026-11-20, ADR 0114): the Crossing sample
(`samples/Crossing`, written by `make_crossing.py`): a hero walked with the
keys or a gamepad round a pixel-art island over a 3D sea, under a raised
road and over it, its sorting and physics layers switching together at
the stairs; lit at dusk by lamps, a spot, and the hero's lantern; a pixel
camera at 320x180. `samples.crossing` walks it by script (held by the bank
and the railing, under the deck on the ground, over the road on the
bridge) and draws it at four window sizes, exactly its 320x180 image
scaled up. Then the owner tries it by hand.

Tried by hand by the owner (2026-11-21 to 2026-11-23): the try found the
hero drawn behind the bridge's railing on the stairs, then its head over
the deck's edge coming up the road; both fixed (ADR 0114, amended) and
tried again. Step 6 is done, its names settled as drafted.

M11's "done when" is met: the Crossing sample is exactly its 320x180 image
at 640x360, 1280x720, 1920x1080, and 1000x700, composited over a 3D sea.
Signed off by the owner on 2026-11-23; M11 is done.

## After M11: importing by dropping files

Asked for by the owner (2026-11-18): files dragged from the system's file
manager onto the editor are copied into the project and imported, their
import settings set as they need (a pixel-art image as a Sprite), without
opening the project's folders. A pixel-art image dropped in can ask for
Sprite usage and open the Sprite Sheet Editor (ADR 0107).

**Status:** done (2026-11-23, ADR 0115), tried by hand by the owner. Files from other programs dropped anywhere in the editor go into
the Assets panel's folder (or the folder tile under them), highlighted
and noted while dragged; a name already there asks Replace, Keep Both,
or Skip; a new image asks Pixel Art, Texture, or UI with a guess from its
pixels; folders come whole, a `.gltf` with its buffers and images, and
files nothing imports are copied and logged; a model or pixel art dropped
on the viewport or the hierarchy is placed there.

## After M11: editor extensions

**Status:** done (2026-11-23 to 2026-11-25, ADRs 0116 to 0128), every step
tried by hand by the owner. Placed by the owner after
importing by dropping files and before the engine review and the first
game, so the game's own tools are built on it. Step 1 done (ADR 0116),
tried by hand by the owner. Step 2 done (ADR 0117), tried by hand by
the owner: the public editor API, with a project's panels reopened in
place after a reload. Step 3, plugins, placed here by the owner
(2026-11-23) and the steps after renumbered; done (ADR 0118), tried by
hand by the owner: source and compiled plugins with code and assets, a
version check, and Build Plugin. Step 4 done (ADR 0119), tried by hand
by the owner: workspaces as tabs among the panels, map mode moved onto
one. Step 5, opening editors, placed here by the owner (2026-11-23) and
the steps after renumbered; done (ADR 0120), tried by hand by the
owner: editors registered for kinds of asset and components, opened by
double-click, the Inspector, and Open With. Step 6 done (ADR 0121), tried
by hand by the owner: viewport tools, the handles and Edit
Points moved onto them, map painting its view's tool. Step 7 split by the
owner (2026-11-24) into 7a, 7b, and 7c; 7a done (ADR 0122), tried by hand
by the owner: scene edits for extensions. 7b done (ADR 0123), tried by
hand by the owner: official plugins, map mode the first, as the
plugin Tilemaps on the public API alone. 7c done (ADR 0124), tried by
hand by the owner: icons and tooltips, and the brush held where
it was grabbed. Step 8 done (ADR 0125), tried by hand by the
owner: preview viewports. Step 9 done (ADR 0126), tried by hand by the
owner: custom inspectors; Add Component's dialog and scrolling menus
found while trying it (ADR 0127). Step 10 done (ADR 0128), tried by hand
by the owner: the character editor, the Walker's Characters plugin.

Asked for by the owner (2026-11-20): a game's own editors, as specialized
as map mode (ADR 0112), built by the people making the game, for example
an RPG's character editor: the character's model in a view of its own,
its stats edited, its animations played. ADR 0002 decided how (editor
code in editor assemblies kept out of shipping builds, the game as the
root plugin) but none of it is built: a game's code references only the
engine, and the editor's shell, panels, map mode, viewport input, undo,
and selection are internal. Map mode in particular is built into the
editor, not something a game could make.

**Done when:** a sample project's editor assembly, using only the public
editor API, adds a character workspace: the Walker's model in a preview
of its own, orbiting; a stats component's fields edited with undo; its
clips played and scrubbed. Map mode runs on the same API. A package of
the sample contains nothing of its editor assembly, and the shipping
configuration builds without it.

**Decides:** where editor code lives and how it's built and reloaded; the
public editor API's shape and what it promises from version to version;
the workspace model; how viewport tools get input and draw; preview
worlds; custom inspector and asset editors.

**Settles:** ADR 0002's open consequences for editor assemblies (hot
reload per assembly, the shipping check).

**Steps** (proposed; each step's decision made at its start):

1. **Editor assemblies.** A project folder for editor code (for example
   `Code/Editor/`), compiled into its own assembly that references the
   game's and the editor's, built and hot-reloaded with the game's code,
   left out of packages; the editor symbol (ADR 0002's
   `CRUCIBLE_EDITOR`) for small touches in game code, with a check that
   builds the game without it. Decides the folder, the assembly, and what
   happens to a plugin's open panels on reload.
2. **The public editor API.** A surface for plugins instead of the
   shell: registering panels, menus, and commands; the selection; undo
   (component edits, and steps of a plugin's own); the asset database
   (reading, and file edits as undo steps); the log and status bar.
   Found by attribute or registered from an entry point. Decides its
   shape, and how much stays stable across Crucible versions.
3. **Plugins** (owner, 2026-11-23). Plugins other than the game: a
   folder in `Plugins/` with runtime and editor code and assets, in
   source (built and reloaded with the game) or compiled (assemblies
   shared between games, checked against the Crucible version they were
   built for), and a command building a source plugin to share. Decides
   what a plugin is, how plugins find each other, and versions.
4. **Workspaces.** What map mode is, made general: a place of its own
   for one task, with its tools and keys, opened for what it's for and
   left with Done. Decided (ADR 0119): a tab among the panels with its
   own parts and view, not a layout swapped in.
5. **Opening editors** (owner, 2026-11-23). Editors say which kinds of
   asset and which components they open; Assets' double-click and Open
   With, the Inspector's button and menu, and the Hierarchy's menu open
   them, asking when several could. Decides how editors are found.
6. **Viewport tools.** Pointer and key input in a viewport routed to a
   plugin's tool, drawing over the view (lines, shapes, images, in world
   or screen space), and picking under the pointer. Chain editing (ADR
   0095) moved onto it. Decides input routing.
7. **Map mode rebuilt on the API** (owner, 2026-11-20), in three parts
   (owner, 2026-11-24): **7a**, what the API lacks for it (entities made
   and arranged with undo, a say in the editor's Duplicate, rename, and
   Delete, the Hierarchy's Create menu, asset textures; ADR 0122); **7b**,
   map mode moved onto it in an assembly of its own, so the compiler
   proves the API is enough: the first official plugin, Tilemaps, used
   by default and removable per project (owner, 2026-11-24; ADR 0123);
   **7c**, the owner's notes (the brush under
   the pointer; buttons with images and tooltips). The test of the
   API, a plugin's-eye rebuild using only what steps 2 to 6 offer,
   cleaning up as it goes: a "Map Mode" of its own, named and entered as
   a workspace rather than built into the editor; the brush under the
   pointer and the rest of the owner's notes from the try (open items).
8. **Preview viewports.** A view a panel holds with a small world of its
   own (a model, a light, a camera that orbits), apart from the scene:
   assets loaded into it, animations played and scrubbed, components
   edited. Decides preview worlds (their own ECS world, render and asset
   isolation).
9. **Custom inspectors.** A plugin's drawer for a component or a field
   type in the Inspector (opening an asset's editor by double-click moved
   to step 5). Decides how drawers and the generated fields mix.
10. **The demonstration:** the character editor above, as a sample
    plugin, only on the public API.

**Not in it:** painting onto a model's textures. It needs engine work of
its own (the texture coordinates under the pointer, painting into a
texture on the GPU, saving it back to the texture's file) and is its own
step, after this or with the first game that needs it. Native modules
(ADR 0074) in plugins come later (ADR 0118).

## After editor extensions: an engine review

**Status:** Done (2026-11-25): foundations up, a written page per system
in docs/review/ discussed with the owner, changes noted in
docs/review/findings.md and made after (owner, 2026-11-25). The core
discussed, its findings noted (to come back to); the platform layer
discussed, its findings noted; assets and scenes discussed, their findings
noted (save games a priority), and mods noted to design; the renderer
discussed, its findings noted; the UI library discussed, its findings
noted; animation and audio discussed, their findings noted (sound latency
a high priority); physics discussed, its findings noted (joint motors and
springs soon); the 2D path discussed, its findings noted (all after v1);
the editor discussed, its findings noted (autosave, multi-select, prefab
editing); shipping discussed, its findings noted (store integration and
patches the most important). Done (2026-11-25): the findings grouped and
ordered (findings.md, "Order"), worked through after the editor's look
pass.

Asked for by the owner (2026-11-18), before any game is built: some parts
of the engine have grown past what the owner knows well. Go over the
whole engine system by system with the owner (what each does, how it
works, why it was built that way), clear up whatever isn't clear, and
decide what, if anything, to change. The order of systems and the form of
each walk-through are decided with the owner at its start.

## After the review: the editor's look

**Status:** Done (2026-11-25 to 2026-11-26; ADRs 0129 to 0133). A pass
over the editor focused on making it look nicer, with an identity of its
own.

Decided by the owner (2026-11-25):

- **Identity:** "Forge": neutral charcoal greys (panels #1e1e1e) with a
  molten orange accent, more saturated than the first mockup (start at
  #ff7418, tuned by hand once it's in the editor). Noto Sans kept.
- **Compact:** 13px text, about 22px rows, tighter padding.
- **Dividers, not cards:** flat panels, hairlines between components and
  sections. Medium corners (4 to 6px).
- **The theme as a file:** Editor.crstyle beside the editor (like its
  fonts), read at start and again whenever it changes, so colors tune
  live. Dark only.
- **Tokens in .crstyle, for games too:** a table of named values that
  styles refer to, readable from C# so custom drawing uses the same
  colors.
- **Icons from an attribute:** components name a Lucide glyph (C# and C++);
  an entity's row shows its main component's.
- **Thumbnails rendered and cached:** images shown as themselves; models,
  prefabs, and materials rendered once offscreen and cached, redone on
  reimport; other kinds an icon each.
- **Pulled in from the review:** descendant selectors, composition tests,
  Add Component's polish, the M7 small fixes.

Steps, each tried by hand:

1. **Tokens, descendant selectors, and the theme file:** the palette,
   density, dividers, and corners. Done (2026-11-25, ADR 0129): tried by
   hand, everything behaving; the colors want more work (step 5).
2. **Layout and clipping:** play controls into the menu bar's row; text
   ending in an ellipsis instead of wrapping mid-word or being cut off;
   the M7 fixes. Done (2026-11-25, ADR 0130), with top-level entities
   given a real order (the M7 hierarchy fix ran deeper); tried by hand.
3. **Icons:** the attribute, hierarchy rows, inspector headers, and Add
   Component with its polish. Done (2026-11-25, ADR 0131): tried by
   hand, with prefab overrides given their own color and an edge bar.
4. **Asset thumbnails.** Done (2026-11-25, ADR 0132): tried by hand;
   models, prefabs, materials (on a sphere, through a new MaterialOverride
   component), and tilemaps rendered and cached; tilesets show their
   sheet; every kind an icon; a tile-size slider and a kind badge.
5. **Tuning the colors** (the owner, after trying step 1): the palette
   gone over once everything else is in. Done (2026-11-26, ADR 0133),
   tried by hand over several looks: palette C (surfaces a step apart, a neutral
   selection with an orange edge, outlined fields), and `BorderWidth` per
   side in the UI library. After the owner's try, more color: the title
   bar and active tabs glow orange (gradients in the UI library), and
   play mode gives the status bar a faint glow (the owner trying it before
   deciding).

Composition tests are added in each step.

## After the editor's look: the owner's additions

**Status:** Done (2026-11-30). Raised by the owner (2026-11-26) after the look pass, to
be done before the first game. Sorted so what blocks people comes first,
each design question goes before what depends on it, and the smallest go
first:

1. **The C# toolchain's roll-forward policy.** Cloning the project onto a
   machine one SDK version ahead broke it: `global.json` pinned the SDK with
   `"rollForward": "disable"` (ADR 0031). (Games' builds were never
   affected: the editor builds them outside any repository.) Built
   (2026-11-26, ADR 0134), to be tried on the other machine: any SDK at or
   above 10.0.403 builds, the AOT compiler and trimmer are pinned so lock
   files don't change, the hosted runtime rolls to a newer major, and CI
   builds with the exact SDK.
2. **Tilemaps revisited** (ADR 0108, 0112). Done (2026-11-26, ADR 0135), tried by
   hand: a map the open scene doesn't use opens on its own
   in the Map tab, and "map mode" reads "the map editor".
   - Double-clicking a tilemap in the Assets panel opens nothing: the
     Tilemaps plugin registers no editor for the asset, as maps are
     edited through a Tilemap entity's Edit Map. Decide whether a map
     opens on its own (its own workspace), or opens the scene entity
     using it.
   - The words left from "map mode" (the Palette's and Layers' hints,
     status messages) are replaced with what it's called now.
3. **The Hierarchy's right-click menu, designed afresh.** Done
   (2026-11-26, ADR 0136), tried by hand: one Create submenu (3D and
   2D), the clipboard, Add Component, Move to Top Level, Frame, Show
   Prefab, empty space's menu, and the same menus in the viewport. It's
   inconsistent and incomplete: what it offers on a row, on several, and
   on empty space, its order and groups, and how it matches the Assets
   panel's and the viewport's menus.
4. **More of the editor in official plugins** (ADR 0123). Designed with
   the owner (2026-11-26); done (2026-11-30) in three steps:
   - **A. Native plugins** (ADR 0137). Done (2026-11-30): a project's plugins' C++, loaded and linked; official
     plugins' modules come with step B, Tilemaps being the first to need
     one. Official and project plugins may carry C++.
     - A plugin's lives in `Plugins/<Name>/Native`, as a game's
       `Project/Native`. The editor builds it into `<Name>.Native`
       (.so/.dll) under the project's Cache, and its `CRUCIBLE_EXPOSE`
       bindings go into the plugin's code assembly.
     - Official plugins' modules are built with the engine, beside the
       editor: shared for JIT, static for AOT.
     - Load order: official plugins the project uses, then the project's
       plugins by dependency, then the game's. A plugin's C++ may include
       the headers of plugins it depends on.
     - Entry points stay `crucibleModuleStart`/`Stop`. Linked statically
       into AOT executables (ADR 0101), each module's are renamed per
       module at compile time. The linked-module limit goes from 4 to 32.
     - Names (`<Plugin>.Native`, ADR 0137) approved to build with, `*`
       until settled.
   - **B. Extension points and Tilemaps' runtime** (ADR 0138). Done
     (2026-11-30), names settled:
     - sprite runs (sorted and drawn with the sprites);
     - outline sources (`ShapeKind2D::Outlines`, was `Tilemap`);
     - importers found by type in plugins' editor assemblies;
     - previews from extensions;
     - official plugins' modules built with the engine, loaded per
       project.

     Tilemaps' drawing, collision, components, and importers moved into
     its plugin. Old scenes read through `[FormerlyNamed]`.
   - **C. Editor tools as official plugins** (ADR 0139). Done
     (2026-11-30), names settled:
     - `SpriteSheets`: the Sprite Sheet Editor;
     - `Chains`: Edit Points, its Inspector button, and Create > Chain;
     - `Lights2D`: the 2D light gizmos.

     New hooks: component gizmos, `SettingsApplied`, the Inspector's
     "Open in …" buttons, `ToolView.SelectAt`, and `ViewportTool.Delete`.

   Survey, kept for the steps above (the original note follows): survey what's
   built into the editor that a game could do without (2D tools, chains,
   the sprite sheet editor, tilemaps' remaining parts in the core), and
   move what fits, keeping the engine's runtime parts where they are.
   After the tilemap revisit, which it touches.
5. **An icon for the editor and for projects** (ADR 0140). Done
   (2026-11-30), names settled:
   - the owner's art (`CrucibleIcon.png`, its painted checkerboard keyed
     out), made into the editor's ICO and PNG by `scripts/make_icons.py`;
   - on Windows, every window's icon and the executable's (for the
     editor, the launcher, and a package's);
   - on Linux, desktop entries for the editor and a package's;
   - a game's icon picked in Build Settings, Crucible's by default.

## After the owner's additions: the review's findings

**Status:** Next.

Worked through in the order findings.md gives ("Order"), each as its own
step with design questions first.

- **The input layer** (ADR 0141). Done (2026-11-30), names settled: actions in action sets from an input asset, in the core and
  bound to C#, with processing (dead zones, thresholds, composites,
  modifiers), edges per frame and per fixed tick, the UI taking what it
  uses, rebinding saved per player, and button prompts' names. The
  Crossing sample reads its Move action.
- **Save games** (ADR 0142). Done (2026-12-01), names settled:
  the game's services and its Saved entities over the scenes as they ship,
  compressed JSON with a format field, named slots written on a job with
  a backup, per-type versions plus the game's own migration, kept data
  written back, and Tools > Unpack Save….
- **Layered archives** (ADR 0143). Done (2026-12-01), names settled:
  pack format 3 with a role, build IDs, and the game's version; archives
  layered in the core, read without locks; a patch over its release,
  refused over another; DLC the game mounts, refused by an older game;
  releases kept in the project with Mark as Release; cumulative patches;
  DLC in Build Settings.
- **Mods** (ADR 0144). Built (2026-12-01), names settled. Step A
  (loading): opt-in per game, from the player data folder, in the
  player's order after what each needs; refused with a reason when they
  don't fit; archives layered and code joining the game's; scenes
  changed by code as they load. Step B (authoring) built
  (2026-12-01): Build Mod Kit (the game's code as compiled plugins, its
  assets cooked with a catalog); mod projects showing the game's assets
  read-only under Game: and running its code; Replace in Mod; Build Mod.
- **Store integration** (ADR 0145). Built (2026-12-01), names settled:
  a store-neutral API in core (achievements, stats, presence, overlay,
  on-screen keyboard, glyphs); Steam as an official plugin, through the
  developer's own Steamworks SDK, restarting through Steam in Shipping;
  native Steam Input from the input asset; cloud saves by Auto-Cloud.
  Tried by hand with app 480 on Linux.
- **Packages for both platforms** (ADR 0146). Built (2026-12-01), names
  settled: Build makes each platform's package, the other's on another
  machine (over the user's own SSH, or WSL) with the same Crucible build
  (a hash of the engine's sources), sending only what changed, built there
  without a GPU (`--no-gpu`). Tried: Walker's Windows package from Linux.
- **Adaptive sound timing** (ADR 0147). Built (2026-12-02), names settled:
  the schedule delay measured and kept at what sounds need (about 9 ms at
  144 fps, from a fixed 50), raised at once on a hitch, eased down
  slowly; `audio::now` for sounds that want the next block; a fixed delay
  as an override; the delay in the log at a run's end.
- **Frame timing on Windows** (ADR 0003's amendment). Built (2026-12-02):
  Slag 1.1.2's D3D12 frame wait waits for the display as Vulkan's does,
  so paced Mailbox runs one frame per refresh on both (16.67 ms at 60 Hz,
  was bursts); pacing stays on by default; late latching measured, then
  decided later.
- **Autosave and recovery** (ADR 0148). Built (2026-12-02), names settled:
  the open scene kept in Cache/Recovery before Play and after edits
  settle, never over its file; offered back when the project or scene
  opens; gone on Save, Don't Save, or a clean quit.
- **Multi-select** (ADR 0149). Built (2026-12-02), names settled:
  Ctrl and Shift in the Hierarchy, Ctrl+click and a box in the viewport,
  Select All; Delete, Duplicate, Cut, Copy, Paste on several; the handles
  about the selection's middle or the active one; the Inspector's shared
  components, "—" for values that differ, an edit to all; any number
  outlined.
- **Prefab editing** (ADR 0150). The scene's side built (2026-12-02):
  Create Prefab… (a save dialog, or rows dragged into Assets, a label
  naming where), Unpack Prefab;
  Apply to Prefab, Apply All, Apply All Overrides, to each level of
  nested prefabs; nested instances marked; Delete inside an instance
  saved as a removal, Restore Removed. Tried by hand by the owner;
  names settled (2026-12-02). The Prefab tab built (2026-12-02): Open
  Prefab or a `.crprefab` opened in its own tab, edited with the editor's
  panels through editor documents (ADR 0151), saved with Ctrl+S, the
  scene's instances following. Tried by hand by the owner; names settled
  (2026-12-03).
- **Renaming and deleting assets** (ADR 0071 amendment, 2026-12-02): a
  tile's or folder row's Rename (F2, in place, the sidecar and asset ID
  moving with the file) and Delete (at once, an undo step keeping the
  bytes); Create > Folder, named as it's made. Tried by hand by the owner;
  names settled (2026-12-02).
- **Reopening the last scene** (ADR 0152, the owner's addition of
  2026-12-03): each project's last scene kept in the editor's settings
  and reopened when the project is opened (at start, Open Project,
  Recent). Built (2026-12-03); tried by hand by the owner, names settled
  (2026-12-03).
- **New Project and the Plugins window** (ADR 0153, the owner's addition
  of 2026-12-03): File > New Project… with the official plugins as a
  checklist, written by name; File > Plugins… with the same checklist and
  the project's own plugins; a change reopens the project, a plugin in
  use turned off after asking, its components removed. Built
  (2026-12-03); tried by hand by the owner (New Tileset's Import… and
  dialog width fixed on the way, ADR 0112 amendment), names settled
  (2026-12-03).
- **3D physics as an official plugin** (the owner's addition of
  2026-12-03, after a survey of the core: 3D physics, 2D physics, and
  audio already sit behind services; 3D animation and the model importers
  would need hooks; the rest stays). Decided with the owner: everything
  moves (components, queries, Box3D, the 3D hitboxes, the editor's
  collider and query drawing), through general hooks the core gains (root
  motion, a world released, a viewport overlay for plugins, cooking for
  the model importer), reused by 2D physics next; the importer asks the
  plugin to cook; a project listing its plugins by name gets it added
  once. ADR 0027's swappable contract becomes "write a plugin". Steps:
  - **A. Keeping components nothing registers** (ADR 0154): kept on the
    entity in the editor, written back, a prefab instance's overrides
    too; a read-only card with Remove and Turn On. Built (2026-12-03);
    tried by hand by the owner, names settled (2026-12-08).
  - **B. A benchmark** (ADR 0155): `samples/PhysicsBench`, an authored
    arena whose code spawns bodies, chains, and characters from prefabs
    and asks queries each step; packaged Shipping, JIT and NativeAOT, run
    on a fixed clock, reporting each physics system's median, p95, and
    maximum per step, with a checksum the runtimes must agree on; small
    in every suite. The numbers before the move are in ADR 0155; after
    it, in step C's. Built (2026-12-08); tried by hand by the owner, names
    settled (2026-12-09).
  - **C. The move**, its names and details designed then. Decided
    already (2026-12-08): the character controller is a plugin of its
    own, using the physics plugin's (a game may bring its own controller
    on the same physics), split out within this step; 2D's the same when
    2D physics moves. Today it reaches into Box3D (its hidden kinematic
    body, `b3World_CastMover`, `CollideMover`, `SolvePlanes`, impulses on
    what it pushes). The physics plugin's public API gains what any
    controller needs: mover queries (a capsule cast and its contact
    planes, ignoring an entity) and impulses. The character's body is a
    kinematic `RigidBody` and a capsule `Collider` beside the controller,
    moved by the existing kinematic sync; the Collider is the only source
    of its size and layers, the controller keeping step height and the
    like; adding a controller adds the two; scenes from before are
    migrated on load; a Dynamic body beside one is a validation warning.
    The controller installs the root-motion hook. Designed (ADR 0156,
    2026-12-09): one ADR, three commits; the shared words stay in the
    core, the names are kept, Generate Collision is a general import
    extension. Built (2026-12-10): the core's general hooks, the Physics
    plugin, and the CharacterController plugin; benchmarked before and
    after (ADR 0156). Amended after the owner's try (2026-12-10, ADR 0157,
    built 2026-12-10): required components (`[RequiresComponents]`,
    `[HoldsField]`, `CRUCIBLE_HINT_REQUIRES` / `_HOLDS`; added with their
    requirer, not removable while it's there, the held field not
    editable), `[ShownWhen]` / `CRUCIBLE_HINT_SHOWN_WHEN` (RigidBody's
    mass and gravity scale only when Dynamic), card warnings
    (`editor.Inspector.AddWarning`), `SetUpRequired` replacing
    `AddCompanions`; the Collider split into BoxCollider, SphereCollider,
    CapsuleCollider (height including its ends), MeshCollider (static
    only), ConvexCollider, old ones upgraded on read; one collider per
    entity (a second kind warned), compound bodies from children later;
    2D colliders split when 2D moves; the controller stays three
    components; benchmark rerun before and after. Tried by hand by the
    owner; ADRs 0156's and 0157's names settled (2026-12-10).
- **2D physics as an official plugin** (after 3D's, findings "More of
  the core could be official plugins"). Decided with the owner
  (2026-12-10): as 3D's, two plugins, 2D physics and its character
  controller (requiring a Kinematic body and a capsule collider); Box2D,
  the components, queries, 2D hitboxes, the chain importer, and the
  editor's 2D drawing move; old scenes upgraded as they're read;
  `Collider2D` split per shape, a chain's collider naming its asset, and
  a plugin able to add a collider of its own made of loops: Tilemaps
  uses 2D physics and owns a `TilemapCollider2D`, requiring its
  `Tilemap`; Chains' editing (Edit Points, Create > Chain) folds into the
  2D physics plugin. Steps:
  - **A. A 2D benchmark** (ADR 0158): a second scene in
    samples/PhysicsBench, `Arena2D`: a tilemap layer's collision and a
    chain under bodies of every 2D shape, hinged chains, characters
    swinging hitboxes, and queries; the same sizes, report, and tests as
    3D's (`samples.physics-bench-2d-jit`, `-aot`, `-match`). Built
    (2026-12-10); tried by hand by the owner, names settled
    (2026-12-10).
  - **B. The move** (ADR 0159), designed after A (2026-12-10): one ADR,
    three commits. The Physics2D plugin (Box2D, the components, queries,
    2D hitboxes, the chain importer, Edit Points, the editor's 2D
    drawing); `Collider2D` split into `BoxCollider2D`,
    `CircleCollider2D`, `CapsuleCollider2D`, `PolygonCollider2D`,
    `ChainCollider2D`, old ones upgraded on read, and Tilemaps'
    `TilemapCollider2D` registered with Physics2D as a loop collider;
    the CharacterController2D plugin on Physics2D's mover calls, its body
    a Kinematic `RigidBody2D` and a `CapsuleCollider2D`. 2D characters
    now block each other as 3D's do, unless their layers and masks say
    otherwise (decided with the owner, 2026-12-10). Built (2026-12-10);
    benchmarked before and after (ADR 0159); tried by hand by the owner,
    names settled (2026-12-11).
- **Animation in the editor's scene** (ADR 0161, the review's order 3):
  the Inspector's preview strip under an Animator or SpriteAnimator plays
  the selected character in its level (its state machine, or one of its
  model's or sheet's clips in its place), paused and scrubbed, on a clock
  shared with the asset previews; nothing it does reaches the scene (no
  root motion, a sprite's frame shown only as the views draw), and it
  ends with the selection or Play. Built (2026-12-11).
- **An animator's pose and its source** (ADR 0162, after the owner's try
  of 0161): the Animator keeps the pose (skeleton, speed, root motion);
  a `ClipAnimationSource` or a `StateMachineAnimationSource` beside it says what plays, and
  2D has `ClipAnimationSource2D` and `StateMachineAnimationSource2D` beside SpriteAnimator.
  Both is warned about. The samples' scenes rewritten once, no upgrader
  (the owner's rule: test scenes don't shape the engine). Built
  (2026-12-11).
- **Animation state machines and sources** (ADR 0163, after the owner's
  try of 0162): the players are animation sources
  (`ClipAnimationSource`, `StateMachineAnimationSource`, and their 2D
  ones), state machines are animation state machines (`.cranimstates`,
  `.cranimmachine`), and the preview strip puts the clip choice
  above Play, the state and time before the slider, and "Inherit from"
  its source first. Built (2026-12-11).
- **Retiring the engine's scene upgraders** (ADR 0164, left by 0162):
  the two samples still in old forms rewritten, then the upgrades of
  ADRs 0138, 0156, 0157, and 0159 and their tests removed, with
  `CRUCIBLE_HINT_FORMERLY`. `Scene.AddComponentUpgrade` and
  `[FormerlyNamed]` on types stay for games and plugins, with tests of
  their own. Built (2026-12-11).
- **The animation state machine editor** (ADR 0165, the review's order 3):
  a `.cranimstates` opens in a tab of its own, a graph of its states and
  transitions with Parameters and Details beside it, its own undo, and
  Ctrl+S; the layout, and now the GUID, in its sidecar's new Editor
  section; Create > Animation State Machine. Built (2026-12-11). Its live
  view: the selected character previewed from the tab, its state and
  blending transition lit on the graph, its parameters shown and set in a
  Live section (`Animator.Playback`, `Animator.Parameter`). Built
  (2026-12-11).
- **Installing the editor** (ADR 0166, the owner's request while trying
  the editor): `cmake --install build/release` copies the editor, and what
  building every kind of package needs (the shipping build included), into
  a movable folder with a desktop entry or Start menu shortcut; started
  without a project, the editor is a small window like a dialog box,
  showing recent projects. Built (2026-12-12).

## After the review: the first game

The turn-based RPG's vertical slice. Whatever it needs that the engine
doesn't have becomes the last work before v1.0.

**Before it starts: Slag 2.0 and Metal** (the owner's note, 2026-12-08).
Slag is gaining a Metal 4 backend for 2.0 (Slag ADR 0074, on its `metal`
branch; macOS 26 on Apple silicon), not ready to integrate yet. Come
back to it before the vertical slice starts. It breaks things: at least
every shader is rewritten, reading resources through the slot accessors
in Slag's `slag.slang` (Slag ADRs 0073, 0074), with no entry point named
`main`, and built for Metal too. Much of the rest is expected to carry
over. Decide then what Crucible takes on with it (macOS as a target, its
platform layer and packages) and in what order.

**Also before it starts** (the owner, 2026-12-12): choosing the GPU and
backend, with a fallback to a software GPU when there's no hardware one
(docs/open-items.md). Built (2026-12-14, ADR 0172).

**Also before it starts: foliage** (ADR 0183, the owner, 2026-12-23): grass
and ground cover as an official plugin, over general hooks in the renderer.
Step 1, the forest benchmark (`samples/ForestBench`) with grass as
entities, built and measured (2026-12-23). Step 2, mesh batches in the core
(`crucible/MeshBatches.h`), built (2026-12-23). Step 3, materials that move
their vertices (`IVertexMaterial`) and `Wind`, built (2026-12-23). Step 4, the
plugin itself (`GroundCover`, `.crfoliage`, `.crdensity`),
built (2026-12-23): the forest at 8 tufts per square meter went from 18.9 to
2.4 ms a frame on the RTX 2070 Super. Step 5, the Paint Foliage brush and the
Foliage panel, built (2026-12-23). Step 6, the materials `FoliageToon` and
`FoliagePbr`, built (2026-12-23). Step 7, plants pushed aside (`Trampler`),
built (2026-12-23).

**Also: Project Settings** (ADR 0186, the owner, 2026-12-25): a window for the
project's input asset, UI theme, layers, and what plugins and games declare;
built (2026-12-25).

**Also: naming new assets before they're made** (ADR 0188), and lists of
materials with only those that work (ADR 0089, both the owner, 2026-12-26),
built (2026-12-26).

**After foliage: particles** (ADR 0185, the owner, 2026-12-23): an official
plugin over a hook in the renderer, simulated on the CPU, in seven steps.
Step 1, the benchmark (`samples/EffectsBench`) with particles as entities,
built and measured (2026-12-23). Step 2, particle batches in the renderer
(`crucible/ParticleBatches.h`), with `softEdge` and surfaces that add light,
built (2026-12-23). Step 3, the Particles plugin's runtime: `.crparticles`,
`ParticleEffect`, and `Effects.Play`, built (2026-12-24). Step 4, its
materials, `ParticleUnlit` and `ParticleToon`, built (2026-12-24). Step 5, the
editor: an effect's tab, and effects playing in the scene, built (2026-12-24).
Step 6, ribbons (`Ribbon`), built (2026-12-24). Step 7, 2D effects
(`.crparticles2d`, `ParticleEffect2D`), built (2026-12-25). 2D ribbons
(`Ribbon2D`), with animation windows on sprite clips, built (2026-12-26, ADR 0189).

**Before the review for bugs and speed: scenes to measure** (the owner,
2026-12-26): `samples/CrowdBench` (ADR 0192), built (2026-12-26);
`samples/SponzaBench` (ADR 0193), built (2026-12-26);
`samples/GlassBench` (ADR 0195), built (2026-12-26). Imports
moved off the frame's thread, with a progress window (ADR 0194), built
(2026-12-26). Pathfinding follows (`docs/open-items.md`).
