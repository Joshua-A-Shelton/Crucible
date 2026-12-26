// Swept hitboxes' bookkeeping (ADR 0096, 0156, 0159), shared by 3D and 2D;
// the sweeps are the Physics and Physics2D plugins'. Kept between runs, per
// hitbox: its last place, whether its window was open and it was active,
// and what its activation has hit; and when in a frame a hitbox was active,
// from its window's open and close events or its enabled flag.

#include "Hitboxes.h"

#include <crucible/Animation.h>
#include <crucible/HashMap.h>
#include <crucible/HitboxSweeps.h>
#include <crucible/Memory.h>
#include <crucible/Physics.h>
#include <crucible/Sprite.h>
#include <crucible/Systems.h>
#include <crucible/Transform.h>
#include <crucible/Vector.h>

#include <algorithm>
#include <cmath>

namespace crucible::hitboxes {

namespace {

constexpr MemoryTag tag = MemoryTag::Physics;

} // namespace

struct WorldHitboxes
{
    const ecs::World* world = nullptr;
    HashMap<uint64_t, Kept> kept[2]{HashMap<uint64_t, Kept>{tag}, HashMap<uint64_t, Kept>{tag}};
    uint64_t run[2] = {0, 0};
};

namespace {

Vector<WorldHitboxes*> worlds{tag};

WorldHitboxes* find(const ecs::World& world)
{
    for (WorldHitboxes* entry : worlds)
    {
        if (entry->world == &world)
        {
            return entry;
        }
    }
    return nullptr;
}

uint32_t indexOf(HitboxSet set)
{
    return set == HitboxSet::Hitboxes3D ? 0 : 1;
}

} // namespace

WorldHitboxes& worldFor(const ecs::World& world)
{
    if (WorldHitboxes* entry = find(world))
    {
        return *entry;
    }
    WorldHitboxes* entry = create<WorldHitboxes>(tag);
    entry->world = &world;
    worlds.pushBack(entry);
    // Kept until the world goes, whichever physics swept it (added once).
    ecs::addWorldReleased(forgetHitboxes);
    return *entry;
}

uint64_t beginRun(const ecs::World& world, HitboxSet set)
{
    return ++worldFor(world).run[indexOf(set)];
}

Kept& keptFor(const ecs::World& world, HitboxSet set, ecs::Entity hitbox, uint64_t run)
{
    Kept& kept = *worldFor(world).kept[indexOf(set)].tryEmplace(hitbox.value).first;
    kept.run = run;
    return kept;
}

void forgetTeleported(const ecs::World& world, ecs::Entity hitbox, Kept& kept)
{
    if (scenes::teleportedSince(world, hitbox, kept.teleports))
    {
        kept.placed = false;
    }
    kept.teleports = scenes::teleportCount(world);
}

void endRun(const ecs::World& world, HitboxSet set, uint64_t run)
{
    HashMap<uint64_t, Kept>& kept = worldFor(world).kept[indexOf(set)];
    Vector<uint64_t> gone(tag);
    for (const auto& entry : kept)
    {
        if (entry.value.run != run)
        {
            gone.pushBack(entry.key);
        }
    }
    for (const uint64_t entity : gone)
    {
        kept.erase(entity);
    }
}

ecs::Entity ownerOf(const ecs::World& world, ecs::Entity entity)
{
    const ecs::ComponentId animator = ecs::componentIdOf<animation::Animator>; // invalid without animation
    ecs::Entity top = entity;
    for (ecs::Entity at = entity; at.value != 0; at = ecs::parentOf(world, at))
    {
        if (animator != ecs::invalidComponent && ecs::hasComponent(world, at, animator))
        {
            return at;
        }
        top = at;
    }
    return top;
}

ecs::Entity animatorOf2D(const ecs::World& world, ecs::Entity entity)
{
    const ecs::ComponentId animators[] = {ecs::componentIdOf<render2d::SpriteAnimator>,
                                          ecs::componentIdOf<animation::Animator>};
    ecs::Entity top = entity;
    for (ecs::Entity at = entity; at.value != 0; at = ecs::parentOf(world, at))
    {
        for (const ecs::ComponentId animator : animators)
        {
            if (animator != ecs::invalidComponent && ecs::hasComponent(world, at, animator))
            {
                return at;
            }
        }
        top = at;
    }
    return top;
}

bool ownedBy(const ecs::World& world, ecs::Entity entity, ecs::Entity owner)
{
    for (ecs::Entity at = entity; at.value != 0; at = ecs::parentOf(world, at))
    {
        if (at.value == owner.value)
        {
            return true;
        }
    }
    return false;
}

uint32_t stretchesOf(const ecs::World& world, std::span<const animation::AnimationEvent> events, ecs::Entity animated,
                     uint32_t window, bool enabled, const FrameSpan& frame, Kept& kept,
                     std::span<Stretch, maxStretches> out)
{
    uint32_t count = 0;
    const bool wasActive = kept.active;
    // A stretch while the window was open; one carried over from the last
    // frame, by a hitbox that wasn't active then (it was just enabled),
    // starts now instead.
    auto add = [&](float from, float to, bool fresh) {
        if (!enabled || count == maxStretches)
        {
            return;
        }
        if (!fresh && !wasActive)
        {
            from = to;
            fresh = true;
        }
        out[count++] = {from, to, fresh};
    };
    if (window == 0)
    {
        add(0, 1, false);
        kept.open = false;
        kept.active = enabled;
        return count;
    }
    bool open = kept.open;
    float openedAt = 0;
    bool fresh = false;
    for (const animation::AnimationEvent& event : events)
    {
        if (event.entity.value != animated.value || event.name != window)
        {
            continue;
        }
        if (event.kind == animation::AnimationEventKind::AnimationWindowOpen && !open)
        {
            open = true;
            openedAt = frame.shareOf(event.timestamp);
            fresh = true;
        }
        else if (event.kind == animation::AnimationEventKind::AnimationWindowClose && open)
        {
            add(openedAt, frame.shareOf(event.timestamp), fresh);
            open = false;
        }
    }
    // What the pose says now settles it (a window its clip left without an
    // event, a pose started over).
    animation::ActiveAnimationWindow windows[16];
    const uint32_t listed = std::min<uint32_t>(animation::activeAnimationWindows(world, animated, windows), 16);
    bool openNow = false;
    for (uint32_t i = 0; i < listed; ++i)
    {
        openNow = openNow || windows[i].name == window;
    }
    if (open)
    {
        add(openedAt, 1, fresh);
    }
    else if (openNow)
    {
        add(1, 1, true);
    }
    kept.open = openNow;
    kept.active = enabled && openNow;
    return count;
}

Vector<animation::AnimationEvent> frameEvents(const ecs::World& world)
{
    Vector<animation::AnimationEvent> events(tag);
    events.resize(animation::events(world, {}));
    animation::events(world, events.span());
    return events;
}

bool hitboxActive(const ecs::World& world, ecs::Entity entity)
{
    const WorldHitboxes* all = find(world);
    if (all == nullptr)
    {
        return false;
    }
    for (const HashMap<uint64_t, Kept>& set : all->kept)
    {
        const Kept* kept = set.find(entity.value);
        if (kept != nullptr && kept->active)
        {
            return true;
        }
    }
    return false;
}

void forgetHitboxes(const ecs::World& world)
{
    for (size_t i = 0; i < worlds.size(); ++i)
    {
        if (worlds[i]->world == &world)
        {
            destroy(tag, worlds[i]);
            worlds.removeSwap(i);
            return;
        }
    }
}

} // namespace crucible::hitboxes
