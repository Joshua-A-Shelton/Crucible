#pragma once

// Swept hitboxes' bookkeeping (ADR 0096, 0156), shared by the 3D hitboxes
// (the Physics plugin's) and the 2D ones (the core's): what each hitbox
// keeps between sweeps, when in a frame it was active (its window's open
// and close events, or its enabled flag), and whom it belongs to. A sweep's
// casts are its own dimension's. Main thread, in the hitbox systems.

#include <crucible/Animation.h>
#include <crucible/Ecs.h>
#include <crucible/Export.h>
#include <crucible/Math.h>
#include <crucible/Memory.h>
#include <crucible/Vector.h>

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <span>

namespace crucible::hitboxes {

inline constexpr float maxPieceTurn = 0.2617994f; // 15 degrees
inline constexpr uint32_t maxPieces = 24;         // a whole turn in one frame
inline constexpr uint32_t maxStretches = 8;       // a window opening and closing within a frame, four times over

// Which hitboxes: each kind is swept by its own system, and kept apart.
enum class HitboxSet : uint32_t
{
    Hitboxes3D,
    Hitboxes2D,
};

// What a hitbox keeps between sweeps.
struct Kept
{
    bool placed = false; // swept before: its place is last frame's
    Vector3 position{};
    Quaternion rotation = Quaternion::identity();
    float angle = 0;                             // 2D's turn
    bool open = false;                           // its window, at the end of the last run
    bool active = false;                         // the hitbox, likewise
    uint64_t run = 0;                            // the last run that saw it
    uint64_t teleports = 0;                      // scenes::teleportCount() then
    Vector<uint64_t> struck{MemoryTag::Physics}; // its activation's targets
};

// The frame a run covers, from the last frame's start to this one's, timed
// as animation events are.
struct FrameSpan
{
    uint64_t start;
    double delta;

    uint64_t at(float share) const
    {
        const double back = (1.0 - share) * delta * 1e9;
        return back >= static_cast<double>(start) ? 0 : start - static_cast<uint64_t>(back);
    }

    float shareOf(uint64_t timestamp) const
    {
        if (delta <= 0 || timestamp >= start)
        {
            return 1;
        }
        return static_cast<float>(std::clamp(1.0 - static_cast<double>(start - timestamp) / (delta * 1e9), 0.0, 1.0));
    }
};

// A stretch of the frame the hitbox was active in, as shares (0 the last
// frame's start, 1 this one's); a fresh one starts an activation.
struct Stretch
{
    float from;
    float to;
    bool fresh;
};

// Starts a run over a world's hitboxes of a set: its number, which marks
// the hitboxes it sees.
CRUCIBLE_EXPORT uint64_t beginRun(const ecs::World& world, HitboxSet set);
// What a hitbox kept (new: nothing yet), marked seen by the run.
CRUCIBLE_EXPORT Kept& keptFor(const ecs::World& world, HitboxSet set, ecs::Entity hitbox, uint64_t run);
// Forgets where it was if it has teleported since the last sweep (ADR 0187),
// so it hits only where it landed.
CRUCIBLE_EXPORT void forgetTeleported(const ecs::World& world, ecs::Entity hitbox, Kept& kept);
// Forgets the set's hitboxes the run didn't see.
CRUCIBLE_EXPORT void endRun(const ecs::World& world, HitboxSet set, uint64_t run);

// The nearest Animator at or above the entity, or the top of its hierarchy.
CRUCIBLE_EXPORT ecs::Entity ownerOf(const ecs::World& world, ecs::Entity entity);
// Whose animation windows a 2D hitbox or ribbon listens to (ADR 0189): the nearest
// SpriteAnimator or Animator at or above it, or the top of its hierarchy.
CRUCIBLE_EXPORT ecs::Entity animatorOf2D(const ecs::World& world, ecs::Entity entity);
// Whether the entity is the owner or under it.
CRUCIBLE_EXPORT bool ownedBy(const ecs::World& world, ecs::Entity entity, ecs::Entity owner);

inline bool struck(const Kept& kept, ecs::Entity target)
{
    return std::find(kept.struck.begin(), kept.struck.end(), target.value) != kept.struck.end();
}

// When in the frame the hitbox was active, as stretches into `out`;
// updates `kept`'s open and active. `window` none: whenever enabled;
// `animated` is whose it is.
CRUCIBLE_EXPORT uint32_t stretchesOf(const ecs::World& world, std::span<const animation::AnimationEvent> events,
                                     ecs::Entity animated, uint32_t window, bool enabled, const FrameSpan& frame,
                                     Kept& kept, std::span<Stretch, maxStretches> out);

// The frame's animation events, for stretchesOf.
CRUCIBLE_EXPORT Vector<animation::AnimationEvent> frameEvents(const ecs::World& world);

// How many pieces a stretch turning this far (radians) is cast in.
inline uint32_t piecesFor(float turned)
{
    return std::clamp<uint32_t>(static_cast<uint32_t>(std::ceil(turned / maxPieceTurn)), 1, maxPieces);
}

// Whether the entity's hitbox (of either set) was active at the end of its
// last sweep, for drawing; false while editing.
CRUCIBLE_EXPORT bool hitboxActive(const ecs::World& world, ecs::Entity entity);

// The entities with a component, in a list (sweeping writes nothing, but
// reads other entities' transforms).
template <class T>
Vector<ecs::Entity> entitiesWith(ecs::World& world)
{
    Vector<ecs::Entity> entities(MemoryTag::Physics);
    const ecs::ComponentId required[] = {ecs::componentIdOf<T>};
    ecs::Query* query = ecs::createQuery(world, {.required = required});
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void* data) {
            const ecs::Entity* chunk = ecs::entitiesOf(view);
            for (uint32_t i = 0; i < ecs::entityCountOf(view); ++i)
            {
                static_cast<Vector<ecs::Entity>*>(data)->pushBack(chunk[i]);
            }
        },
        &entities);
    ecs::destroyQuery(query);
    return entities;
}

} // namespace crucible::hitboxes
