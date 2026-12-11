#pragma once

// Swept hitboxes' bookkeeping (ADR 0096, 0156, 0159): the core's side of
// crucible/HitboxSweeps.h (Hitboxes.cpp).

#include <crucible/Ecs.h>

namespace crucible::hitboxes {

struct WorldHitboxes;

// A world's kept hitboxes, made the first time.
WorldHitboxes& worldFor(const ecs::World& world);

// Drops what's kept for the world (its hitboxes' last places and hits).
void forgetHitboxes(const ecs::World& world);

} // namespace crucible::hitboxes
