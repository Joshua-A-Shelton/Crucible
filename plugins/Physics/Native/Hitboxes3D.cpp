// The Physics plugin's 3D hitboxes (ADR 0096, 0156): each frame, each
// active Hitbox swept from where it was to where it is, through Box3D's
// shapeCastAll, on the core's shared bookkeeping (crucible/HitboxSweeps.h):
// last frame's place carried to this one's as a screw, a steady turn about
// an axis with a steady slide along it, cast in pieces turning at most
// hitboxes::maxPieceTurn.

#include "Physics3D.h"

#include <crucible/Animation.h>
#include <crucible/HashMap.h>
#include <crucible/HitboxSweeps.h>
#include <crucible/Memory.h>
#include <crucible/Systems.h>
#include <crucible/Transform.h>
#include <crucible/TransformParts.h>
#include <crucible/Vector.h>

#include <algorithm>
#include <cmath>

namespace crucible::physics {

namespace {

using namespace hitboxes;

constexpr MemoryTag tag = MemoryTag::Physics;

// Each world's hits from its last run.
struct WorldHits
{
    const ecs::World* world = nullptr;
    Vector<HitboxHit> hits{tag};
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

Vector<HitboxHit>& hitsOf(const ecs::World& world)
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

QueryShape scaled(const Hitbox& hitbox, Vector3 scale)
{
    const Vector3 s{std::fabs(scale.x), std::fabs(scale.y), std::fabs(scale.z)};
    const float largest = std::max({s.x, s.y, s.z});
    switch (hitbox.shape)
    {
    case ShapeKind::Box:
        return {hitbox.shape, {hitbox.size.x * s.x, hitbox.size.y * s.y, hitbox.size.z * s.z}};
    case ShapeKind::Sphere:
        return {hitbox.shape, {hitbox.size.x * largest, 0, 0}};
    case ShapeKind::Capsule:
        return {hitbox.shape, {hitbox.size.x * largest, hitbox.size.y * largest, 0}};
    default:
        return {hitbox.shape, hitbox.size}; // not a query shape: finds nothing
    }
}

// Last frame's place carried to this one's: turned by `turn` about the axis
// through `center`, slid by `slide` along it; without a turn, moved by
// `slide`.
struct Screw
{
    Vector3 from;
    Quaternion fromRotation;
    Quaternion turn = Quaternion::identity();
    float angle = 0;
    Vector3 center{};
    Vector3 slide{};

    Vector3 positionAt(float share) const
    {
        if (angle == 0)
        {
            return from + slide * share;
        }
        return rotate(from - center, slerp(Quaternion::identity(), turn, share)) + center + slide * share;
    }

