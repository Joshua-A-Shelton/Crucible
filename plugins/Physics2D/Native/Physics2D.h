#pragma once

// The official plugin Physics2D (ADR 0159; was the core's 2D physics
// contract, ADR 0093): 2D physics on Box2D, the same shape as the Physics
// plugin's 3D (Physics3D.h, ADR 0156) for entities with a Transform2D:
//   - Components, the data: RigidBody2D, the colliders (one per shape, ADR
//     0159), Joint2D.
//   - Systems, by name: "Physics2D.Sync" (PrePhysics) makes, changes, and
//     removes bodies to match; "Physics2D.Step" (Physics) advances it;
//     "Physics2D.WriteBack" (PostPhysics) writes dynamic bodies back; and
//     once a frame "Physics2D.Interpolate" (Update) sets each dynamic body's
//     Transform2D between its last two ticks. Gameplay systems, like 3D's.
//   - The calls: queries, contacts, and the mover calls a character
//     controller moves on (the CharacterController2D plugin's, ADR 0159).
//
// Box2D's (Box2dPhysics.cpp). Bodies live in the XY plane:
// a Transform2D's position and angle; its depth is left alone. Units are
// meters, seconds, and kilograms; Y is up. Layers and query filters are 3D's
// (the project's 32 named layers, physics::QueryFilter), the core's
// (crucible/Physics.h).
//
// Another official plugin's module calls some of these from its own native
// code (Tilemaps' outlines), so they're exported from the shared module and
// linked from the static one.

#include <crucible/AssetSource.h>
#include <crucible/Ecs.h>
#include <crucible/Expose.h>
#include <crucible/Math.h>
#include <crucible/Physics.h>
#include <crucible/Vector.h>

#include <cstdint>
#include <span>
#include <string_view>

#if defined(Physics2D_Native_STATIC)
#define CRUCIBLE_PHYSICS2D_API
#elif defined(_WIN32)
#if defined(Physics2D_Native_BUILDING)
#define CRUCIBLE_PHYSICS2D_API __declspec(dllexport)
#else
#define CRUCIBLE_PHYSICS2D_API __declspec(dllimport)
#endif
#else
#define CRUCIBLE_PHYSICS2D_API __attribute__((visibility("default")))
#endif

