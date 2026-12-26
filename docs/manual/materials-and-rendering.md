# 11. Materials, shaders, and the render pipeline

The rendering reference (reference/rendering.md) covers the components
you place: meshes, cameras, lights, the sky. This chapter covers how
surfaces get their look (materials and the shaders behind them), how to
write your own, and how the frame is drawn, step by step, so a game or
plugin can add steps of its own.

## 11.1 Materials and shaders

A **material shader** is Slang code that says what a surface computes: its
colour, normal, roughness, and so on, from its parameters and textures.
A **material** is one set of values for one of those shaders: "red
brick", "mossy brick". Many materials share one shader.

Shaders are written as **surface functions**: a material fills in a
`SurfaceData`, and the engine supplies everything else (vertex
processing, skinning, the lighting loop, shadows, and the shading
model). So a material shader is short, and can't get lighting wrong.

**Shading models** are separate again: how a surface responds to light.
Crucible has two, and games can add their own (§11.4):

| Model | Looks |
|---|---|
| `ToonShading` (the default) | Light in a few flat **bands** (2 by default) with softened edges; shadowed areas **tinted** (toward a shadow colour, not black); a **rim light** on lit edges. Shadows band like faces turned away from the light. The target art style's look |
| `PbrShading` | Physically based, metallic-roughness as glTF defines it (GGX, Smith visibility, Schlick Fresnel, Lambert diffuse). For realistic surfaces. Ambient light is diffuse only, until image-based lighting exists |

**Why Slang, and why these interfaces?** Slang compiles one source to
both GPU bytecodes Crucible needs (DXIL for D3D12, SPIR-V for Vulkan),
and its interfaces and generics let the engine's lighting loop be written
once against `IShadingModel` and then **specialized** for each model at
compile time: no runtime branching on the model, no copy of the loop per
model. **Shaders are compiled at import**, never by a shipped game:
every variant a material needs exists before the game runs, and pipelines
are created while loading, on background jobs, never mid-frame.

**Variants are few on purpose.** A separate compiled variant exists only
where the GPU needs one: different pipeline state (opaque, alpha-tested,
blended; one- or two-sided), static or skinned vertices, the shading
model, or the pass (depth only, shadow, the main pass). Everything else is
material data read in the shader.

**Bindless parameters.** Every material's parameters sit in one big GPU
buffer; each draw passes the material's index, and textures are
**descriptor slot numbers** inside the parameters. So the renderer never
binds per-material resources, and switching materials between draws
costs nothing.

## 11.2 A model's own materials

Importing a model makes a material for each of its **slots** (the
materials the modelling tool assigned), filled from the file's material:
base colour, metallic, roughness, normal, occlusion and emissive maps,
with glTF's meaning. These **generated materials** use the engine's
`DefaultToon` or `DefaultPbr` shader, chosen by the model's import
setting **Shading** (toon by default), and live inside the model's
`.crmesh`, not as separate files.

The model's import settings also hold its **outline** (width in pixels,
colour, and how much the surface colour tints it), drawn as an inverted
hull: a slightly larger copy of the mesh drawn inside out behind it,
which reads as a clean ink line, thinning with distance past 10 m.

To give a slot a material of your own, set it in the model's import
settings' **Materials** list, by slot. A slot left empty keeps its
generated material. To swap one entity's material at run time, use a
`MaterialOverride` component.

## 11.3 Authored materials

**Making one.** In the Assets panel, **Create > Material** lists every
material type the project's shaders declare, as "Brick (Bricks.slang)";
right-clicking a material shader offers **Create Material** for its own
types. Either asks for a name first, then makes a `.crmaterial` naming the
shader and type, with every parameter at the shader's default.

**Editing one.** Selecting a material shows it in the Inspector:
- first its own settings: the shader and type, the alpha mode (with the
  cutoff for `Mask`), whether it's double-sided, and, for a type that
  moves its vertices, how far it moves them;
