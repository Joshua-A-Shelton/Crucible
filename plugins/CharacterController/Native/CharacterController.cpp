// The CharacterController plugin's module (ADR 0156; the controller of ADR
// 0091): moveCharacter on the Physics plugin's mover calls, as Box3D's
// sample character moves: the capsule (riding a step height above the feet)
// gathers the planes it touches, solves the move against them, and casts
// what's left, a few times over; then a short sphere cast down puts the
// feet on walkable ground. Its own body and triggers are left out.

#include "CharacterController.h"
#include "Physics3D.h"

#include <crucible/Animation.h>
#include <crucible/HashMap.h>
#include <crucible/Jobs.h>
#include <crucible/Log.h>
#include <crucible/Memory.h>
#include <crucible/Module.h>
#include <crucible/Transform.h>
#include <crucible/Vector.h>

#include <algorithm>
#include <cmath>

namespace crucible::physics::controller {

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
    Vector3 groundNormal{0, 1, 0};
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
        if (!ecs::isAlive(world, entity) || ecs::read<CharacterController>(world, entity) == nullptr)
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

// The capsule the mover casts, from the feet: the CapsuleCollider's, its
// bottom cap raised a step height (it rides above the ground, ADR 0091),
// never above its top.
MoverCapsule moverCapsule(const CapsuleCollider& collider, float stepHeight)
{
    const float radius = std::max(collider.radius, 0.01f);
    const float half = std::max(collider.height - 2 * collider.radius, 0.0f) * 0.5f;
    const Vector3 top = collider.offset + Vector3{0, half, 0};
    Vector3 bottom = collider.offset + Vector3{0, -half + std::max(stepHeight, 0.0f), 0};
    bottom.y = std::min(bottom.y, top.y);
    return {bottom, top, radius};
}

// The feet's height on ground found at `ground`: up onto a step or down to
// the one below eased over the step smoothing, so a character rises and
// settles rather than snaps (an exponential approach, nine-tenths of the way
// in that time, the same at any frame rate). Going down, the feet float
// briefly above the lower ground; the ground cast reaches a step below
// them, so they stay grounded. Landing from a fall isn't eased.
float settle(float feet, float ground, const CharacterController& controller, bool wasGrounded, float seconds)
{
    if (!wasGrounded || controller.stepSmoothing <= 0 || seconds <= 0)
    {
        return ground;
    }
    const float closed = 1 - std::exp(-seconds * 2.302585f / controller.stepSmoothing);
    return feet + (ground - feet) * closed;
}

// Too steep to walk up: a wall, pushing only sideways, so the solver
// doesn't slide the character up it.
void flattenWalls(std::span<MoverPlane> planes, float walkable)
{
    for (MoverPlane& plane : planes)
    {
        if (plane.normal.y > 0 && plane.normal.y < walkable)
        {
            const float side = std::sqrt(plane.normal.x * plane.normal.x + plane.normal.z * plane.normal.z);
            if (side > 1e-4f)
            {
                plane.normal = {plane.normal.x / side, 0, plane.normal.z / side};
            }
        }
    }
}

// Dynamic bodies the character walked into are pushed (as Box3D's sample
// does): an impulse along each plane to stop closing on it. The planes were
// gathered at `gatheredAt`, before the last cast; the push is from where
// the character ended up.
void pushBodies(ecs::World& world, std::span<const MoverPlane> planes, Vector3 gatheredAt, Vector3 at, Vector3 velocity)
{
    for (const MoverPlane& plane : planes)
    {
        const Vector3 point = at + (plane.point - gatheredAt);
        const Vector3 normal = -plane.normal;
        const float impulse = stoppingImpulse(world, plane.entity, point, normal, velocity);
        if (impulse > 0)
        {
            applyImpulse(world, plane.entity, normal * impulse, point);
        }
    }
}

// One character's move, in three steps, so that moveAll can take the middle
// one on many threads: prepareMove finds it, solveMove works it out, and
// finishMove pushes what it met and writes where it ended up.
struct Moving
{
    ecs::Entity entity;
    Vector3 displacement;
    float seconds = 0;
    scenes::LocalTransform* transform = nullptr; // null: there's nothing to move
    const CharacterController* controller = nullptr;
    const CapsuleCollider* collider = nullptr;
    const RigidBody* body = nullptr;
    Character* character = nullptr; // null: it just moves
    Vector3 start;
    Vector3 at;
    Vector3 gatheredAt; // where the planes were gathered, before the last cast
    MoverPlane planes[maxPlanes];
    uint32_t planeCount = 0;
};

void prepareMove(ecs::World& world, Moving& move)
{
    move.planeCount = 0;
    move.character = nullptr;
    move.transform = ecs::get<scenes::LocalTransform>(world, move.entity);
    if (move.transform == nullptr)
    {
        return;
    }
    move.start = move.at = move.transform->position;
    move.controller = ecs::read<CharacterController>(world, move.entity);
    move.collider = ecs::read<CapsuleCollider>(world, move.entity);
    move.body = ecs::read<RigidBody>(world, move.entity);
    const bool hasBody = move.collider != nullptr && move.body != nullptr;
    // No character, one without its body, or before the physics has a world
    // (while editing): it just moves.
    if (move.controller == nullptr || !hasBody || !simulates(world))
    {
        if (move.controller != nullptr && !hasBody)
        {
            Character& character = characterOf(world, move.entity);
            if (!character.warned)
            {
                character.warned = true;
                log::warning("CharacterController: entity %llu has no CapsuleCollider and RigidBody; it moves "
                             "without colliding",
                             static_cast<unsigned long long>(move.entity.value));
            }
        }
        return;
    }
    move.character = &characterOf(world, move.entity);
    if (move.body->kind == BodyKind::Dynamic && !move.character->warned)
    {
        move.character->warned = true;
        log::warning(
            "CharacterController: its RigidBody is Dynamic; a character's body must be Kinematic (entity %llu)",
            static_cast<unsigned long long>(move.entity.value));
    }
}

// Only asks the physics and changes only this character, so any thread may
// run it while nothing else changes the world.
void solveMove(ecs::World& world, Moving& move)
{
    if (move.character == nullptr)
    {
        move.at = move.start + move.displacement;
        return;
    }
    Character& character = *move.character;
    const CharacterController& controller = *move.controller;
    const CapsuleCollider& collider = *move.collider;
    const float time = move.seconds;
    // Falling: off the ground, or going up; on it, the fall's over.
    if (!character.grounded || character.fallSpeed > 0)
    {
        character.fallSpeed += gravity.y * controller.gravityScale * time;
    }
    else
    {
        character.fallSpeed = 0;
    }
    const float limit = std::clamp(controller.slopeLimit, 0.0f, 1.5707963f);
    const float walkable = std::cos(limit);
    const MoverCapsule capsule = moverCapsule(collider, controller.stepHeight);
    const QueryFilter filter{move.body->mask, move.entity, false};

    const Vector3 start = move.start;
    const Vector3 target = start + move.displacement + Vector3{0, character.fallSpeed * time, 0};
    Vector3 at = start;
    for (int iteration = 0; iteration < moveIterations; ++iteration)
    {
        move.gatheredAt = at;
        move.planeCount = std::min(moverPlanes(world, capsule, at, filter, move.planes), maxPlanes);
        const std::span<MoverPlane> touching(move.planes, move.planeCount);
        flattenWalls(touching, walkable);
        const Vector3 solved = solveMover(target - at, touching);
        const MoverHit hit = castMover(world, capsule, at, solved, filter);
        const Vector3 moved = solved * hit.fraction;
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

    // The ground: a sphere a little smaller than the capsule cast down from
    // its bottom cap, as far as the feet ride (and, standing, a step more,
    // to follow it down stairs and slopes).
    const bool wasGrounded = character.grounded;
    character.grounded = false;
    character.groundNormal = {0, 1, 0};
    if (character.fallSpeed <= 0)
    {
        const float radius = capsule.radius * 0.95f;
        const float ride = capsule.bottom.y - radius;
        const float reach = ride + groundSkin + (wasGrounded ? controller.stepHeight : 0.0f);
        const Vector3 from = at + Vector3{0, capsule.bottom.y, 0};
        const RayHit ground = shapeCast(world, {ShapeKind::Sphere, {radius, 0, 0}}, from, Quaternion::identity(),
                                        {0, -1, 0}, reach, filter);
        if (ground.hit && ground.normal.y >= walkable)
        {
            at.y = settle(at.y, from.y - ground.distance - radius, controller, wasGrounded, time);
            character.grounded = true;
            character.groundNormal = ground.normal;
            character.fallSpeed = 0;
        }
        else
        {
            // Over an edge the sphere meets its corner, too steep to stand
            // on: a ray straight down from the middle finds the step below.
            const Vector3 middle = at + Vector3{0, ride, 0};
            const RayHit below = raycast(world, middle, {0, -1, 0}, ride + reach, filter);
            if (below.hit && below.normal.y >= walkable && below.distance <= ride + reach)
            {
                at.y = settle(at.y, middle.y - below.distance, controller, wasGrounded, time);
                character.grounded = true;
                character.groundNormal = below.normal;
                character.fallSpeed = 0;
            }
        }
    }
    move.at = at;
}

CharacterMove finishMove(ecs::World& world, const Moving& move)
{
    if (move.transform == nullptr)
    {
        return {};
    }
    move.transform->position = move.at;
    if (move.character == nullptr)
    {
        return {move.at, false, {0, 1, 0}, 0};
    }
    if (move.seconds > 0)
    {
        pushBodies(world, std::span<const MoverPlane>(move.planes, move.planeCount), move.gatheredAt, move.at,
                   (move.at - move.start) * (1 / move.seconds));
    }
    return {move.at, move.character->grounded, move.character->groundNormal, move.character->fallSpeed};
}

// moveAll's, kept so a crowd's moves allocate nothing once it has been moved.
Vector<Moving> moves{tag};
HashMap<uint64_t, uint32_t> listed{tag};

} // namespace

CharacterMove moveCharacter(ecs::World& world, ecs::Entity entity, Vector3 displacement, float seconds)
{
    Moving move;
    move.entity = entity;
    move.displacement = displacement;
    move.seconds = std::max(seconds, 0.0f);
    prepareMove(world, move);
    solveMove(world, move);
    return finishMove(world, move);
}

ecs::Entity moveAll(ecs::World& world, std::span<const ecs::Entity> characters, std::span<const Vector3> displacements,
                    float seconds, std::span<CharacterMove> results)
{
    const size_t count = std::min(characters.size(), displacements.size());
    listed.clear();
    for (size_t i = 0; i < count; ++i)
    {
        if (!listed.tryEmplace(characters[i].value, 0u).second)
        {
            return characters[i];
        }
    }
    moves.resize(count);
    for (size_t i = 0; i < count; ++i)
    {
        moves[i].entity = characters[i];
        moves[i].displacement = displacements[i];
        moves[i].seconds = std::max(seconds, 0.0f);
        prepareMove(world, moves[i]);
    }
    // A character met for the first time may have moved the others in memory.
    for (Moving& move : moves)
    {
        if (move.character != nullptr)
        {
            move.character = &characterOf(world, move.entity);
        }
    }
    // Characters don't meet each other's moves until the physics steps, so
    // they can be worked out in any order. Pushes change the bodies' speeds,
    // which the next push reads: those are in order, as one by one.
    jobs::parallelFor(
        static_cast<uint32_t>(count), 0,
        [](void* data, uint32_t begin, uint32_t end) {
            for (uint32_t i = begin; i < end; ++i)
            {
                solveMove(*static_cast<ecs::World*>(data), moves[i]);
            }
        },
        &world);
    for (size_t i = 0; i < count; ++i)
    {
        const CharacterMove moved = finishMove(world, moves[i]);
        if (i < results.size())
        {
            results[i] = moved;
        }
    }
    return ecs::nullEntity;
}

void launchCharacter(ecs::World& world, ecs::Entity entity, float upwardSpeed)
{
    Character& character = characterOf(world, entity);
    character.fallSpeed = upwardSpeed;
    character.grounded = false;
}

namespace {

void rootMotion(ecs::World& world, ecs::Entity entity, Vector3 displacement, float seconds)
{
    (void)moveCharacter(world, entity, displacement, seconds);
}

} // namespace

void registerCharacterController()
{
    // The Physics plugin's components, read here by the IDs its registration
    // gave their names.
    ecs::registerComponent<RigidBody>("Crucible.Physics.RigidBody");
    ecs::registerComponent<CapsuleCollider>("Crucible.Physics.CapsuleCollider");
    ecs::registerComponent<CharacterController>("Crucible.Physics.CharacterController");
    // Through the core's general hooks (ADR 0156): root motion walks a
    // character; a world's characters go with it.
    animation::installRootMotion(rootMotion);
    ecs::addWorldReleased(forgetCharacters);
}

void unregisterCharacterController()
{
    ecs::removeWorldReleased(forgetCharacters);
    animation::installRootMotion(nullptr);
}

} // namespace crucible::physics::controller

CRUCIBLE_MODULE_EXPORT bool crucibleModuleStart()
{
    crucible::linkEngineComponents();
    crucible::physics::controller::registerCharacterController();
    return true;
}

CRUCIBLE_MODULE_EXPORT void crucibleModuleStop()
{
    crucible::physics::controller::unregisterCharacterController();
}
