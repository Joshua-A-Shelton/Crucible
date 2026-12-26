// Ribbons (ADR 0185): what each entity with one has left behind it, added to
// once everything has moved, its strips built on jobs and drawn as particle
// batches, or a 2D one's (ADR 0189) among the sprites. Nothing here does more than look for one while there are none.

#include "Ribbons.h"
#include "Emitter.h"

#include <crucible/AssetLoads.h>
#include <crucible/HashMap.h>
#include <crucible/HitboxSweeps.h>
#include <crucible/Jobs.h>
#include <crucible/Memory.h>
#include <crucible/Profiler.h>
#include <crucible/Sprite.h>
#include <crucible/SpriteRuns.h>
#include <crucible/Transform.h>

#include <algorithm>
#include <cstring>
#include <type_traits>

namespace crucible::particles {

namespace {

constexpr MemoryTag tag = MemoryTag::Render;
constexpr size_t trailsAJob = 32;

struct Left
{
    ecs::Entity entity;    // none once it's gone; what it left still fades
    RibbonSettings ribbon; // as it last was
    SortPlace sorted{};    // in 2D, as it was last drawn
    float pixel = 1;       // one of a 2D one's texture's, in meters; 0 until that has loaded
    TrailPoint last{};     // where it was at the last step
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
    HashMap<uint64_t, Left*> entities[2]{HashMap<uint64_t, Left*>{tag}, HashMap<uint64_t, Left*>{tag}}; // 3D's, 2D's
    Vector<Left*> all{tag}; // those, and the ones whose entity is gone
    double clock = 0;
    uint64_t steps = 0;
    uint32_t version = 0;   // of the world, before the last step
    uint64_t teleports = 0; // teleportCount() at the last step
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

// Where it is in its chunk, good until components are next added or removed.
struct Seen
{
    ecs::Entity entity;
    const Ribbon* ribbon;     // one of these
    const Ribbon2D* ribbon2D; // is null
    bool changed;             // since the last step, or one beside it was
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
    Vector<Trail*> sampleTrails2D{tag};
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

bool emits(const Seen& one)
{
    return one.ribbon != nullptr ? one.ribbon->emitting : one.ribbon2D->emitting;
}

uint32_t windowOf(const Seen& one)
{
    return one.ribbon != nullptr ? one.ribbon->animationWindow : one.ribbon2D->animationWindow;
}

RibbonSettings settingsOf(const Seen& one)
{
    return one.ribbon != nullptr ? RibbonSettings(*one.ribbon) : RibbonSettings(*one.ribbon2D);
}

template <class R>
void findKind(ecs::World& world, uint32_t since, Vector<Seen>& found)
{
    if (ecs::componentIdOf<R> == ecs::invalidComponent)
    {
        return;
    }
    struct Search
    {
        Vector<Seen>& found;
        uint32_t since;
    } search{found, since};
    const ecs::ComponentId required[] = {ecs::componentIdOf<R>};
    ecs::Query* query = ecs::createQuery(world, {.required = required});
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void* data) {
            const std::span<const R> ribbons = ecs::readColumn<R>(view);
            const ecs::Entity* entities = ecs::entitiesOf(view);
            const auto& [found, since] = *static_cast<Search*>(data);
            const bool changed = ecs::changedSince(view, ecs::componentIdOf<R>, since);
            for (size_t i = 0; i < ribbons.size(); ++i)
            {
                if constexpr (std::is_same_v<R, Ribbon>)
                {
                    found.pushBack({entities[i], &ribbons[i], nullptr, changed});
                }
                else
                {
                    found.pushBack({entities[i], nullptr, &ribbons[i], changed});
                }
            }
        },
        &search);
    ecs::destroyQuery(query);
}

void findRibbons(ecs::World& world, uint32_t since, Vector<Seen>& found)
{
    found.clear();
    findKind<Ribbon>(world, since, found);
    findKind<Ribbon2D>(world, since, found);
}

// Where the entity is, and in 2D which sorting layer.
TrailPoint pointAt(const ecs::World& world, ecs::Entity entity, const RibbonSettings& ribbon, double time)
{
    TrailPoint point = ribbonPoint(ribbon, scenes::computeWorldTransform(world, entity), time);
    if (ribbon.is2D && ribbon.useSpriteLayer)
    {
        if (const ecs::Entity sprite = spriteFor(world, entity); sprite.value != 0)
        {
            point.layer = ecs::read<render2d::Sprite>(world, sprite)->sortingLayer;
        }
    }
    return point;
}

// The step a trail is given: which part of the frame it's laid in.
struct Frame
{
    const ecs::World& world;
    std::span<const animation::AnimationEvent> events;
    hitboxes::FrameSpan span;
    double before; // the clock at the last step
    double now;
    uint64_t teleports; // teleportCount() at the last step
};

void addTo(Left& left, const Frame& frame)
{
    const RibbonSettings& ribbon = left.ribbon;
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
        const ecs::Entity animated = ribbon.is2D ? hitboxes::animatorOf2D(frame.world, left.entity)
                                                 : hitboxes::ownerOf(frame.world, left.entity);
        count = hitboxes::stretchesOf(frame.world, frame.events, animated, ribbon.window, true, frame.span, kept,
                                      stretches);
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
    const TrailPoint here = pointAt(frame.world, left.entity, ribbon, frame.now);
    auto at = [&](float share) {
        return frame.before + (frame.now - frame.before) * static_cast<double>(share);
    };
    bool on = false;
    if (scenes::teleportedSince(frame.world, left.entity, frame.teleports))
    {
        // What's laid fades where it is; a new piece starts where it landed.
        left.trail.end(left.last.time);
        on = count > 0 && stretches[count - 1].to >= 1;
        if (on)
        {
            left.trail.begin(frame.now, nullptr);
            left.trail.add(here, ribbon.duration);
        }
        count = 0;
    }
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
        windows |= windowOf(one) != 0 && emits(one);
    }
    Vector<animation::AnimationEvent> events(tag);
    if (windows)
    {
        events = hitboxes::frameEvents(world);
    }
    const Frame frame{world,  events.span(), {context.frameStartNs, context.deltaSeconds},
                      before, here.clock,    here.teleports};
    here.teleports = scenes::teleportCount(world);
    for (const Seen& one : state.seen)
    {
        HashMap<uint64_t, Left*>& entities = here.entities[one.ribbon2D != nullptr ? 1 : 0];
        Left** known = entities.find(one.entity.value);
        if (known == nullptr)
        {
            if (!emits(one))
            {
                continue;
            }
            auto* left = create<Left>(tag);
            left->entity = one.entity;
            left->ribbon = settingsOf(one);
            // Its own number, spread over 0 to 1.
            left->random = static_cast<float>((++state.made * 2654435769u) >> 8) / 16777216.0f;
            entities.insertOrAssign(one.entity.value, left);
            here.all.pushBack(left);
            known = entities.find(one.entity.value);
        }
        Left& left = **known;
        if (one.changed) // it's large, for its curves
        {
            const RibbonSettings ribbon = settingsOf(one);
            if (left.ribbon.axis != ribbon.axis && left.placed)
            {
                // What's laid fades as it was; the rest goes on from there,
                // turned the new way.
                left.last.across = ribbonAcross(ribbon, scenes::computeWorldTransform(world, one.entity));
                if (left.trail.grows())
                {
                    left.trail.begin(left.last.time, &left.last);
                }
            }
            left.ribbon = ribbon;
        }
        left.seen = here.steps;
        addTo(left, frame);
    }
}

// One pixel of its texture, in meters; 0 until that has loaded. `artPixel`:
// the world's, once it's been asked for.
float pixelOf(ecs::World& world, const RibbonSettings& ribbon, float& artPixel)
{
    if (!ribbon.is2D)
    {
        return 1;
    }
    if (ribbon.texture == assets::AssetId{})
    {
        artPixel = artPixel > 0 ? artPixel : artPixelOf(world);
        return artPixel;
    }
    const render2d::SpriteTexture texture = render2d::spriteTexture(ribbon.texture);
    return texture.ready && texture.pixelsPerUnit > 0 ? 1 / texture.pixelsPerUnit : 0;
}

// Lets go of what has faded, and starts building the rest.
void buildAll(ecs::World& world, WorldRibbons& here)
{
    float artPixel = 0;
    size_t kept = 0;
    for (Left* left : here.all)
    {
        const bool gone = left->entity.value == 0 || left->seen != here.steps;
        if (gone && left->entity.value != 0)
        {
            left->trail.end(left->last.time);
            here.entities[left->ribbon.is2D ? 1 : 0].erase(left->entity.value);
            left->entity = {};
        }
        if (!left->trail.expire(here.clock, left->ribbon.duration) && gone)
        {
            destroy(tag, left);
            continue;
        }
        left->pixel = pixelOf(world, left->ribbon, artPixel);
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
                                     left->trail.build(left->ribbon, job.clock, left->random, left->pixel);
                                 }
                             },
                             &one});
    }
    if (!state.jobs.empty())
    {
        jobs::run(state.jobs.span(), jobs::JobPriority::Frame, state.building);
    }
}

