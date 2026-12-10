#pragma once

// What the Box3D tests share (ADR 0085): a world with bodies, run tick by
// tick and frame by frame as the loop runs the physics systems.

#include "SubsystemTestSupport.h"

#include "CharacterController.h"
#include "Physics3D.h"
#include <crucible/DebugLines.h>
#include <crucible/Transform.h>

#include <doctest/doctest.h>

#include <algorithm>
#include <cmath>
#include <vector>

namespace crucible::physics::testing {

constexpr double tickSeconds = 1.0 / 60;

// A collider of any kind, as the tests write one (the Collider before ADR
// 0157): added as the component of its shape, a capsule's size.y between its
// caps' centers.
struct Collider
{
    ShapeKind shape = ShapeKind::Box;
    Vector3 size{};
    Vector3 offset{};
    float friction = 0;
    float restitution = 0;
    bool isTrigger = false;
    assets::AssetId mesh{};
    int32_t meshIndex = 0;
    bool generateIfMissing = false;
};

// The component a test collider is added as.
inline ecs::ComponentId componentOf(ShapeKind shape)
{
    switch (shape)
    {
    case ShapeKind::Sphere:
        return ecs::componentIdOf<SphereCollider>;
    case ShapeKind::Capsule:
        return ecs::componentIdOf<CapsuleCollider>;
    case ShapeKind::Convex:
        return ecs::componentIdOf<ConvexCollider>;
    case ShapeKind::Mesh:
        return ecs::componentIdOf<MeshCollider>;
    default:
        return ecs::componentIdOf<BoxCollider>;
    }
}

inline void setCollider(ecs::World& world, ecs::Entity entity, const Collider& c)
{
    switch (c.shape)
    {
    case ShapeKind::Sphere:
        *ecs::get<SphereCollider>(world, entity) = {c.size.x, c.offset, c.friction, c.restitution, c.isTrigger};
        break;
    case ShapeKind::Capsule:
        *ecs::get<CapsuleCollider>(world, entity) = {c.size.x,   c.size.y + 2 * c.size.x, c.offset,
                                                     c.friction, c.restitution,           c.isTrigger};
        break;
    case ShapeKind::Convex:
        *ecs::get<ConvexCollider>(world, entity) = {c.mesh,     c.meshIndex,   c.generateIfMissing, c.offset,
                                                    c.friction, c.restitution, c.isTrigger};
        break;
    case ShapeKind::Mesh:
        *ecs::get<MeshCollider>(world, entity) = {c.mesh,     c.meshIndex,   c.generateIfMissing,
                                                  c.friction, c.restitution, c.isTrigger};
        break;
    default:
        *ecs::get<BoxCollider>(world, entity) = {c.size, c.offset, c.friction, c.restitution, c.isTrigger};
        break;
    }
}

struct Scene
{
    ecs::World* world = nullptr;
    uint64_t frame = 1;

    Scene()
    {
        registerPhysics();
        controller::registerCharacterController();
        scenes::registerTransforms();
        world = ecs::createWorld();
    }

    ~Scene()
    {
        releasePhysics(*world);
        ecs::destroyWorld(world);
    }

    Scene(const Scene&) = delete;
    Scene& operator=(const Scene&) = delete;

