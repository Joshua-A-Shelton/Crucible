#pragma once

// The official plugin Physics (ADR 0156; was the core's physics contract,
// ADR 0075): 3D physics on Box3D (ADR 0085). Three parts:
//
//   - Components, the data: RigidBody, a collider of each shape (BoxCollider,
//     SphereCollider, CapsuleCollider, ConvexCollider, MeshCollider; ADR
//     0157), Joint, Hitbox.
//   - Systems, the per-frame work, crossing the boundary once per tick:
//     "Physics.Sync" (PrePhysics) pushes new, removed, and moved bodies into
//     the simulation; "Physics.Step" (Physics) advances it; "Physics.WriteBack"
//     (PostPhysics) writes dynamic bodies back; and once a frame
//     "Physics.Interpolate" (Update) sets each dynamic body's LocalTransform
//     between its last two ticks, so motion is smooth at any frame rate. They're
//     gameplay systems: they run while the game plays, not while editing.
//   - The calls: queries (ADR 0090), which see the last tick's world,
//     contacts, and what a character controller needs (a capsule's moves and
//     the planes it touches, and pushing bodies), the CharacterController
//     plugin's (ADR 0156).
//
// The words 2D shares (layers, BodyKind, QueryFilter, ContactKind) are the
// core's (crucible/Physics.h).
//
// Units are meters, seconds, and kilograms; Y is up (ADR 0024).
//
// Another official plugin's module calls these from its own native code
// (CharacterController's, ADR 0156), so they're exported from the shared
// module and linked from the static one.

#include <crucible/Ecs.h>
#include <crucible/Expose.h>
#include <crucible/Math.h>
#include <crucible/Physics.h>
#include <crucible/RenderAssets.h>
#include <crucible/Vector.h>

#include <cstdint>
#include <span>
#include <string_view>

#if defined(Physics_Native_STATIC)
#define CRUCIBLE_PHYSICS_API
#elif defined(_WIN32)
#if defined(Physics_Native_BUILDING)
#define CRUCIBLE_PHYSICS_API __declspec(dllexport)
#else
#define CRUCIBLE_PHYSICS_API __declspec(dllimport)
#endif
#else
#define CRUCIBLE_PHYSICS_API __attribute__((visibility("default")))
#endif

