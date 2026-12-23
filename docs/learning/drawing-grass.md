# Drawing a field of grass

How the Foliage plugin draws hundreds of thousands of plants, and why each
part is the way it is (ADR 0183). The manual's Foliage chapter says how to
use it; this is what goes on underneath.

## Why not entities

An entity is something a game can find, move, and change. The engine pays
for that every frame: it works out where the entity is, whether the camera
sees it, how detailed a model it needs, and sends its transform to the GPU.
That's about nothing for one, and most of a frame for 300,000.

A tuft of grass needs none of it. It never moves from its place and nobody
asks for it by name. So the plugin works out where the plants stand once,
puts that in GPU memory, and leaves it there. In the forest benchmark, at 8
tufts to the square meter on an RTX 2070 Super, a frame went from 18.9 ms to
2.4.

## Decide for many at once

The ground is cut into tiles of 8 m. The CPU decides tile by tile: is it in
view, how far is it, how detailed should its plants be. A tile of 500 tufts
costs as much as one of 5.

The size is a balance. Small tiles mean many draw calls. Large ones mean
drawing many plants that are out of view, because a tile is drawn if any of
it can be seen.

## The same field every time

Nothing records where each plant is. A tile's plants are worked out from the
tile's coordinates and the layer's name, through a hash: a function that
turns its inputs into a number that looks random but is always the same for
the same inputs. So a field takes no room in the project, two machines grow
the same one, and a tile that's dropped and comes back is unchanged.

Each spot also has a fixed random threshold, and grows a plant if the painted
density is above it. That's why painting adds plants between those already
there, rather than shuffling them.

## Fewer with distance, without popping

Far away, eight tufts cover the same few pixels as two. A tile's plants are
stored in a random order, so drawing the first half of the list draws an even
half of the field. "How many" is one number, whatever the tile holds.

Dropping a plant would be seen as a pop. So the last ones on the list are
drawn smaller, down to nothing at the very end, and as the number falls each
plant shrinks before it goes.

## Moving without moving anything

The placings in GPU memory never change, but the grass sways. The **vertex
shader**, the program that puts each corner of a model on the screen, adds
the movement as it draws: more for a vertex high up the blade, none at the
root. It's worked out from the place and the time, so nothing is remembered
between frames.

Everything drawn from the mesh must move alike. The renderer draws depth
first and color second, and shadows from the sun's side. If only the color
pass swayed, blades would vanish behind their own unswayed depth. That's why
a material says how it moves in one function, and every pass calls it.

## Remembering where someone walked

Trampled grass is different: it depends on what happened a second ago, so
something has to remember. Two ways to do it:

- **Give the shader a list of walkers.** Simple, but every vertex checks
  every walker, and there's no trail, because the list only says where they
  are now.
- **Give it a map.** Walkers press down cells of a map seen from above, the
  cells rise again over time, and each vertex reads its own place in it. A
  hundred walkers cost a vertex no more than one.

The map wins, and the trail comes for free. It's **sparse**: only the 4 m
squares someone walked through exist, and a small table says where each is.
That's the idea behind a page table: a big space, mostly empty, reached
through an index.

Two details matter more than they look:

- **Blend between cells.** Cells are 25 cm wide. Reading only the nearest
  would bend plants in squares. Reading four and mixing them by distance
  (bilinear filtering, as textures use) hides the grid.
- **Which way they lie.** Away from the walker, on every side. But "away"
  changes as it passes: grass that was ahead of it is soon behind. Setting
  the new direction at once would snap blades over, and blending the two
  directions as vectors would pass through zero, standing them up halfway. So
  each cell stores a direction and *turns* it, most of the way in a tenth of
  a second, and the blades sweep around the feet.

## Try it

Open `samples/ForestBench` in the editor and press Play. Select a figure
that's walking, and change its Trampler's `Radius` and `Recovery`.
