# Foliage component

The **Foliage** official plugin's component: grass, flowers, and other
small plants over the ground. A project turns the plugin on in Project
Settings, or with `"Official": ["Foliage"]` in its `.crproject`.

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

A JSON file of layers, written by hand for now. Only `Model` is needed;
the rest are shown at their defaults, and a mistake is an import error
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

## Where it grows: `.crdensity`

A binary file holding a map for each layer, matched by name, seen from
above in the ground's own space. From 0 (none) to full (`Density`), blended
between its texels. A layer the map doesn't have grows nowhere, and so does
everything outside it. Without a density map, every layer grows everywhere.
There's no brush to paint one yet; editor code can write one with the
plugin's `DensityData`.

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