- then a row for each of its type's parameters, in the shader's order:
  numbers, vectors, colours, and a texture picker for each `TextureSlot`,
  drawn as component fields are, with the hints the shader gives (§11.4).

A parameter the file doesn't set shows the shader's default. Once it's
changed, its name is marked, and **Revert** in its right-click menu takes
it back to the default. Each edit saves the file as one undo step, and
the material reimports. While a number is dragged, the material changes
in the scene as it moves, and the file is saved (and the thumbnail
redrawn) when the drag ends. Changing the shader or type keeps the values the new type has;
the Log names the ones dropped.

The file is plain JSON, so it can also be written by hand:

```json
{
  "$guid": "4b7f2c11-…",
  "Shader": "8e3d9a02-…",
  "Type": "Brick",
  "AlphaMode": "Opaque",
  "DoubleSided": false,
  "AlphaCutoff": 0.5,
  "Values": { "roughness": 0.8, "tint": [1, 0.55, 0.4, 1], "mortarWidth": 0.06 },
  "Textures": { "albedo": "c1a0f6e4-…" }
}
```

- `Shader` is the material shader's asset, and `Type` which of its
  materials (one `.slang` file can define several).
- `AlphaMode`: `Opaque`; `Mask` (alpha-tested against `AlphaCutoff`:
  foliage, fences); or `Blend` (drawn in the transparent pass, sorted back
  to front: glass, smoke).
- `MaxOffset` is only for a type that moves its vertices (§11.4): the
  furthest it moves one, in meters, 0.5 if left out. On other types it's
  an error.
- `Values` and `Textures` set parameters **by name**; parameters left out
  keep the shader's defaults.

The importer lays the values out exactly as the shader reads them, using
the shader's own reflection, so a material can never disagree with its
shader's layout. A material depends on its shader: changing the shader
reimports its materials.

## 11.4 Writing a material shader

A material shader is a `.slang` file in `Assets/`. Each struct in it that
implements `IMaterial` is a material type; its fields are its
parameters, and its field initializers their defaults. A parameter is a
32-bit number (`float`, `int`, `uint`), a `bool` (a checkbox in the
Inspector, `true` or `false` in the file, a `bool` in C#), a float vector, a `float4x4`, or a `TextureSlot`. It can't be an array:
Slang's Metal output can't load one yet (ADR 0181), so use a parameter
for each element.

**Editing it in the editor.** In the Assets panel, **Create > Shader**
asks for a name, then makes a `.slang` in the folder: one material type
named after the file ("Lake Water" gives `LakeWater`), with a `[Color]`
tint and the PBR shading model, ready to change. It opens in its tab.
Double-click a shader to open it in a tab of its own, **Edit Shader**.
A shader's file can be called anything; the material types in it are
what materials list, and their names must differ from every other
shader's (each becomes a C# struct). The text is highlighted: keywords, types (yours, the library's,
and the built-in ones), functions, members, numbers, strings, comments,
and `#` lines each have their colour. A pause in typing compiles it in
the background, as importing it would: the first error's line is marked
in red and the error is in the toolbar (or a warning, if there's no
error), with all of them in the toolbar's tooltip. Ctrl+S saves it,
which imports it again. Ctrl+Z and Ctrl+Y undo and redo.

A list of what fits opens as you type, narrowed as you go: after a `.`,
the members of what's before it (`input.` lists `SurfaceInput`'s
fields, `tint.` a vector's components); after `import `, the modules
there are; after `[` before a declaration, the attributes; and once a
word is two letters long, the names it could be (keywords, built-in
types and functions, your file's names, and the public names of the
modules you import), but not while you name something new. Ctrl+Space
asks for the list anywhere. Up and Down choose, Enter or Tab writes the
choice, Escape closes the list. The list knows names by where they were
declared, not by what Slang infers: a `let` or `var` has no members to
list.

