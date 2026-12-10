#pragma once

// Swept hitboxes (ADR 0096, 0156): the core's 2D sweep, and what Box2D's
// physics asks of the shared bookkeeping (Hitboxes.cpp, crucible/HitboxSweeps.h).

#include <crucible/Ecs.h>

namespace crucible::hitboxes {

struct WorldHitboxes;

// A world's kept hitboxes, made the first time.
WorldHitboxes& worldFor(const ecs::World& world);

// Drops what's kept for the world (its hitboxes' last places and hits).
void forgetHitboxes(const ecs::World& world);

} // namespace crucible::hitboxes

namespace crucible::physics2d {

// Registers Hitbox2D and "Physics2D.Hitboxes".
void registerHitboxes2D();

} // namespace crucible::physics2d
