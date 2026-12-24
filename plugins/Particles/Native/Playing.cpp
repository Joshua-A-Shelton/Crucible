// What's playing (ADR 0185): effects read once, played on entities and by
// call, their emitters stepped on jobs after everything has moved, and drawn
// as particle batches. The jobs run on from the step to the gather, or to
// whatever asks first.

#include "Emitter.h"
#include "Particles.h"
#include "Ribbons.h"

#include <crucible/AssetLoads.h>
#include <crucible/HashMap.h>
#include <crucible/Jobs.h>
#include <crucible/Log.h>
#include <crucible/Memory.h>
#include <crucible/ParticleBatches.h>
#include <crucible/Profiler.h>
#include <crucible/Transform.h>
#include <crucible/Wind.h>

#include <algorithm>
#include <bit>
#include <chrono>
#include <cmath>
#include <limits>
#include <utility>

namespace crucible::particles {

namespace {

constexpr std::string_view afterTransforms = "crucible.TransformPropagation";

struct IdHash
{
    size_t operator()(const assets::AssetId& id) const
    {
        uint64_t hash = 14695981039346656037ull;
        for (const uint8_t byte : id.bytes)
        {
            hash = (hash ^ byte) * 1099511628211ull;
        }
        return static_cast<size_t>(hash);
    }
};

bool isZero(const assets::AssetId& id)
{
    return id == assets::AssetId{};
}

struct Effect
{
    uint64_t load = 0; // which load fills it; a reload starts another
    bool loading = true;
    bool good = false;
    EffectData data;
    Vector<render::MaterialHandle> materials{memoryTag}; // one per emitter
};

struct Playing
{
    uint32_t index = 0;
    uint32_t generation = 0; // 0 while its slot is free
    assets::AssetId effect{};
    const ecs::World* world = nullptr; // null until the game's next step takes it
    ecs::Entity entity{};              // whose place it follows; none for a call's
    Matrix4x4 from{};
    Matrix4x4 to{};
    uint64_t seed = 0;
    double time = 0;
    bool placed = false; // `from` is a place it has been
    bool stopped = false;
    bool ended = false; // nothing more to make
    Vector<Emitter> emitters{memoryTag};
};

// An entity with a ParticleEffect, since it was first seen.
struct EntityEffect
{
    assets::AssetId effect;
    PlayingEffect playing;
    uint64_t seen;  // the last step it was there
    float idle = 0; // edited: how long since it ended
};

struct WorldEffects
{
    const ecs::World* world;
    HashMap<uint64_t, EntityEffect> entities{memoryTag};
    double windTravel = 0; // the gusts', in gust lengths
    uint64_t steps = 0;
    Vector3 forward{};   // the last view's
    bool edited = false; // stepEditedEffects()'s
};

struct EmitterJob
{
    Emitter* emitter;
    EmitterStep step;
    uint64_t ns = 0; // how long it took
};

struct State
{
    HashMap<assets::AssetId, Effect*, IdHash> effects{memoryTag};
    Vector<Playing*> playing{memoryTag}; // by index; those free kept for their memory
    Vector<uint32_t> unused{memoryTag};
    Vector<WorldEffects*> worlds{memoryTag};
    const ecs::World* game = nullptr; // the last one stepped
    jobs::JobCounter stepping;        // `work`'s
    Vector<EmitterJob> work{memoryTag};
    bool counted = false; // `work` is a game's, for the stats
    Vector<jobs::Job> jobs{memoryTag};
    uint64_t loads = 0;
    uint64_t seeds = 0;
    double passed = 0; // since the last step, in seconds
    ParticleStats stats{};
};

State state;

uint64_t nanoseconds(std::chrono::steady_clock::time_point since)
{
    return static_cast<uint64_t>(
        std::chrono::duration_cast<std::chrono::nanoseconds>(std::chrono::steady_clock::now() - since).count());
}

uint64_t workNs()
{
    uint64_t sum = 0;
    for (const EmitterJob& one : state.work)
    {
        sum += one.ns;
    }
    return sum;
}

// Whatever touches particles, or starts another step, waits for the last.
void finishStep()
{
    if (jobs::isDone(state.stepping))
    {
        return;
    }
    CRUCIBLE_PROFILE_SCOPE("Particles.Wait");
    const auto started = std::chrono::steady_clock::now();
    jobs::wait(state.stepping);
    state.stats.waitNs += nanoseconds(started);
}

// ---------------------------------------------------------------------------
// Assets
// ---------------------------------------------------------------------------

void releaseMaterials(Effect& effect)
{
    for (const render::MaterialHandle material : effect.materials)
    {
        if (material.generation != 0)
        {
            render::releaseMaterial(material);
        }
    }
    effect.materials.clear();
}

// The effect, a load of it started now if need be; it may still be loading.
Effect& effectOf(const assets::AssetId& id)
{
    if (Effect** found = state.effects.find(id))
    {
        return **found;
    }
    struct Load
    {
        assets::AssetId id;
        uint64_t load;
        bool good;
        EffectData data;
    };
    auto* effect = create<Effect>(memoryTag);
    effect->load = ++state.loads;
    state.effects.insertOrAssign(id, effect);
    auto* load = create<Load>(memoryTag);
    load->id = id;
    load->load = effect->load;
    load->good = false;
    assets::startLoad({
        .id = id,
        .context = load,
        .prepare =
            [](void* context, std::span<const uint8_t> bytes, bool found) {
                auto& self = *static_cast<Load*>(context);
                self.good = found && self.data.read(bytes);
            },
        .publish =
            [](void* context) {
                auto* self = static_cast<Load*>(context);
                Effect** entry = state.effects.find(self->id);
                if (entry != nullptr && (*entry)->load == self->load) // not reloaded meanwhile
                {
                    Effect& into = **entry;
                    into.loading = false;
                    into.good = self->good;
                    into.data = static_cast<EffectData&&>(self->data);
                    if (self->good)
                    {
                        for (const EmitterInfo& emitter : into.data.emitters)
                        {
                            const Result<render::MaterialHandle> material = render::acquireMaterial(emitter.material);
                            into.materials.pushBack(material ? material.value() : render::MaterialHandle{});
                        }
                    }
                    else
                    {
                        log::warning("a particle effect can't be read (reimport it)");
                    }
                }
                destroy(memoryTag, self);
            },
    });
    return **state.effects.find(id); // published already, without job workers
}

// ---------------------------------------------------------------------------
// Playing
// ---------------------------------------------------------------------------

Playing* find(PlayingEffect effect)
{
    if (effect.generation == 0 || effect.index >= state.playing.size())
    {
        return nullptr;
    }
    Playing* playing = state.playing[effect.index];
    return playing->generation == effect.generation ? playing : nullptr;
}

PlayingEffect handleOf(const Playing& playing)
{
    return {playing.index, playing.generation};
}

Playing& start(const assets::AssetId& effect, const ecs::World* world, const Matrix4x4& place, uint32_t seed)
{
    static uint32_t generations = 0;
    Playing* playing;
    if (!state.unused.empty())
    {
        playing = state.playing[state.unused.back()];
        state.unused.popBack();
    }
    else
    {
        playing = create<Playing>(memoryTag);
        playing->index = static_cast<uint32_t>(state.playing.size());
        state.playing.pushBack(playing);
    }
    generations += generations + 1 == 0 ? 2 : 1; // never 0
    playing->generation = generations;
    playing->effect = effect;
    playing->world = world;
    playing->entity = {};
    playing->from = playing->to = place;
    playing->seed = seed != 0 ? seed : (++state.seeds << 32 | 0x5eed);
    playing->time = 0;
    playing->placed = playing->stopped = playing->ended = false;
    effectOf(effect); // loading, if it isn't here
    return *playing;
}

// Its slot, and its emitters' memory, are the next one's.
void free(Playing& playing)
{
    for (Emitter& emitter : playing.emitters)
    {
        emitter.clear();
    }
    playing.generation = 0;
    state.unused.pushBack(playing.index);
}

void stop(PlayingEffect effect, bool clear)
{
    Playing* playing = find(effect);
    if (playing == nullptr)
    {
        return;
    }
    playing->stopped = true;
    if (clear)
    {
        free(*playing);
    }
}

size_t alive(const Playing& playing)
{
    size_t count = 0;
    for (const Emitter& emitter : playing.emitters)
    {
        count += emitter.count();
    }
    return count;
}

WorldEffects& worldOf(const ecs::World& world)
{
    for (WorldEffects* one : state.worlds)
    {
        if (one->world == &world)
        {
            return *one;
        }
    }
    auto* added = create<WorldEffects>(memoryTag);
    added->world = &world;
    state.worlds.pushBack(added);
    return *added;
}

// Every effect of a world's, gone.
void clearWorld(const ecs::World& world)
{
    for (Playing* playing : state.playing)
    {
        if (playing->generation != 0 && playing->world == &world)
        {
            free(*playing);
        }
    }
    worldOf(world).entities.clear();
}

// A world as its game sees it: what the editor played in it before is gone.
WorldEffects& gameWorld(const ecs::World& world)
{
    WorldEffects& here = worldOf(world);
    if (here.edited)
    {
        finishStep();
        clearWorld(world);
        here.edited = false;
    }
    return here;
}

// ---------------------------------------------------------------------------
// The step
// ---------------------------------------------------------------------------

struct Seen
{
    ecs::Entity entity;
    ParticleEffect effect;
    Matrix4x4 matrix;
};

// Places are worked out here, not read from WorldTransform: in the editor's
// Play this runs before that's brought up to date, and an entity just made
// has none yet.
void findEffects(ecs::World& world, Vector<Seen>& found)
{
    if (ecs::componentIdOf<ParticleEffect> == ecs::invalidComponent)
    {
        return;
    }
    const ecs::ComponentId required[] = {ecs::componentIdOf<ParticleEffect>};
    ecs::Query* query = ecs::createQuery(world, {.required = required});
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void* data) {
            const std::span<const ParticleEffect> effects = ecs::readColumn<ParticleEffect>(view);
            const ecs::Entity* entities = ecs::entitiesOf(view);
            for (size_t i = 0; i < effects.size(); ++i)
            {
                static_cast<Vector<Seen>*>(data)->pushBack({entities[i], effects[i], {}});
            }
        },
        &found);
    ecs::destroyQuery(query);
    for (Seen& one : found)
    {
        one.matrix = scenes::computeWorldTransform(world, one.entity);
    }
}