void addStrips(render::ParticleBatchGather& gather, const RibbonSettings& ribbon, const Trail& trail, Vector3 at)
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
                                  .facing = strip.flat ? render::ParticleFacing::Flat : render::ParticleFacing::Camera,
                                  .strip = true,
                                  .boundsMin = strip.boundsMin,
                                  .boundsMax = strip.boundsMax,
                                  .depth = render::viewDepth(gather, at)});
    }
}

Trail& sampleTrail(Vector<Trail*>& trails, size_t i)
{
    while (trails.size() <= i)
    {
        trails.pushBack(create<Trail>(tag));
    }
    return *trails[i];
}

void gatherSamples(render::ParticleBatchGather& gather)
{
    for (size_t i = 0; i < state.samples.size(); ++i)
    {
        const ecs::Entity entity = state.samples[i];
        const Ribbon* ribbon = ecs::isAlive(*gather.world, entity) ? ecs::read<Ribbon>(*gather.world, entity) : nullptr;
        if (ribbon == nullptr)
        {
            continue;
        }
        const Matrix4x4 place = scenes::computeWorldTransform(*gather.world, entity);
        Trail& trail = sampleTrail(state.sampleTrails, i);
        layRibbonSample(trail, *ribbon, place);
        trail.build(*ribbon, 0, 0.5f);
        addStrips(gather, *ribbon, trail, {place.rows[3].x, place.rows[3].y, place.rows[3].z});
    }
}

