#include <crucible/Transform.h>

#include <crucible/Ecs.h>
#include <crucible/HashMap.h>
#include <crucible/Memory.h>
#include <crucible/Systems.h>
#include <crucible/TransformParts.h>
#include <crucible/Vector.h>

#include <algorithm>
#include <cmath>
#include <mutex>
#include <span>

namespace crucible::scenes {

namespace {

// Scale, then rotation, then translation, without the full products.
Matrix4x4 localMatrix(const LocalTransform& local)
{
    Matrix4x4 m = Matrix4x4::rotation(local.rotation);
    m.rows[0] = m.rows[0] * local.scale.x;
    m.rows[1] = m.rows[1] * local.scale.y;
    m.rows[2] = m.rows[2] * local.scale.z;
    m.rows[3] = {local.position.x, local.position.y, local.position.z, 1};
    return m;
}

// A 2D transform the same way (ADR 0093): scale, a turn about Z, then the
// position at its depth.
Matrix4x4 localMatrix(const Transform2D& local)
{
    Matrix4x4 m = Matrix4x4::rotationZ(local.angle);
    m.rows[0] = m.rows[0] * local.scale.x;
    m.rows[1] = m.rows[1] * local.scale.y;
    m.rows[3] = {local.position.x, local.position.y, local.depth, 1};
    return m;
}

// Its local matrix, from whichever transform it has (LocalTransform first);
// false with neither.
bool localOf(const ecs::World& world, ecs::Entity entity, Matrix4x4& matrix)
{
    if (const LocalTransform* local = ecs::read<LocalTransform>(world, entity))
    {
        matrix = localMatrix(*local);
        return true;
    }
    if (const Transform2D* flat = ecs::read<Transform2D>(world, entity))
    {
        matrix = localMatrix(*flat);
        return true;
    }
    return false;
}

bool transformed(const ecs::World& world, ecs::Entity entity)
{
    return ecs::hasComponent(world, entity, ecs::componentIdOf<LocalTransform>) ||
           ecs::hasComponent(world, entity, ecs::componentIdOf<Transform2D>);
}

const WorldTransform* transformedParent(const ecs::World& world, ecs::Entity entity)
{
    const ecs::Entity parent = ecs::parentOf(world, entity);
    if (parent == ecs::nullEntity || !transformed(world, parent))
    {
        return nullptr;
    }
    return ecs::read<WorldTransform>(world, parent);
}

// Writes the matrix; stamping is atomic, so jobs may write different
// entities of one chunk.
const Matrix4x4& place(ecs::World& world, ecs::Entity entity, const Matrix4x4& matrix)
{
    WorldTransform* transform = ecs::get<WorldTransform>(world, entity);
    transform->matrix = matrix;
    return transform->matrix;
}

// Depth first, so a parent is final before its children. Every matrix is
// recomputed every run: skipping unchanged ones saved nothing measurable on
// the M5 demonstration (ADR 0056).
void placeChildren(ecs::World& world, ecs::Entity parent, const Matrix4x4& parentMatrix)
{
    for (const ecs::Entity child : ecs::childrenOf(world, parent))
    {
        Matrix4x4 local;
        if (!ecs::hasComponent(world, child, ecs::componentIdOf<WorldTransform>) || !localOf(world, child, local))
        {
            continue; // its children are roots of their own
        }
        const Matrix4x4 matrix = place(world, child, local * parentMatrix);
        placeChildren(world, child, matrix);
    }
}

// One job per chunk: each root (no parent, or one without transforms)
// places its subtree. Subtrees are disjoint, so they run in parallel. For
// LocalTransform's chunks and then Transform2D's (one without the other's).
template <typename Local>
void placeSubtrees(const ecs::ChunkView& view, void* data)
{
    ecs::World& world = *static_cast<ecs::World*>(data);
    const std::span<const Local> locals = ecs::readColumn<Local>(view);
    const ecs::Entity* entities = ecs::entitiesOf(view);
    const bool hasParents = ecs::readColumn(view, ecs::parentComponent()) != nullptr;
    for (size_t i = 0; i < locals.size(); ++i)
    {
        if (hasParents && transformedParent(world, entities[i]) != nullptr)
        {
            continue; // placed by its root
        }
        Matrix4x4 local;
        (void)localOf(world, entities[i], local); // LocalTransform first, if it has both
        placeChildren(world, entities[i], place(world, entities[i], local));
    }
}

struct MissingData
{
    const ecs::World* world;
    ecs::CommandBuffer* commands;
};

// Entities with a LocalTransform (or Transform2D) but no WorldTransform get
// one, already placed under their parent's current matrix.
template <typename Local>
void addMissing(const ecs::ChunkView& view, void* data)
{
    const auto& missing = *static_cast<const MissingData*>(data);
    const std::span<const Local> locals = ecs::readColumn<Local>(view);
    const ecs::Entity* entities = ecs::entitiesOf(view);
    for (size_t i = 0; i < locals.size(); ++i)
    {
        WorldTransform transform{};
        (void)localOf(*missing.world, entities[i], transform.matrix);
        if (const WorldTransform* parent = transformedParent(*missing.world, entities[i]))
        {
            transform.matrix = transform.matrix * parent->matrix;
        }
        ecs::recordSet(*missing.commands, entities[i], transform);
    }
}

void propagate(ecs::World& world, ecs::CommandBuffer* commands)
{
    // Made per call: they're cheap next to the work, and nothing outlives the
    // world they match.
    const ecs::ComponentId both[] = {ecs::componentIdOf<LocalTransform>, ecs::componentIdOf<WorldTransform>};
    ecs::Query* placed = ecs::createQuery(world, {.required = both});
    ecs::parallelForEachChunk(*placed, placeSubtrees<LocalTransform>, &world);
    ecs::destroyQuery(placed);
    // 2D entities (ADR 0093), those with a LocalTransform too already placed.
    const ecs::ComponentId flat[] = {ecs::componentIdOf<Transform2D>, ecs::componentIdOf<WorldTransform>};
    const ecs::ComponentId notLocal[] = {ecs::componentIdOf<LocalTransform>};
    ecs::Query* placedFlat = ecs::createQuery(world, {.required = flat, .excluded = notLocal});
    ecs::parallelForEachChunk(*placedFlat, placeSubtrees<Transform2D>, &world);
    ecs::destroyQuery(placedFlat);

    if (commands != nullptr)
    {
        const ecs::ComponentId local[] = {ecs::componentIdOf<LocalTransform>};
        const ecs::ComponentId worldOnly[] = {ecs::componentIdOf<WorldTransform>};
        ecs::Query* untransformed = ecs::createQuery(world, {.required = local, .excluded = worldOnly});
        MissingData data{&world, commands};
        ecs::forEachChunk(*untransformed, addMissing<LocalTransform>, &data);
        ecs::destroyQuery(untransformed);
        const ecs::ComponentId flatOnly[] = {ecs::componentIdOf<Transform2D>};
        const ecs::ComponentId worldOrLocal[] = {ecs::componentIdOf<WorldTransform>,
                                                 ecs::componentIdOf<LocalTransform>};
        ecs::Query* untransformedFlat = ecs::createQuery(world, {.required = flatOnly, .excluded = worldOrLocal});
        ecs::forEachChunk(*untransformedFlat, addMissing<Transform2D>, &data);
        ecs::destroyQuery(untransformedFlat);
    }
}

void propagationSystem(const loop::SystemContext& context, void*)
{
    if (context.world != nullptr) // a loop without a world (C# tests)
    {
        propagate(*context.world, context.commands);
    }
}

} // namespace

void updateWorldTransforms(ecs::World& world)
{
    propagate(world, nullptr);
}

Matrix4x4 computeWorldTransform(const ecs::World& world, ecs::Entity entity)
{
    Matrix4x4 matrix;
    if (!localOf(world, entity, matrix))
    {
        return Matrix4x4::identity();
    }
    // Up through the same ancestors propagation would use.
    for (ecs::Entity parent = entity; transformedParent(world, parent) != nullptr;)
    {
        parent = ecs::parentOf(world, parent);
        Matrix4x4 local;
        (void)localOf(world, parent, local);
        matrix = matrix * local;
    }
    return matrix;
}

// ---------------------------------------------------------------------------
// Teleports (ADR 0187)
// ---------------------------------------------------------------------------

namespace {

// A world's: which teleport was each entity's last, counted from 1. Kept
// rather than cleared each frame, so nothing misses one, however seldom it
// looks.
struct WorldTeleports
{
    const ecs::World* world;
    uint64_t count = 0;
    HashMap<uint64_t, uint64_t> last{MemoryTag::Ecs};
    size_t tidyAt = 256;
};

struct Teleports
{
    std::mutex mutex;
    Vector<WorldTeleports*> worlds{MemoryTag::Ecs};
};

Teleports& teleports()
{
    static Teleports all;
    return all;
}

WorldTeleports* teleportsOf(const Teleports& all, const ecs::World& world)
{
    for (WorldTeleports* one : all.worlds)
    {
        if (one->world == &world)
        {
            return one;
        }
    }
    return nullptr;
}

void forgetTeleports(const ecs::World& world)
{
    Teleports& all = teleports();
    std::lock_guard lock(all.mutex);
    for (size_t i = 0; i < all.worlds.size(); ++i)
    {
        if (all.worlds[i]->world == &world)
        {
            destroy(MemoryTag::Ecs, all.worlds[i]);
            all.worlds.removeSwap(i);
            break;
        }
    }
    if (all.worlds.empty())
    {
        all.worlds = Vector<WorldTeleports*>(MemoryTag::Ecs); // its memory too
    }
}

void markSubtree(const ecs::World& world, ecs::Entity entity, WorldTeleports& here)
{
    here.last.insertOrAssign(entity.value, here.count);
    for (const ecs::Entity child : ecs::childrenOf(world, entity))
    {
        markSubtree(world, child, here);
    }
}

void markTeleported(const ecs::World& world, ecs::Entity entity)
{
    ecs::addWorldReleased(forgetTeleports);
    Teleports& all = teleports();
    std::lock_guard lock(all.mutex);
    WorldTeleports* here = teleportsOf(all, world);
    if (here == nullptr)
    {
        here = create<WorldTeleports>(MemoryTag::Ecs);
        here->world = &world;
        all.worlds.pushBack(here);
    }
    ++here->count;
    markSubtree(world, entity, *here);
    if (here->last.size() >= here->tidyAt)
    {
        HashMap<uint64_t, uint64_t> living(MemoryTag::Ecs);
        for (const auto& entry : here->last)
        {
            if (ecs::isAlive(world, ecs::Entity{entry.key}))
            {
                living.insertOrAssign(entry.key, entry.value);
            }
        }
        here->last = std::move(living);
        here->tidyAt = std::max<size_t>(here->last.size() * 2, 256);
    }
}

// The world matrix of the parent its transform is relative to.
Matrix4x4 parentMatrix(const ecs::World& world, ecs::Entity entity)
{
    return transformedParent(world, entity) != nullptr ? computeWorldTransform(world, ecs::parentOf(world, entity))
                                                       : Matrix4x4::identity();
}

} // namespace

bool teleportLocal(ecs::World& world, ecs::Entity entity, Vector3 position, Quaternion rotation, bool turns)
{
    if (!ecs::isAlive(world, entity) || !ecs::hasComponent(world, entity, ecs::componentIdOf<LocalTransform>))
    {
        return false;
    }
    const Matrix4x4 parent = parentMatrix(world, entity);
    Matrix4x4 inverse;
    if (!invert(parent, inverse))
    {
        inverse = Matrix4x4::identity(); // flattened: nowhere in it is anywhere else in the world
    }
    LocalTransform& local = *ecs::get<LocalTransform>(world, entity);
    local.position = transformPoint(position, inverse);
    if (turns)
    {
        local.rotation = decompose(Matrix4x4::rotation(rotation) * inverse).rotation;
    }
    markTeleported(world, entity);
    return true;
}

bool teleport2D(ecs::World& world, ecs::Entity entity, Vector2 position, float angle, bool turns)
{
    if (!ecs::isAlive(world, entity) || !ecs::hasComponent(world, entity, ecs::componentIdOf<Transform2D>))
    {
        return false;
    }
    const Matrix4x4 parent = parentMatrix(world, entity);
    Matrix4x4 inverse;
    if (!invert(parent, inverse))
    {
        inverse = Matrix4x4::identity();
    }
    Transform2D& local = *ecs::get<Transform2D>(world, entity);
    const Vector3 now = transformPoint({local.position.x, local.position.y, local.depth}, parent);
    const Vector3 there = transformPoint({position.x, position.y, now.z}, inverse);
    local.position = {there.x, there.y};
    if (turns)
    {
        const Vector3 along = transformDirection({std::cos(angle), std::sin(angle), 0}, inverse);
        local.angle = std::atan2(along.y, along.x);
    }
    markTeleported(world, entity);
    return true;
}

Result<void> teleport(ecs::World& world, ecs::Entity entity, Vector3 position)
{
    return teleportLocal(world, entity, position, {}, false) ? Result<void>{} : Status::NotFound;
}

Result<void> teleport(ecs::World& world, ecs::Entity entity, Vector3 position, Quaternion rotation)
{
    return teleportLocal(world, entity, position, rotation, true) ? Result<void>{} : Status::NotFound;
}

Result<void> teleport(ecs::World& world, ecs::Entity entity, Vector2 position)
{
    return teleport2D(world, entity, position, 0, false) ? Result<void>{} : Status::NotFound;
}

Result<void> teleport(ecs::World& world, ecs::Entity entity, Vector2 position, float angle)
{
    return teleport2D(world, entity, position, angle, true) ? Result<void>{} : Status::NotFound;
}

uint64_t teleportCount(const ecs::World& world)
{
    Teleports& all = teleports();
    std::lock_guard lock(all.mutex);
    const WorldTeleports* here = teleportsOf(all, world);
    return here != nullptr ? here->count : 0;
}

bool teleportedSince(const ecs::World& world, ecs::Entity entity, uint64_t count)
{
    Teleports& all = teleports();
    std::lock_guard lock(all.mutex);
    const WorldTeleports* here = teleportsOf(all, world);
    if (here == nullptr || here->count <= count)
    {
        return false;
    }
    const uint64_t* last = here->last.find(entity.value);
    return last != nullptr && *last > count;
}

void registerTransforms()
{
    ecs::registerComponent<LocalTransform>("Crucible.Scenes.LocalTransform");
    ecs::registerComponent<Transform2D>("Crucible.Scenes.Transform2D");
    ecs::registerComponent<WorldTransform>("Crucible.Scenes.WorldTransform");
}

uint64_t transformPropagationFunction()
{
    const loop::SystemFunction function = propagationSystem;
    return reinterpret_cast<uint64_t>(function);
}

} // namespace crucible::scenes
