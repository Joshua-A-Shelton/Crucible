# Simulating particles

How the Particles plugin makes and moves particles, and why each part is
the way it is (ADR 0185). The manual's *Particles components* page says how
to use it.

## Births at any frame rate

An emitter makes 100 particles a second. The simple way adds `100 × frame
time` to a counter and makes that many whole ones. It goes wrong in ways you
can see: at 30 frames a second they're born in clumps of three, all in one
place, and rounding makes slightly more or fewer at another rate.

Instead, the nth particle is born at exactly `n / 100` seconds, and a frame
asks which births fall within it. Each is then given the time it has already
lived: moved along that far, from where the effect was at that moment. A
torch swung quickly leaves an even trail.

Bursts are asked the same way: is this burst's time within this frame? That
works only if one frame ends exactly where the next begins. Working out the
two separately can differ in the last digit, and a burst on the edge is then
missed, or made twice.

## Random, and the same again

Taking numbers from one random generator in turn makes each particle depend
on all before it, so one dropped birth changes the rest. Here a particle's
numbers come from **mixing the seed with its own number**. Any particle can
be worked out alone, in any order, on any thread.

## Curves as tables

A smooth curve with five points means finding the right piece and evaluating
a cubic, for five curves, for each particle, each frame. The importer does it
once instead, at 128 ages, and keeps the results in rows: size, speed, spin,
opacity, and color together. A particle reads two neighbouring rows and
blends. The cost is the same however elaborate the curves are, and it all
sits in one small piece of memory.

The curves themselves are **monotone**: a normal smooth curve through 0, 1,
1, 0 bulges above 1 between the two middle points. An opacity of 1.1 is
merely wrong, but a size below zero turns the quad inside out. So the slope
at each point is limited to what can't overshoot, and flat at every peak.

## Swirling without clumping

Give every place in the air a random direction and particles gather where
the directions meet, and leave holes elsewhere. Real air doesn't, because it
can't be squeezed into one place. The turbulence here is a field with that
property: how fast x changes depends only on y and z, and so on around. What
flows into any small box then equals what flows out.

In 2D there's no y and z to choose from: if how fast x changes depended on y
alone, and y on x, the swirls would line up in a grid. So four waves run
through the plane at different angles and sizes, and each pushes particles
only sideways to the way it runs, as a wave in a shaken rope does. A sideways
push can't bunch anything up along the wave, so none of the four gathers
particles, and neither does their sum.

## Arrays of what

The usual advice is an array for each field, so that a loop reads only what
it needs (*SIMD and data layout*). The design said so here too, but moving a
particle reads and writes nearly all of its 64 bytes: a whole cache line,
with nothing wasted. One array of whole particles was simpler and lost
nothing.

## Many small jobs

A job for each emitter lets the main thread go on with other work. Timed on
one thread, 10,000 particles in 100 emitters take 0.2 to 0.4 ms on a fast
desktop. In a game there, the same jobs' times add up to about 0.9 ms: they
land on idle threads that have to wake, with the particles not yet in their
caches. What the player waits for is still less than 0.1 ms. Both numbers are
true, and they answer different questions: how much work there is, and how
long the frame takes.