void addStrips2D(render2d::SpriteGather& gather, const RibbonSettings& ribbon, Trail& trail, const SortPlace& place,
                 float pixel)
{
    if (trail.strips().empty() || !(pixel > 0))
    {
        return;
    }
    const uint32_t texture =
        ribbon.texture == assets::AssetId{} ? whiteDescriptor() : render2d::spriteTexture(ribbon.texture).descriptor;
    if (texture == 0)
    {
        return;
    }
    for (const Trail::Strip& strip : trail.strips())
    {
        // Each part in the layer it was laid in: out from under a bridge, the
        // rest of the trail is still under it.
        render2d::SpriteInstance placing{};
        placing.lit = render2d::isLit(strip.layer, ribbon.unlit) ? 1 : 0;
        const std::span<render2d::SpriteInstance> points = trail.pointsOf2D(strip);
        for (render2d::SpriteInstance& point : points)
        {
            point.texture = texture;
        }
        render2d::addSpriteRun(gather, {.sortingLayer = strip.layer,
                                        .orderInLayer = place.order,
                                        .height = place.height,
                                        .entity = place.index,
                                        .placing = placing,
                                        .instances = points.data(),
                                        .count = static_cast<uint32_t>(points.size()),
                                        .material = ribbon.material,
                                        .strip = true,
                                        .behindSprite = true});
    }
}

