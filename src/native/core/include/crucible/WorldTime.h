#pragma once

// A world's own time (ADR 0183): what materials read as their time, and the
// wind and trampled plants go by. A game's world goes by the game's, so it
// all stops and slows down with it; any other, such as a scene being edited,
// by the clock. The system "Render.WorldTime" moves the game's on.

#include <crucible/Expose.h>
#include <crucible/Systems.h>

namespace crucible::ecs {
struct World;
}

namespace crucible::render {

// In seconds. Main thread, as everything here is.
CRUCIBLE_EXPORT double worldTime(const ecs::World& world);

// Moves it on by hand from now on, rather than by the clock.
CRUCIBLE_EXPORT void advanceWorldTime(const ecs::World& world, double seconds);

// By the clock again, from where it is.
CRUCIBLE_EXPORT void releaseWorldTime(const ecs::World& world);

} // namespace crucible::render