// Entities this step didn't see.
void forgetUnseen(WorldEffects& here, bool clear)
{
    Vector<uint64_t> gone(memoryTag);
    for (const auto& entry : here.entities)
    {
        if (entry.value.seen != here.steps)
        {
            stop(entry.value.playing, clear);
            gone.pushBack(entry.key);
        }
    }
    for (const uint64_t key : gone)
    {
        here.entities.erase(key);
    }
}

void stepEntities(ecs::World& world, WorldEffects& here)
{
    Vector<Seen> found(memoryTag);
    findEffects(world, found);
    for (const Seen& one : found)
    {
        EntityEffect* known = here.entities.find(one.entity.value);
        bool begin = false;
        if (known == nullptr)
        {
            here.entities.insertOrAssign(one.entity.value, {one.effect.effect, {}, 0});
            known = here.entities.find(one.entity.value);
            begin = one.effect.playOnStart;
        }
        else if (!(known->effect == one.effect.effect))
        {
            // Given another while it played: on with that one.
            const Playing* playing = find(known->playing);
            begin = playing != nullptr && !playing->stopped;
            stop(known->playing, false);
            known->effect = one.effect.effect;
        }
        known->seen = here.steps;
        if (begin && !isZero(one.effect.effect))
        {
            Playing& playing = start(one.effect.effect, &world, one.matrix, 0);
            playing.entity = one.entity;
            known->playing = handleOf(playing);
        }
    }
    forgetUnseen(here, false); // their particles finish without them
}