A small square sits before each `float3(…)` or `float4(…)` of plain
numbers from 0 to 1, showing it as a colour. The numbers are linear, as
shaders work in; the square shows them as the screen would. Clicking it
opens the colour picker, which writes the colour back as linear numbers
as you pick (a `float4`'s fourth number is its alpha); one undo takes
the whole pick back. A vector that isn't a colour, like
`float3(0, 0, 1)`, gets a square too; leave it be.

**Hints for the Inspector.** Attributes on a parameter, declared by
`crucible.material`, shape its row, as the same hints do on components:

| Attribute | Does |
|---|---|
| `[Color]` | A `float3` or `float4` shown as a colour (RGB or RGBA) |
| `[Range(min, max)]` | A number shown with a slider; values outside can still be typed |
| `[Limits(min, max)]` | A number kept within the bounds, without a slider |
| `[Tooltip("...")]` | Help shown in the status bar when the pointer is over the row |
| `[Header("...")]` | A heading above the row, starting a group |
| `[Label("...")]` | The name shown, in place of the field's own |
| `[ShownWhen("field", "values")]` | The row shown only while another parameter is one of the comma-separated values |

A hint that doesn't fit its parameter (`[Color]` on a `float`, a range
whose least isn't below its most, a `[ShownWhen]` naming no other
parameter) fails the shader's import, saying which.

```slang
import crucible.material;

// Bricks: a tinted texture with procedural mortar lines, toon-shaded.
public struct Brick : IMaterial
{
    [Color] public float4 tint = float4(1, 1, 1, 1);
    [Range(0, 1)] public float roughness = 0.8;
    [Header("Mortar")] [Range(0, 0.5)] [Tooltip("As a share of a brick")] public float mortarWidth = 0.05;
    [Color] public float3 mortarColor = float3(0.35, 0.33, 0.3);
    public TextureSlot albedo;                       // a texture: its descriptor slot

    public typealias Shading = ToonShading;

    public SurfaceData surface(SurfaceInput input)
    {
        SurfaceData s = SurfaceData.defaults(input);
        float4 colour = tint * albedo.sample(input.uv0, float4(1, 1, 1, 1));
        float2 cell = frac(input.uv0 * float2(4, 8));
        bool mortar = any(cell < mortarWidth);
        s.albedo = mortar ? mortarColor : colour.rgb;
        s.roughness = roughness;
        s.alpha = colour.a;
        return s;
    }

    public ToonData shading(SurfaceInput input)
    {
        ToonData d = ToonData.defaults();
        d.bands = 3;
        return d;
    }
}
```

What a material gets, in `SurfaceInput`:

| Field | Is |
|---|---|
| `position` | World position |
| `normal`, `tangent` | The interpolated vertex normal, and tangent (bitangent sign in w); `toWorld(n)` maps a normal-map normal to world space |
| `uv0`, `uv1` | Two UV sets |
| `color` | The vertex colour, linear |
| `view` | Toward the camera, normalized |
| `screenPosition` | Pixel coordinates and depth |
| `time` | Seconds since the renderer started (animated materials) |
| `entity` | The instance's entity index (per-instance variation) |
| `particle` | What a particle is, when it's one of those; zero for a mesh (below) |

And what it fills, in `SurfaceData`: `albedo`, `normal` (world space),
`roughness`, `metallic`, `emissive`, `alpha`, `occlusion`, `additive`. These are the
same for every shading model, so a material can switch models by
changing its `Shading` alone. A `TextureSlot`'s `sample(uv, fallback)`
samples its texture, or returns the fallback when none is set.

