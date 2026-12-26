# Foliage components

The **Foliage** official plugin's components: grass, flowers, and other
small plants over the ground. A project turns the plugin on in **File >
Plugins…**, or with `"Official": ["Foliage"]` in its `.crproject`.

## How foliage works

A field holds hundreds of thousands of plants. As entities, each would be
culled and uploaded every frame, though it never moves and nothing refers
to it. So the plugin's plants **aren't entities**. The ground is one entity
with a `GroundCover`, which names **what grows** (a `.crfoliage`) and,
optionally, **where** (a `.crdensity`), and the plugin does the rest:

- The ground is cut into **tiles** 8 m square. Those near a camera have
  their plants placed on background threads, nearest first, and are
  uploaded to the GPU once. Drawing them again costs a draw call a tile and
  layer, whatever they hold.
- **Placing is repeatable.** Every spot a plant could stand is worked out
  from the layer's name and the place on the ground, so the same files give
  the same field on every machine, and a denser field keeps the plants a
  thinner one had. Renaming a layer moves its plants; reordering layers
  doesn't.
- **Distance thins them out.** All of a layer's plants are drawn to a third
  of its `ViewDistance`, then fewer and fewer, none at the end. A plant
  about to go shrinks into the ground first, so none pops.
- **Plants belong to the ground.** They follow its slope, and are placed
  again when its entity moves, which is far too slow to do every frame:
  don't grow grass on a moving ship. Where the mesh has surfaces above one
  another, the topmost gets the plants, so make a bridge its own object.

Plants are only seen: nothing collides with them, and a script can't look
one up. Trees, and anything a player touches, stay entities. Clicking a
plant in the editor selects its ground.

Plants receive every light and shadow, and cast shadows from the sun if
their layer says so. They never cast them from point and spot lights.
Their materials must be opaque or alpha-tested, not blended, and can move
their vertices to sway in the wind (chapter 5); a mesh batch's instances
have random numbers of their own, so they don't sway in step.

## What grows: `.crfoliage`

A JSON file of layers, edited in the Foliage panel (below) or by hand. Only
`Model` is needed; the rest are shown at their defaults, and a mistake is an import error
naming the layer.

```json
{
    "Layers": [
        {
            "Name": "Grass",
            "Model": "the model's ID",
            "Material": null,
            "Density": 4,
            "MinScale": 0.8,
            "MaxScale": 1.2,
            "MaxSlope": 45,
            "FollowSlope": false,
            "ColorA": [1, 1, 1],
            "ColorB": [1, 1, 1],
            "ViewDistance": 60,
            "CastShadows": false,
            "Clumps": { "Size": 2, "Height": 0, "Color": 0, "Turn": 0, "Lean": 0 }
        }
    ]
}
```

| Key | What it is |
|---|---|
| `Name` | Unique in the file: a density map finds its layers by it |
| `Model` | The model's asset ID (in its `.crmeta`); its first mesh is drawn |
| `Material` | A material's ID, in place of the model's own |
| `Density` | Plants per square meter where the ground is fully grown |
| `MinScale`, `MaxScale` | Each plant's size is somewhere between |
| `MaxSlope` | In degrees from level: steeper ground is bare |
| `FollowSlope` | Stand square to the ground, rather than upright |
| `ColorA`, `ColorB` | Red, green, blue, 0 to 1: each plant multiplies its color by one between the two |
| `ViewDistance` | In meters, how far the layer is drawn |
| `CastShadows` | Into the sun's shadows. It costs another draw a tile in each cascade |
| `Clumps` | How plants act together, below |

**Clumps.** Real grass grows in patches. With `Clumps`, points are
scattered `Size` meters apart and each plant belongs to the nearest.
`Height`, `Color`, and `Turn`, from 0 to 1, are how much of a plant's
size, color, and turn it shares with its clump instead of having its own;
`Lean` is how far a clump leans over together, to about 30 degrees at 1.

**The model.** Make it a **tuft of several blades**, not one blade: a tenth
of the plants for the same look. In its import settings, set `LodMethod` to
`Thin`. The usual levels of detail (`Simplify`) are made for closed
surfaces, and wear blades away until the field looks bald. `Thin` looks at
the separate pieces a mesh is made of, keeps half of them each level, and
widens those to cover what the others did.

## Materials for plants

