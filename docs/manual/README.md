# The Crucible manual

How Crucible works and how to use it: what each part is, how to use it
from the editor and from code, how it works inside, and why it's built
the way it is. Each chapter explains everything it relies on, so the
manual reads in order without needing the design records
(`docs/decisions/`) or the source; it names a record only for anyone who
wants the history.


## Foundations

1. [What Crucible is](overview.md): the layers, how a program starts,
   JIT and NativeAOT, hot reload, the frame, the data model, the binding
   generator.
2. [Entities and components](entities-and-components.md): entities,
   storage kinds, archetypes and chunks, field attributes, queries,
   command buffers, the hierarchy, change detection, C++ components.
3. [Systems and the frame](systems-and-the-frame.md): writing systems
   in C# and C++, ordering, the frame context, the fixed tick, services,
   the job system, replacing the loop.
4. [Scenes, prefabs, and saves](scenes-prefabs-and-saves.md):
   serialization and versioning, scene files, prefabs and overrides,
   save games.
5. [Assets](assets.md): asset IDs and sidecars, importers and the
   cache, references, asynchronous loading, cooking, patches and DLC,
   writing an importer.
6. [Game code](game-code.md): the project's code, building, hot reload,
   Play and Run Standalone, editor-only code, native modules, logging.

## Component reference

Every component the engine and the official plugins provide, with all of
its properties. The property tables are generated from the components
themselves (see below); the text around them is written by hand.

- [Scene](reference/scenes.md): EntityName, LocalTransform, Transform2D,
  Saved
- [Rendering](reference/rendering.md): MeshInstance, MaterialOverride,
  Camera, PostProcess, Sky, Wind, and the lights
- [Animation](reference/animation.md): Animator, its sources,
  BoneAttachment
- [Audio](reference/audio.md): AudioSource, AudioListener
- [Physics](reference/physics.md): RigidBody, the colliders, Joint,
  CharacterController, Hitbox
- [2D physics](reference/physics-2d.md): the same in 2D
- [2D rendering](reference/rendering-2d.md): Sprite, PixelCamera,
  SpriteAnimator, its sources, the 2D lights
- [Foliage](reference/foliage.md): GroundCover, Trampler
- [Particles](reference/particles.md): ParticleEffect, ParticleEffect2D, Ribbon, Ribbon2D, effects, and playing
  them from code
- [Tilemaps](reference/tilemaps.md): Tilemap, TilemapLayers,
  TilemapCollider2D

## Extending Crucible

7. [Plugins](plugins.md): why to make one, its layout and manifest,
   dependencies, building and loading, hooking into the editor, compiled
   plugins, the official plugins, a worked example.
8. [Editor extensions](editor-extensions.md): how extensions load and
   unload, panels, commands, changing the scene, undo, Inspector drawers,
   viewport tools, gizmos and overlays, workspaces, assets, dialogs.

## Subsystems

Rendering, animation, physics, audio, and 2D are explained in their
component reference pages above, each opening with how the subsystem
works as a whole. These chapters cover the rest:

9. [Input](input.md): actions and the input asset, reading actions,
   when input is read, rebinding, button prompts, Steam Input, raw
   events.
10. [UI](ui.md): the design, elements, layout, themes and styles, input
    and gamepad navigation, animation, custom drawing, UI in a game,
    binding values, layout files, and the layout editor.
11. [Materials, shaders, and the render pipeline](materials-and-rendering.md):
    shading models, a model's own materials, authored materials, writing
    material shaders and shading models, materials from code, the render
    steps and adding your own.
12. [Packaging and shipping](packaging-and-shipping.md): Build, JIT and
    NativeAOT, Shipping and Development, other platforms, the game's
    identity, releases, updates and DLC, stores and Steam.
13. [Mods](mods.md): what mods can do, taking them, how they load, a mod
    menu, mod kits and mod projects.
14. [Debugging and profiling](debugging-and-profiling.md): logging,
    errors, debug drawing, graphics validation, debuggers, reproducible
    runs, latency and audio timing, crash reports, the Profiler, and
    what's missing.

## The generated tables

Each component's table sits between two markers:

```
<!-- reference: Crucible.Physics.RigidBody -->
…
<!-- /reference -->
```

Don't edit between them by hand. After changing a component, rewrite
them with the editor, from the build folder:

```bash
ctest --preset debug -R manual.reference
```

fails when a table is out of date, a component has no table, or a
marker names something that isn't a component. To rewrite them, run the
test's command with `write-manual-reference` in place of
`check-manual-reference` (`ctest -R manual.reference -V -N` prints it).
The tables come from the same metadata the Inspector uses, read with
every official plugin loaded: each property's name, its name in the
Inspector, its type, the value a newly added component starts with, and
its range, tooltip, and when it's shown.
