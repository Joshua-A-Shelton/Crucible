// Ribbons (ADR 0185): what each entity with one has left behind it, added to
// once everything has moved, its strips built on jobs and drawn as particle
// batches. Nothing here does more than look for one while there are none.

#include "Ribbons.h"

#include <crucible/AssetLoads.h>
#include <crucible/HashMap.h>
#include <crucible/HitboxSweeps.h>
#include <crucible/Jobs.h>
#include <crucible/Memory.h>
#include <crucible/Profiler.h>
#include <crucible/Transform.h>

#include <algorithm>
#include <cstring>

namespace crucible::particles {

namespace {

constexpr MemoryTag tag = MemoryTag::Render;
constexpr size_t trailsAJob = 32;

struct Left
{
    ecs::Entity entity; // none once it's gone; what it left still fades
    Ribbon ribbon;      // as it last was
    TrailPoint last{};  // where it was at the last step
    bool placed = false;
    bool open = false; // its window
    bool active = false;
    uint64_t seen = 0;
    float random = 0;
    Trail trail;
};

struct WorldRibbons
{
    const ecs::World* world;
    HashMap<uint64_t, Left*> entities{tag};
    Vector<Left*> all{tag}; // those, and the ones whose entity is gone
    double clock = 0;
    uint64_t steps = 0;
};

struct Material
{
    assets::AssetId id;
    render::MaterialHandle handle; // none if it couldn't be had
};

struct BuildJob
{
    std::span<Left* const> trails;
    double clock;
};

struct Seen
{
    ecs::Entity entity;
    Ribbon ribbon;
};

struct State
{
    Vector<WorldRibbons*> worlds{tag}; // those that have had one
    const ecs::World* game = nullptr;
    Vector<Material> materials{tag}; // few, and kept until the plugin stops
    Vector<Seen> seen{tag};
    jobs::JobCounter building;
    Vector<BuildJob> work{tag};
    Vector<jobs::Job> jobs{tag};
    uint32_t made = 0;
    // The editor's.
    const ecs::World* sampled = nullptr;
    Vector<ecs::Entity> samples{tag};
    Vector<Trail*> sampleTrails{tag};
};

State state;

// Whatever touches trails waits for them to be built.
void finishBuilding()
{
    if (!jobs::isDone(state.building))
    {
        CRUCIBLE_PROFILE_SCOPE("Particles.WaitForRibbons");
        jobs::wait(state.building);
    }
}

render::MaterialHandle materialOf(const assets::AssetId& id)
{
    for (const Material& one : state.materials)
    {
        if (one.id == id)
        {
            return one.handle;
        }
    }
    render::MaterialHandle handle{};
    if (!(id == assets::AssetId{}))
    {
        const Result<render::MaterialHandle> made = render::acquireMaterial(id);
        handle = made ? made.value() : render::MaterialHandle{};
    }
    state.materials.pushBack({id, handle});
    return handle;
}

WorldRibbons* find(const ecs::World* world)
{
    for (WorldRibbons* one : state.worlds)
    {
        if (one->world == world)
        {
            return one;
        }
    }
    return nullptr;
}

void forgetWorld(const ecs::World* world)
{
    for (size_t i = 0; i < state.worlds.size(); ++i)
    {
        if (state.worlds[i]->world == world)
        {
            for (Left* left : state.worlds[i]->all)
            {
                destroy(tag, left);
            }
            destroy(tag, state.worlds[i]);
            state.worlds.removeSwap(i);
            return;
        }
    }
}

void findRibbons(ecs::World& world, Vector<Seen>& found)
{
    found.clear();
    if (ecs::componentIdOf<Ribbon> == ecs::invalidComponent)
    {
        return;
    }
    const ecs::ComponentId required[] = {ecs::componentIdOf<Ribbon>};
    ecs::Query* query = ecs::createQuery(world, {.required = required});
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void* data) {
            const std::span<const Ribbon> ribbons = ecs::readColumn<Ribbon>(view);
            const ecs::Entity* entities = ecs::entitiesOf(view);
            for (size_t i = 0; i < ribbons.size(); ++i)
            {
                static_cast<Vector<Seen>*>(data)->pushBack({entities[i], ribbons[i]});
            }
        },
        &found);
    ecs::destroyQuery(query);
}