// As stepEntities(), for the editor.
void stepEditedEntities(ecs::World& world, WorldEffects& here, std::span<const ecs::Entity> shown, bool all,
                        float seconds)
{
    constexpr float rest = 0.5f; // before one that ended plays again
    Vector<Seen> found(memoryTag);
    findEffects(world, found);
    for (const Seen& one : found)
    {
        if (isZero(one.effect.effect) || (!all && std::find(shown.begin(), shown.end(), one.entity) == shown.end()))
        {
            continue;
        }
        EntityEffect* known = here.entities.find(one.entity.value);
        if (known == nullptr)
        {
            here.entities.insertOrAssign(one.entity.value, {one.effect.effect, {}, 0, rest});
            known = here.entities.find(one.entity.value);
        }
        else if (!(known->effect == one.effect.effect))
        {
            stop(known->playing, true);
            known->effect = one.effect.effect;
            known->idle = rest;
        }
        known->seen = here.steps;
        if (find(known->playing) != nullptr)
        {
            continue;
        }
        known->idle += seconds;
        if (known->idle >= rest)
        {
            Playing& playing = start(one.effect.effect, &world, one.matrix, 0);
            playing.entity = one.entity;
            known->playing = handleOf(playing);
            known->idle = 0;
        }
    }
    forgetUnseen(here, true);
}