namespace crucible::physics2d {

inline constexpr std::string_view syncSystemName = "Physics2D.Sync";
inline constexpr std::string_view stepSystemName = "Physics2D.Step";
inline constexpr std::string_view writeBackSystemName = "Physics2D.WriteBack";
inline constexpr std::string_view interpolateSystemName = "Physics2D.Interpolate";
inline constexpr std::string_view hitboxSystemName = "Physics2D.Hitboxes";

// 2D gravity (meters per second squared).
inline constexpr Vector2 gravity{0, -9.81f};

// The most points a polygon collider has (Box2D's limit).
inline constexpr int32_t maxPolygonPoints = 8;

// A hitbox's or a query's shape.
enum class CRUCIBLE_EXPOSE ShapeKind2D : uint32_t
{
    Box,     // size: the full extents
    Circle,  // size.x: the radius
    Capsule, // size.x: the radius; size.y: the length between the end caps' centers, along Y
    Polygon, // not a query shape
    Chain,   // not a query shape
};

// An entity simulated by 2D physics; it needs a 2D collider too (on itself).
struct CRUCIBLE_EXPOSE RigidBody2D
{
    physics::BodyKind kind;
    CRUCIBLE_HINT_SHOWN_WHEN(kind, Dynamic) CRUCIBLE_HINT_LIMITS(0, 10000) float mass; // kilograms
    Vector2 linearVelocity;                                                            // meters per second
    float angularVelocity; // radians per second, +X toward +Y
    CRUCIBLE_HINT_SHOWN_WHEN(kind, Dynamic) CRUCIBLE_HINT_RANGE(-2, 2) float gravityScale;
    CRUCIBLE_HINT_LAYERS uint32_t layers; // the layers it's on
    CRUCIBLE_HINT_LAYERS uint32_t mask;   // the layers it collides with
};

// The shape 2D physics sees, in the entity's space: one collider per
// entity, of one of these kinds (ADR 0159, as 3D's, ADR 0157), or one a
// plugin adds (addLoopCollider); with more, physics uses the first in this
// order, then the plugins'. A collider alone is a static body. Each is
// scaled with the entity: a box and a polygon by each axis, a circle's and a
// capsule's radius by the larger.

// A box.
struct CRUCIBLE_EXPOSE BoxCollider2D
{
    Vector2 size;   // its full extents
    Vector2 offset; // from the entity's origin
    CRUCIBLE_HINT_SHOWN_WHEN(isTrigger, false) CRUCIBLE_HINT_RANGE(0, 2) float friction;
    CRUCIBLE_HINT_SHOWN_WHEN(isTrigger, false) CRUCIBLE_HINT_RANGE(0, 1) float restitution; // bounciness
    bool isTrigger; // reports contacts but doesn't collide
};

// A circle.
struct CRUCIBLE_EXPOSE CircleCollider2D
{
    float radius;
    Vector2 offset; // from the entity's origin
    CRUCIBLE_HINT_SHOWN_WHEN(isTrigger, false) CRUCIBLE_HINT_RANGE(0, 2) float friction;
    CRUCIBLE_HINT_SHOWN_WHEN(isTrigger, false) CRUCIBLE_HINT_RANGE(0, 1) float restitution; // bounciness
    bool isTrigger; // reports contacts but doesn't collide
};

// A capsule, upright along Y.
struct CRUCIBLE_EXPOSE CapsuleCollider2D
{
    float radius;
    float height;   // from end to end, its rounded ends included (at least twice its radius)
    Vector2 offset; // from the entity's origin to its middle
    CRUCIBLE_HINT_SHOWN_WHEN(isTrigger, false) CRUCIBLE_HINT_RANGE(0, 2) float friction;
    CRUCIBLE_HINT_SHOWN_WHEN(isTrigger, false) CRUCIBLE_HINT_RANGE(0, 1) float restitution; // bounciness
    bool isTrigger; // reports contacts but doesn't collide
};

// The convex hull of its points (3 to 8), in the entity's space.
struct CRUCIBLE_EXPOSE PolygonCollider2D
{
    Vector2 points[maxPolygonPoints];
    CRUCIBLE_HINT_RANGE(0, 8) int32_t pointCount;
    CRUCIBLE_HINT_SHOWN_WHEN(isTrigger, false) CRUCIBLE_HINT_RANGE(0, 2) float friction;
    CRUCIBLE_HINT_SHOWN_WHEN(isTrigger, false) CRUCIBLE_HINT_RANGE(0, 1) float restitution; // bounciness
    bool isTrigger; // reports contacts but doesn't collide
};

// An imported .crchain's segments (ADR 0095), solid on the right of the
// points' direction: not on dynamic bodies, never a trigger.
struct CRUCIBLE_EXPOSE ChainCollider2D
{
    CRUCIBLE_HINT_ASSET(".crchn") assets::AssetId chain;
    Vector2 offset; // from the entity's origin
    CRUCIBLE_HINT_RANGE(0, 2) float friction;
    CRUCIBLE_HINT_RANGE(0, 1) float restitution; // bounciness
};

enum class CRUCIBLE_EXPOSE JointKind2D : uint32_t
{
    Fixed,    // no relative movement
    Hinge,    // turns about Z, within lowerLimit..upperLimit radians
    Distance, // keeps the anchors lowerLimit..upperLimit meters apart
    Slider,   // moves along axis, within lowerLimit..upperLimit meters, without turning
};

// Joins its entity's body to another's, or (other none) to the world where
// it is when made (ADR 0094, as 3D's, ADR 0092): limits off unless set
// (lower < upper), angles and positions counted from how the bodies sit
// when it's made.
struct CRUCIBLE_EXPOSE Joint2D
{
    JointKind2D kind;
    CRUCIBLE_HINT_ENTITY_WITH(RigidBody2D) ecs::Entity other; // the body it's joined to
    Vector2 anchor;                                           // in this entity's space
    Vector2 otherAnchor;                                      // in the other's
    Vector2 axis;                                             // Slider: in this entity's space
    float lowerLimit;
    float upperLimit;
    // A spring pulling it back to how it sat when made (ADR 0169): every kind.
    CRUCIBLE_HINT_HEADER("Spring") CRUCIBLE_HINT_LIMITS(0, 1000) float springHertz; // stiffness; 0: none
    CRUCIBLE_HINT_RANGE(0, 2) float springDamping; // damping ratio: 1 settles without bouncing
    // A motor: a hinge turns this entity at motorSpeed radians a second, a
    // slider moves it and a distance joint lengthens at motorSpeed meters a second.
    CRUCIBLE_HINT_HEADER("Motor") CRUCIBLE_HINT_SHOWN_WHEN(kind, Hinge, Distance, Slider) float motorSpeed;
    CRUCIBLE_HINT_SHOWN_WHEN(kind, Hinge, Distance, Slider)
    CRUCIBLE_HINT_TOOLTIP("The most it pushes with: newtons, or newton-meters on a hinge; 0: no motor")
    CRUCIBLE_HINT_LIMITS(0, 1000000) float motorMaxForce;
    // Breaking: past either, the joint lets go and broken is set (a frame's
    // breaks are in brokenJoints); clear it to join again. 0: never.
    CRUCIBLE_HINT_HEADER("Breaking") CRUCIBLE_HINT_LIMITS(0, 1000000) float breakForce; // newtons
    CRUCIBLE_HINT_LIMITS(0, 1000000) float breakTorque;                                 // newton-meters
    bool broken; // set when it broke; clear it to join again
};

// A shape for casts and overlaps: Box, Circle, or Capsule, sized as the collider of that shape.
struct CRUCIBLE_EXPOSE QueryShape2D
{
    ShapeKind2D kind;
    Vector2 size;
};

struct CRUCIBLE_EXPOSE RayHit2D
{
    bool hit;
    ecs::Entity entity;
    Vector2 point;
    Vector2 normal;
    float distance;
};

// Two entities that started or stopped touching during this frame's ticks.
struct CRUCIBLE_EXPOSE ContactEvent2D
{
    physics::ContactKind kind;
    bool trigger; // one of them is a trigger
    ecs::Entity a;
    ecs::Entity b;
    Vector2 point;
    Vector2 normal; // from a to b
};

// A 2D shape that strikes (ADR 0096), as physics::Hitbox does in 3D, swept by
// "Physics2D.Hitboxes" (in the Animation phase after
// "Animation.BoneAttachments", while the game plays) in pieces that turn at
// most 15 degrees.
struct CRUCIBLE_EXPOSE Hitbox2D
{
    ShapeKind2D shape;                  // Box, Circle, or Capsule
    Vector2 size;                       // as its collider's, scaled the same way
    CRUCIBLE_HINT_LAYERS uint32_t mask; // the layers it hits
    CRUCIBLE_FORMERLY_NAMED("Window")
    CRUCIBLE_HINT_ANIMATION_WINDOW uint32_t
        animationWindow; // the animation window it's active in; none: whenever enabled
    bool enabled;
};

// A 2D hitbox touching something, timed as physics::HitboxHit is.
struct CRUCIBLE_EXPOSE HitboxHit2D
{
    ecs::Entity hitbox;
    ecs::Entity owner;
    ecs::Entity target; // the collider's entity
    Vector2 point;
    Vector2 normal; // the target's surface there
    uint64_t timestamp;
};

struct CRUCIBLE_EXPOSE BodyPose2D
{
    bool found;
    Vector2 position;
    float angle;
};

// Queries see the last tick's world, as 3D's do (ADR 0090): the first hit
// along a ray (direction normalized), not counting the collider it starts in.
CRUCIBLE_EXPOSE CRUCIBLE_PHYSICS2D_API RayHit2D raycast(ecs::World& world, Vector2 from, Vector2 direction,
                                                        float distance, physics::QueryFilter filter);
// The first hit of a shape swept along a ray; one touching at its start hits at 0.
CRUCIBLE_EXPOSE CRUCIBLE_PHYSICS2D_API RayHit2D shapeCast(ecs::World& world, QueryShape2D shape, Vector2 from,
                                                          float angle, Vector2 direction, float distance,
                                                          physics::QueryFilter filter);
// Every hit of a shape swept along a ray (ADR 0096), nearest first, each
// entity once (where it's first touched), as many as fit; returns how many
// there are. One touching at its start is hit at 0.
CRUCIBLE_EXPOSE uint32_t shapeCastAll(ecs::World& world, QueryShape2D shape, Vector2 from, float angle,
                                      Vector2 direction, float distance, physics::QueryFilter filter,
                                      std::span<RayHit2D> into);
// The entities whose colliders overlap the shape, each once, as many as fit;
// returns how many there are.
CRUCIBLE_EXPOSE uint32_t overlap(ecs::World& world, QueryShape2D shape, Vector2 at, float angle,
                                 physics::QueryFilter filter, std::span<ecs::Entity> into);
// The contact events of every tick since the last frame, as many as fit;
// returns how many there are.
CRUCIBLE_EXPOSE uint32_t contacts(ecs::World& world, std::span<ContactEvent2D> into);
// The entities whose joints broke during this frame's ticks (ADR 0169), as
// many as fit; returns how many there are.
CRUCIBLE_EXPOSE uint32_t brokenJoints(const ecs::World& world, std::span<ecs::Entity> into);

// --- For character controllers (ADR 0094, 0159) ----------------------------
//
// Box2D's mover, as the Physics plugin's in 3D (Physics3D.h): a controller
// gathers the planes its capsule touches, solves its move against them, and
// casts what's left, a few times over (the CharacterController2D plugin's
// moveCharacter is one). These see the last tick's world, as queries do, and
// aren't drawn with them. They never see triggers; what else they see is the
// filter's layers, so characters pass through each other only where their
// layers and masks say so.

// A capsule: its caps' centers, relative to where it's cast from or
// gathers at, and its radius.
struct CRUCIBLE_EXPOSE MoverCapsule2D
{
    Vector2 bottom;
    Vector2 top;
    float radius;
};

// How far along its displacement a capsule went before touching something
// (1: all the way).
struct CRUCIBLE_EXPOSE MoverHit2D
{
    bool hit;
    float fraction;
};

// A plane a capsule touches: the side it's pushed out to, how far it
// overlaps (negative) or keeps clear, where it touches (in world space),
// and whose collider it is.
struct CRUCIBLE_EXPOSE MoverPlane2D
{
    Vector2 normal;
    float offset;
    Vector2 point;
    ecs::Entity entity;
};

// Casts a capsule from `from` along `displacement`, stopping short of what
// it would go into. What it starts inside is passed through (Box2D's mover
// cast takes no filter callback, so the filter's ignored entity is left out
// that way: a character's own capsule is always round it).
CRUCIBLE_EXPOSE CRUCIBLE_PHYSICS2D_API MoverHit2D castMover(ecs::World& world, MoverCapsule2D capsule, Vector2 from,
                                                            Vector2 displacement, physics::QueryFilter filter);
// The planes of what a capsule at `at` touches, as many as fit; returns how
// many there are.
CRUCIBLE_EXPOSE CRUCIBLE_PHYSICS2D_API uint32_t moverPlanes(ecs::World& world, MoverCapsule2D capsule, Vector2 at,
                                                            physics::QueryFilter filter, std::span<MoverPlane2D> into);
// The part of a displacement the planes leave: what a capsule can move
// without going into them (Box2D's plane solver; every plane is rigid).
CRUCIBLE_EXPOSE CRUCIBLE_PHYSICS2D_API Vector2 solveMover2D(Vector2 displacement, std::span<MoverPlane2D> planes);
// The impulse along `normal` that stops a dynamic body closing on
// something moving at `velocity` at `at` (0 for any other body, or one
// already moving away).
CRUCIBLE_EXPOSE CRUCIBLE_PHYSICS2D_API float stoppingImpulse2D(ecs::World& world, ecs::Entity entity, Vector2 at,
                                                               Vector2 normal, Vector2 velocity);
// Whether the physics has a world for this one: from its first
// Physics2D.Sync (while the game plays) until it's released. Before, a
// controller's character just moves.
CRUCIBLE_PHYSICS2D_API bool simulates2D(const ecs::World& world);
// Pushes a dynamic body (newton-seconds, at a point in world space), waking
// it; any other body isn't pushed.
CRUCIBLE_EXPOSE CRUCIBLE_PHYSICS2D_API void applyImpulse(ecs::World& world, ecs::Entity entity, Vector2 impulse,
                                                         Vector2 at);

// Reads a chain asset again after a reimport; the colliders using it are
// rebuilt at the next sync (ADR 0095). False if no collider had read it.
CRUCIBLE_EXPOSE bool reloadChainAsset(assets::AssetId chain);

// A dynamic body's pose as of the last tick (its Transform2D is
// interpolated), in the world; found false without a body.
CRUCIBLE_EXPOSE BodyPose2D bodyPose(const ecs::World& world, ecs::Entity entity);

// The last "Physics2D.Hitboxes" run's hits in the world, by timestamp, as
// many as fit; returns how many there are.
CRUCIBLE_EXPOSE uint32_t hitboxHits(const ecs::World& world, std::span<HitboxHit2D> into);
// "Physics2D.Hitboxes"' body, for tests and schedules built by hand.
CRUCIBLE_EXPOSE_INTERNAL void sweepHitboxes(ecs::World& world, float deltaSeconds, uint64_t frameStartNs);

// Registers the components, Box2D's systems, and "Physics2D.Hitboxes", and
// hooks world release; the module's start calls it. unregisterPhysics2D
// undoes the hooks, at its stop. Registering again is harmless.
void registerPhysics2D();
void unregisterPhysics2D();
void registerHitboxes2D();
// Frees a world's 2D physics, and its hitboxes' hits (when it's released,
// ecs::addWorldReleased).
void releasePhysics2D(const ecs::World& world);
void forgetHitboxHits2D(const ecs::World& world);

// Adds debug lines along every 2D collider's outline, from the components,
// so it works while editing too.
CRUCIBLE_EXPOSE void drawColliders2D(const ecs::World& world, Vector4 color);
// The editor's View > Queries for 2D, as physics::recordQueries and drawQueries.
CRUCIBLE_EXPOSE_INTERNAL void recordQueries2D(bool on);
CRUCIBLE_EXPOSE_INTERNAL void drawQueries2D(Vector4 missed, Vector4 hit);

// A collider another plugin adds (ADR 0138, 0159): its component, whose
// entity's shape is loops of points read from an asset the component names
// (a TilemapCollider2D's, its tilemap's tiles' shapes). As a chain, not on
// dynamic bodies, never a trigger. The physics loads the asset off the main
// thread, waits for it as for a chain, reads it again when it's reloaded
// (reloadChainAsset), and draws its loops.
struct LoopCollider
{
    ecs::ComponentId component;
    // Which asset the entity's component names, which part of it (a
    // tilemap's layer, say), and its friction and restitution; false for
    // none. Main thread.
    bool (*resolve)(const ecs::World& world, ecs::Entity entity, assets::AssetId& asset, uint32_t& key, float& friction,
                    float& restitution);
    // The part's loops from the asset's bytes: their points one loop after
    // another, and each loop's count (at least 3; each loop is closed).
    // False if the bytes are wrong. Any thread.
    bool (*read)(std::span<const uint8_t> bytes, uint32_t key, Vector<Vector2>& points, Vector<uint32_t>& loopCounts);
};

// Adds a collider (replacing one for the same component), after the
// others in the order physics picks one, or removes the component's.
CRUCIBLE_PHYSICS2D_API void addLoopCollider(const LoopCollider& collider);
CRUCIBLE_PHYSICS2D_API void removeLoopCollider(ecs::ComponentId component);

} // namespace crucible::physics2d
