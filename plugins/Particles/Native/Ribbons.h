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
// Playing.cpp's, for 2D ribbons as well: a white texture's descriptor, and one
// pixel of the world's art in meters.
uint32_t whiteDescriptor();
float artPixelOf(ecs::World& world);
// The sprite whose sorting layer an entity's effect or ribbon uses: the
// nearest at or above it; none without one.
ecs::Entity spriteFor(const ecs::World& world, ecs::Entity entity);
// Where in the 2D drawing order something is.
struct SortPlace
{
    uint32_t layer = 0;
    int32_t order = 0;
    float height = 0;
    uint32_t index = 0; // the entity it's sorted with
};
// An entity's effect or ribbon's as it's drawn. With `useSprite`, and a
// sprite, that sprite's, `order` counted from it (ADR 0189).
SortPlace sortPlaceOf(const ecs::World& world, ecs::Entity entity, bool useSprite, uint32_t layer, int32_t order);
// Materials that couldn't be had are asked for again.
void retryRibbonMaterials();
// What an entity has left, its strips built, of the one kind it has; null for
// nothing (the tests').
Trail* trailOf(const ecs::World& world, ecs::Entity entity);
// Entities with a trail and trails still fading without theirs (the tests').
size_t ribbonsLeft(const ecs::World& world);

} // namespace crucible::particles
