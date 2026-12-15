# 0171 — Sprite materials

**Status:** Accepted (2026-12-14), the owner's choices; names settled as
drafted (docs/naming.md). Option B2 of the options draft
(`docs/material-and-sprite-options.md`), built on ADR 0170's editing.

## Context

Sprites (ADRs 0104, 0106) drew one way: the texture times the tint, lit by
the 2D light (ADR 0113). A hit flash, an outline, a dissolve, water or
swaying grass needed engine changes. 3D models already had authored
materials (ADR 0052) and, since ADR 0170, editing them in the editor.

## Decision

Decided with the owner (2026-12-14):

1. **Sprite material shaders** (B2). A shader file's structs implementing
   `ISpriteMaterial` (module `crucible.sprite`) are sprite material types,
   authored, edited, created and thumbnailed as 3D ones are. A type
   writes `float4 color(SpriteInput)`; the rest has defaults.
2. **Per-sprite data** (B-D1 a): `Sprite.materialData`, a `float4` the
   material reads as `input.data`, so a flash's amount or a dissolve's
   progress is a component field, animated or set without touching the
   material every sprite shares.
3. **A vertex hook** (B-D2 a): `float2 offset(SpriteInput)` moves a
   corner in the sprite's local meters. Picking and sorting still use the
   unmoved quad.
4. **Blend modes** (B-D3 b): `Alpha`, `Additive`, `Multiply`, the
   `.crmaterial` key `BlendMode` (C++/C# `SpriteBlendMode`), in place of a
   3D material's `AlphaMode`, `AlphaCutoff`, `DoubleSided` and `Outline`.
5. **Tilemap layers too** (B-D4 b): `Tilemap.material` and
   `Tilemap.materialData`, for every tile of the layer.
6. **The material may take the light** (B-D5 b): an optional
   `float4 shade(SpriteInput, float4 color, float3 light)`, by default
   `color * min(light, 2)` as before, called only for lit sprites.
7. **Ready materials in an official plugin**, `SpriteEffects`: its
   `SpriteEffects.slang` (`SpriteFlash`, `SpriteOutline`,
   `SpriteDissolve`) and `Flash`, `Outline` and `Dissolve.crmaterial`.
   The first official plugin of assets alone: CMake's
   `crucible_add_official_assets` copies its manifest and `Assets/` into
   the editor's `Plugins/`.
8. **Thumbnails** draw the editor's own test sprite, `Editor:Sprite.png`.
9. TextureSlot, the hints and the samplers moved from `crucible.material`
   into `crucible.parameters`, which both kinds import (each kind's module
   declares its own push constants, so neither can import the other).

## How it maps

Nothing backend-specific: both kinds are Slang compiled to DXIL and
SPIR-V (and Metal, under Slag 2.0) by the same compiler.

- **Entry points.** Each sprite type `T` compiles to `T_spriteVertex`,
  `T_spritePixel` and `T_spritePick`, generic instantiations of
  `crucible.sprite`'s mains, so nothing dispatches at runtime. The engine's
  own look is `DefaultSprite`, built the same way.
- **Kinds.** The `.crshader` records each type's `MaterialKind` (`Mesh`,
  `Sprite`). A file holding both is refused: the two modules' push
  constants clash. Default interface bodies need `override` where a type
  replaces them (`public override float2 offset(...)`), checked on HLSL,
  SPIR-V and Metal.
- **Data.** Parameters live in the material buffer (a `ByteAddressBuffer`
  at its fixed slot), as 3D materials' do; `SpriteInstance` (112 bytes)
  carries the byte offset and `materialData`. `SpriteConstants` (112
  bytes) gains the buffer's slot and the frame's time.
- **Blending.** `Alpha` is SrcAlpha/InvSrcAlpha (alpha One/InvSrcAlpha into
  a pixel camera's images, premultiplied for its composite); `Additive`
  SrcAlpha/One; `Multiply` Zero/SrcColor, the shader writing
  `lerp(1, rgb, a)` so clear texels leave the target alone.
- **Draws.** Still one instanced draw per run in sorted order, split where
  the pipelines, blend mode or behind-the-3D state change; parameters and
  `materialData` never split one. Materials are cached by asset ID and
  expire as textures do.
- **Formats.** `shaderFileVersion` 3, `materialFileVersion` 3 (adding
  `MaterialInfo.blendMode` and `MaterialTypeInfo.kind`), `meshFileVersion`
  5, since a model embeds `MaterialInfo`.
- **Warnings.** The compiler silences Slang's E41012 ("profile implicitly
  upgraded"): heap texture calls in sprite shaders raise it, the upgrade
  happens anyway, and authors can't act on it.

## Consequences

- Through a pixel camera, sprites in front of the 3D are drawn into an
  image of their own before it's composited, so `Multiply` there darkens
  only sprites drawn before it in that image, not the 3D.
- The light is a colour, with no direction: no normal-mapped sprites.
- `offset` doesn't move picking or sorting.
- A shader file holds one kind; a project needing both writes two.
- Bumping three file versions reimports every shader, material and model
  once.

## As built (2026-12-14)

Renderer: `Materials.cpp` (sprite pipelines, `spriteMaterialDraw`,
`spriteBlend`), `Sprites.cpp` (the material cache, draws per run),
`TilemapDrawing.cpp`. Compiler: `ShaderCompiler.cpp`. Editor:
`MaterialSection` (BlendMode for sprite types; retyping drops the other
kind's keys), `Thumbnails.TestSprite`, `Shell.IsSpriteMaterial`. Tests:
`SpriteTests.cpp` (data, offset, blend modes, light, tilemaps, and the
SpriteEffects materials, on every backend), `ShaderCompilerTests.cpp`,
`MaterialImporterTests.cs`, and `MaterialChecks` in the editor.