namespace crucible::physics {

inline constexpr std::string_view syncSystemName = "Physics.Sync";
inline constexpr std::string_view stepSystemName = "Physics.Step";
inline constexpr std::string_view writeBackSystemName = "Physics.WriteBack";
inline constexpr std::string_view interpolateSystemName = "Physics.Interpolate";
inline constexpr std::string_view hitboxSystemName = "Physics.Hitboxes";

// The world's gravity, for bodies and characters (meters per second squared).
inline constexpr Vector3 gravity{0, -9.81f, 0};

enum class CRUCIBLE_EXPOSE ShapeKind : uint32_t
{
    Box,     // size: the full extents
    Sphere,  // size.x: the radius
    Capsule, // size.x: the radius; size.y: the height between the end caps' centers, along Y
    Mesh,    // a model's triangles, imported (its Collision setting), built at load, or made at run time; static
             // bodies only (Box3D collides meshes only there); scaled, not offset
    Convex,  // the convex hull of a model's mesh's vertices, likewise; scaled and offset
};

// An entity simulated by physics; it needs a collider too (on itself).
struct CRUCIBLE_EXPOSE RigidBody
{
    BodyKind kind;
    CRUCIBLE_HINT_SHOWN_WHEN(kind, Dynamic) CRUCIBLE_HINT_LIMITS(0, 10000) float mass; // kilograms
    Vector3 linearVelocity;                                                            // meters per second
    Vector3 angularVelocity; // radians per second, around each axis
    CRUCIBLE_HINT_SHOWN_WHEN(kind, Dynamic) CRUCIBLE_HINT_RANGE(-2, 2) float gravityScale;
    CRUCIBLE_HINT_LAYERS uint32_t layers; // the layers it's on
    CRUCIBLE_HINT_LAYERS uint32_t mask;   // the layers it collides with
};

// The shape physics sees, in the entity's space: one collider per entity, of
// one of these kinds (ADR 0157); with more, physics uses the first in this
// order. A collider alone is a static body. Each is scaled with the entity:
// a box by each axis, a sphere's and a capsule's radius by the largest.

// A box.
struct CRUCIBLE_EXPOSE BoxCollider
{
    Vector3 size;   // its full extents
    Vector3 offset; // from the entity's origin
    CRUCIBLE_HINT_SHOWN_WHEN(isTrigger, false) CRUCIBLE_HINT_RANGE(0, 2) float friction;
    CRUCIBLE_HINT_SHOWN_WHEN(isTrigger, false) CRUCIBLE_HINT_RANGE(0, 1) float restitution; // bounciness
    bool isTrigger; // reports contacts but doesn't collide
};

// A sphere.
struct CRUCIBLE_EXPOSE SphereCollider
{
    float radius;
    Vector3 offset; // from the entity's origin
    CRUCIBLE_HINT_SHOWN_WHEN(isTrigger, false) CRUCIBLE_HINT_RANGE(0, 2) float friction;
    CRUCIBLE_HINT_SHOWN_WHEN(isTrigger, false) CRUCIBLE_HINT_RANGE(0, 1) float restitution; // bounciness
    bool isTrigger; // reports contacts but doesn't collide
};

// A capsule, upright along Y.
struct CRUCIBLE_EXPOSE CapsuleCollider
{
    float radius;
    float height;   // from end to end, its rounded ends included (at least twice its radius)
    Vector3 offset; // from the entity's origin to its middle
    CRUCIBLE_HINT_SHOWN_WHEN(isTrigger, false) CRUCIBLE_HINT_RANGE(0, 2) float friction;
    CRUCIBLE_HINT_SHOWN_WHEN(isTrigger, false) CRUCIBLE_HINT_RANGE(0, 1) float restitution; // bounciness
    bool isTrigger; // reports contacts but doesn't collide
};

// The convex hull of a model's mesh's vertices (ADR 0086): imported (its
// Collision setting), built at load, or made at run time; any body.
struct CRUCIBLE_EXPOSE ConvexCollider
{
    CRUCIBLE_HINT_ASSET(".crmesh") assets::AssetId mesh; // the model
    CRUCIBLE_HINT_MESH_OF(mesh) int32_t meshIndex;       // which of its meshes
    CRUCIBLE_HINT_TOOLTIP("Generate the collision data at load if the model has none generated")
    bool generateIfMissing; // build from the model's triangles when not imported (ADR 0086)
    Vector3 offset;         // from the entity's origin
    CRUCIBLE_HINT_SHOWN_WHEN(isTrigger, false) CRUCIBLE_HINT_RANGE(0, 2) float friction;
    CRUCIBLE_HINT_SHOWN_WHEN(isTrigger, false) CRUCIBLE_HINT_RANGE(0, 1) float restitution; // bounciness
    bool isTrigger; // reports contacts but doesn't collide
};

// A model's triangles (ADR 0086): imported, built at load, or made at run
// time; static bodies only (Box3D collides meshes only there); not offset.
struct CRUCIBLE_EXPOSE MeshCollider
{
    CRUCIBLE_HINT_ASSET(".crmesh") assets::AssetId mesh; // the model
    CRUCIBLE_HINT_MESH_OF(mesh) int32_t meshIndex;       // which of its meshes
    CRUCIBLE_HINT_TOOLTIP("Generate the collision data at load if the model has none generated")
    bool generateIfMissing; // build from the model's triangles when not imported (ADR 0086)
    CRUCIBLE_HINT_SHOWN_WHEN(isTrigger, false) CRUCIBLE_HINT_RANGE(0, 2) float friction;
    CRUCIBLE_HINT_SHOWN_WHEN(isTrigger, false) CRUCIBLE_HINT_RANGE(0, 1) float restitution; // bounciness
    bool isTrigger; // reports contacts but doesn't collide
};

enum class CRUCIBLE_EXPOSE JointKind : uint32_t
{
    Fixed,      // no relative movement
    Hinge,      // turns around axis, within lowerLimit..upperLimit radians
    BallSocket, // turns any way around the anchor
    SwingTwist, // a ragdoll's joint: swings within swingLimit, twists around axis within twistLimit
    Distance,   // keeps the anchors lowerLimit..upperLimit meters apart
};

// Joins its entity's body to another's.
struct CRUCIBLE_EXPOSE Joint
{
    JointKind kind;
    CRUCIBLE_HINT_ENTITY_WITH(RigidBody) ecs::Entity other; // the body it's joined to; none: the world
    Vector3 anchor;                                         // in this entity's space
    Vector3 otherAnchor;                                    // in the other's
    Vector3 axis;                                           // in this entity's space
    float lowerLimit;
    float upperLimit;
    CRUCIBLE_HINT_RANGE(0, 3.14159f) float swingLimit; // radians
    CRUCIBLE_HINT_RANGE(0, 3.14159f) float twistLimit; // radians
    // A spring pulling it back to how it sat when made (ADR 0169): every kind.
    CRUCIBLE_HINT_HEADER("Spring") CRUCIBLE_HINT_LIMITS(0, 1000) float springHertz; // stiffness; 0: none
    CRUCIBLE_HINT_RANGE(0, 2) float springDamping; // damping ratio: 1 settles without bouncing
    // A motor: a hinge turns this entity at motorSpeed radians a second, a
    // distance joint lengthens at motorSpeed meters a second.
    CRUCIBLE_HINT_HEADER("Motor") CRUCIBLE_HINT_SHOWN_WHEN(kind, Hinge, Distance) float motorSpeed;
    CRUCIBLE_HINT_SHOWN_WHEN(kind, Hinge, Distance)
    CRUCIBLE_HINT_TOOLTIP("The most it pushes with: newtons, or newton-meters on a hinge; 0: no motor")
    CRUCIBLE_HINT_LIMITS(0, 1000000) float motorMaxForce;
    // Breaking: past either, the joint lets go and broken is set (a frame's
    // breaks are in brokenJoints); clear it to join again. 0: never.
    CRUCIBLE_HINT_HEADER("Breaking") CRUCIBLE_HINT_LIMITS(0, 1000000) float breakForce; // newtons
    CRUCIBLE_HINT_LIMITS(0, 1000000) float breakTorque;                                 // newton-meters
    bool broken; // set when it broke; clear it to join again
};

// A shape for casts and overlaps: Box (size: its full extents), Sphere
// (size.x: its radius), or Capsule (size.x: its radius; size.y: the height
// between its end caps' centers, along Y).
struct CRUCIBLE_EXPOSE QueryShape
{
    ShapeKind kind;
    Vector3 size;
};

struct CRUCIBLE_EXPOSE RayHit
{
    bool hit;
    ecs::Entity entity;
    Vector3 point;
    Vector3 normal;
    float distance;
};

// Two entities that started or stopped touching during this frame's ticks.
struct CRUCIBLE_EXPOSE ContactEvent
{
    ContactKind kind;
    bool trigger; // one of them is a trigger
    ecs::Entity a;
    ecs::Entity b;
    Vector3 point;
    Vector3 normal; // from a to b
};

// A shape that strikes (ADR 0027, 0096), on its own entity: a BoneAttachment
// on a bone, or anything that moves (a projectile). While active, each frame
// sweeps it from where it was to where it is ("Physics.Hitboxes", in the
// Animation phase after "Animation.BoneAttachments", while the game plays),
// in pieces that turn at most 15 degrees, so a swing's arc is followed at any
// frame rate. Active while enabled and, with a window, while the nearest
// Animator at or above it has that window open (from when it opened to when
// it closed, within the frame). Each entity it touches is hit once per
// activation, triggers too; never its owner (that Animator's entity, or
// without one the top of its hierarchy) or anything under the owner.
struct CRUCIBLE_EXPOSE Hitbox
{
    ShapeKind shape;                    // Box, Sphere, or Capsule
    Vector3 size;                       // as a QueryShape's, scaled as a collider is
    CRUCIBLE_HINT_LAYERS uint32_t mask; // the layers it hits
    CRUCIBLE_FORMERLY_NAMED("Window")
    CRUCIBLE_HINT_ANIMATION_WINDOW uint32_t
        animationWindow; // the animation window it's active in; none: whenever enabled
    bool enabled;
};

// A hitbox touching something. The timestamp is when, on the input clock
// (platform::timestampNow): the sweep covers the time from the last frame's
// start to this one's, as animation events do, and a hit a share of the way
// along is that share of the way between them.
struct CRUCIBLE_EXPOSE HitboxHit
{
    ecs::Entity hitbox;
    ecs::Entity owner;
    ecs::Entity target; // the collider's entity
    Vector3 point;
    Vector3 normal; // the target's surface there
    uint64_t timestamp;
};

// Queries (ADR 0090) see where bodies were at the last tick: a body the
// game moves is seen there after the next Physics.Sync. Only while the game
// plays is there a world to hit.
//
// The first hit along a ray (direction normalized), or none. A ray starting
// inside a collider doesn't hit it; a mesh's back faces are never hit.
CRUCIBLE_EXPOSE CRUCIBLE_PHYSICS_API RayHit raycast(ecs::World& world, Vector3 from, Vector3 direction, float distance,
                                                    QueryFilter filter);
// The first hit of a shape swept along a ray: hitboxes (ADR 0027). One
// already touching something at the start hits it at distance 0.
CRUCIBLE_EXPOSE CRUCIBLE_PHYSICS_API RayHit shapeCast(ecs::World& world, QueryShape shape, Vector3 from,
                                                      Quaternion rotation, Vector3 direction, float distance,
                                                      QueryFilter filter);
// Every hit of a shape swept along a ray (ADR 0096), nearest first, each
// entity once (where it's first touched), as many as fit; returns how many
// there are. Like shapeCast, one touching at the start is hit at 0.
CRUCIBLE_EXPOSE uint32_t shapeCastAll(ecs::World& world, QueryShape shape, Vector3 from, Quaternion rotation,
                                      Vector3 direction, float distance, QueryFilter filter, std::span<RayHit> into);
// The entities whose colliders overlap the shape, each once, as many as
// fit; returns how many there are.
CRUCIBLE_EXPOSE uint32_t overlap(ecs::World& world, QueryShape shape, Vector3 at, Quaternion rotation,
                                 QueryFilter filter, std::span<ecs::Entity> into);
// The contact events of every tick since the last frame, as many as fit;
// returns how many there are.
CRUCIBLE_EXPOSE uint32_t contacts(ecs::World& world, std::span<ContactEvent> into);
// The entities whose joints broke during this frame's ticks (ADR 0169), as
// many as fit; returns how many there are.
CRUCIBLE_EXPOSE uint32_t brokenJoints(const ecs::World& world, std::span<ecs::Entity> into);
// --- For character controllers (ADR 0091, 0156) ----------------------------
//
// Box3D's mover: a controller gathers the planes its capsule touches,
// solves its move against them, and casts what's left, a few times over
// (the CharacterController plugin's moveCharacter is one). These see the
// last tick's world, as queries do, and aren't drawn with them.

// A capsule: its caps' centers, relative to where it's cast from or
// gathers at, and its radius.
struct CRUCIBLE_EXPOSE MoverCapsule
{
    Vector3 bottom;
    Vector3 top;
    float radius;
};

// How far along its displacement a capsule went before touching something
// (1: all the way).
struct CRUCIBLE_EXPOSE MoverHit
{
    bool hit;
    float fraction;
};

// A plane a capsule touches: the side it's pushed out to, how far it
// overlaps (negative) or keeps clear, where it touches (in world space),
// and whose collider it is.
struct CRUCIBLE_EXPOSE MoverPlane
{
    Vector3 normal;
    float offset;
    Vector3 point;
    ecs::Entity entity;
};

// Casts a capsule from `from` along `displacement`, stopping short of what
// it would go into; one already touching moves on away from it.
CRUCIBLE_EXPOSE CRUCIBLE_PHYSICS_API MoverHit castMover(ecs::World& world, MoverCapsule capsule, Vector3 from,
                                                        Vector3 displacement, QueryFilter filter);
// The planes of what a capsule at `at` touches, as many as fit; returns how
// many there are.
CRUCIBLE_EXPOSE CRUCIBLE_PHYSICS_API uint32_t moverPlanes(ecs::World& world, MoverCapsule capsule, Vector3 at,
                                                          QueryFilter filter, std::span<MoverPlane> into);
// The part of a displacement the planes leave: what a capsule can move
// without going into them (Box3D's plane solver; every plane is rigid).
CRUCIBLE_EXPOSE CRUCIBLE_PHYSICS_API Vector3 solveMover(Vector3 displacement, std::span<MoverPlane> planes);
// The impulse along `normal` that stops a dynamic body closing on
// something moving at `velocity` at `at` (0 for any other body, or one
// already moving away).
CRUCIBLE_EXPOSE CRUCIBLE_PHYSICS_API float stoppingImpulse(ecs::World& world, ecs::Entity entity, Vector3 at,
                                                           Vector3 normal, Vector3 velocity);
// Whether the physics has a world for this one: from its first Physics.Sync
// (while the game plays) until it's released. Before, a controller's
// character just moves.
CRUCIBLE_PHYSICS_API bool simulates(const ecs::World& world);
// Pushes a dynamic body (newton-seconds, at a point in world space), waking
// it; any other body isn't pushed.
CRUCIBLE_EXPOSE CRUCIBLE_PHYSICS_API void applyImpulse(ecs::World& world, ecs::Entity entity, Vector3 impulse,
                                                       Vector3 at);

// A dynamic body's pose as of the last tick (its LocalTransform is
// interpolated, up to a tick behind), in world space; found false for an
// entity without a body.
struct CRUCIBLE_EXPOSE BodyPose
{
    bool found;
    Vector3 position;
    Quaternion rotation;
};

CRUCIBLE_EXPOSE BodyPose bodyPose(const ecs::World& world, ecs::Entity entity);

// Adds debug lines (crucible/DebugLines.h) along every collider's outline,
// from the components, so it works while editing too.
CRUCIBLE_EXPOSE void drawColliders(const ecs::World& world, Vector4 color);
// The editor's View > Queries (ADR 0090): while on, Box3D's queries are
// kept, and drawQueries adds debug lines for each kept since the last call
// (a ray's or cast's path, its hit point and normal, a shape's outline at
// its start and end), in `hit` where it found something, then forgets them.
CRUCIBLE_EXPOSE_INTERNAL void recordQueries(bool on);
CRUCIBLE_EXPOSE_INTERNAL void drawQueries(Vector4 missed, Vector4 hit);

// The last "Physics.Hitboxes" run's hits in the world, by timestamp, as
// many as fit; returns how many there are.
CRUCIBLE_EXPOSE uint32_t hitboxHits(const ecs::World& world, std::span<HitboxHit> into);
// "Physics.Hitboxes"' body, for tests and schedules built by hand: sweeps
// the world's hitboxes over the frame starting at frameStartNs on the input
// clock, deltaSeconds after the last.
CRUCIBLE_EXPOSE_INTERNAL void sweepHitboxes(ecs::World& world, float deltaSeconds, uint64_t frameStartNs);

// --- Mesh and Convex colliders (ADR 0086) -----------------------------------

// Cooking, for the model importer: Box3D's collision data for one mesh, in
// its own format (COLM and COLH, crucible/MeshFile.h). Triangles face the way
// Crucible's meshes do (clockwise as seen from the front, in its left-handed
// space; meshes are one-sided); a hull keeps at most
// maxVertices (4 to 128) of the points'. False if it can't be made.
bool cookCollisionMesh(std::span<const Vector3> positions, std::span<const uint32_t> indices, Vector<uint8_t>& out);
bool cookCollisionHull(std::span<const Vector3> points, uint32_t maxVertices, Vector<uint8_t>& out);
// For the plugin's import extension (ADR 0156): cooks one mesh, a hull of
// its positions (at most maxVertices) or its triangles, kept on this thread
// for copyCooked; returns its size, 0 if it can't be made.
CRUCIBLE_EXPOSE_INTERNAL uint32_t cookCollision(std::span<const Vector3> positions, std::span<const uint32_t> indices,
                                                bool hull, uint32_t maxVertices);
CRUCIBLE_EXPOSE_INTERNAL void copyCooked(std::span<uint8_t> into);

// Built at run time, from geometry the game makes (generated, or changing):
// an ID a Mesh or Convex collider's mesh takes (meshIndex 0), as an imported model's would;
// none if it can't be made. Destroyed, colliders using it lose their shape.
CRUCIBLE_EXPOSE assets::AssetId createCollisionMesh(std::span<const Vector3> positions,
                                                    std::span<const uint32_t> indices);
CRUCIBLE_EXPOSE assets::AssetId createCollisionHull(std::span<const Vector3> points, uint32_t maxVertices);
CRUCIBLE_EXPOSE void destroyCollisionShape(assets::AssetId shape);

// Forgets a model's collision data read before (the editor after a
// reimport): colliders using it are rebuilt from the new. True if it was read.
CRUCIBLE_EXPOSE bool reloadCollisionAsset(assets::AssetId model);

// Frees the world's physics, and its hitboxes' hits (when it's released,
// ecs::addWorldReleased).
void releasePhysics(const ecs::World& world);
void forgetHitboxHits(const ecs::World& world);

// Registers the components, Box3D's systems (ADR 0085), and "Physics.Hitboxes",
// and hooks root motion and world release; the module's start calls it.
// unregisterPhysics undoes the hooks, at its stop.
void registerPhysics();
void unregisterPhysics();
void registerHitboxes();

} // namespace crucible::physics