**What the import makes:** the shader compiles for every variant its
materials need, and each material type gets a generated C# struct of its
parameters, in `Code/Generated/Materials/<Type>.g.cs` (namespace
`Crucible.Materials`, laid out at the shader's offsets, with the shader's
defaults as `Defaults`), so code can set them (§11.5). Modules it imports from `Assets/` are dependencies. An
`import` is looked for beside the shader, then in its `Assets/`, then in
the `Assets/` of each plugin the project uses (`import Foliage;` finds that
plugin's `Foliage.slang`), then in Crucible's library. A compile
error fails the import, with Slang's message on the asset. **Saving the
shader** in the editor recompiles it and swaps the pipelines in place:
materials and models using it update without reloading.

### Materials that move their vertices

A material type that also implements `IVertexMaterial` can move the mesh
it's on: leaves in the wind, a flag, waves. It adds one function,
`offset`, which returns how far to move a vertex from where it rests, in
world space, in meters:

```slang
public struct Leaves : IMaterial, IVertexMaterial
{
    [Color] public float4 color = float4(0.2, 0.4, 0.1, 1);
    [Tooltip("Meters it leans, at 1 m up, per m/s of wind")] public float bend = 0.01;
    public typealias Shading = ToonShading;

    public float3 offset(VertexInput input)
    {
        // Rocks about where the wind pushes it, each plant in its own time.
        float rock = 1 + 0.3 * sin(input.time * 2 + input.random.x * 6.283);
        float height = max(input.height, 0);
        return input.wind * bend * height * height * rock;
    }

    public SurfaceData surface(SurfaceInput input)
    {
        SurfaceData s = SurfaceData.defaults(input);
        s.albedo = color.rgb;
        return s;
    }

    public ToonData shading(SurfaceInput input) { return ToonData.defaults(); }
}
```

What it gets, in `VertexInput`:

| Field | Is |
|---|---|
| `position` | The vertex's world position, at rest |
| `origin` | Its instance's world position |
| `height` | How far the vertex is above the origin, along the instance's up, in meters |
| `normal` | The vertex normal, in world space |
| `tangent` | Along `uv0`'s x, and the bitangent's sign in `w`; zero if the mesh has none |
| `ground` | The way the ground faces under a mesh batch's instance (a plant's); an entity's own up |
| `uv0`, `uv1`, `color` | The vertex's UVs and colour. Painting how much a vertex may move into its colour is a common trick |
| `random` | Two numbers from 0 to 1, each instance's own and the same every frame, so neighbours don't move in step |
| `data` | Four numbers from the plugin drawing the instance, if it's drawn by a mesh batch; zero for entities. A plugin with more to say adds them to the frame, and its shader reads them with `batchData(index)` |
| `time` | The game's time in seconds: it stops while the game is paused. In the editor's Viewport and previews, the clock's |
| `wind` | The wind at the origin, gusts included, in meters per second (the `Wind` component; zero without one) |

`windAt(position)` gives the wind anywhere else. Use it for things wide
enough that one end should feel a gust before the other.

**Every pass moves the surface the same way.** A mesh is drawn several
times in a frame: its depth first, into each shadow map, its outline, its
colour, and in the editor for picking. If one of them disagreed about
where a vertex is, the surface would vanish behind its own depth, or stand
beside its shadow. So a type with an `offset` gets vertex shaders of its
own that all call it. Other types keep the shared ones and cost nothing
more.

**Say how far it moves.** The renderer skips what's outside the view by
its bounds, and it can't know what a shader does to them. `MaxOffset` in
the `.crmaterial` widens them. Too small, and things pop out of sight at
the screen's edge; much too large, and more is drawn than needed. Keep
`offset` within it: clamp what grows with the wind's speed.

Worth knowing:

- **Two materials on one model** (a trunk and its leaves) come apart
  unless they move alike. Use one type for both, with the same numbers for
  the shared part.
- **Lamps' shadows stay still.** Point and spot lights' shadow maps are
  kept until something in them moves, so they're drawn with the time and
  the wind at zero, and with `view.cameraPosition` at the light. The sun's shadows move.
- **Normals stay the mesh's own,** and for small sways it doesn't show. A
  type can add `public override float3 normal(VertexInput input)`, returning
  the vertex's normal in world space, normalized: a wave's slope, a flag's
  fold. It's given the vertex at rest, as `offset` is.