ParticleWind windOf(ecs::World& world, WorldEffects& here, float seconds)
{
    struct Best
    {
        uint32_t entity = UINT32_MAX;
        render::Wind wind{};
    } best;
    if (ecs::componentIdOf<render::Wind> != ecs::invalidComponent)
    {
        const ecs::ComponentId required[] = {ecs::componentIdOf<render::Wind>};
        ecs::Query* query = ecs::createQuery(world, {.required = required});
        ecs::forEachChunk(
            *query,
            [](const ecs::ChunkView& view, void* data) {
                auto& lowest = *static_cast<Best*>(data);
                const std::span<const render::Wind> winds = ecs::readColumn<render::Wind>(view);
                const ecs::Entity* entities = ecs::entitiesOf(view);
                for (size_t i = 0; i < winds.size(); ++i)
                {
                    if (ecs::indexOf(entities[i]) < lowest.entity)
                    {
                        lowest = {ecs::indexOf(entities[i]), winds[i]};
                    }
                }
            },
            &best);
        ecs::destroyQuery(query);
    }
    const float reach = length(best.wind.direction);
    if (best.entity == UINT32_MAX || !(reach > 0))
    {
        return {};
    }
    ParticleWind wind;
    wind.direction = best.wind.direction / reach;
    wind.velocity = wind.direction * best.wind.speed;
    wind.gusts = std::clamp(best.wind.gusts, 0.0f, 1.0f);
    wind.gustLength = std::max(best.wind.gustLength, 0.01f);
    here.windTravel = std::fmod(here.windTravel + static_cast<double>(best.wind.speed * seconds / wind.gustLength),
                                1000.0); // where both of its waves repeat
    wind.travel = static_cast<float>(here.windTravel);
    return wind;
}

void addWork(Playing& playing, const Effect& effect, const EmitterStep& common)
{
    playing.emitters.resize(effect.data.emitters.size());
    playing.ended = true;
    for (size_t i = 0; i < playing.emitters.size(); ++i)
    {
        const EmitterInfo& info = effect.data.emitters[i];
        EmitterStep step = common;
        step.info = &info;
        step.bursts = effect.data.burstsOf(i);
        step.life = effect.data.lifeOf(i);
        step.from = playing.from;
        step.to = playing.to;
        step.time = playing.time;
        step.seed = playing.seed + i * 0x9e3779b97f4a7c15ull;
        step.emitting = !playing.stopped && !Emitter::ended(info, playing.time);
        playing.ended &= !step.emitting;
        if (step.emitting || playing.emitters[i].count() > 0)
        {
            state.work.pushBack({&playing.emitters[i], step});
        }
    }
    playing.time += static_cast<double>(common.seconds);
    playing.from = playing.to;
}