// 2D's, among the sprites.
void gatherRibbons2D(render2d::SpriteGather& gather, void*)
{
    if (state.sampled == gather.world && state.sampled != state.game)
    {
        float artPixel = 0;
        for (size_t i = 0; i < state.samples.size(); ++i)
        {
            const ecs::Entity entity = state.samples[i];
            const Ribbon2D* found =
                ecs::isAlive(*gather.world, entity) ? ecs::read<Ribbon2D>(*gather.world, entity) : nullptr;
            if (found == nullptr)
            {
                continue;
            }
            RibbonSettings ribbon(*found);
            const SortPlace sorted =
                sortPlaceOf(*gather.world, entity, ribbon.useSpriteLayer, ribbon.sortingLayer, ribbon.orderInLayer);
            ribbon.sortingLayer = sorted.layer;
            const Matrix4x4 place = scenes::computeWorldTransform(*gather.world, entity);
            const float pixel = pixelOf(*gather.world, ribbon, artPixel);
            Trail& trail = sampleTrail(state.sampleTrails2D, i);
            layRibbonSample(trail, ribbon, place);
            trail.build(ribbon, 0, 0.5f, pixel);
            addStrips2D(gather, ribbon, trail, sorted, pixel);
        }
    }
    const WorldRibbons* here = find(gather.world);
    if (here == nullptr)
    {
        return;
    }
    finishBuilding();
    for (Left* left : here->all)
    {
        const RibbonSettings& ribbon = left->ribbon;
        if (ribbon.is2D)
        {
            if (left->entity.value != 0 && ecs::isAlive(*gather.world, left->entity)) // else as it was
            {
                left->sorted = sortPlaceOf(*gather.world, left->entity, ribbon.useSpriteLayer, ribbon.sortingLayer,
                                           ribbon.orderInLayer);
            }
            addStrips2D(gather, ribbon, left->trail, left->sorted, left->pixel);
        }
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
        if (!left->ribbon.is2D)
        {
            addStrips(gather, left->ribbon, left->trail, left->last.position);
        }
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

// The load starter (ADR 0099): every ribbon's material, and a 2D one's texture.
uint32_t startRibbonLoads(ecs::World& world)
{
    findRibbons(world, 0, state.seen);
    uint32_t waiting = 0;
    for (const Seen& one : state.seen)
    {
        if (one.ribbon2D != nullptr && !(one.ribbon2D->texture == assets::AssetId{}))
        {
            waiting += render2d::spriteTexture(one.ribbon2D->texture).loading ? 1 : 0;
        }
        const render::MaterialHandle material =
            materialOf(one.ribbon != nullptr ? one.ribbon->material : one.ribbon2D->material);
        waiting += material.generation != 0 && assets::pendingLoads() > 0 && !render::isMaterialReady(material) ? 1 : 0;
    }
    return waiting;
}

constexpr render::ParticleBatchSource source{.gather = gatherRibbons, .release = forgetMaterials, .user = nullptr};
constexpr render2d::SpriteRunSource sprites{.gather = gatherRibbons2D, .release = nullptr, .user = nullptr};

// The entity's, of either kind, 3D's first.
Left* leftOf(const ecs::World& world, ecs::Entity entity, size_t kind)
{
    WorldRibbons* here = find(&world);
    Left** left = here != nullptr ? here->entities[kind].find(entity.value) : nullptr;
    return left != nullptr ? *left : nullptr;
}

} // namespace

void stepRibbons(const loop::SystemContext& context, float seconds)
{
    ecs::World& world = *context.world;
    WorldRibbons* here = find(&world);
    findRibbons(world, here != nullptr ? here->version : 0, state.seen);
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
    here->version = ecs::currentVersion(world) - 1; // what's written after this at the same one counts
    buildAll(world, *here);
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
    for (size_t kind = 0; kind < 2; ++kind)
    {
        if (Left* left = leftOf(world, entity, kind))
        {
            finishBuilding();
            left->trail.clear();
            left->placed = false;
        }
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

Trail* trailOf(const ecs::World& world, ecs::Entity entity)
{
    finishBuilding();
    Left* left = leftOf(world, entity, 0);
    left = left != nullptr ? left : leftOf(world, entity, 1);
    return left != nullptr ? &left->trail : nullptr;
}

size_t ribbonsLeft(const ecs::World& world)
{
    const WorldRibbons* here = find(&world);
    return here != nullptr ? here->all.size() : 0;
}

void startRibbons()
{
    ecs::registerComponent<Ribbon>("Crucible.Particles.Ribbon");
    ecs::registerComponent<Ribbon2D>("Crucible.Particles.Ribbon2D");
    render::addParticleBatchSource(source);
    render2d::addSpriteRunSource(sprites);
    assets::registerLoadStarter(startRibbonLoads);
    ecs::addWorldReleased(worldReleased);
}

void stopRibbons()
{
    ecs::removeWorldReleased(worldReleased);
    render::removeParticleBatchSource(source);
    render2d::removeSpriteRunSource(sprites);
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
    for (Vector<Trail*>* trails : {&state.sampleTrails, &state.sampleTrails2D})
    {
        for (Trail* trail : *trails)
        {
            destroy(tag, trail);
        }
        trails->clear();
    }
    state.samples.clear();
    state.sampled = state.game = nullptr;
}

} // namespace crucible::particles