The plugin has two material types, **FoliageToon** and **FoliagePbr**, and a
ready `.crmaterial` of each: choose one as a layer's Material. For a color or
texture of your own, make a material with `Foliage.slang` as its shader.
Both sway in the `Wind`, give way to a `Trampler` (below), and do four things a plain material doesn't, each
answering something that goes wrong with grass:

- **A blade seen edge-on is thinner than a pixel** and flickers or vanishes.
  They widen it across the view by up to `widen` meters, the more the nearer
  it is to edge-on.
- **A flat blade looks like paper.** `rounding` tilts its normal outward to
  either side, at no cost in triangles.
- **Upright blades don't show the shape of the land.** Their normals are
  drawn toward the ground's, so a hillside facing the sun is brighter than
  the one behind it.
- **Far off, each blade is smaller than a pixel,** and its detail sparkles as
  the camera moves. From a third of `farDistance` to all of it, plants
  *settle*: the rounding and gloss go, the normal becomes the ground's, and
  the color goes to `farColor` as far as its alpha says. Choose a color like
  the ground's, so the field runs into the bare ground beyond it.

| Setting | Default | What it is |
|---|---|---|
| `color`, `baseColor` | white, none | Times each other, the vertex colors, and the layer's Color A to B |
| `roughness` | 0.7 | FoliagePbr only |
| `glare` | 0 | FoliagePbr only. How strongly it mirrors a low sun, 0 to 1. A blade's normal faces up though the blade stands, so looking toward a low sun every one is a mirror: at 1 a field can turn white |
| `bend` | 0.08 | Meters it leans, at 1 m up, per meter per second of wind. It grows with the height squared, and stops short of lying flat |
| `flutter` | 0.004 | Meters its leaves shake |
| `trample` | 1 | How far it gives way to a Trampler: 0 for a stiff shrub that stands, 1 to lie almost flat |
| `widen` | 0.01 | Meters added across a blade seen edge-on |
| `rounding` | 0.4 | 0 flat, 1 round |
| `translucency` | 0.4 | How much light shines through from behind: the glow of grass toward a low sun |
| `lightBySide` | off | Lit by the side you see, so undersides are darker. Off, both sides are lit as if facing up, which suits grass; on suits broad leaves |
| `farColor` | alpha 0 | What color it settles to; its alpha is how much |
| `farDistance` | 40 | Meters by which it has settled |

**What the model needs.** Each blade's or leaf's UVs run **across** it, 0 at
one side and 1 at the other; its middle, and a tip, are 0.5. Along the blade
is up to you: a texture that darkens toward the root looks good. The importer
makes tangents from the UVs (`GenerateTangents`, on by default), and those
tell the shader which way is across: without them, `widen` and `rounding` do
nothing. Model one side only: the ready materials are `DoubleSided`, and light
both alike. Plants over about 60 cm need more than the `MaxOffset` of 0.5 a
material has if it doesn't say: three quarters of their height is enough.

**In your own shader,** `import Foliage;` gives the parts:

| Function | Use it in | Returns |
|---|---|---|
| `foliageSway(input, bend, flutter)` | `offset` | How far the wind moves the vertex |
| `foliageTrample(input, amount)` | `offset` | How far what walks through it pushes it aside |
| `foliageWiden(input, width)` | `offset` | How far to move it to widen the blade; add the three |
| `foliageRounding(input, amount, lightBySide)` | `surface` | The pixel's normal; `lightBySide` may be left out, for off |
| `foliageSettle(position, distance)` | either | 0 near to 1 settled |

`FoliageToonShading` and `FoliagePbrShading` are the shading models, with the
light shining through.

## Walking through it: Trampler

Put a **Trampler** on whatever walks through plants: a character, an animal,
a cart. Those within `Radius` meters bend outward and down, flat close in and
less toward the edge. They lie away from it on every side, and keep turning
to as it moves. Once it has gone they stand again over `Recovery` seconds, so
it leaves a trail that closes behind it, parted to the left and right.

- **Put it at the feet.** The radius reaches as far up and down as it does
  to the sides, so what passes overhead, or walks over a bridge or in a
  cellar below, leaves the plants alone. A `CharacterController`'s entity is
  at its feet already. For a cart, put one at each wheel, on a child entity.
- **It bends only plants grown by a `GroundCover`,** and only those whose
  material does it: FoliageToon, FoliagePbr, or a shader of your own that
  calls `foliageTrample`.