// Whatever plays in the world, its jobs started.
void stepPlaying(ecs::World& world, WorldEffects& here, float seconds)
{
    EmitterStep common{};
    common.seconds = seconds;
    common.wind = windOf(world, here, seconds);
    common.forward = here.forward;
    state.work.clear();
    for (Playing* playing : state.playing)
    {
        if (playing->generation == 0)
        {
            continue;
        }
        ++state.stats.effects;
        if (playing->world == nullptr && !here.edited)
        {
            playing->world = &world; // played by call
        }
        if (playing->world != &world)
        {
            continue;
        }
        const Effect& effect = effectOf(playing->effect);
        const size_t living = alive(*playing); // after the last step
        state.stats.particles += static_cast<uint32_t>(living);
        if ((!effect.loading && !effect.good) || ((playing->ended || playing->stopped) && living == 0))
        {
            free(*playing);
            --state.stats.effects;
            continue;
        }
        if (effect.loading)
        {
            continue; // it begins once it's here
        }
        if (playing->entity.value != 0 && ecs::isAlive(world, playing->entity))
        {
            playing->to = scenes::computeWorldTransform(world, playing->entity);
        }
        if (!playing->placed)
        {
            playing->from = playing->to;
            playing->placed = true;
        }
        addWork(*playing, effect, common);
    }

    // Large emitters split further, so the first job may as well be the
    // largest.
    state.jobs.clear();
    for (EmitterJob& one : state.work)
    {
        state.jobs.pushBack({[](void* data) {
                                 CRUCIBLE_PROFILE_SCOPE("Particles.Emitter");
                                 auto& job = *static_cast<EmitterJob*>(data);
                                 const auto began = std::chrono::steady_clock::now();
                                 job.emitter->step(job.step);
                                 job.ns = nanoseconds(began);
                             },
                             &one});
    }
    if (!state.jobs.empty())
    {
        jobs::run(state.jobs.span(), jobs::JobPriority::Frame, state.stepping);
    }
}

// ---------------------------------------------------------------------------
// Drawing
// ---------------------------------------------------------------------------

void gatherParticles(render::ParticleBatchGather& gather, void*)
{
    finishStep();
    state.stats.batches = 0;
    WorldEffects* here = nullptr;
    for (WorldEffects* one : state.worlds)
    {
        here = one->world == gather.world ? one : here;
    }
    if (here == nullptr)
    {
        return;
    }
    here->forward = gather.forward;
    for (Playing* playing : state.playing)
    {
        if (playing->generation == 0 || playing->world != gather.world || playing->emitters.empty())
        {
            continue;
        }
        const Effect** found = const_cast<const Effect**>(state.effects.find(playing->effect));
        if (found == nullptr || !(*found)->good)
        {
            continue;
        }
        const Effect& effect = **found;
        const Vector4 origin = playing->to.rows[3];
        const float depth = render::viewDepth(gather, {origin.x, origin.y, origin.z});
        for (size_t i = 0; i < playing->emitters.size(); ++i)
        {
            Emitter& emitter = playing->emitters[i];
            const EmitterInfo& info = effect.data.emitters[i];
            if (emitter.count() == 0 || effect.materials[i].generation == 0)
            {
                continue;
            }
            if (info.sorted != 0)
            {
                emitter.sort(gather.forward); // only if the view has turned since the step
            }
            render::addParticleBatch(gather, {.quads = emitter.quads(),
                                              .material = effect.materials[i],
                                              .facing = static_cast<render::ParticleFacing>(info.facing),
                                              .columns = info.columns,
                                              .rows = info.rows,
                                              .boundsMin = emitter.boundsMin,
                                              .boundsMax = emitter.boundsMax,
                                              .depth = depth});
            ++state.stats.batches;
        }
    }
}

// `renderer`: it's still there to hand materials back to.
void forgetAll(bool renderer)
{
    finishStep();
    for (Playing* playing : state.playing)
    {
        destroy(memoryTag, playing);
    }
    state.playing.clear();
    state.unused.clear();
    for (WorldEffects* world : state.worlds)
    {
        destroy(memoryTag, world);
    }
    state.worlds.clear();
    for (auto& entry : state.effects)
    {
        if (renderer)
        {
            releaseMaterials(*entry.value);
        }
        destroy(memoryTag, entry.value);
    }
    state.effects.clear();
    state.game = nullptr;
    state.stats = {};
}

void releaseAll(void*)
{
    forgetAll(false);
}

void worldReleased(const ecs::World& world)
{
    finishStep();
    const bool game = state.game == &world;
    for (Playing* playing : state.playing)
    {
        if (playing->generation != 0 && (playing->world == &world || (game && playing->world == nullptr)))
        {
            free(*playing);
        }
    }
    size_t kept = 0;
    for (WorldEffects* one : state.worlds)
    {
        if (one->world == &world)
        {
            destroy(memoryTag, one);
        }
        else
        {
            state.worlds[kept++] = one;
        }
    }
    state.worlds.resize(kept);
    state.game = game ? nullptr : state.game;
}

