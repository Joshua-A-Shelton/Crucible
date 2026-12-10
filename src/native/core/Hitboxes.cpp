// Swept hitboxes' bookkeeping (ADR 0096, 0156), shared by 3D and 2D, and
// the 2D sweep, on Box2D's shapeCastAll; the 3D sweep is the Physics
// plugin's. Each run, for each hitbox: the stretches of the frame it was
// active in (from its window's open and close events, or its enabled flag),
// and for each stretch a sweep from where it was then to where it was at the
// stretch's end. Its place in between is last frame's carried to this one's
// as a screw: a steady turn about a point, with a steady slide. A hitbox
// swung round a pivot follows its circle; one moved without turning goes in
// a straight line. The sweep is split so no piece turns more than
// maxPieceTurn, each piece a straight cast at the piece's middle turn. Kept
// between runs, per hitbox: its last place, whether its window was open and
// it was active, and what its activation has hit.

#include "Hitboxes.h"

#include <crucible/Animation.h>
#include <crucible/HashMap.h>
#include <crucible/HitboxSweeps.h>
#include <crucible/Memory.h>
#include <crucible/Physics.h>
#include <crucible/Physics2D.h>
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
    Vector<physics2d::HitboxHit2D> hits2D{tag};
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

uint32_t stretchesOf(const ecs::World& world, std::span<const animation::AnimationEvent> events, ecs::Entity owner,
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
        if (event.entity.value != owner.value || event.name != window)
        {
            continue;
        }
        if (event.kind == animation::AnimationEventKind::WindowOpen && !open)
        {
            open = true;
            openedAt = frame.shareOf(event.timestamp);
            fresh = true;
        }
        else if (event.kind == animation::AnimationEventKind::WindowClose && open)
        {
            add(openedAt, frame.shareOf(event.timestamp), fresh);
            open = false;
        }
    }
    // What the pose says now settles it (a window its clip left without an
    // event, a pose started over).
    animation::OpenWindow windows[16];
    const uint32_t listed = std::min<uint32_t>(animation::openWindows(world, owner, windows), 16);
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

namespace crucible::physics2d {

namespace {

using namespace hitboxes;

constexpr float pi = 3.14159265f;

float wrapAngle(float angle)
{
    angle = std::fmod(angle + pi, 2 * pi);
    return (angle < 0 ? angle + 2 * pi : angle) - pi;
}

struct Place2D
{
    Vector2 position;
    float angle;
    Vector2 scale;
};

// As Box2D's bodies take it: a mirror turns the angle, not the shape.
Place2D place2D(const Matrix4x4& m)
{
    const bool mirrored = m.rows[0].x * m.rows[1].y - m.rows[0].y * m.rows[1].x < 0;
    const float sign = mirrored ? -1.0f : 1.0f;
    return {{m.rows[3].x, m.rows[3].y},
            std::atan2(sign * m.rows[0].y, sign * m.rows[0].x),
            {std::sqrt(m.rows[0].x * m.rows[0].x + m.rows[0].y * m.rows[0].y),
             std::sqrt(m.rows[1].x * m.rows[1].x + m.rows[1].y * m.rows[1].y)}};
}

QueryShape2D scaled(const Hitbox2D& hitbox, Vector2 scale)
{
    const float largest = std::max(scale.x, scale.y);
    switch (hitbox.shape)
    {
    case ShapeKind2D::Box:
        return {hitbox.shape, {hitbox.size.x * scale.x, hitbox.size.y * scale.y}};
    case ShapeKind2D::Circle:
        return {hitbox.shape, {hitbox.size.x * largest, 0}};
    case ShapeKind2D::Capsule:
        return {hitbox.shape, {hitbox.size.x * largest, hitbox.size.y * largest}};
    default:
        return {hitbox.shape, hitbox.size}; // not a query shape: finds nothing
    }
}

// 3D's Screw in the plane: turned by `turn` radians (the short way) about
// `center`; without a turn, moved by `slide`.
struct Screw2D
{
    Vector2 from;
    float fromAngle;
    float turn = 0;
    Vector2 center{};
    Vector2 slide{};

    Vector2 positionAt(float share) const
    {
        if (turn == 0)
        {
            return from + slide * share;
        }
        const float c = std::cos(turn * share), s = std::sin(turn * share);
        const Vector2 r = from - center;
        return center + Vector2{r.x * c - r.y * s, r.x * s + r.y * c};
    }