- **Textures** can be sampled in `offset`, but only at a level you give
  (`SampleLevel`): a vertex has no neighbouring pixels to choose one by.
- **Physics doesn't see it.** Colliders stay where they are.

The forest benchmark's trees (`samples/ForestBench`,
`Assets/Materials/Sway.slang`) are a complete example.

### Blended materials: adding light, and soft edges

A material whose `.crmaterial` says `"AlphaMode": "Blend"` is drawn over
what's behind it, by its `alpha`. Two things are for these alone.

**`additive`** says how the surface's colour meets what's behind it. At 0,
the default, it covers it, as glass and smoke do: half of one and half of
the other at an alpha of 0.5. At 1 it's added to it, as light is: fire,
sparks, a hologram. What was behind stays as bright as it was, so an added
black is invisible and nothing added can darken. In between, it does some
of each. `alpha` scales both, so fading works the same way.

Added light has one more advantage: the order it's drawn in doesn't matter,
since 1 + 2 is 2 + 1. Covering depends on what's in front.

**`softEdge(input, distance)`** fades a surface where it meets something
solid. A flat puff of smoke standing in the ground ends in a hard, straight
line there, which gives away that it's flat. `softEdge` compares how far
away the surface is with how far away the solid thing behind it is, at that
pixel. It returns 0 where they touch, 1 where the solid thing is `distance`
meters or more farther along, and what's between in between. Multiply
`alpha` by it:

```slang
s.alpha = color.a * shape.sample(input.uv0, float4(1, 1, 1, 1)).a * softEdge(input, 0.5);
```

It reads the depth of everything opaque, which is finished before anything
blended is drawn, so other blended surfaces don't fade it. In a material
that isn't blended, it's 1. It also works for a force field that should
glow where it cuts the ground: `1 - softEdge(input, 0.3)` is that line.

### Materials for particles

Particles are quads drawn by a plugin through the renderer's particle
batches (`crucible/ParticleBatches.h`): thousands of them in one draw, with
no entity for each. The official Particles plugin is one that does. It has
two material types ready, ParticleUnlit and ParticleToon (*Particles
components*). A blended material type of your own can be drawn with them if
it says so, by naming `IParticleMaterial` beside `IMaterial`. There's nothing
in it to implement:

```slang
public struct Ember : IMaterial, IParticleMaterial
{
    [Color] public float4 color = float4(1, 0.4, 0.1, 1);
    public float brightness = 3;
    public TextureSlot shape;
    public typealias Shading = ToonShading;

    public SurfaceData surface(SurfaceInput input)
    {
        SurfaceData s = SurfaceData.defaults(input);
        const float4 own = color * input.color;             // the particle's colour
        const float cooling = 1 - input.particle.age;       // white hot, then dull
        s.albedo = float3(0, 0, 0);                         // no light falls on it
        s.emissive = own.rgb * brightness * cooling;
        s.alpha = own.a * shape.sample(input.uv0, float4(1, 1, 1, 1)).a;
        s.additive = 1;
        return s;
    }

    public ToonData shading(SurfaceInput input) { return ToonData.defaults(); }
}
```

Its `surface` gets everything a mesh's does, and finds the particle there:

| In `SurfaceInput` | Is, for a particle |
|---|---|
| `color` | The particle's own colour and opacity. Multiply by it, or its effect can't tint or fade it |
| `uv0` | Across the particle's flipbook frame, so sampling a texture there draws that frame |
| `uv1` | Across the next frame |
| `particle.frameBlend` | How far it is from the one to the other, 0 to 1: `lerp` two samples by it for a smooth flipbook |
| `particle.age` | 0 when it's born, 1 when it dies; along a ribbon, 0 at its entity and 1 at the tail |
| `particle.random` | A number from 0 to 1 of its own, the same all its life |
| `particle.across` | Where the pixel is on the particle, -1 to 1 from left to right and bottom to top, turned with it |
| `normal` | Toward the camera; for one lying flat, its upper side, or its lower one from below |
| `entity` | 0: a particle isn't an entity |