// The load starter (ADR 0099): every entity's effect, then its materials.
uint32_t startParticleLoads(ecs::World& world)
{
    Vector<Seen> found(memoryTag);
    findEffects(world, found);
    uint32_t waiting = 0;
    for (const Seen& one : found)
    {
        if (isZero(one.effect.effect))
        {
            continue;
        }
        const Effect& effect = effectOf(one.effect.effect);
        bool loading = effect.loading;
        if (!loading && assets::pendingLoads() > 0)
        {
            for (const render::MaterialHandle material : effect.materials)
            {
                loading |= material.generation != 0 && !render::isMaterialReady(material);
            }
        }
        waiting += loading ? 1 : 0;
    }
    return waiting;
}

constexpr render::ParticleBatchSource source{.gather = gatherParticles, .release = releaseAll, .user = nullptr};

} // namespace

void passParticleTime(const loop::SystemContext& context, void*)
{
    state.passed += std::max(context.deltaSeconds, 0.0);
}

void endParticles(const loop::SystemContext&, void*)
{
    endRibbons();
    if (state.game != nullptr)
    {
        worldReleased(*state.game);
        state.stats = {};
        state.passed = 0;
    }
}

void stepParticles(const loop::SystemContext& context, void*)
{
    finishStep();
    const auto started = std::chrono::steady_clock::now();
    ecs::World& world = *context.world;
    state.game = &world;
    WorldEffects& here = gameWorld(world);
    ++here.steps;
    const auto seconds = static_cast<float>(std::exchange(state.passed, 0.0));
    state.stats = {.batches = state.stats.batches};
    stepEntities(world, here);
    state.counted = true;
    stepPlaying(world, here, seconds);
    stepRibbons(context, seconds);
    state.stats.stepNs = nanoseconds(started);
}

PlayingEffect playEffect(assets::AssetId effect, Vector3 position, Quaternion rotation, uint32_t seed)
{
    if (isZero(effect))
    {
        return {};
    }
    finishStep();
    return handleOf(start(effect, nullptr, Matrix4x4::rotation(rotation) * Matrix4x4::translation(position), seed));
}

void moveEffect(PlayingEffect effect, Vector3 position, Quaternion rotation)
{
    if (Playing* playing = find(effect)) // the jobs have copies of its place
    {
        playing->to = Matrix4x4::rotation(rotation) * Matrix4x4::translation(position);
    }
}

void stopEffect(PlayingEffect effect, bool clear)
{
    finishStep();
    stop(effect, clear);
}

bool isEffectPlaying(PlayingEffect effect)
{
    finishStep();
    const Playing* playing = find(effect);
    if (playing == nullptr)
    {
        return false;
    }
    return (!playing->ended && !playing->stopped) || alive(*playing) > 0;
}

void playEntityEffect(ecs::World& world, ecs::Entity entity)
{
    const ParticleEffect* effect = ecs::isAlive(world, entity) ? ecs::read<ParticleEffect>(world, entity) : nullptr;
    if (effect == nullptr)
    {
        return;
    }
    finishStep();
    WorldEffects& here = gameWorld(world);
    if (const EntityEffect* known = here.entities.find(entity.value))
    {
        stop(known->playing, false);
    }
    EntityEffect now{effect->effect, {}, here.steps};
    if (!isZero(effect->effect))
    {
        Playing& playing = start(effect->effect, &world, scenes::computeWorldTransform(world, entity), 0);
        playing.entity = entity;
        now.playing = handleOf(playing);
    }
    here.entities.insertOrAssign(entity.value, now);
}

void stopEntityEffect(ecs::World& world, ecs::Entity entity, bool clear)
{
    finishStep();
    WorldEffects& here = gameWorld(world);
    if (const EntityEffect* known = here.entities.find(entity.value))
    {
        stop(known->playing, clear);
        return;
    }
    // Before it was ever seen: its start is past.
    if (const ParticleEffect* effect = ecs::isAlive(world, entity) ? ecs::read<ParticleEffect>(world, entity) : nullptr)
    {
        here.entities.insertOrAssign(entity.value, {effect->effect, {}, here.steps});
    }
}

