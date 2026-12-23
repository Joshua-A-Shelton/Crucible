#pragma once

// The scene's wind (ADR 0183), which materials that move their vertices
// (IVertexMaterial) sway by. Shared with C# as Crucible.Render.Wind, saved
// in scenes; registered with the lights (registerLights). One per world:
// with several, the one with the lowest entity index; with none, it's calm.

#include <crucible/Expose.h>
#include <crucible/Math.h>

namespace crucible::render {

struct CRUCIBLE_EXPOSE Wind
{
    Vector3 direction;                     // where it blows toward, any length; zero is calm
    float speed;                           // meters per second
    CRUCIBLE_HINT_RANGE(0, 1) float gusts; // how far it rises and falls around speed: 0 steady, 1 from none to twice
    float gustLength;                      // meters from one gust to the next
};

} // namespace crucible::render
