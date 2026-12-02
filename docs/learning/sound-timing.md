# Sound timing

Why a game's sounds are deliberately a little late, and how Crucible keeps
that lateness as small as the game allows (ADR 0147).

## Two clocks

The game runs in frames, 30 to 144 or more a second. The audio device runs
on its own clock, asking for small blocks of samples every few
milliseconds. The two aren't in step. A footstep happens at a moment in
the game's time, often between frames, but the code that plays it runs
during a frame, a little later.

## On time, or on schedule

The mixer can start a sound in one of two ways:

- **As soon as it hears of it.** This is the quickest, but each sound
  lands wherever its frame happened to fall. A run of footsteps comes out
  unevenly spaced, by up to a frame each, and the ear hears uneven rhythm
  before it hears delay.
- **At its own moment plus a fixed delay.** Every sound is late by the
  same amount, so the spacing is perfect. The delay must be at least as
  long as the slowest trip from the event to the mixer. A sound whose
  moment has passed by the time the mixer hears of it can only start late.

Crucible schedules. The question is how long the delay should be.

## Measuring instead of guessing

A fixed delay must cover the worst case it was designed for: 50 ms, for
a 30 fps game. A 144 fps game, whose events reach the mixer about 7 ms
after they happen, waits that full 50 ms anyway.

So the mixer measures. Each sound arrives with its event's time, and the
mixer knows its own clock, so it can see how far in the past that moment
already is. The delay follows the largest such gap of the last couple of
seconds, plus a small margin:

- **Rising:** if a sound arrives later than the delay allows (a frame
  hitched), the delay rises at once, before that sound is placed, so it
  still starts on time.
- **Falling:** going down, it eases slowly, a hundredth of a second each
  second, so the spacing of sounds hardly changes while it settles.

## When response beats rhythm

A menu's click has no rhythm to keep; it just wants to be heard as soon as
possible. So a sound can ask to start now, with the next block, ignoring
its timestamp. And a rhythm game that wants a known, fixed delay can still
set one.

## What can't be removed

Samples already handed to the device are queued for the speaker; that's
the device's buffer, about 10 ms on a typical PC. Every sound pays it, so
the delay discussed here is what comes on top of it.