bool isEntityEffectPlaying(ecs::World& world, ecs::Entity entity)
{
    const EntityEffect* known = gameWorld(world).entities.find(entity.value);
    return known != nullptr && isEffectPlaying(known->playing);
}

bool reloadParticles(assets::AssetId id)
{
    retryRibbonMaterials();
    Effect** found = state.effects.find(id);
    if (found == nullptr)
    {
        return false;
    }
    finishStep();
    for (Playing* playing : state.playing)
    {
        if (playing->generation == 0 || !(playing->effect == id))
        {
            continue;
        }
        for (Emitter& emitter : playing->emitters)
        {
            emitter.clear();
        }
        playing->time = 0;
        playing->placed = playing->ended = false;
    }
    releaseMaterials(**found);
    destroy(memoryTag, *found);
    state.effects.erase(id);
    return true;
}

ParticleStats particleStats()
{
    finishStep();
    ParticleStats stats = state.stats;
    if (state.counted)
    {
        stats.jobNs += workNs();
    }
    return stats;
}

void stepEditedEffects(ecs::World& world, std::span<const ecs::Entity> playing, bool all, float seconds)
{
    if (state.game == &world)
    {
        return;
    }
    finishStep();
    WorldEffects& here = worldOf(world);
    if (!here.edited)
    {
        clearWorld(world);
        here.edited = true;
    }
    ++here.steps;
    // The stats are the game's.
    ParticleStats stats = state.stats;
    stats.jobNs += state.counted ? workNs() : 0;
    state.counted = false;
    stepEditedEntities(world, here, playing, all, seconds);
    stepPlaying(world, here, seconds);
    state.stats = stats;
}

void restartEditedEffects(ecs::World& world)
{
    if (worldOf(world).edited)
    {
        finishStep();
        clearWorld(world);
    }
}

bool changeParticles(assets::AssetId id, std::span<const EmitterInfo> emitters, std::span<const EmitterBurst> bursts,
                     std::span<const LifeRow> life)
{
    EffectData data;
    auto copy = [](const auto& from, auto& to) {
        to.reserve(from.size());
        for (const auto& one : from)
        {
            to.pushBack(one);
        }
    };
    copy(emitters, data.emitters);
    copy(bursts, data.bursts);
    copy(life, data.life);
    if (isZero(id) || !data.isSound())
    {
        return false;
    }
    finishStep();
    Effect& effect = effectOf(id);
    effect.load = ++state.loads; // what's still loading is older
    Vector<render::MaterialHandle> materials(memoryTag);
    for (const EmitterInfo& emitter : data.emitters)
    {
        const Result<render::MaterialHandle> material = render::acquireMaterial(emitter.material);
        materials.pushBack(material ? material.value() : render::MaterialHandle{});
    }
    for (Playing* playing : state.playing)
    {
        if (playing->generation == 0 || !(playing->effect == id) || playing->emitters.empty())
        {
            continue;
        }
        const size_t before = std::min(playing->emitters.size(), effect.data.emitters.size());
        playing->emitters.resize(data.emitters.size());
        for (size_t i = 0; i < playing->emitters.size(); ++i)
        {
            const EmitterInfo& now = data.emitters[i];
            playing->emitters[i].change(i < before ? effect.data.emitters[i] : now, now, playing->time);
        }
        playing->ended = false;
    }
    releaseMaterials(effect);
    effect.materials = static_cast<Vector<render::MaterialHandle>&&>(materials);
    effect.data = static_cast<EffectData&&>(data);
    effect.loading = false;
    effect.good = true;
    return true;
}