// The step a trail is given: which part of the frame it's laid in.
struct Frame
{
    const ecs::World& world;
    std::span<const animation::AnimationEvent> events;
    hitboxes::FrameSpan span;
    double before; // the clock at the last step
    double now;
};

void addTo(Left& left, const Frame& frame)
{
    const Ribbon& ribbon = left.ribbon;
    hitboxes::Stretch stretches[hitboxes::maxStretches];
    uint32_t count = 0;
    if (ribbon.window == 0)
    {
        if (ribbon.emitting)
        {
            stretches[count++] = {left.trail.grows() ? 0.0f : 1.0f, 1, !left.trail.grows()};
        }
        left.open = left.active = false;
    }
    else if (ribbon.emitting)
    {
        hitboxes::Kept kept;
        kept.open = left.open;
        kept.active = left.active;
        count = hitboxes::stretchesOf(frame.world, frame.events, hitboxes::ownerOf(frame.world, left.entity),
                                      ribbon.window, true, frame.span, kept, stretches);
        left.open = kept.open;
        left.active = kept.active;
    }
    else
    {
        left.open = left.active = false;
    }

    if (!ribbon.emitting)
    {
        left.trail.end(left.last.time);
        left.placed = false; // it isn't followed
        return;
    }
    // With a window it's followed while that's closed too, to begin where it
    // was as it opened.
    const Matrix4x4 place = scenes::computeWorldTransform(frame.world, left.entity);
    const TrailPoint here{{place.rows[3].x, place.rows[3].y, place.rows[3].z}, ribbonAcross(ribbon, place), frame.now};
    auto at = [&](float share) {
        return frame.before + (frame.now - frame.before) * static_cast<double>(share);
    };
    bool on = false;
    for (uint32_t i = 0; i < count; ++i)
    {
        const hitboxes::Stretch& stretch = stretches[i];
        if (stretch.fresh || !left.trail.grows())
        {
            left.trail.begin(at(stretch.from), left.placed ? &left.last : nullptr);
        }
        left.trail.add(here, ribbon.duration);
        on = stretch.to >= 1;
        if (!on)
        {
            left.trail.end(at(stretch.to));
        }
    }
    if (!on)
    {
        left.trail.end(frame.before);
    }
    left.last = here;
    left.placed = true;
}

void addToAll(ecs::World& world, WorldRibbons& here, const loop::SystemContext& context, float seconds)
{
    const double before = here.clock;
    here.clock += static_cast<double>(seconds);
    ++here.steps;
    bool windows = false;
    for (const Seen& one : state.seen)
    {
        windows |= one.ribbon.window != 0 && one.ribbon.emitting;
    }
    Vector<animation::AnimationEvent> events(tag);
    if (windows)
    {
        events = hitboxes::frameEvents(world);
    }
    const Frame frame{world, events.span(), {context.frameStartNs, context.deltaSeconds}, before, here.clock};
    for (const Seen& one : state.seen)
    {
        Left** known = here.entities.find(one.entity.value);
        if (known == nullptr)
        {
            if (!one.ribbon.emitting)
            {
                continue;
            }
            auto* left = create<Left>(tag);
            left->entity = one.entity;
            // Its own number, spread over 0 to 1.
            left->random = static_cast<float>((++state.made * 2654435769u) >> 8) / 16777216.0f;
            here.entities.insertOrAssign(one.entity.value, left);
            here.all.pushBack(left);
            known = here.entities.find(one.entity.value);
        }
        Left& left = **known;
        if (left.ribbon.facing != one.ribbon.facing && left.placed)
        {
            // Turned otherwise from here on: what's laid has no such axis.
            left.trail.clear();
            left.placed = false;
        }
        left.ribbon = one.ribbon;
        left.seen = here.steps;
        addTo(left, frame);
    }
}

