# Options: material editing and sprite materials

Draft for the owner (2026-12-14). Decided and built: A1 with M1–M4 (ADR
0170) and B2 with B-D1 to B-D5 (ADR 0171), names settled there; M5 for
now (open items, before v1). A2 and A3 are still open.
Once the rest is decided, it becomes ADRs and this file is deleted.

## Where things stand

**Materials (ADR 0052).**
- A `.crmaterial` is JSON: the shader's asset ID, the material type,
  `AlphaMode`, `DoubleSided`, `AlphaCutoff`, and `Values` and `Textures`
  by parameter name.
- The importer lays the values out from the shader's reflection: the
  `.crshader`'s material types, each parameter's name, offset, kind
  (`Float`, `Int`, `Uint`, `Texture`), rows, columns and array length, and
  the defaults.
- The editor has no Create > Material entry and no Inspector for a
  material's values, so a material is written by hand, GUIDs included.
  Thumbnails already draw a material on a sphere.

**Sprites (ADRs 0104, 0106, 0113).**
- `Sprite` has a texture, region, pivot, tint, flips and `Unlit`.
- The engine has one sprite shader (`sprite.slang`). Every sprite is an
  instance in one buffer, sorted on the CPU, and drawn in instanced draws.
  Each sprite reads its own texture from the heap, so textures never split
  a draw.
- The engine also owns lighting (the 2D light buffer), picking (alpha
  under 0.5 is clear), and the pixel camera.
- There's no way to change how a sprite is drawn.

## What Slag 2.0 changes (ADRs 0073, 0074)

Slag 2.0 adds a Metal 4 backend, and its shaders change with it:

1. **Slot accessors replace direct heap indexing.** Shaders read
   resources through `heapResource<T>(slot)` and `heapSampler<T>(slot)`
   from `slag.slang`, never `ResourceDescriptorHeap[...]` or
   `SamplerDescriptorHeap[...]`. Every Crucible shader (`material.slang`,
   `sprite.slang`, and the rest) indexes the heaps directly today, so all
   of them get rewritten.
2. **A third bytecode:** metallibs, wrapped in `.slagmetal`, built with
   Apple's `metal` compiler, so only on a Mac.
3. **No entry point named `main`.**
4. **Layouts can differ on Metal.**
   - In constant buffers, a `float3` takes 16 bytes on Metal, so the
     fields after it move.
   - Slang's Metal output can't `Load<T>` a `bool` or an array from a
     byte address buffer (shader-slang/slang#14157, plus an array case
     not yet reported).
   - Checked with Slang 2026.18.2 (2026-12-14), emitting HLSL, GLSL and
     Metal on Linux: materials are loaded with `ByteAddressBuffer.Load<M>`,
     which Slang lowers to one load per scalar at offsets of its own, and
     these are **the same on all three targets.** A `float3` is 12 bytes
     with the next field straight after it, on Metal too. So the
     constant-buffer difference doesn't reach materials.
   - **Arrays are the exception:** on Metal, Slang loads a whole array
     with one `as_type<array<...>>` cast, which Apple's compiler rejects.
     Material parameters may be arrays today (the importer tests use
     `float weights[3]`). `bool` would fail the same way, but materials
     already refuse it.
   - Apple's compiler wasn't run; that needs a Mac.

Crucible doesn't target macOS in v1 (CLAUDE.md §2). But moving to Slag 2.0
means the rewrite in point 1 regardless, and the layout question
decides whether materials made now still work on Metal later. So both
features below should follow three rules, whichever options are chosen:

- **User shaders never name a heap.** Material code samples through
  Crucible's helpers (`TextureSlot`, `sampleTexture`), as it does already.
  The rewrite then stays inside `shaders/crucible/` and no game's shader
  changes. Sprite materials must keep to the same rule.
- **Files store values by name, never bytes or offsets.** `.crmaterial`
  already does. The editor must keep it that way, so a layout that differs
  per backend is the importer's concern alone.
- **Parameters are limited to types that load the same everywhere,**
  which today means everything but arrays (decision M5 below).

---

## Part A: editing materials in the editor

### A1. The Inspector edits a material (built: ADR 0170, 2026-12-14)

- **Create > Material** asks for a shader and, if the shader has more than
  one, a material type. It writes a `.crmaterial` holding only those, with
  every parameter at the shader's default, and names it, as Create > Scene
  does.
- **Selecting a material** shows its fields in the Inspector:
  - the shader and type;
  - `AlphaMode`, `DoubleSided`, and `AlphaCutoff` (shown only for
    `Mask`);
  - then one row per parameter from the shader's reflection: numbers and
    vectors as fields, textures as asset pickers, and a reset to the
    shader's default per row.
- **Values the file leaves out show the default** and stay unwritten until
  changed, so changing a default in the shader still reaches them.
