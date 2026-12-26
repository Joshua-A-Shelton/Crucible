# 0187 — Teleports

**Status:** Accepted (2026-12-25). Each choice below was the owner's.

## Context

Ribbons, effects, tramplers, and hitboxes (ADRs 0096, 0183, 0185) follow an entity from
frame to frame and fill in the way between, so a fast one leaves no gaps. An
entity put somewhere else at once has no way between: a portal, a respawn, a
short blink in the middle of an attack.

## Options

- **Guess from the distance or the speed.** Nothing to call, but a blink of
  three meters looks just like a dash of three meters.
- **A call for each thing that follows,** as `Ribbons.Clear` is. Every game
  forgets one.
- **One call that moves the entity and says so to all of them.**

## Decision

1. **`Transforms.Teleport(world, entity, position)`,** with an optional
   rotation, for a `LocalTransform`; the same with a `Vector2` and an optional
   angle for a `Transform2D`. C++ has `scenes::teleport` with the same four.
2. **The place is in the world,** and the engine works out the local one.
   Scale and depth stay. A physics body keeps its velocity, as it does when its
   transform is written.
3. **It counts for everything attached under the entity.**
4. **Without that transform,** C# throws and C++ returns an error.
5. **A ribbon breaks:** the old part stays and fades, and a new piece starts
   where it lands. `Ribbons.Clear` stays, for leaving nothing behind.
6. **An effect goes on at the new place,** with nothing made in between.
7. **A trampler presses only where it lands.** For these alone, a jump faster
   than 300 m/s counts as a teleport without the call.
8. **An active hitbox hits only where it lands,** 3D and 2D, and is swept
   again from there. Found while building; the owner chose it over hitting
   whatever is between.

## As built

Each world counts its teleports and keeps which was each entity's last.
Whatever follows entities remembers the count from its last look
(`teleportCount`, `teleportedSince`), so nothing has to be cleared each
frame, and something that skips frames, or looks twice in one, still sees
each teleport once.

## Why

Only the game knows whether something moved or was put there, and it knows at
the line that writes the position.