The same material on a mesh works too, with `particle` all zero. Particles
are lit and shadowed by whatever shading model the material names. They cast
no shadows.

A batch is sorted among the other blended surfaces **as one thing**: all of
it is in front of a window or all of it is behind. A material that isn't
blended, or whose type doesn't name `IParticleMaterial`, isn't drawn, and
the log says so once.

What particles cost is mostly **how many times over they cover the
screen**. Each layer runs `surface` and the lighting again for every pixel
under it, so a few puffs of smoke close to the camera can cost more than
thousands of sparks far away. Fewer and larger isn't cheaper; fewer and
denser is.

### A shading model of your own

A shading model implements `IShadingModel`: its own inputs (`Data`, which
the material fills), its running state across lights (`Accumulator`),
and four hooks the engine's lighting loop calls, in order:

```slang
public struct HalftoneShading : IShadingModel
{
    public struct Data { public float dotScale; }
    public struct Accumulator { public float3 albedo; public float3 normal; public float light; public float3 ambient; public float dotScale; }

    public static Accumulator begin(SurfaceData s, Data d, SurfaceInput input)
    {
        Accumulator a;
        a.albedo = s.albedo; a.normal = s.normal; a.light = 0; a.ambient = 0; a.dotScale = d.dotScale;
        return a;
    }

    // Once per light reaching the pixel: its direction, colour (attenuation
    // applied), and shadow (0 shadowed to 1 lit).
    public static void light(inout Accumulator a, LightSample light)
    {
        a.light += saturate(dot(a.normal, light.direction)) * light.shadow * dot(light.color, float3(0.3, 0.6, 0.1));
    }

    public static void ambient(inout Accumulator a, AmbientSample ambient) { a.ambient = ambient.color; }

    // Everything at once: what needs every light together goes here.
    public static float4 finish(Accumulator a, SurfaceData s, Data d, SurfaceInput input)
    {
        float2 cell = frac(input.screenPosition.xy / a.dotScale) - 0.5;
        float lit = length(cell) < sqrt(saturate(a.light)) * 0.7 ? 1 : 0;
        return float4(a.albedo * (lit + a.ambient), s.alpha);
    }
}
```

The lighting loop never shows a model its internals (clusters, shadow
maps): it hands over one light at a time. Effects needing every light
together (quantizing the total, a dominant light) go in `finish`.

## 11.5 Materials from code

```csharp
using Crucible.Materials;   // the generated structs
using Crucible.Render;

MaterialHandle brick = RenderAssets.AcquireMaterial(brickMaterial);   // loads it, counted
Brick values = Brick.Defaults;                                        // the shader's field initializers
values.Tint = new Vector4(1, 0.2f, 0.2f, 1);                          // fields are PascalCased
RenderAssets.SetMaterial(brick, values);
RenderAssets.ReleaseMaterial(brick);
```

`SetMaterial` replaces the material's parameters for every instance using
it (frames already submitted keep the old values) and throws if the
struct is for another type. For one entity's look, give it a
`MaterialOverride` naming a different material instead. `RenderAssets`
also acquires meshes and textures by hand (`AcquireMesh`,
`AcquireTexture`), counted the same way, for code that draws them
itself.

## 11.6 Sprite materials

A sprite material changes how a sprite, or a tilemap layer, is drawn:
a flash when it's hit, an outline, a dissolve, water, swaying grass. It's
an authored material (§11.3) whose shader declares sprite materials
instead of 3D ones, and it's made, edited and previewed the same way. Its
thumbnail shows it on the editor's own test sprite.