- **While a value is dragged, the material changes live:** the editor
  calls `SetMaterial`-equivalent code with the edited bytes, with no
  reimport, and the file is written when the edit ends (one undo step).
  The reimport that follows confirms it.
- **Changing the shader or type** keeps the values whose names still
  exist and lists the dropped ones in the Log.

**Cost:** moderate. The Inspector already draws import settings from
`SerializedField` lists, so the work is turning reflected parameters into
such a list, plus Create > Material and the live path.

### A2. A material workspace (later, on top of A1)

A tab, like the UI layout and state machine workspaces, with a large
preview:
- a sphere, cube, plane, or a chosen model;
- a light to turn, toon or PBR;
- the Inspector rows beside it.

It's worth having once people author many materials. A1's thumbnail and
the scene view cover the first game.

### A3. Material variants (later)

A material based on another, overriding some values ("mossy brick" from
"brick"), with changes to the base flowing through. Useful at scale.
Not needed for A1, and its file format can be added without breaking
A1's.

### Left out

A node-graph editor stays after v1 (open items).

### Decisions for A

- **M1. Inspector hints in shaders.** The Inspector needs to know that a
  `float4` is a colour, that roughness runs 0 to 1, and what a field
  means:
  - **(a) Slang attributes (recommended):** Slang allows user-defined
    attributes, and reflection reports them. For example,
    `[Color] public float4 tint;`, `[Range(0, 1)] public float roughness;`,
    `[Tooltip("...")]`, `[Header("Mortar")]`, `[ShownWhen(...)]`. They
    mirror the component hints, so the Inspector reuses its drawers.
    `crucible.material` declares them.
  - **(b) Conventions:** names ending in `color` or `colour` are colours,
    and there are no ranges. This needs no syntax, but it's guesswork.
  - **(c) A sidecar file per shader:** this keeps the shader clean, but two
    files drift apart.
- **M2. Live edits:** (a) live while dragging, saved at the end of the
  edit (recommended); or (b) only on save and reimport, which is simpler
  but laggy.
- **M3. Where Create > Material starts:** (a) asks for the shader
  (recommended); (b) creates from a selected shader asset, via the
  shader's context menu. Both can exist.
- **M4. Samplers.** Today every material samples linear-repeat (open
  item). Slag 2.0's `heapSampler` is a natural point to let a texture
  parameter choose. It could be (a) left for now (recommended), or (b) a
  per-texture choice from a short fixed list (linear or point, repeat or
  clamp) in A1.
- **M5. Array parameters, which Slang can't load on Metal.** *Decided
  for now (owner, 2026-12-14): kept, the array case not reported yet;
  must be decided before v1 (open items).* Every other
  parameter type lays out the same on D3D12, Vulkan and Metal (checked;
  see "What Slag 2.0 changes").
  - **(a) Refuse arrays in material parameters for now:** the importer
    says to use separate fields or `float4`s. They can come back when
    Slang fixes the cast. Shipped materials can't use them, so nothing
    breaks later. A material needing many values can read them from a
    texture.
  - **(b) Keep arrays, and work around them when porting to Slag 2.0:**
    the importer would generate a per-type load function that reads
    arrays element by element, in place of `Load<M>`. Nothing is lost
    now, but the port gets harder, and the workaround is code Slang may
    make unneeded.
  - **(c) Keep arrays and decide at the port:** the same as (b) without
    committing. Any material written meanwhile with an array might need
    changing then.

---

## Part B: sprite materials

What games ask of sprites: a flash on hit, outlines, dissolves, palette
swaps, scrolling UVs (water, conveyor belts), wobble (wind, jelly),
additive glow (fire, magic). Reading the scene behind the sprite
(distortion, heat haze) needs a copy of the scene colour and is out of
scope here.

### B1. Built-in effects as Sprite fields

Add a few fields to `Sprite`, drawn by the one sprite shader: a flash
colour and amount, an outline width and colour, and a blend mode (alpha,
additive).
- **For:** no shader writing; nothing splits a draw; the cheapest to
  build.
- **Against:** a fixed menu. A dissolve, palette swap or wobble needs
  engine work each time, and `Sprite` grows with every effect.

### B2. Sprite material shaders as surface functions (recommended)

The same shape as 3D materials:
- **The shader:** a sprite material is a Slang struct implementing
  `ISpriteMaterial` (placeholder). Its fields are parameters, as
  `IMaterial`'s are. It has one required function,
  `float4 color(SpriteInput input)`, and one optional function,
  `float2 offset(SpriteInput input)`, which moves corners in local meters
  for wobble.
- **The input:** `SpriteInput` gives the UV within the region, the full
  texture's UV, the sprite's own texture
  (`sampleSprite(uv)` samples it point-clamped as today), the tint, world
  and screen position, time, the entity, and a per-instance value (B-D1).