    // A collider (static, alone) or a body, at a place.
    ecs::Entity add(Collider collider, Vector3 at, const RigidBody* body = nullptr, Vector3 scale = {1, 1, 1})
    {
        Vector<ecs::ComponentId> set(MemoryTag::General);
        set.pushBack(componentOf(collider.shape));
        set.pushBack(ecs::componentIdOf<scenes::LocalTransform>);
        set.pushBack(ecs::componentIdOf<scenes::WorldTransform>);
        if (body != nullptr)
        {
            set.pushBack(ecs::componentIdOf<RigidBody>);
        }
        const ecs::Entity entity = ecs::createEntity(*world, set.span());
        setCollider(*world, entity, collider);
        *ecs::get<scenes::LocalTransform>(*world, entity) = {at, Quaternion::identity(), scale};
        if (body != nullptr)
        {
            *ecs::get<RigidBody>(*world, entity) = *body;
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

    // One fixed tick: sync, step, write back.
    void tick()
    {
        run(syncSystemName);
        run(stepSystemName);
        run(writeBackSystemName);
    }

    // A frame of `ticks` ticks, then the interpolation at `alpha`.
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

    Vector3 position(ecs::Entity entity) const
    {
        return ecs::read<scenes::LocalTransform>(*world, entity)->position;
    }

    std::vector<ContactEvent> events() const
    {
        std::vector<ContactEvent> found(contacts(*world, {}));
        (void)contacts(*world, found);
        return found;
    }
};

inline Collider box(Vector3 size)
{
    return {ShapeKind::Box, size, {}, 0.6f, 0, false, {}, 0};
}

inline Collider sphere(float radius)
{
    return {ShapeKind::Sphere, {radius, 0, 0}, {}, 0.6f, 0, false, {}, 0};
}

inline RigidBody dynamic(float mass = 1)
{
    return {BodyKind::Dynamic, mass, {}, {}, 1, 1, allLayers};
}

// A character (ADR 0091, 0156): a capsule 0.4 m by 1 m between its caps
// above 0.3 m steps, down to its feet at `at`, on a Kinematic body; 45
// degree slopes, falling under gravity.
inline ecs::Entity character(Scene& scene, Vector3 at, float gravityScale = 1)
{
    const ecs::ComponentId set[] = {ecs::componentIdOf<CharacterController>, ecs::componentIdOf<RigidBody>,
                                    ecs::componentIdOf<CapsuleCollider>, ecs::componentIdOf<scenes::LocalTransform>,
                                    ecs::componentIdOf<scenes::WorldTransform>};
    const ecs::Entity entity = ecs::createEntity(*scene.world, set);
    *ecs::get<CharacterController>(*scene.world, entity) = {0.3f, 0.785398f, gravityScale, 0};
    *ecs::get<RigidBody>(*scene.world, entity) = {BodyKind::Kinematic, 1, {}, {}, 1, 1, allLayers};
    // Box3D's default friction, which its own body had before.
    *ecs::get<CapsuleCollider>(*scene.world, entity) = {0.4f, 2.1f, {0, 1.05f, 0}, 0.6f, 0, false};
    *ecs::get<scenes::LocalTransform>(*scene.world, entity) = {at, Quaternion::identity(), {1, 1, 1}};
    return entity;
}

// A character's moves, one a tick, each followed by the tick (so its body
// follows, and bodies move); the last move's result.
inline CharacterMove walk(Scene& scene, ecs::Entity entity, Vector3 perMove, int moves)
{
    CharacterMove last{};
    for (int i = 0; i < moves; ++i)
    {
        last = controller::moveCharacter(*scene.world, entity, perMove, static_cast<float>(tickSeconds));
        scene.step();
    }
    return last;
}

// Gives an entity a Joint (ADR 0092).
inline void join(Scene& scene, ecs::Entity entity, const Joint& joint)
{
    if (ecs::read<Joint>(*scene.world, entity) == nullptr)
    {
        ecs::addComponent(*scene.world, entity, ecs::componentIdOf<Joint>);
    }
    *ecs::get<Joint>(*scene.world, entity) = joint;
}

// How far a body has turned from upright: the angle between its up and the world's.
inline float tilt(Scene& scene, ecs::Entity entity)
{
    const Vector3 up = rotate(Vector3{0, 1, 0}, bodyPose(*scene.world, entity).rotation);
    return std::acos(std::clamp(up.y, -1.0f, 1.0f));
}

// The ground: a static box whose top is at y = 0.
inline ecs::Entity ground(Scene& scene)
{
    return scene.add(box({40, 1, 40}), {0, -0.5f, 0});
}

} // namespace crucible::physics::testing