- **It's only seen.** Nothing slows the walker down and no sound plays: a
  game does those itself.
- **It follows the game's time,** as the wind does: while the game is paused,
  plants stay as they are. In the editor they bend without playing too, by the
  clock.
- **However fast it goes, it presses its whole path,** from where it was a
  frame ago. To move it without that, use `Transforms.Teleport` (*Scenes and
  transforms*). A jump of more than 300 m/s counts as a teleport by itself.
- **It can be any size.** Of a very large one, only the plants near its middle
  and near the camera are pressed; what's out of sight is once you get there.
- **Each costs very little.** What's pressed is drawn once into a map of
  quarter-meter cells, and a plant reads its place there however many
  walkers there are. The map reaches 32 m from the camera, and with a whole
  crowd in the grass, only the 64 squares of 4 m nearest the camera are used.
  Both are in **File > Project Settings…**, Foliage: **Trample Distance**, 8 to
  128 m, and **Trample Patches**, 1 to 1024. Each patch in use is 2 KB sent to
  the graphics card every frame.

## Where it grows: `.crdensity`

A binary file holding a map for each layer, matched by name, seen from
above in the ground's own space. From 0 (none) to full (`Density`), blended
between its texels. A layer the map doesn't have grows nowhere, and so does
everything outside it. Without a density map, every layer grows everywhere.
The Foliage panel makes one and the brush paints it. A texel is half a
meter, or more where a ground is over 2 km across.

## Painting

**Paint Foliage** (B, or the sprout in the viewport's bar) paints with the
left button on the ground under the pointer, and opens the **Foliage**
panel. The panel follows the selected ground; selecting something that
isn't one keeps the last. Clicking another ground with the brush selects it,
and if it grows a different file, the first click only does that, so you see
its layers before you paint them.

A ground with no density map grows everywhere, so there's nothing to paint.
The panel offers two ways to start: **Start Full** keeps it as it is, to
erase from; **Start Empty** clears it, to paint on. Either saves a
`.crdensity` beside the scene, named after the ground.

| Mode | Dragging |
|---|---|
| Paint | Grows the ticked layers |
| Erase | Removes them. **Shift** erases in any mode but Fill |
| Smooth | Evens them out with what's around. **Ctrl** smooths in any mode |
| Fill | A click grows them over the whole ground; **Shift** and a click clears them |

A stroke changes **every layer whose box is ticked**, and no other.

- **Size** is the brush's width in meters, the outer circle. **[** and
  **]** change it.
- **Strength** is how far one stroke goes toward full, or toward none. How
  slowly you drag, and whether you cross your own path, makes no
  difference: let go and drag again to go further.
- **Hardness** is how much of the brush, the inner circle, is at full
  strength before it fades to nothing at the edge.

You see plants change as you paint; the file is written when you let go, and
each stroke is one undo step. Plants are only as fine as the map: a path
narrower than a texel can't be painted.

**Layers.** Click a layer's name to edit its values below the list; each
edit is saved, and one undo step. They change every ground that uses the
file, in every scene. **Add Layer…** asks for the plant's model. A ground
with nothing growing on it has a **New Foliage** button; Create > Foliage in
the Assets panel makes a file too.

- **Renaming** a layer renames it in the density maps of every ground that
  uses the file, in every scene and prefab, so the painting stays.
- **Deleting** a layer takes what was painted of it out of those maps too.
  Undo brings both back. Both are one undo step.

## GroundCover

Goes on an entity with a `MeshInstance`: its mesh is the ground.

<!-- reference: Crucible.Foliage.GroundCover -->
**`Crucible.Foliage.GroundCover`** · Rendering · from `Foliage`

> Grows grass and small plants over the entity's mesh.

Requires: `MeshInstance` (added with it, kept while it's there).

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Foliage` | Foliage | asset (.crfol) | — | What grows |
| `Density` | Density | asset (.crden) | — | Where; zero for everywhere |
<!-- /reference -->

## Trampler

<!-- reference: Crucible.Foliage.Trampler -->
**`Crucible.Foliage.Trampler`** · Rendering · from `Foliage`

> Pushes grass and small plants aside as it moves through them.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Radius` | Radius | float | `0.5` | In meters |
| `Recovery` | Recovery | float | `1.5` | How long they take to stand again, in seconds |
<!-- /reference -->
