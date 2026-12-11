#pragma once

// What the Box2D tests share (ADR 0093): a world of 2D bodies, run tick by
// tick and frame by frame as the loop runs the 2D physics systems.

#include "SubsystemTestSupport.h"

#include "CharacterController2D.h"
#include "Physics2D.h"
#include <crucible/Transform.h>

#include <doctest/doctest.h>

#include <cmath>
#include <vector>

namespace crucible::physics2d::testing {

constexpr double tickSeconds = 1.0 / 60;

struct Scene2D
{
    ecs::World* world = nullptr;
    uint64_t frame = 1;

    Scene2D()
    {
        registerPhysics2D();
        controller::registerCharacterController2D();
        scenes::registerTransforms();
        world = ecs::createWorld();
    }

    ~Scene2D()
    {
        releasePhysics2D(*world);
        ecs::destroyWorld(world);
    }

    Scene2D(const Scene2D&) = delete;
    Scene2D& operator=(const Scene2D&) = delete;

    // A collider of any kind (static, alone) or a body, at a place.
    template <class Collider>
    ecs::Entity add(const Collider& collider, Vector2 at, const RigidBody2D* body = nullptr, float angle = 0)
    {
        const ecs::ComponentId plain[] = {ecs::componentIdOf<Collider>, ecs::componentIdOf<scenes::Transform2D>,
                                          ecs::componentIdOf<scenes::WorldTransform>};
        const ecs::ComponentId bodied[] = {ecs::componentIdOf<Collider>, ecs::componentIdOf<scenes::Transform2D>,
                                           ecs::componentIdOf<scenes::WorldTransform>, ecs::componentIdOf<RigidBody2D>};
        const ecs::Entity entity =
            body != nullptr ? ecs::createEntity(*world, bodied) : ecs::createEntity(*world, plain);
        *ecs::get<Collider>(*world, entity) = collider;
        *ecs::get<scenes::Transform2D>(*world, entity) = {at, angle, {1, 1}, 0};
        if (body != nullptr)
        {
            *ecs::get<RigidBody2D>(*world, entity) = *body;
        }
        return entity;
    }

    void run(std::string_view name, double alpha = 0)
    {
        const int32_t index = test::systemIndex(name);
        REQUIRE(index >= 0);
        const auto function =
            reinterpret_cast<loop::SystemFunction>(loop::nativeSystemFunction(static_cast<uint32_t>(index)));
        const loop::SystemContext context{world, nullptr, frame, tickSeconds, tickSeconds, alpha, 0, 0};
        function(context, loop::nativeSystemUserData(static_cast<uint32_t>(index)));
    }

    void tick()
    {
        run(syncSystemName);
        run(stepSystemName);
        run(writeBackSystemName);
    }

    void step(int ticks = 1, double alpha = 0)
    {
        ++frame;
        for (int i = 0; i < ticks; ++i)
        {
            tick();
        }
        run(interpolateSystemName, alpha);
    }

    void seconds(double time)
    {
        for (int i = static_cast<int>(time / tickSeconds + 0.5); i > 0; --i)
        {
            step();
        }
    }

    const scenes::Transform2D& transform(ecs::Entity entity) const
    {
        return *ecs::read<scenes::Transform2D>(*world, entity);
    }

    std::vector<ContactEvent2D> events() const
    {
        std::vector<ContactEvent2D> found(contacts(*world, {}));
        (void)contacts(*world, found);
        return found;
    }
};

inline BoxCollider2D box2D(Vector2 size)
{
    BoxCollider2D collider{};
    collider.size = size;
    collider.friction = 0.6f;
    return collider;
}

inline CircleCollider2D circle2D(float radius)
{
    CircleCollider2D collider{};
    collider.radius = radius;
    collider.friction = 0.6f;
    return collider;
}

inline RigidBody2D dynamic2D(float mass = 1)
{
    return {physics::BodyKind::Dynamic, mass, {}, 0, 1, 1, physics::allLayers};
}

inline void join2D(Scene2D& scene, ecs::Entity entity, const Joint2D& joint)
{
    if (ecs::read<Joint2D>(*scene.world, entity) == nullptr)
    {
        ecs::addComponent(*scene.world, entity, ecs::componentIdOf<Joint2D>);
    }
    *ecs::get<Joint2D>(*scene.world, entity) = joint;
}

// A 2D character (the CharacterController2D plugin's, ADR 0159): a Kinematic
// body and a capsule 0.4 m round and 2.1 m end to end (1 m between its caps
// above 0.3 m steps), 45 degree slopes, falling under gravity; its feet at
// `at`, on `layers`, colliding with `mask`.
inline ecs::Entity character2D(Scene2D& scene, Vector2 at, float gravityScale = 1, uint32_t layers = 1,
                               uint32_t mask = physics::allLayers)
{
    const ecs::ComponentId set[] = {ecs::componentIdOf<CharacterController2D>, ecs::componentIdOf<RigidBody2D>,
                                    ecs::componentIdOf<CapsuleCollider2D>, ecs::componentIdOf<scenes::Transform2D>,
                                    ecs::componentIdOf<scenes::WorldTransform>};
    const ecs::Entity entity = ecs::createEntity(*scene.world, set);
    *ecs::get<CharacterController2D>(*scene.world, entity) = {0.3f, 0.785398f, gravityScale, 0};
    *ecs::get<RigidBody2D>(*scene.world, entity) = {physics::BodyKind::Kinematic, 1, {}, 0, 1, layers, mask};
    // Box2D's default friction, which its own capsule had before.
    *ecs::get<CapsuleCollider2D>(*scene.world, entity) = {0.4f, 2.1f, {0, 1.05f}, 0.6f, 0, false};
    *ecs::get<scenes::Transform2D>(*scene.world, entity) = {at, 0, {1, 1}, 0};
    return entity;
}

// A character's moves, one a tick, each followed by the tick.
inline CharacterMove2D walk2D(Scene2D& scene, ecs::Entity entity, Vector2 perMove, int moves)
{
    CharacterMove2D last{};
    for (int i = 0; i < moves; ++i)
    {
        last = controller::moveCharacter(*scene.world, entity, perMove, static_cast<float>(tickSeconds));
        scene.step();
    }
    return last;
}

// The ground: a static box whose top is at y = 0.
inline ecs::Entity ground2D(Scene2D& scene)
{
    return scene.add(box2D({40, 1}), {0, -0.5f});
}

} // namespace crucible::physics2d::testing