**Using one.** A `Sprite` (or a `Tilemap` layer) has two fields for it:
- `Material`: the sprite material; none draws the sprite as before. The
  list has only sprite materials.
- `MaterialData`: a `Vector4` that the material reads per sprite, such
  as how far a flash has gone or how much has dissolved. It's a
  component field, so it can be animated or set from code without
  touching the material, which every sprite using it shares.

```csharp
ref Sprite sprite = ref world.Get<Sprite>(enemy);
sprite.Material = flash;                  // the SpriteEffects plugin's Flash.crmaterial
sprite.MaterialData = new Vector4(1, 0, 0, 0);   // full flash; ease x back to 0
```

**Ready-made ones.** The official plugin **SpriteEffects** holds three,
each with its material file, to use as they are or copy:

| Material | Parameters | `MaterialData.x` |
|---|---|---|
| `Flash` (`SpriteFlash`) | Flash Color | how far toward it, 0 to 1; shows in the dark |
| `Outline` (`SpriteOutline`) | Outline Color, Width (texels) | unused |
| `Dissolve` (`SpriteDissolve`) | Edge Color, Edge Width | how much has gone, 0 to 1 |

New projects use it. An older project turns it on in File > Plugins…
(official plugins a project lists don't change by themselves, §7.7). An
outline is drawn in the picture's clear texels, so give the picture a
clear border at least as wide as the outline.

**Blend mode.** A sprite material has a **Blend Mode** in place of a 3D
material's alpha mode and sides (`"BlendMode"` in the file):
- `Alpha` covers what's behind it by its alpha, as every sprite does.
- `Additive` adds its colour to what's behind it, for glows, fire and
  magic.
- `Multiply` multiplies what's behind it by its colour, for shadows and
  darkening (white leaves it unchanged).

Through a pixel camera, sprites in front of the 3D are drawn into an
image of their own before it's laid over the scene. So there, a
`Multiply` sprite darkens only the sprites drawn before it, not the 3D
behind them.

**Writing one.** A sprite material shader imports `crucible.sprite`, and
each struct implementing `ISpriteMaterial` is a material type. Its fields
are its parameters, with the same hints as a 3D material's (§11.4).

```slang
import crucible.sprite;

public struct Shimmer : ISpriteMaterial
{
    [Color] public float4 glint = float4(1, 1, 0.7, 1);
    [Range(0, 4)] public float speed = 1;

    // Required: the pixel's colour, straight (not premultiplied) alpha.
    public float4 color(SpriteInput input)
    {
        float4 texel = input.sampleSprite(input.uv) * input.tint;
        float wave = saturate(sin(input.time * speed + input.worldPosition.x) * 4 - 3);
        return float4(lerp(texel.rgb, glint.rgb, wave * glint.a), texel.a);
    }

    // Optional: move this corner, in the sprite's own meters (wind, wobble).
    public override float2 offset(SpriteInput input)
    {
        return float2(sin(input.time * 2) * 0.05 * (1 - input.uv.y), 0);
    }

    // Optional: take the 2D light yourself; the default is color * light.
    public override float4 shade(SpriteInput input, float4 color, float3 light)
    {
        return float4(color.rgb * max(light, 0.5), color.a);   // never darker than half
    }
}
```

`offset` and `shade` have default bodies, so a material that replaces one
marks it `override`. `shade` is called only for lit sprites, so `Unlit`
sprites and unlit sorting layers still opt out. The light is a colour
only, with no direction, so nothing can depend on where a light is.
What `SpriteInput` gives:

| Field | What it is |
|---|---|
| `uv` | Within the sprite's region: (0, 0) its top-left, (1, 1) its bottom-right, as the picture shows (flips included) |
| `atlasUv` | The same point in the whole texture |
| `texelSize` | One of the texture's pixels, in `uv` |
| `tint` | The sprite's tint |
| `worldPosition` | In meters |
| `screenPosition` | In the target's pixels, or a pixel camera's virtual pixels; 0 in `offset` |
| `time` | Seconds |
| `entity` | The entity's index plus 1 |
| `data` | The sprite's `MaterialData` |
| `sampleSprite(uv)` | The sprite's own texture at `uv`, point-sampled, untinted; clear outside the region |

A shader file holds 3D materials or sprite materials, not both, since
each kind is drawn differently. Moving a sprite with `offset` doesn't
move what's picked or how it sorts: those use the quad where it was.

**Batching.** Sprites still draw in sorted order. A draw ends where the
material type or blend mode changes between neighbours, but not where
only parameters or `MaterialData` differ. A scene of mostly plain
sprites draws as it did.

## 11.7 The render pipeline

A frame is drawn by a **render schedule**: named steps in order, edited
by name the way frame phases are (chapter 3). The default steps:

| Step | Does |
|---|---|
| `Skinning` | Deforms skinned meshes by their poses, once, for every pass that draws them |
| `Clear` | Clears the targets |
| `DepthPrepass` | Draws opaque depth first, so the main pass shades each pixel once |
| `LightClustering` | Lists the lights touching each cluster of the view (compute) |
| `Shadows` | Draws the sun's cascades and the shadow atlas's changed tiles |
| `Opaque` | Opaque and alpha-tested surfaces, lit |
| `Outlines` | Inverted-hull outlines |
| `Sky` | The sky, wherever nothing was drawn |
| `Transparent` | Blended surfaces and particles, sorted back to front |
| `Bloom` | Blurs what's past the threshold |
| `Tonemap` | Exposure, bloom, white balance, the tonemapper, grading; writes the final image |
| `DebugLines` | Debug lines over the finished image |

After `Tonemap`, 2D sprites and UI draw (their colours aren't
tonemapped), and in the editor, `Grid`, `Pick`,
`SelectionOutline`, and `Overdraw`.

**Adding a step.** A step is a C# class implementing `IRenderStep`:
`Prepare()` creates its pipelines (when it joins, or the renderer
restarts), `AddPasses(context)` adds its passes each frame, and
`Release()` destroys what it made. Steps share textures and buffers
through a **blackboard** of named keys (`BlackboardKey`; plugins register
their own names): a step reads what earlier steps published
(`context.Texture(BlackboardKey.SceneColor)`, `SceneDepth`, the lights)
and publishes its own. Each pass declares what it reads and writes, and
the render graph places barriers and ordering from that, so steps never
synchronize by hand.

```csharp
RenderSchedule.Default.InsertAfter("Tonemap", "Vignette", new VignetteStep());
RenderSchedule.Default.Replace("Outlines", "InkOutlines", new InkOutlineStep());
RenderSchedule.Default.Remove("Bloom");
```

Steps a game adds run on the GPU in the same frame as the engine's, with
the same per-frame upload buffer (`context.Upload<T>(count)`) and
transient textures (`CreateTexture`), and the native renderer calls them
through one trampoline, so it never holds a pointer into game code that
hot reload could unload.

**A step's shaders** read textures, buffers, and samplers by their slot
in the device's heaps (the number a pass's `Use(resource, usage)`
returns, passed in through push constants) through Slag's accessors,
which every shader can import:

```slang
import slag;

Texture2D<float4> scene = heapResource<Texture2D<float4>>(constants.scene);
SamplerState linear = heapSampler<SamplerState>(constants.sampler);
RWStructuredBuffer<uint> counts = heapResource<RWStructuredBuffer<uint>>(constants.counts);
float4 texel = heapResource<Texture2D<float4>>(nonUniform(slot)).Sample(linear, uv); // a slot that varies per pixel
```

On Direct3D 12 and Vulkan these compile to the same code as indexing
`ResourceDescriptorHeap` and `SamplerDescriptorHeap` directly; Metal has
no such arrays, so a shader that indexes them won't build for macOS (ADR
0181). The engine's own shaders all use the accessors.