    float angleAt(float share) const
    {
        return fromAngle + turn * share;
    }
};

Screw2D screwBetween(Vector2 p0, float a0, Vector2 p1, float a1)
{
    Screw2D screw{p0, a0};
    screw.slide = p1 - p0;
    const float turn = wrapAngle(a1 - a0);
    if (std::fabs(turn) < 1e-4f)
    {
        return screw;
    }
    // p1 = center + R (p0 - center): (I - R) center = p1 - R p0.
    const float c = std::cos(turn), s = std::sin(turn);
    const Vector2 t = p1 - Vector2{p0.x * c - p0.y * s, p0.x * s + p0.y * c};
    const float det = (1 - c) * (1 - c) + s * s;
    screw.center = {((1 - c) * t.x - s * t.y) / det, (s * t.x + (1 - c) * t.y) / det};
    screw.turn = turn;
    return screw;
}

struct Sweep2D
{
    ecs::Entity hitbox;
    ecs::Entity owner;
    QueryShape2D shape;
    physics::QueryFilter filter;
    Screw2D motion;
};

void sweepStretch2D(ecs::World& world, const Sweep2D& sweep, const Stretch& stretch, const FrameSpan& frame, Kept& kept,
                    Vector<RayHit2D>& found, Vector<HitboxHit2D>& hits)
{
    if (stretch.fresh)
    {
        kept.struck.clear();
    }
    const uint32_t pieces = piecesFor(std::fabs(sweep.motion.turn) * (stretch.to - stretch.from));
    for (uint32_t i = 0; i < pieces; ++i)
    {
        const float s0 = stretch.from + (stretch.to - stretch.from) * static_cast<float>(i) / pieces;
        const float s1 = stretch.from + (stretch.to - stretch.from) * static_cast<float>(i + 1) / pieces;
        const Vector2 p0 = sweep.motion.positionAt(s0);
        Vector2 direction = sweep.motion.positionAt(s1) - p0;
        float distance = length(direction);
        if (distance > 1e-6f)
        {
            direction = direction * (1.0f / distance);
        }
        else
        {
            direction = {1, 0};
            distance = 0;
        }
        const float angle = sweep.motion.angleAt((s0 + s1) * 0.5f);
        uint32_t count = shapeCastAll(world, sweep.shape, p0, angle, direction, distance, sweep.filter, found.span());
        if (count > found.size())
        {
            found.resize(count);
            count = shapeCastAll(world, sweep.shape, p0, angle, direction, distance, sweep.filter, found.span());
        }
        for (uint32_t j = 0; j < count && j < found.size(); ++j)
        {
            const RayHit2D& hit = found[j];
            if (ownedBy(world, hit.entity, sweep.owner) || struck(kept, hit.entity))
            {
                continue;
            }
            const float along = distance > 0 ? std::clamp(hit.distance / distance, 0.0f, 1.0f) : 0.0f;
            kept.struck.pushBack(hit.entity.value);
            hits.pushBack(
                {sweep.hitbox, sweep.owner, hit.entity, hit.point, hit.normal, frame.at(s0 + along * (s1 - s0))});
        }
    }
}

void sweepWorld2D(ecs::World& world, float deltaSeconds, uint64_t frameStartNs)
{
    Vector<HitboxHit2D>& hits = worldFor(world).hits2D;
    const uint64_t run = beginRun(world, HitboxSet::Hitboxes2D);
    hits.clear();
    const FrameSpan frame{frameStartNs, deltaSeconds};
    const Vector<animation::AnimationEvent> events = frameEvents(world);
    Vector<RayHit2D> found(MemoryTag::Physics);
    found.resize(16);
    for (const ecs::Entity entity : entitiesWith<Hitbox2D>(world))
    {
        const Hitbox2D hitbox = *ecs::read<Hitbox2D>(world, entity);
        const Place2D now = place2D(scenes::computeWorldTransform(world, entity));
        Kept& kept = keptFor(world, HitboxSet::Hitboxes2D, entity, run);
        const ecs::Entity owner = ownerOf(world, entity);
        Stretch stretches[maxStretches];
        const uint32_t count =
            stretchesOf(world, events.span(), owner, hitbox.window, hitbox.enabled, frame, kept, stretches);
        const Vector2 from = kept.placed ? Vector2{kept.position.x, kept.position.y} : now.position;
        const float fromAngle = kept.placed ? kept.angle : now.angle;
        const Sweep2D sweep{entity,
                            owner,
                            scaled(hitbox, now.scale),
                            {hitbox.mask, entity, true},
                            screwBetween(from, fromAngle, now.position, now.angle)};
        for (uint32_t i = 0; i < count; ++i)
        {
            sweepStretch2D(world, sweep, stretches[i], frame, kept, found, hits);
        }
        kept.placed = true;
        kept.position = {now.position.x, now.position.y, 0};
        kept.angle = now.angle;
    }
    endRun(world, HitboxSet::Hitboxes2D, run);
    std::stable_sort(hits.begin(), hits.end(),
                     [](const HitboxHit2D& a, const HitboxHit2D& b) { return a.timestamp < b.timestamp; });
}

void system2D(const loop::SystemContext& context, void*)
{
    if (context.world != nullptr)
    {
        sweepWorld2D(*context.world, static_cast<float>(context.deltaSeconds), context.frameStartNs);
    }
}

constexpr std::string_view afterBoneAttachments[] = {animation::boneAttachmentSystemName};

} // namespace

void registerHitboxes2D()
{
    ecs::registerComponent<Hitbox2D>("Crucible.Physics2D.Hitbox2D");
    loop::registerDefaultSystem({.name = hitboxSystemName,
                                 .phase = "Animation",
                                 .function = system2D,
                                 .after = afterBoneAttachments,
                                 .gameplay = true});
}

uint32_t hitboxHits(const ecs::World& world, std::span<HitboxHit2D> into)
{
    const Vector<HitboxHit2D>& hits = hitboxes::worldFor(world).hits2D;
    std::copy_n(hits.begin(), std::min(hits.size(), into.size()), into.begin());
    return static_cast<uint32_t>(hits.size());
}

void sweepHitboxes(ecs::World& world, float deltaSeconds, uint64_t frameStartNs)
{
    sweepWorld2D(world, deltaSeconds, frameStartNs);
}

} // namespace crucible::physics2d
