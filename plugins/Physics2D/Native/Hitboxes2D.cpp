// The Physics2D plugin's 2D hitboxes (ADR 0096, 0159): each frame, each
// active Hitbox2D swept from where it was to where it is, through Box2D's
// shapeCastAll, on the core's shared bookkeeping (crucible/HitboxSweeps.h):
// last frame's place carried to this one's as a screw, a steady turn about
// a point with a steady slide, cast in pieces turning at most
// hitboxes::maxPieceTurn.

#include "Physics2D.h"

#include <crucible/Animation.h>
#include <crucible/HitboxSweeps.h>
#include <crucible/Memory.h>
#include <crucible/Physics.h>
#include <crucible/Systems.h>
#include <crucible/Transform.h>
#include <crucible/Vector.h>

#include <algorithm>
#include <cmath>

namespace crucible::physics2d {

namespace {

using namespace hitboxes;

constexpr MemoryTag tag = MemoryTag::Physics;

// Each world's hits from its last run.
struct WorldHits
{
    const ecs::World* world = nullptr;
    Vector<HitboxHit2D> hits{tag};
};

Vector<WorldHits*> worlds{tag};

WorldHits* findHits(const ecs::World& world)
{
    for (WorldHits* entry : worlds)
    {
        if (entry->world == &world)
        {
            return entry;
        }
    }
    return nullptr;
}

Vector<HitboxHit2D>& hitsOf(const ecs::World& world)
{
    if (WorldHits* entry = findHits(world))
    {
        return entry->hits;
    }
    WorldHits* entry = create<WorldHits>(tag);
    entry->world = &world;
    worlds.pushBack(entry);
    return entry->hits;
}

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
    Vector<HitboxHit2D>& hits = hitsOf(world);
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
        forgetTeleported(world, entity, kept);
        const ecs::Entity owner = ownerOf(world, entity);
        Stretch stretches[maxStretches];
        const uint32_t count =
            stretchesOf(world, events.span(), hitbox.animationWindow != 0 ? animatorOf2D(world, entity) : owner,
                        hitbox.animationWindow, hitbox.enabled, frame, kept, stretches);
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
    const WorldHits* entry = findHits(world);
    if (entry == nullptr)
    {
        return 0;
    }
    const Vector<HitboxHit2D>& hits = entry->hits;
    std::copy_n(hits.begin(), std::min(hits.size(), into.size()), into.begin());
    return static_cast<uint32_t>(hits.size());
}

void forgetHitboxHits2D(const ecs::World& world)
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

void sweepHitboxes(ecs::World& world, float deltaSeconds, uint64_t frameStartNs)
{
    sweepWorld2D(world, deltaSeconds, frameStartNs);
}

} // namespace crucible::physics2d