// Lets go of what has faded, and starts building the rest.
void buildAll(WorldRibbons& here)
{
    size_t kept = 0;
    for (Left* left : here.all)
    {
        const bool gone = left->entity.value == 0 || left->seen != here.steps;
        if (gone && left->entity.value != 0)
        {
            left->trail.end(left->last.time);
            here.entities.erase(left->entity.value);
            left->entity = {};
        }
        if (!left->trail.expire(here.clock, left->ribbon.duration) && gone)
        {
            destroy(tag, left);
            continue;
        }
        here.all[kept++] = left;
    }
    here.all.resize(kept);
    state.work.clear();
    state.jobs.clear();
    for (size_t first = 0; first < kept; first += trailsAJob)
    {
        state.work.pushBack({here.all.span().subspan(first, std::min(trailsAJob, kept - first)), here.clock});
    }
    for (BuildJob& one : state.work)
    {
        state.jobs.pushBack({[](void* data) {
                                 CRUCIBLE_PROFILE_SCOPE("Particles.Ribbons");
                                 const auto& job = *static_cast<BuildJob*>(data);
                                 for (Left* left : job.trails)
                                 {
                                     left->trail.build(left->ribbon, job.clock, left->random);
                                 }
                             },
                             &one});
    }
    if (!state.jobs.empty())
    {
        jobs::run(state.jobs.span(), jobs::JobPriority::Frame, state.building);
    }
}

void addStrips(render::ParticleBatchGather& gather, const Ribbon& ribbon, const Trail& trail, Vector3 at)
{
    if (trail.strips().empty())
    {
        return;
    }
    const render::MaterialHandle material = materialOf(ribbon.material);
    if (material.generation == 0)
    {
        return;
    }
    for (const Trail::Strip& strip : trail.strips())
    {
        render::addParticleBatch(gather,
                                 {.quads = trail.pointsOf(strip),
                                  .material = material,
                                  .facing = ribbon.facing == RibbonFacing::Camera ? render::ParticleFacing::Camera
                                                                                  : render::ParticleFacing::Flat,
                                  .strip = true,
                                  .boundsMin = strip.boundsMin,
                                  .boundsMax = strip.boundsMax,
                                  .depth = render::viewDepth(gather, at)});
    }
}

void gatherSamples(render::ParticleBatchGather& gather)
{
    while (state.sampleTrails.size() < state.samples.size())
    {
        state.sampleTrails.pushBack(create<Trail>(tag));
    }
    for (size_t i = 0; i < state.samples.size(); ++i)
    {
        const ecs::Entity entity = state.samples[i];
        const Ribbon* ribbon = ecs::isAlive(*gather.world, entity) ? ecs::read<Ribbon>(*gather.world, entity) : nullptr;
        if (ribbon == nullptr)
        {
            continue;
        }
        const Matrix4x4 place = scenes::computeWorldTransform(*gather.world, entity);
        Trail& trail = *state.sampleTrails[i];
        layRibbonSample(trail, *ribbon, place);
        trail.build(*ribbon, 0, 0.5f);
        addStrips(gather, *ribbon, trail, {place.rows[3].x, place.rows[3].y, place.rows[3].z});
    }
}

void gatherRibbons(render::ParticleBatchGather& gather, void*)
{
    if (state.sampled == gather.world && state.sampled != state.game)
    {
        gatherSamples(gather);
    }
    const WorldRibbons* here = find(gather.world);
    if (here == nullptr)
    {
        return;
    }
    finishBuilding();
    for (const Left* left : here->all)
    {
        addStrips(gather, left->ribbon, left->trail, left->last.position);
    }
}