- **What the engine keeps:** sorting, 2D lighting (applied after
  `color`, unless `Unlit`), picking (from `color`'s alpha), and the pixel
  camera. A material can't break them, as a 3D material can't break
  lighting.
- **Files and code:** a `.crmaterial` whose shader is a sprite material,
  so the same importer, generated C# structs, `SetMaterial`, thumbnails,
  and Part A's editing apply. `Sprite` gains a `Material` field (none
  means the default look, unchanged).
- **Engine-supplied materials:** flash, outline and dissolve, as ready
  assets and as examples to copy.
- **Batching:** draws still go in sorted order. A draw splits only where
  the material type (the pipeline) changes between neighbours. Different
  values of the same type don't split it, since parameters are bindless,
  as in 3D. A scene mostly on the default material draws as today.
- **For:** open-ended, consistent with 3D, and no engine work per effect.
- **Against:** more work than B1, and best after A1, since sprite
  materials are otherwise hand-written JSON too.

### B3. Whole custom sprite shaders

Users write the vertex and pixel shaders themselves. Rejected:
- they'd redo lighting, picking and the pixel camera;
- every one would break with Slag 2.0's heap rewrite, against the first
  rule above.

### B4. B2, plus a flash on every sprite

The same as B2, but the default sprite shader also gets a flash colour
and amount as `Sprite` fields, the one effect nearly every action game
needs per enemy. This is only worth it if B-D1 is answered (c).

### Decisions for B

**Decided (owner, 2026-12-14):** B2; B-D1 (a), a per-instance `float4`;
B-D2 (a), the vertex hook included; B-D3 (b), alpha, additive and
multiply; B-D4 (b), tilemap layers name a sprite material too; B-D5 (b),
the material may take the light itself. Names settled as drafted:
`ISpriteMaterial`, `SpriteInput`, `color`, `offset`, `sampleSprite`,
`input.data`, `Sprite.material`, `Sprite.materialData`, the
`.crmaterial` key `BlendMode` (`Alpha`, `Additive`, `Multiply`), and the
engine's `SpriteFlash`, `SpriteOutline` and `SpriteDissolve`.

**Then (owner, 2026-12-14):**
- The light: an optional `float4 shade(SpriteInput, float4 color, float3
  light)`, by default today's `color * min(light, 2)`, called only for
  lit sprites. The light buffer is colour only, so nothing depends on a
  light's direction.
- Tilemaps: `Tilemap` gains `material` and `materialData`, as `Sprite`
  does, for every tile of its layer; `SpriteRun` carries them.
- The engine's materials ship in an official plugin, `SpriteEffects`
  (`SpriteEffects.slang`; `Flash`, `Outline`, `Dissolve.crmaterial`).
- Thumbnails draw the editor's own test sprite, `Editor:Sprite.png`.
- Names settled: `shade`, `SpriteInput`'s `uv`, `atlasUv`, `tint`,
  `worldPosition`, `screenPosition`, `time`, `entity`, `data`, and the
  module `crucible.sprite`.

- **B-D1. Per-instance values.** A material is shared: `SetMaterial`
  changes every sprite using it, so flashing one enemy needs something
  per sprite.
  - **(a) A per-instance `float4` (recommended):** `Sprite` gains one
    `float4` (placeholder `MaterialData`) that the material reads as
    `input.data`. A flash amount, dissolve progress, or palette row is
    then set per entity, animatable like any field, and costs 16 bytes an
    instance.
  - **(b) `MaterialOverride` to another material:** this works, but it
    needs a material per state and doesn't animate.
  - **(c) None, plus B4's built-in flash.**
- **B-D2. The vertex hook (`offset`):** (a) include it (recommended),
  since wobble and wind are common and it's cheap; (b) leave it out.
- **B-D3. Blend modes:**
  - (a) alpha and additive (recommended);
  - (b) also multiply;
  - (c) alpha only.

  Additive matters for glows. A material sets it, as 3D's `AlphaMode`
  does.
- **B-D4. Tilemaps:** (a) not now (recommended): tilemaps draw through
  their own path, and a layer-wide material can follow when a game needs
  water tiles; (b) let a tilemap layer name a sprite material too.
- **B-D5. Lighting:** (a) the engine applies 2D light after `color`, and
  `Unlit` still opts out (recommended); (b) the material may take the
  light itself (`input.light`) for custom lit looks, such as a rim on
  sprites.

---

## Suggested order

1. **M5 first,** since it's the one choice Slag 2.0 can make expensive
   later.
2. **A1,** with M1 to M4.
3. **B2,** with B-D1 to B-D5, on A1's editing.
4. **Port to Slag 2.0** when Crucible takes it: only `shaders/crucible/`
   and the importer's formats change, and no game's materials do.
5. **A2 and A3** when material counts grow.