    Quaternion rotationAt(float share) const
    {
        return normalize(slerp(Quaternion::identity(), turn, share) * fromRotation);
    }
};

Screw screwBetween(Vector3 p0, Quaternion q0, Vector3 p1, Quaternion q1)
{
    Screw screw{p0, q0};
    screw.slide = p1 - p0;
    Quaternion turn = normalize(q1 * conjugate(q0)); // q1 = turn after q0
    if (turn.w < 0)
    {
        turn = {-turn.x, -turn.y, -turn.z, -turn.w}; // the short way
    }
    const float sinHalf = length(Vector3{turn.x, turn.y, turn.z});
    const float angle = 2 * std::atan2(sinHalf, turn.w);
    screw.turn = turn;
    if (angle < 1e-4f)
    {
        screw.turn = Quaternion::identity();
        return screw;
    }
    const Vector3 axis = Vector3{turn.x, turn.y, turn.z} * (1.0f / sinHalf);
    // p1 = turned p0 + t; t's part along the axis is the slide, and the
    // part across it places the axis: (I - R) center = across.
    const Vector3 t = p1 - rotate(p0, turn);
    const Vector3 along = axis * dot(t, axis);
    const Vector3 across = t - along;
    const Vector3 u =
        normalize(std::fabs(axis.x) < 0.9f ? cross(axis, Vector3{1, 0, 0}) : cross(axis, Vector3{0, 1, 0}));
    const Vector3 w = cross(axis, u);
    // In (u, w), R is [[a, -b], [b, a]]: R u = a u + b w.
    const Vector3 turnedU = rotate(u, turn);
    const float a = dot(turnedU, u), b = dot(turnedU, w);
    const float tu = dot(across, u), tw = dot(across, w);
    const float det = (1 - a) * (1 - a) + b * b;
    screw.center = u * (((1 - a) * tu - b * tw) / det) + w * ((b * tu + (1 - a) * tw) / det);
    screw.slide = along;
    screw.angle = angle;
    return screw;
}

struct Sweep
{
    ecs::Entity hitbox;
    ecs::Entity owner;
    QueryShape shape;
    QueryFilter filter;
    Screw motion;
};

void sweepStretch(ecs::World& world, const Sweep& sweep, const Stretch& stretch, const FrameSpan& frame, Kept& kept,
                  Vector<RayHit>& found, Vector<HitboxHit>& hits)
{
    if (stretch.fresh)
    {
        kept.struck.clear();
    }
    const uint32_t pieces = piecesFor(sweep.motion.angle * (stretch.to - stretch.from));
    for (uint32_t i = 0; i < pieces; ++i)
    {
        const float s0 = stretch.from + (stretch.to - stretch.from) * static_cast<float>(i) / pieces;
        const float s1 = stretch.from + (stretch.to - stretch.from) * static_cast<float>(i + 1) / pieces;
        const Vector3 p0 = sweep.motion.positionAt(s0);
        Vector3 direction = sweep.motion.positionAt(s1) - p0;
        float distance = length(direction);
        if (distance > 1e-6f)
        {
            direction = direction * (1.0f / distance);
        }
        else
        {
            direction = {0, 0, 1};
            distance = 0; // an overlap where it is
        }
        const Quaternion turn = sweep.motion.rotationAt((s0 + s1) * 0.5f);
        uint32_t count = shapeCastAll(world, sweep.shape, p0, turn, direction, distance, sweep.filter, found.span());
        if (count > found.size())
        {
            found.resize(count);
            count = shapeCastAll(world, sweep.shape, p0, turn, direction, distance, sweep.filter, found.span());
        }
        for (uint32_t j = 0; j < count && j < found.size(); ++j)
        {
            const RayHit& hit = found[j];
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

void sweepWorld(ecs::World& world, float deltaSeconds, uint64_t frameStartNs)
{
    Vector<HitboxHit>& hits = hitsOf(world);
    const uint64_t run = beginRun(world, HitboxSet::Hitboxes3D);
    hits.clear();
    const FrameSpan frame{frameStartNs, deltaSeconds};
    const Vector<animation::AnimationEvent> events = frameEvents(world);
    Vector<RayHit> found(tag);
    found.resize(16);
    for (const ecs::Entity entity : entitiesWith<Hitbox>(world))
    {
        const Hitbox hitbox = *ecs::read<Hitbox>(world, entity);
        const TransformParts now = decompose(scenes::computeWorldTransform(world, entity));
        Kept& kept = keptFor(world, HitboxSet::Hitboxes3D, entity, run);
        forgetTeleported(world, entity, kept);
        const ecs::Entity owner = ownerOf(world, entity);
        Stretch stretches[maxStretches];
        const uint32_t count =
            stretchesOf(world, events.span(), owner, hitbox.animationWindow, hitbox.enabled, frame, kept, stretches);
        const Sweep sweep{entity,
                          owner,
                          scaled(hitbox, now.scale),
                          {hitbox.mask, entity, true},
                          screwBetween(kept.placed ? kept.position : now.position,
                                       kept.placed ? kept.rotation : now.rotation, now.position, now.rotation)};
        for (uint32_t i = 0; i < count; ++i)
        {
            sweepStretch(world, sweep, stretches[i], frame, kept, found, hits);
        }
        kept.placed = true;
        kept.position = now.position;
        kept.rotation = now.rotation;
    }
    endRun(world, HitboxSet::Hitboxes3D, run);
    std::stable_sort(hits.begin(), hits.end(),
                     [](const HitboxHit& a, const HitboxHit& b) { return a.timestamp < b.timestamp; });
}

void system3D(const loop::SystemContext& context, void*)
{
    if (context.world != nullptr)
    {
        sweepWorld(*context.world, static_cast<float>(context.deltaSeconds), context.frameStartNs);
    }
}

constexpr std::string_view afterBoneAttachments[] = {animation::boneAttachmentSystemName};

} // namespace

void registerHitboxes()
{
    ecs::registerComponent<Hitbox>("Crucible.Physics.Hitbox");
    loop::registerDefaultSystem({.name = hitboxSystemName,
                                 .phase = "Animation",
                                 .function = system3D,
                                 .after = afterBoneAttachments,
                                 .gameplay = true});
}

void forgetHitboxHits(const ecs::World& world)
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

uint32_t hitboxHits(const ecs::World& world, std::span<HitboxHit> into)
{
    const WorldHits* all = findHits(world);
    if (all == nullptr)
    {
        return 0;
    }
    std::copy_n(all->hits.begin(), std::min(all->hits.size(), into.size()), into.begin());
    return static_cast<uint32_t>(all->hits.size());
}

void sweepHitboxes(ecs::World& world, float deltaSeconds, uint64_t frameStartNs)
{
    sweepWorld(world, deltaSeconds, frameStartNs);
}

} // namespace crucible::physics
