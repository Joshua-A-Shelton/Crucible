# 0170 — Editing materials in the editor

**Status:** Accepted (2026-12-14), the owner's choices; names settled as
drafted (docs/naming.md). Option A1 of the options draft
(`docs/material-and-sprite-options.md`).

## Context

Authored materials (ADR 0052) are `.crmaterial` JSON files, and nothing in
the editor made or edited them: no Create entry, no Inspector rows. A
material was written by hand, its shader's and textures' GUIDs included,
and the only way to see a change was to save and wait for the import.

## Decision

Decided with the owner (2026-12-14):

1. **Hints in the shader as Slang attributes** (M1). `crucible.material`
   declares `[Color]`, `[Range(min, max)]`, `[Limits(min, max)]`,
   `[Tooltip]`, `[Header]`, `[Label]` and `[ShownWhen("field", "values")]`,
   mirroring the component hints so the Inspector draws parameters with
   the components' editors. Chosen over naming conventions (guesswork) and
   a sidecar file per shader (drifts from the shader).
2. **Live while dragging** (M2): the loaded material changes as a number
   is dragged, and the file is written when the drag ends, as one undo
   step. Every other edit writes the file at once, also one undo step.
3. **Both ways to create** (M3): the Assets panel's **Create > Material**
   lists the project's material types; a material shader's context menu
   has **Create Material** for its own.
4. **No sampler choice yet** (M4): textures keep sampling linear-repeat.
   Slag 2.0's `heapSampler` rewrite is the time to add one.
5. **Names** settled as drafted: the attribute names above,
   **Create > Material**, **Create Material**, `New Material.crmaterial`.

The file stays the material: the editor writes values **by name**, never
bytes or offsets, so a layout that differs between backends stays the
importer's concern (the options draft's first rule for Slag 2.0).

## How it works

- **Hints.** The shader compiler reads each material field's attributes
  through Slang's reflection and stores them, as a small JSON object, in
  the parameter's record (`MaterialParameter::hintsOffset`, `hintsLength`;
  the `.crshader` goes to version 2, so shaders reimport). A shader's own
  attributes are left alone. A hint that doesn't fit its parameter fails
  the import: `[Color]` on anything but a `float3` or `float4`; a range on
  anything but a number, or with its least not below its most; a
  `[ShownWhen]` naming no other parameter.
- **The Inspector.** Selecting a `.crmaterial` shows a `MaterialSection`
  (in place of import settings; a material has none): its settings
  (`Shader`, `Type`, `AlphaMode`, `AlphaCutoff` shown for `Mask`,
  `DoubleSided`), then a row per parameter, made from the shader's
  reflection (`AssetDatabase.MaterialTypesOf`) as a `SerializedField`:
  numbers, vectors, `float4x4`, fixed arrays, and a texture picker for a
  `TextureSlot`. A parameter the file leaves out shows the shader's
  default and is written only once changed; its Revert takes it out of the
  file again. Changing the shader or type keeps the values the new type
  has and names the dropped ones in the Log. The rows are made again when
  the shader's reflection changes (a field added, a hint changed).
- **Writing.** Edits go through `Shell.WriteExtensionFile` (an
  `AssetFileEdit` undo step); the import that follows reloads the
  material in place (ADR 0072).
- **Live edits.** The section acquires the material while it's shown. A
  drag reads the material's parameters as drawn (`materialParameters`,
  new and internal), with the texture slots the renderer filled in,
  writes the one parameter changed (`MaterialImporter.WriteValue`, as the
  import would), and sets them back. Textures change only through the
  import.
- **Creating.** `Shell.CreateMaterial` writes the shader and type alone
  (with `$guid`), so every parameter starts at the shader's default; the
  Assets panel shows it with its name open, as Create > Scene does.

## Consequences

- Materials are made and tuned without hand-written JSON or GUIDs, and
  numbers can be tuned against the scene as they're dragged.
- A material shader's author shapes its rows, as a component's does.
- Outlines on authored materials (`"Outline"`, ADR 0055) still need the
  file: the Inspector leaves them as they are.
- The engine's own `DefaultToon` and `DefaultPbr` aren't assets, so
  Create > Material can't make materials of them; a project wanting them
  copies their source into its own shader.

## As built (2026-12-14)

- `shaders/crucible/material.slang`: the attributes.
- `ShaderCompiler.cpp`: `describeHints`; `MaterialFile.h`'s fields;
  `shaderFileVersion` 2, `ShaderImporter` `KindVersion` and `Version` 2.
- `Materials.cpp`, `RenderAssets.h`: `materialParameters`.
- `AssetDatabase.MaterialTypesOf`; `MaterialImporter.WriteValue` internal.
- Editor: `MaterialSection.cs` (`InspectorPanel.Material`),
  `Shell.Materials.cs` (`MaterialTypeChoices`, `CreateMaterial`,
  `MaterialCreateMenu`, `AddCreateMaterialItem`),
  `AssetsPanel.NewMaterial`.
- Tests: `ShaderCompilerTests` (hints read, a shader's own attribute left
  out, misfit hints refused); `MaterialChecks` (`launcher.jit.materials`:
  both Create menus, the new file and its undo step, the rows and their
  hints, defaults, an edit and its undo, a texture, a live drag keeping
  the texture and written once, Revert, a type changed, a material
  without a shader).