void forgetMaterials(void*) // the renderer has stopped, and they with it
{
    state.materials.clear();
}

void worldReleased(const ecs::World& world)
{
    finishBuilding();
    forgetWorld(&world);
    state.game = state.game == &world ? nullptr : state.game;
    if (state.sampled == &world)
    {
        state.sampled = nullptr;
        state.samples.clear();
    }
}

// The load starter (ADR 0099): every ribbon's material.
uint32_t startRibbonLoads(ecs::World& world)
{
    findRibbons(world, state.seen);
    uint32_t waiting = 0;
    for (const Seen& one : state.seen)
    {
        const render::MaterialHandle material = materialOf(one.ribbon.material);
        waiting += material.generation != 0 && assets::pendingLoads() > 0 && !render::isMaterialReady(material) ? 1 : 0;
    }
    return waiting;
}

constexpr render::ParticleBatchSource source{.gather = gatherRibbons, .release = forgetMaterials, .user = nullptr};

} // namespace

void stepRibbons(const loop::SystemContext& context, float seconds)
{
    ecs::World& world = *context.world;
    findRibbons(world, state.seen);
    WorldRibbons* here = find(&world);
    state.game = &world;
    if ((here == nullptr && state.seen.empty()) || !(seconds > 0)) // none, or the game is held
    {
        return;
    }
    finishBuilding();
    if (here == nullptr)
    {
        here = create<WorldRibbons>(tag);
        here->world = &world;
        state.worlds.pushBack(here);
    }
    addToAll(world, *here, context, seconds);
    buildAll(*here);
    if (here->all.empty())
    {
        forgetWorld(&world);
    }
}

void endRibbons()
{
    finishBuilding();
    forgetWorld(state.game);
    state.game = nullptr;
}

void clearRibbon(ecs::World& world, ecs::Entity entity)
{
    WorldRibbons* here = find(&world);
    Left** left = here != nullptr ? here->entities.find(entity.value) : nullptr;
    if (left != nullptr)
    {
        finishBuilding();
        (*left)->trail.clear();
        (*left)->placed = false;
    }
}

void showRibbonSamples(ecs::World& world, std::span<const ecs::Entity> entities)
{
    state.sampled = entities.empty() ? nullptr : &world;
    state.samples.assign(entities);
}

void retryRibbonMaterials()
{
    size_t kept = 0;
    for (const Material& one : state.materials)
    {
        if (one.handle.generation != 0)
        {
            state.materials[kept++] = one;
        }
    }
    state.materials.resize(kept);
}

const Trail* trailOf(const ecs::World& world, ecs::Entity entity)
{
    finishBuilding();
    WorldRibbons* here = find(&world);
    Left** left = here != nullptr ? here->entities.find(entity.value) : nullptr;
    return left != nullptr ? &(*left)->trail : nullptr;
}

size_t ribbonsLeft(const ecs::World& world)
{
    const WorldRibbons* here = find(&world);
    return here != nullptr ? here->all.size() : 0;
}

void startRibbons()
{
    ecs::registerComponent<Ribbon>("Crucible.Particles.Ribbon");
    render::addParticleBatchSource(source);
    assets::registerLoadStarter(startRibbonLoads);
    ecs::addWorldReleased(worldReleased);
}

void stopRibbons()
{
    ecs::removeWorldReleased(worldReleased);
    render::removeParticleBatchSource(source);
    finishBuilding();
    while (!state.worlds.empty())
    {
        forgetWorld(state.worlds.back()->world);
    }
    for (const Material& one : state.materials)
    {
        if (one.handle.generation != 0)
        {
            render::releaseMaterial(one.handle);
        }
    }
    state.materials.clear();
    for (Trail* trail : state.sampleTrails)
    {
        destroy(tag, trail);
    }
    state.sampleTrails.clear();
    state.samples.clear();
    state.sampled = state.game = nullptr;
}

} // namespace crucible::particles
