# Review findings

What the engine review (milestones, "After editor extensions: an engine
review") decided to change, system by system, with the owner. Changes are
made after the walk-through, or between systems when the owner says so,
each as its own step.

## Order

Decided with the owner (2026-11-25). The editor's look pass comes first
(milestones); findings that fit it may be pulled in there. Then the
owner's additions of 2026-11-26 (milestones: roll-forward, tilemaps, the
Hierarchy's menu, official plugins, icons) before these.

1. **What players and shipping depend on:** an input layer (Steam Input
   builds on it); save games (cloud saves build on them); layered archives
   (patches and DLC, then mods' design on the same layering); store
   integration (Steamworks as a plugin, its SDK's license needing the
   owner's approval); packages for both platforms.
2. **Feel:** the 50 ms sound delay; frame timing on Windows (D3D12 against
   Vulkan), with late latching.
3. **The editor for building levels:** the owner's additions of
   2026-12-03 first (the last scene reopened; New Project and a Plugins
   window), then autosave and recovery;
   multi-select; prefab editing (made and applied from the scene, nested
   overrides); keeping components nothing registers; animation in the
   editor's scene, then the state machine graph editor; joint motors,
   springs, and breaking.
4. **Before v1:** the UI's (descendant selectors, layout assets, data
   binding, composition tests); the renderer's revisits; physics while
   editing, ragdolls; file watching's timing.
5. **Before the first game:** music streaming; the Deck's Mesa; crash
   reporting; the asset info API.
6. **After v1, or come back to:** the 2D path's; CJK text; the core's.

## Findings

Status "Noted" is a finding to come back to; "Open item" is one since
copied to `docs/open-items.md` (2026-12-14), where it's tracked.

| System | Finding | Decision | Status |
|---|---|---|---|
| Core | Running a world outside the loop (a preview's) is hand work: animation steps, missing world transforms, the world's version. A way to run chosen systems on a world with its own clock. | Come back to (owner, 2026-11-25) | Open item |
| Core | `World.UpdateWorldTransforms` updates existing world transforms but doesn't add missing ones, as the propagation system does. | Come back to (owner, 2026-11-25) | Open item |
| Core | The editor doesn't show the schedule (phases, systems, order, timing) that ADR 0013 says it would, with gameplay and other systems running at different times. | Come back to (owner, 2026-11-25) | Open item |
| Core | Per-process state (component registration, registries) is a likely cause of two engine tests that fail once in a while in parallel runs. | Come back to (owner, 2026-11-25) | Noted |
| Core | Systems run one at a time; revisit if a game's frame is CPU-bound on the main thread. | Come back to (owner, 2026-11-25) | Open item |
| Platform | Games have no input layer above raw events: no actions bound to keys and buttons, no rebinding, no stick dead zones or smoothing. | Come back to (owner, 2026-11-25); first of the findings' order | Built (ADR 0141): actions in sets, rebinding, dead zones; no smoothing (it adds latency) |
| Platform | D3D12 and Vulkan frame timing differ on Windows: under Mailbox, D3D12's latency waitable doesn't hold frames to the refresh (frames in bursts), and whether pacing stays on under Mailbox is undecided. | Come back to, a priority (owner, 2026-11-25) | Built (Slag 1.1.2, ADR 0003's amendment): D3D12 waits for the display as Vulkan does; pacing stays on |
| Platform | Typed text and keys are separate streams; only the UI library joins them, so a game not using it would redo that. | Come back to (owner, 2026-11-25) | Open item |
| Assets and scenes | A scene silently loses components nothing registers (a plugin removed): left out on load with a warning, gone on save. Keep them as JSON until something registers them. | Address (owner, 2026-11-25); moved first as step A of moving 3D physics (2026-12-03): kept on the entity in the editor only, a read-only card, prefab overrides too | Built (ADR 0154) |
| Assets and scenes | Editor code can't ask an asset about itself (a clip's length, a mesh's bounds, a texture's size): an asset info API. | Address (owner, 2026-11-25) | Built (ADR 0182) |
| Assets and scenes | Save games aren't built (ADR 0021 sketched them): versioned, loading across game updates; decide before there are saves to keep working. | Address, a priority (owner, 2026-11-25) | Built (ADR 0142) |
| Assets and scenes | Prefab overrides apply only at the outermost level of nested prefabs. | Address (owner, 2026-11-25) | Built (ADR 0150): nested instances marked, Apply offering each level, outermost first |
| Assets and scenes | File watching is timing-sensitive (watchers wait for quiet; one settled late on Windows during a package run). | Address (owner, 2026-11-25) | Open item |
| Mods | Not built: no loading of mod code into JIT games (ADR 0001, 0100), and one asset source at a time, so no archive layered over Game.crpak. Proposed: a mod is a plugin built against a shipped game (Build Mod: its code against Game.dll, its assets cooked into its own archive, a manifest naming the game's version); loaded from Mods/ with its archive layered over the game's (its IDs win: replace or add); data-only mods in AOT games too; authored in a mod project with the game read-only. Open: load order and conflicts, scene patches, the game's API stability, mod shaders. | Design (owner, 2026-11-25) | Built (ADR 0144) |
| Renderer | One camera, one image: no rendering to a texture a game can use (portraits, minimaps, mirrors), no split screen. | Revisit (owner, 2026-11-25) | Open item |
| Renderer | Limits are silent: lights past 64 in a cluster dropped, a full shadow atlas leaves a light unshadowed, visible lights kept in entity order; none reported. | Revisit (owner, 2026-11-25) | Noted |
| Renderer | Material gaps: no per-instance overrides, samplers fixed to linear repeat, no shader hot reload, material type names in one C# namespace. | Revisit (owner, 2026-11-25) | Noted |
| Renderer | Outlines are only hulls; edge-detected outlines and painted line maps were set aside. | Revisit (owner, 2026-11-25) | Noted |
| Renderer | Late latching is ready but not built (ADR 0050); revisit with the D3D12 timing priority. | Revisit (owner, 2026-11-25) | Noted |
| UI | No descendant selectors: icons can't follow their button's hover, tooltip text needed its own class, disabled play buttons dim by opacity. | Revisit before v1 (owner, 2026-11-25); pulled into the editor's look | Built (ADR 0129) |
| UI | Layouts are code only: designers can restyle a HUD or menu but not arrange it; a layout asset, then an editor for it. | Revisit before v1 (owner, 2026-11-25) | Built (ADR 0167) |
| UI | No data binding: controls are filled and read by hand; a light binding (a property path, an observable value). | Revisit before v1 (owner, 2026-11-25) | Built (ADR 0167) |
| UI | Latin text only: CJK (font fallback, larger glyph caches) for Japanese titles, names, or a localized release. | Revisit after v1 (owner, 2026-11-25) | Noted |
| UI | Composition bugs found late (a menu in a scroll view, a list in a dialog); tests cover controls alone, not combined. | Revisit before v1 (owner, 2026-11-25) | Built (ADR 0063's amendment of 2026-12-23): 16 combinations tested, the bugs they found fixed |
| Animation and audio | Every sound is 50 ms late (the fixed schedule delay): a shorter delay for sounds triggered by input, or a measured, adaptive one. | Address, a high priority (owner, 2026-11-25) | Built (ADR 0147) |
| Animation and audio | State machines are hand-edited JSON; the graph editor (planned for the action RPG) as a workspace: every game will need it. | Address soon (owner, 2026-11-25); decided (2026-12-11): a core workspace with its own undo, the layout and GUID in the sidecar, then a live view | Built, with its live view (ADR 0165) |
| Animation and audio | No animation in the editor's scene: characters hold their first pose while editing; preview a clip on a scene's character with a preview's clock. | Address (owner, 2026-11-25); decided (2026-12-11): the selected entity, from the Inspector, skeletons and sprites, its state machine or a chosen clip, on a clock shared with the asset previews (the core finding left open) | Built (ADR 0161) |
| Animation and audio | Music is loaded whole into memory; stream it from disk. | Address before the first game (owner, 2026-11-25) | Noted |
| Physics | No physics while editing (the world isn't stepped, queries find nothing): a simulate mode, physics only, for level building. | Address at some point (owner, 2026-11-25) | Open item |
| Physics | Joints have no motors, springs, or breaking (both libraries support them). | Address sooner rather than later (owner, 2026-11-25) | Done (ADR 0169) |
| Physics | No ragdoll workflow: bodies per bone, joints between them, blending from animation, all by hand. | Address at some point (owner, 2026-11-25) | Open item |
| 2D | Sorting layers are edited in the project file by hand: no editor UI for adding, ordering, or y-sorting them; `Behind3D` untried by hand. | Address after v1, not critical (owner, 2026-11-25) | Open item |
| 2D | No importing levels from Tiled or LDtk. | Address after v1, not critical (owner, 2026-11-25) | Noted |
| 2D | Tilemap features waiting for a game: auto-tiling, animated tiles, 90° turns per cell, chunk culling, a trigger layer. | Address after v1, not critical (owner, 2026-11-25) | Noted |
| 2D | 2D lighting has no shadows, normal maps, or lights limited to layers. | Address after v1, not critical (owner, 2026-11-25) | Noted |
| 2D | The Sprite Sheet Editor needs Select and Draw tools; 2D sprite tooling could become an official plugin. | Address after v1, not critical (owner, 2026-11-25) | Noted |
| Editor | A native crash in Play (in the editor's process) loses unsaved scene edits: no autosave or recovery. | Address (owner, 2026-11-25) | Built (ADR 0148) |
| Editor | One entity selected at a time: no multi-select for moving, deleting, duplicating, or editing fields across several. | Address (owner, 2026-11-25) | Built (ADR 0149) |
| Editor | Prefabs can't be made or changed from the scene: no "make a prefab", "apply overrides", or editing a prefab on its own. | Address (owner, 2026-11-25) | Built (ADR 0150, 0151): the scene's side, then the Prefab tab |
| Editor | Restarting the editor reopens the project but not its scene: it always starts empty. | Address (owner, 2026-12-03): the last scene remembered per project in the editor's settings (editor.json), yours alone | Built (ADR 0152) |
| Editor | No New Project command (only New Mod Project), and a project's official plugins are chosen by editing its file. | Address (owner, 2026-12-03): File > New Project… with a checklist of the official plugins, the same checklist in a Plugins window for an open project (with its own plugins); unticking one in use asks, then strips its components from scenes and prefabs | Built (ADR 0153) |
| Core | More of the core could be official plugins (2D, 3D physics, audio, animation, …). | Investigate, then discuss (owner, 2026-12-03): a deeper look at what moves and how, not a checkbox per system. Discussed (2026-12-03): 3D physics first, everything moving (components, queries, Box3D, 3D hitboxes, the editor's drawing) through general hooks; steps A (ADR 0154), B (a packaged benchmark, ADR 0155, built), C (the move: ADR 0156, built: the Physics and CharacterController plugins; amended by ADR 0157: required components, colliders per shape). 2D next, decided (2026-12-10) as 3D's, Tilemaps using it with its own collider, Chains folded in: A (a 2D benchmark, ADR 0158, built), B (the move: ADR 0159, built: the Physics2D and CharacterController2D plugins, colliders per shape, Tilemaps' TilemapCollider2D) | Built: 3D and 2D physics (audio, animation, and the rest not yet looked at) |
| Shipping | Steam Deck untested; Slag needs RADV from Mesa 26.2 (`VK_EXT_descriptor_heap`), and whether SteamOS ships it isn't known. | Worth addressing (owner, 2026-11-25) | Noted |
| Shipping | Packages build only for the editor's own platform: cross-building, or a documented second-machine or CI step. | Address next after store integration and patches (owner, 2026-11-25) | Built (ADR 0146) |
| Shipping | No crash reporting: no crash handler, minidump, or note in the log. | Worth addressing (owner, 2026-11-25) | Built (ADR 0178) |
| Shipping | No store integration (Steamworks: achievements, cloud saves, overlay, Steam Input, on-screen keyboard); touches platform, save games, input. | Most important (owner, 2026-11-25) | Built (ADR 0145) |
| Shipping | One archive per game: no layering, patches, or DLC; shares layering with mods. | Most important (owner, 2026-11-25) | Built (ADR 0143) |