EffectCost effectCost(ecs::World& world, ecs::Entity entity, Vector3 camera, Quaternion rotation, Vector2 slopes)
{
    finishStep();
    const Matrix4x4 turned = Matrix4x4::rotation(rotation);
    const Vector3 right{turned.rows[0].x, turned.rows[0].y, turned.rows[0].z};
    const Vector3 up{turned.rows[1].x, turned.rows[1].y, turned.rows[1].z};
    const Vector3 forward{turned.rows[2].x, turned.rows[2].y, turned.rows[2].z};
    auto half = [](uint32_t bits) {
        return bits == 0 ? 0.0f : std::bit_cast<float>((bits << 13) + (112u << 23)); // as positiveHalf() makes them
    };
    // The part of a span's length, `reach` either side of `at`, within -1 to 1.
    auto within = [](float at, float reach) {
        return std::max(std::min(at + reach, 1.0f) - std::max(at - reach, -1.0f), 0.0f);
    };
    EffectCost cost{};
    constexpr float far = std::numeric_limits<float>::max();
    Vector3 low{far, far, far}, high{-far, -far, -far};
    double covered = 0; // of the view's 2 by 2
    for (const Playing* playing : state.playing)
    {
        if (playing->generation == 0 || playing->world != &world ||
            (entity.value != 0 && playing->entity.value != entity.value))
        {
            continue;
        }
        const Effect** effect = const_cast<const Effect**>(state.effects.find(playing->effect));
        for (size_t i = 0; i < playing->emitters.size(); ++i)
        {
            const Emitter& emitter = playing->emitters[i];
            if (emitter.count() == 0)
            {
                continue;
            }
            low = min(low, emitter.boundsMin);
            high = max(high, emitter.boundsMax);
            cost.particles += static_cast<uint32_t>(emitter.count());
            const auto facing = static_cast<render::ParticleFacing>((*effect)->data.emitters[i].facing);
            for (const render::ParticleQuad& quad : emitter.quads())
            {
                const Vector3 from = quad.position - camera;
                const float depth = dot(from, forward);
                if (depth < 0.05f)
                {
                    continue;
                }
                float area = half(quad.size & 0xffff) * half(quad.size >> 16);
                if (facing != render::ParticleFacing::Camera)
                {
                    // Seen at a slant, it covers less.
                    const float x = static_cast<float>(static_cast<int16_t>(quad.axis & 0xffff)) / 32767.0f;
                    const float y = static_cast<float>(static_cast<int16_t>(quad.axis >> 16)) / 32767.0f;
                    Vector3 axis{x, y, 1 - std::fabs(x) - std::fabs(y)};
                    if (axis.z < 0)
                    {
                        axis.x = (1 - std::fabs(y)) * (x >= 0 ? 1.0f : -1.0f);
                        axis.y = (1 - std::fabs(x)) * (y >= 0 ? 1.0f : -1.0f);
                    }
                    const float along = std::fabs(dot(axis, from)) / std::max(length(axis) * length(from), 1.0e-6f);
                    area *=
                        facing == render::ParticleFacing::Flat ? along : std::sqrt(std::max(1 - along * along, 0.0f));
                }
                const float reach = 0.5f * std::sqrt(area) / depth;
                covered += static_cast<double>(within(dot(from, right) / (depth * slopes.x), reach / slopes.x) *
                                               within(dot(from, up) / (depth * slopes.y), reach / slopes.y));
            }
        }
    }
    cost.coverage = static_cast<float>(covered / 4);
    if (cost.particles > 0)
    {
        cost.boundsMin = low;
        cost.boundsMax = high;
    }
    return cost;
}

void startParticles()
{
    ecs::registerComponent<ParticleEffect>("Crucible.Particles.ParticleEffect");
    const std::string_view after[] = {afterTransforms};
    loop::registerSystem({.name = stepSystemName,
                          .phase = "RenderPrepare",
                          .function = stepParticles,
                          .after = after,
                          .gameplay = true,
                          .stop = endParticles});
    loop::registerSystem(
        {.name = timeSystemName, .phase = "LateUpdate", .function = passParticleTime, .gameplay = true});
    render::addParticleBatchSource(source);
    assets::registerLoadStarter(startParticleLoads);
    ecs::addWorldReleased(worldReleased);
    startRibbons();
}

void stopParticles()
{
    stopRibbons();
    ecs::removeWorldReleased(worldReleased);
    render::removeParticleBatchSource(source);
    loop::unregisterSystem(stepSystemName);
    loop::unregisterSystem(timeSystemName);
    forgetAll(true);
}

} // namespace crucible::particles
