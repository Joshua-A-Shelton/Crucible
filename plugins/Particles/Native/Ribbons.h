#pragma once

// Ribbons' part of the plugin's running (ADR 0185), which Playing.cpp calls.

#include "Trail.h"

namespace crucible::particles {

void startRibbons();
void stopRibbons();
// Once everything has moved. `seconds` of the game's time have passed since
// the last.
void stepRibbons(const loop::SystemContext& context, float seconds);
void endRibbons();
// Materials that couldn't be had are asked for again.
void retryRibbonMaterials();
// What an entity has left, its strips built; null for nothing (the tests').
const Trail* trailOf(const ecs::World& world, ecs::Entity entity);
// Entities with a trail and trails still fading without theirs (the tests').
size_t ribbonsLeft(const ecs::World& world);

} // namespace crucible::particles
