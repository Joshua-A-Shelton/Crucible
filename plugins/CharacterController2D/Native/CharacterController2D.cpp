// The CharacterController2D plugin's module (ADR 0159; the controller of ADR
// 0094): moveCharacter on the Physics2D plugin's mover calls, as the
// CharacterController plugin's does in 3D: the capsule (riding a step
// height above the feet) gathers the planes it touches, solves the move
// against them, and casts what's left, a few times over; then a short circle
// cast down puts the feet on walkable ground. Its own body and triggers are
// left out.

#include "CharacterController2D.h"
#include "Physics2D.h"

#include <crucible/HashMap.h>
#include <crucible/Log.h>
#include <crucible/Memory.h>
#include <crucible/Module.h>
#include <crucible/Transform.h>
#include <crucible/Vector.h>

#include <algorithm>
#include <cmath>

namespace crucible::physics2d::controller {

namespace {

constexpr MemoryTag tag = MemoryTag::Physics;
constexpr uint32_t maxPlanes = 16;
constexpr int moveIterations = 5;
constexpr float groundSkin = 0.02f; // how far below the feet still counts as standing

// What a move keeps for the next.
struct Character
{
    float fallSpeed = 0;
    bool grounded = false;
    Vector2 groundNormal{0, 1};
    bool warned = false; // about its body, once
};

// A world's characters, kept until it's released. Entities gone are dropped
// whenever the list has doubled since the last time.
struct WorldCharacters
{
    const ecs::World* world = nullptr;
    HashMap<uint64_t, Character> characters{tag};
    size_t pruned = 0;
};

Vector<WorldCharacters*> worlds{tag};

void forgetCharacters(const ecs::World& world)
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

void prune(ecs::World& world, WorldCharacters& kept)
{
    Vector<uint64_t> gone(tag);
    for (const auto& entry : kept.characters)
    {
        const ecs::Entity entity{entry.key};
        if (!ecs::isAlive(world, entity) || ecs::read<CharacterController2D>(world, entity) == nullptr)
        {
            gone.pushBack(entry.key);
        }
    }
    for (const uint64_t key : gone)
    {
        kept.characters.erase(key);
    }
    kept.pruned = kept.characters.size();
}

Character& characterOf(ecs::World& world, ecs::Entity entity)
{
    WorldCharacters* kept = nullptr;
    for (WorldCharacters* entry : worlds)
    {
        if (entry->world == &world)
        {
            kept = entry;
            break;
        }
    }
    if (kept == nullptr)
    {
        kept = create<WorldCharacters>(tag);
        kept->world = &world;
        worlds.pushBack(kept);
    }
    if (Character* found = kept->characters.find(entity.value))
    {
        return *found;
    }
    if (kept->characters.size() >= std::max<size_t>(2 * kept->pruned, 64))
    {
        prune(world, *kept);
    }
    return *kept->characters.tryEmplace(entity.value).first;
}

// The capsule the mover casts, from the feet: the CapsuleCollider2D's, its
// bottom cap raised a step height (it rides above the ground, ADR 0094),
// never above its top.
MoverCapsule2D moverCapsule(const CapsuleCollider2D& collider, float stepHeight)
{
    const float radius = std::max(collider.radius, 0.01f);
    const float half = std::max(collider.height - 2 * collider.radius, 0.0f) * 0.5f;
    const Vector2 top = collider.offset + Vector2{0, half};
    Vector2 bottom = collider.offset + Vector2{0, -half + std::max(stepHeight, 0.0f)};
    bottom.y = std::min(bottom.y, top.y);
    return {bottom, top, radius};
}

// Feet up onto higher ground and down to lower ground eased over the step
// smoothing, as in 3D (nine-tenths of the way in that time, the same at any
// frame rate); landing from a fall isn't.
float settle(float feet, float ground, const CharacterController2D& controller, bool wasGrounded, float seconds)
{
    if (!wasGrounded || controller.stepSmoothing <= 0 || seconds <= 0)
    {
        return ground;
    }
    return feet + (ground - feet) * (1 - std::exp(-seconds * 2.302585f / controller.stepSmoothing));
}

// Too steep to walk up: a wall, pushing only sideways, so the solver
// doesn't slide the character up it.
void flattenWalls(std::span<MoverPlane2D> planes, float walkable)
{
    for (MoverPlane2D& plane : planes)
    {
        if (plane.normal.y > 0 && plane.normal.y < walkable && std::fabs(plane.normal.x) > 1e-4f)
        {
            plane.normal = {plane.normal.x > 0 ? 1.0f : -1.0f, 0};
        }
    }
}

// Dynamic bodies the character walked into are pushed: an impulse along
// each plane to stop closing on it. The planes were gathered at
// `gatheredAt`, before the last cast; the push is from where the character
// ended up.
void pushBodies(ecs::World& world, std::span<const MoverPlane2D> planes, Vector2 gatheredAt, Vector2 at,
                Vector2 velocity)
{
    for (const MoverPlane2D& plane : planes)
    {
        const Vector2 point = at + (plane.point - gatheredAt);
        const Vector2 normal = -plane.normal;
        const float impulse = stoppingImpulse2D(world, plane.entity, point, normal, velocity);
        if (impulse > 0)
        {
            applyImpulse(world, plane.entity, normal * impulse, point);
        }
    }
}

} // namespace

CharacterMove2D moveCharacter(ecs::World& world, ecs::Entity entity, Vector2 displacement, float seconds)
{
    scenes::Transform2D* transform = ecs::get<scenes::Transform2D>(world, entity);
    if (transform == nullptr)
    {
        return {};
    }
    const CharacterController2D* controller = ecs::read<CharacterController2D>(world, entity);
    const CapsuleCollider2D* collider = ecs::read<CapsuleCollider2D>(world, entity);
    const RigidBody2D* body = ecs::read<RigidBody2D>(world, entity);
    const bool hasBody = collider != nullptr && body != nullptr;
    // No character, one without its body, or before the physics has a world
    // (while editing): it just moves.
    if (controller == nullptr || !hasBody || !simulates2D(world))
    {
        if (controller != nullptr && !hasBody)
        {
            Character& character = characterOf(world, entity);
            if (!character.warned)
            {
                character.warned = true;
                log::warning("CharacterController2D: entity %llu has no CapsuleCollider2D and RigidBody2D; it moves "
                             "without colliding",
                             static_cast<unsigned long long>(entity.value));
            }
        }
        transform->position = transform->position + displacement;
        return {transform->position, false, {0, 1}, 0};
    }
    Character& character = characterOf(world, entity);
    if (body->kind == physics::BodyKind::Dynamic && !character.warned)
    {
        character.warned = true;
        log::warning(
            "CharacterController2D: its RigidBody2D is Dynamic; a character's body must be Kinematic (entity %llu)",
            static_cast<unsigned long long>(entity.value));
    }
    const float time = std::max(seconds, 0.0f);
    // Falling: off the ground, or going up; on it, the fall's over.
    if (!character.grounded || character.fallSpeed > 0)
    {
        character.fallSpeed += gravity.y * controller->gravityScale * time;
    }
    else
    {
        character.fallSpeed = 0;
    }
    const float walkable = std::cos(std::clamp(controller->slopeLimit, 0.0f, 1.5707963f));
    const MoverCapsule2D capsule = moverCapsule(*collider, controller->stepHeight);
    const physics::QueryFilter filter{body->mask, entity, false};

    const Vector2 start = transform->position;
    const Vector2 target = start + displacement + Vector2{0, character.fallSpeed * time};
    Vector2 at = start;
    MoverPlane2D planes[maxPlanes];
    uint32_t planeCount = 0;
    Vector2 gatheredAt = at;
    for (int iteration = 0; iteration < moveIterations; ++iteration)
    {
        gatheredAt = at;
        planeCount = std::min(moverPlanes(world, capsule, at, filter, planes), maxPlanes);
        const std::span<MoverPlane2D> touching(planes, planeCount);
        flattenWalls(touching, walkable);
        const Vector2 solved = solveMover2D(target - at, touching);
        const MoverHit2D hit = castMover(world, capsule, at, solved, filter);
        const Vector2 moved = solved * hit.fraction;
        at = at + moved;
        if (length(moved) < 0.001f)
        {
            break;
        }
    }
    // A head against a ceiling stops going up.
    if (character.fallSpeed > 0 && at.y - start.y < character.fallSpeed * time * 0.5f)
    {
        character.fallSpeed = 0;
    }

    // The ground: a circle a little smaller than the capsule cast down from
    // its bottom cap, as far as the feet ride (and, standing, a step more,
    // to follow it down stairs and slopes); over an edge, a ray straight
    // down from the middle.
    const bool wasGrounded = character.grounded;
    character.grounded = false;
    character.groundNormal = {0, 1};
    if (character.fallSpeed <= 0)
    {
        const float radius = capsule.radius * 0.95f;
        const float ride = capsule.bottom.y - radius;
        const float reach = ride + groundSkin + (wasGrounded ? controller->stepHeight : 0.0f);
        const Vector2 from = at + Vector2{0, capsule.bottom.y};
        const RayHit2D ground = shapeCast(world, {ShapeKind2D::Circle, {radius, 0}}, from, 0, {0, -1}, reach, filter);
        if (ground.hit && ground.normal.y >= walkable)
        {
            at.y = settle(at.y, from.y - ground.distance - radius, *controller, wasGrounded, time);
            character.grounded = true;
            character.groundNormal = ground.normal;
        }
        else
        {
            const Vector2 middle = at + Vector2{0, ride};
            const RayHit2D below = raycast(world, middle, {0, -1}, ride + reach, filter);
            if (below.hit && below.normal.y >= walkable)
            {
                at.y = settle(at.y, middle.y - below.distance, *controller, wasGrounded, time);
                character.grounded = true;
                character.groundNormal = below.normal;
            }
        }
        if (character.grounded)
        {
            character.fallSpeed = 0;
        }
    }
    if (time > 0)
    {
        pushBodies(world, std::span<const MoverPlane2D>(planes, planeCount), gatheredAt, at, (at - start) * (1 / time));
    }
    transform->position = at;
    return {at, character.grounded, character.groundNormal, character.fallSpeed};
}

void launchCharacter(ecs::World& world, ecs::Entity entity, float upwardSpeed)
{
    Character& character = characterOf(world, entity);
    character.fallSpeed = upwardSpeed;
    character.grounded = false;
}

void registerCharacterController2D()
{
    // The Physics2D plugin's components, read here by the IDs its
    // registration gave their names.
    ecs::registerComponent<RigidBody2D>("Crucible.Physics2D.RigidBody2D");
    ecs::registerComponent<CapsuleCollider2D>("Crucible.Physics2D.CapsuleCollider2D");
    ecs::registerComponent<CharacterController2D>("Crucible.Physics2D.CharacterController2D");
    // A world's characters go with it (the core's general hook, ADR 0156).
    ecs::addWorldReleased(forgetCharacters);
}

void unregisterCharacterController2D()
{
    ecs::removeWorldReleased(forgetCharacters);
}

} // namespace crucible::physics2d::controller

CRUCIBLE_MODULE_EXPORT bool crucibleModuleStart()
{
    crucible::linkEngineComponents();
    crucible::physics2d::controller::registerCharacterController2D();
    return true;
}

CRUCIBLE_MODULE_EXPORT void crucibleModuleStop()
{
    crucible::physics2d::controller::unregisterCharacterController2D();
}
