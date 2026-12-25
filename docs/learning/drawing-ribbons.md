# Drawing a ribbon

How the Particles plugin draws the trail behind a sword or a missile, and why
each part is the way it is (ADR 0185). The manual's *Particles components*
page says how to use it.

## Round from a few frames

A sword swings through half a circle in 0.15 seconds. At 30 frames a second
the game sees it in four or five places, and a strip drawn straight between
those is a corner of a polygon, not a swing.

So the strip is a curve through the places. At each one it needs a direction.
The simple choice, toward the next place from the last, leans too far
whenever the two are at different distances, as they are when a swing speeds
up. Weighting each side by the length of the *other* gives the direction of
the circle through all three, or close to it. Between two places, a cubic with
those directions at its ends does the rest. Seen in steps of 27 degrees, a
circle of a meter comes out right within six millimeters.

The first and last places have only one side. Going straight there would
flatten both ends of every swing, so they're given the direction that carries
on the same bend.

## Only the points that matter

A trail of 10 seconds at 240 frames a second is 2,400 places, and a missile
flying straight needs two. The newest place always marks where the entity is.
When the next arrives, the newest stays only if it's worth something: the path
bent there by more than 5 degrees, the blade turned, a thirty-second of the
trail's time has passed, or a rest ended. Otherwise the new one replaces it.

The curve then does the same thing again: more points are drawn where it bends
and none where it doesn't. A trail costs about as much at 1,000 frames a second
as at 60.

A trail that widens in its middle needs points there too, however straight it
is. With such a curve, no two points drawn are further apart than a
thirty-second of the trail's time.

A rest needs care. If a sword stands still for a second and moves on, the
piece between "arrived" and "left" has no length but a whole second of age.
Keep only one of the two places and the next piece seems to have taken that
second, so its colors come out old.

## What was and what is

Some of how a trail looks belongs to the moment each part was laid: how wide
the ribbon was, its color, how large its entity. The rest is about the whole
trail as it is now: its tint, and how it narrows and fades toward its tail.
So each place carries the first kind, a few numbers more, and the second is
multiplied in when the strip is made. A trail can change color halfway along
and still be one strip, drawn at once.

A repeating texture is measured in the same spirit. Each place knows how far
along the trail it is, with every step divided by the entity's scale there, so
the repeats grow with it and none moves when it grows again.

## Between frames

An animation's window opens at 0.225 seconds, and the frames are at 0.2 and
0.233. Begin at the next frame and the start of the trail moves with the frame
rate, which shows on something as fast as a sword. Every place has a time, so
the trail can keep the places on both sides of the moment, draw the curve
through both, and start partway along it. The tail is cut the same way: it
creeps along between two places, instead of jumping from one to the next.

## A strip that faces you

A flat strip seen from its edge vanishes. For light and magic, each point's
width is turned in the vertex shader to lie across both the path and the
direction to the camera, so it's as wide from anywhere. For a blade it lies
along the blade, wherever that is. The CPU sends the same 32 bytes a point
either way, and a point is the end of one piece and the start of the next, so
nothing is sent twice.
