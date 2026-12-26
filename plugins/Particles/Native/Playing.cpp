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
#include <crucible/Sprite.h>
#include <crucible/SpriteRuns.h>
#include <crucible/TextureFile.h>
#include <crucible/Transform.h>
#include <crucible/Wind.h>
#include <crucible/WorldTime.h>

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
    bool flat = false; // played as a 2D effect
    uint32_t sortingLayer = 0;
    int32_t orderInLayer = 0;
    bool useSpriteLayer = false;
    SortPlace sorted{}; // as it was last drawn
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
    // By entity: those with a ParticleEffect, and those with a ParticleEffect2D.
    HashMap<uint64_t, EntityEffect> entities[2]{HashMap<uint64_t, EntityEffect>(memoryTag),
                                                HashMap<uint64_t, EntityEffect>(memoryTag)};
    uint64_t steps = 0;
    Vector3 forward{};      // the last view's
    bool edited = false;    // stepEditedEffects()'s
    uint64_t teleports = 0; // teleportCount() at the last step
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
    double passed = 0;                    // since the last step, in seconds
    render::TextureHandle white{};        // what a 2D emitter without a texture shows
    Vector<Playing*> gathered{memoryTag}; // 2D's, in the order they were played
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

// Each emitter's; a 2D one's may be none, and is found by its ID as it's drawn.
void acquireMaterials(const EffectData& data, Vector<render::MaterialHandle>& into)
{
    for (const EmitterInfo& emitter : data.emitters)
    {
        if (!data.flat.empty() && isZero(emitter.material))
        {
            into.pushBack({});
            continue;
        }
        const Result<render::MaterialHandle> material = render::acquireMaterial(emitter.material);
        into.pushBack(material ? material.value() : render::MaterialHandle{});
    }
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
                        acquireMaterials(into.data, into.materials);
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
    playing->flat = false;
    playing->sortingLayer = 0;
    playing->orderInLayer = 0;
    playing->useSpriteLayer = false;
    playing->sorted = {};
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
    for (auto& entities : worldOf(world).entities)
    {
        entities.clear();
    }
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

// An entity's effect, 2D or 3D.
struct Seen
{
    ecs::Entity entity;
    ParticleEffect2D effect; // a 3D one's layer and order are 0
    bool flat;
    Matrix4x4 matrix;
};

ParticleEffect2D seenAs(const ParticleEffect& effect)
{
    return {.effect = effect.effect,
            .playOnStart = effect.playOnStart,
            .useSpriteLayer = false,
            .sortingLayer = 0,
            .orderInLayer = 0};
}

ParticleEffect2D seenAs(const ParticleEffect2D& effect)
{
    return effect;
}

// Places are worked out here, not read from WorldTransform: in the editor's
// Play this runs before that's brought up to date, and an entity just made
// has none yet.
template <class Component>
void findEffectsOf(ecs::World& world, Vector<Seen>& found)
{
    if (ecs::componentIdOf<Component> == ecs::invalidComponent)
    {
        return;
    }
    const ecs::ComponentId required[] = {ecs::componentIdOf<Component>};
    ecs::Query* query = ecs::createQuery(world, {.required = required});
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void* data) {
            const std::span<const Component> effects = ecs::readColumn<Component>(view);
            const ecs::Entity* entities = ecs::entitiesOf(view);
            for (size_t i = 0; i < effects.size(); ++i)
            {
                static_cast<Vector<Seen>*>(data)->pushBack(
                    {entities[i], seenAs(effects[i]), std::is_same_v<Component, ParticleEffect2D>, {}});
            }
        },
        &found);
    ecs::destroyQuery(query);
}

void findEffects(ecs::World& world, Vector<Seen>& found)
{
    findEffectsOf<ParticleEffect>(world, found);
    findEffectsOf<ParticleEffect2D>(world, found);
    for (Seen& one : found)
    {
        one.matrix = scenes::computeWorldTransform(world, one.entity);
    }
}

// Entities this step didn't see.
void forgetUnseen(WorldEffects& here, bool clear)
{
    Vector<uint64_t> gone(memoryTag);
    for (auto& entities : here.entities)
    {
        gone.clear();
        for (const auto& entry : entities)
        {
            if (entry.value.seen != here.steps)
            {
                stop(entry.value.playing, clear);
                gone.pushBack(entry.key);
            }
        }
        for (const uint64_t key : gone)
        {
            entities.erase(key);
        }
    }
}

// An entity's effect from its start, where it is.
PlayingEffect startEntity(ecs::World& world, const Seen& one)
{
    Playing& playing = start(one.effect.effect, &world, one.matrix, 0);
    playing.entity = one.entity;
    playing.flat = one.flat;
    playing.sortingLayer = one.effect.sortingLayer;
    playing.orderInLayer = one.effect.orderInLayer;
    playing.useSpriteLayer = one.effect.useSpriteLayer;
    return handleOf(playing);
}

// Where it's sorted is the component's to change as it plays.
void sortAs(PlayingEffect effect, const Seen& one)
{
    if (Playing* playing = find(effect))
    {
        playing->sortingLayer = one.effect.sortingLayer;
        playing->orderInLayer = one.effect.orderInLayer;
        playing->useSpriteLayer = one.effect.useSpriteLayer;
    }
}

void stepEntities(ecs::World& world, WorldEffects& here)
{
    Vector<Seen> found(memoryTag);
    findEffects(world, found);
    for (const Seen& one : found)
    {
        auto& entities = here.entities[one.flat ? 1 : 0];
        EntityEffect* known = entities.find(one.entity.value);
        bool begin = false;
        if (known == nullptr)
        {
            entities.insertOrAssign(one.entity.value, {one.effect.effect, {}, 0});
            known = entities.find(one.entity.value);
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
            known->playing = startEntity(world, one);
        }
        sortAs(known->playing, one);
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
        auto& entities = here.entities[one.flat ? 1 : 0];
        EntityEffect* known = entities.find(one.entity.value);
        if (known == nullptr)
        {
            entities.insertOrAssign(one.entity.value, {one.effect.effect, {}, 0, rest});
            known = entities.find(one.entity.value);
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
            sortAs(known->playing, one);
            continue;
        }
        known->idle += seconds;
        if (known->idle >= rest)
        {
            known->playing = startEntity(world, one);
            known->idle = 0;
        }
    }
    forgetUnseen(here, true);
}

} // namespace

// A white pixel, made the first time a 2D emitter or ribbon has no texture of
// its own.
uint32_t whiteDescriptor()
{
    if (state.white.generation == 0)
    {
        const assets::TextureInfo info{
            .format = assets::TextureFormat::Rgba8, .width = 1, .height = 1, .mipCount = 1, .srgb = 1};
        const uint8_t pixel[] = {255, 255, 255, 255};
        binary::Writer* writer = binary::createWriter(assets::textureFileKind, assets::textureFileVersion);
        Vector<std::byte> file(memoryTag);
        const bool made = binary::addSection(*writer, binary::tag("INFO"), 1,
                                             std::span(reinterpret_cast<const uint8_t*>(&info), sizeof(info)), 16) &&
                          binary::addSection(*writer, assets::textureMipTag(0), 1, pixel, 16) &&
                          binary::writeToMemory(*writer, binary::Compression::None, file);
        binary::destroyWriter(writer);
        const Result<render::TextureHandle> loaded =
            made ? render::loadTexture(std::span(reinterpret_cast<const uint8_t*>(file.data()), file.size()))
                 : Result<render::TextureHandle>(Status::InvalidData);
        state.white = loaded ? loaded.value() : render::TextureHandle{};
    }
    return render::textureDescriptor(state.white);
}

namespace {

// The size of one frame of a 2D emitter's picture, in meters; zero until its
// texture has loaded.
Vector2 pictureOf(const EmitterInfo& info, const Emitter2DInfo& flat, float artPixel)
{
    if (isZero(flat.texture))
    {
        return {artPixel, artPixel};
    }
    const render2d::SpriteTexture texture = render2d::spriteTexture(flat.texture);
    if (!texture.ready || !(texture.pixelsPerUnit > 0))
    {
        return {};
    }
    return {static_cast<float>(texture.width) / (static_cast<float>(info.columns) * texture.pixelsPerUnit),
            static_cast<float>(texture.height) / (static_cast<float>(info.rows) * texture.pixelsPerUnit)};
}

} // namespace

ecs::Entity spriteFor(const ecs::World& world, ecs::Entity entity)
{
    const ecs::ComponentId sprite = ecs::componentIdOf<render2d::Sprite>;
    if (sprite == ecs::invalidComponent)
    {
        return ecs::nullEntity;
    }
    while (entity.value != 0 && !ecs::hasComponent(world, entity, sprite))
    {
        entity = ecs::parentOf(world, entity);
    }
    return entity;
}

SortPlace sortPlaceOf(const ecs::World& world, ecs::Entity entity, bool useSprite, uint32_t layer, int32_t order)
{
    const ecs::Entity sprite = useSprite ? spriteFor(world, entity) : ecs::nullEntity;
    const ecs::Entity with = sprite.value != 0 ? sprite : entity;
    // As the Sprites step reads a sprite's, to tie with it exactly.
    const scenes::WorldTransform* place = ecs::read<scenes::WorldTransform>(world, with);
    SortPlace found{layer, order,
                    place != nullptr ? place->matrix.rows[3].y : scenes::computeWorldTransform(world, with).rows[3].y,
                    ecs::indexOf(with)};
    if (sprite.value != 0)
    {
        const render2d::Sprite* its = ecs::read<render2d::Sprite>(world, sprite);
        found.layer = its->sortingLayer;
        found.order = its->orderInLayer + order;
    }
    return found;
}

// One pixel of the world's art, in meters: its pixel camera's (the one the
// Sprites step draws with), or as sprites are by default.
float artPixelOf(ecs::World& world)
{
    struct Found
    {
        uint32_t entity = UINT32_MAX;
        float pixelsPerUnit = assets::defaultPixelsPerUnit;
    } found;
    if (ecs::componentIdOf<render2d::PixelCamera> == ecs::invalidComponent)
    {
        return 1 / found.pixelsPerUnit;
    }
    const ecs::ComponentId required[] = {ecs::componentIdOf<render2d::PixelCamera>};
    ecs::Query* query = ecs::createQuery(world, {.required = required});
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void* data) {
            auto& found = *static_cast<Found*>(data);
            const std::span<const render2d::PixelCamera> cameras = ecs::readColumn<render2d::PixelCamera>(view);
            const ecs::Entity* entities = ecs::entitiesOf(view);
            for (size_t i = 0; i < cameras.size(); ++i)
            {
                if (ecs::indexOf(entities[i]) < found.entity && cameras[i].width > 0 && cameras[i].height > 0 &&
                    cameras[i].pixelsPerUnit > 0)
                {
                    found = {ecs::indexOf(entities[i]), cameras[i].pixelsPerUnit};
                }
            }
        },
        &found);
    ecs::destroyQuery(query);
    return 1 / found.pixelsPerUnit;
}

namespace {

void addWork(Playing& playing, const Effect& effect, const EmitterStep& common, float artPixel)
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
        if (playing.flat)
        {
            step.flat = &effect.data.flat[i];
            step.picture = pictureOf(info, *step.flat, artPixel);
        }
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
    common.wind = render::blowingWind(world);
    common.forward = here.forward;
    float artPixel = 0; // looked for once a 2D effect plays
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
        if (playing->flat == effect.data.flat.empty() && !effect.data.emitters.empty())
        {
            log::warning(playing->flat ? "a 3D particle effect was played as a 2D one: use Effects.Play"
                                       : "a 2D particle effect was played as a 3D one: use Effects.Play2D");
            free(*playing);
            --state.stats.effects;
            continue;
        }
        if (playing->flat && artPixel == 0)
        {
            artPixel = artPixelOf(world);
        }
        if (playing->entity.value != 0 && ecs::isAlive(world, playing->entity))
        {
            playing->to = scenes::computeWorldTransform(world, playing->entity);
            if (scenes::teleportedSince(world, playing->entity, here.teleports))
            {
                playing->from = playing->to; // nothing made on the way
            }
        }
        if (!playing->placed)
        {
            playing->from = playing->to;
            playing->placed = true;
        }
        addWork(*playing, effect, common, artPixel);
    }

    here.teleports = scenes::teleportCount(world);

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
    state.stats.batches = 0; // the sprites' gather comes after this one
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
        if (playing->generation == 0 || playing->world != gather.world || playing->flat || playing->emitters.empty())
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

// 2D's, among the sprites.
void gatherSprites(render2d::SpriteGather& gather, void*)
{
    state.gathered.clear();
    for (Playing* playing : state.playing)
    {
        if (playing->generation != 0 && playing->world == gather.world && playing->flat && !playing->emitters.empty())
        {
            state.gathered.pushBack(playing);
        }
    }
    if (state.gathered.empty())
    {
        return;
    }
    finishStep();
    // Those played by call sort after every entity, the later the further.
    std::sort(state.gathered.begin(), state.gathered.end(),
              [](const Playing* a, const Playing* b) { return a->generation < b->generation; });
    for (Playing* playing : state.gathered)
    {
        if (playing->entity.value == 0)
        {
            playing->sorted = {playing->sortingLayer, playing->orderInLayer, playing->to.rows[3].y, UINT32_MAX};
        }
        else if (ecs::isAlive(*gather.world, playing->entity)) // else as it was
        {
            playing->sorted = sortPlaceOf(*gather.world, playing->entity, playing->useSpriteLayer,
                                          playing->sortingLayer, playing->orderInLayer);
        }
        const Effect** found = const_cast<const Effect**>(state.effects.find(playing->effect));
        if (found == nullptr || !(*found)->good || (*found)->data.flat.size() != playing->emitters.size())
        {
            continue;
        }
        const EffectData& data = (*found)->data;
        // The first in the list is in front, so it's added last.
        for (size_t i = playing->emitters.size(); i-- > 0;)
        {
            Emitter& emitter = const_cast<Emitter&>(playing->emitters[i]);
            const Emitter2DInfo& info = data.flat[i];
            if (emitter.count() == 0)
            {
                continue;
            }
            const uint32_t texture =
                isZero(info.texture) ? whiteDescriptor() : render2d::spriteTexture(info.texture).descriptor;
            if (texture == 0)
            {
                continue;
            }
            emitter.showing(texture);
            render2d::SpriteInstance placing{};
            placing.lit = render2d::isLit(playing->sorted.layer, info.unlit != 0) ? 1 : 0;
            render2d::addSpriteRun(gather, {.sortingLayer = playing->sorted.layer,
                                            .orderInLayer = playing->sorted.order,
                                            .height = playing->sorted.height,
                                            .entity = playing->sorted.index,
                                            .placing = placing,
                                            .instances = emitter.sprites().data(),
                                            .count = static_cast<uint32_t>(emitter.sprites().size()),
                                            .material = data.emitters[i].material,
                                            .ownPlacing = true});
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
    if (renderer && state.white.generation != 0)
    {
        render::unloadTexture(state.white);
    }
    state.white = {};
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
        for (const Emitter2DInfo& emitter : effect.data.flat)
        {
            loading |= !isZero(emitter.texture) && render2d::spriteTexture(emitter.texture).loading;
        }
        waiting += loading ? 1 : 0;
    }
    return waiting;
}

constexpr render2d::SpriteRunSource sprites{.gather = gatherSprites, .release = nullptr, .user = nullptr};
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

PlayingEffect playEffect2D(assets::AssetId effect, Vector2 position, uint32_t sortingLayer, int32_t orderInLayer,
                           float rotation, uint32_t seed)
{
    if (isZero(effect))
    {
        return {};
    }
    finishStep();
    const Quaternion turned{0, 0, std::sin(rotation * 0.5f), std::cos(rotation * 0.5f)};
    Playing& playing =
        start(effect, nullptr, Matrix4x4::rotation(turned) * Matrix4x4::translation({position.x, position.y, 0}), seed);
    playing.flat = true;
    playing.sortingLayer = sortingLayer;
    playing.orderInLayer = orderInLayer;
    return handleOf(playing);
}

void moveEffect(PlayingEffect effect, Vector3 position, Quaternion rotation, bool turns)
{
    if (Playing* playing = find(effect)) // the jobs have copies of its place
    {
        if (turns)
        {
            playing->to = Matrix4x4::rotation(rotation);
        }
        playing->to.rows[3] = {position.x, position.y, position.z, 1};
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

namespace {

// What an entity plays: `flat` for its ParticleEffect2D.
bool effectOn(ecs::World& world, ecs::Entity entity, bool flat, Seen& seen)
{
    if (!ecs::isAlive(world, entity))
    {
        return false;
    }
    seen = {entity, {}, flat, {}};
    if (flat)
    {
        const ParticleEffect2D* effect = ecs::componentIdOf<ParticleEffect2D> != ecs::invalidComponent
                                             ? ecs::read<ParticleEffect2D>(world, entity)
                                             : nullptr;
        seen.effect = effect != nullptr ? *effect : ParticleEffect2D{};
        return effect != nullptr;
    }
    const ParticleEffect* effect = ecs::read<ParticleEffect>(world, entity);
    seen.effect = effect != nullptr ? seenAs(*effect) : ParticleEffect2D{};
    return effect != nullptr;
}

} // namespace

void playEntityEffect(ecs::World& world, ecs::Entity entity)
{
    finishStep();
    for (const bool flat : {false, true})
    {
        Seen seen{};
        if (!effectOn(world, entity, flat, seen))
        {
            continue;
        }
        WorldEffects& here = gameWorld(world);
        auto& entities = here.entities[flat ? 1 : 0];
        if (const EntityEffect* known = entities.find(entity.value))
        {
            stop(known->playing, false);
        }
        EntityEffect now{seen.effect.effect, {}, here.steps};
        if (!isZero(seen.effect.effect))
        {
            seen.matrix = scenes::computeWorldTransform(world, entity);
            now.playing = startEntity(world, seen);
        }
        entities.insertOrAssign(entity.value, now);
    }
}

void stopEntityEffect(ecs::World& world, ecs::Entity entity, bool clear)
{
    finishStep();
    WorldEffects& here = gameWorld(world);
    for (const bool flat : {false, true})
    {
        auto& entities = here.entities[flat ? 1 : 0];
        Seen seen{};
        if (const EntityEffect* known = entities.find(entity.value))
        {
            stop(known->playing, clear);
        }
        // Before it was ever seen: its start is past.
        else if (effectOn(world, entity, flat, seen))
        {
            entities.insertOrAssign(entity.value, {seen.effect.effect, {}, here.steps});
        }
    }
}

bool isEntityEffectPlaying(ecs::World& world, ecs::Entity entity)
{
    for (const auto& entities : gameWorld(world).entities)
    {
        const EntityEffect* known = entities.find(entity.value);
        if (known != nullptr && isEffectPlaying(known->playing))
        {
            return true;
        }
    }
    return false;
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

void stepEditedEffects(ecs::World& world, std::span<const ecs::Entity> playing, bool all, float seconds,
                       bool wholeWorld)
{
    if (state.game == &world)
    {
        return;
    }
    if (wholeWorld)
    {
        render::advanceWorldTime(world, static_cast<double>(seconds));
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
                     std::span<const LifeRow> life, std::span<const Emitter2DInfo> flat)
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
    copy(flat, data.flat);
    if (isZero(id) || !data.isSound())
    {
        return false;
    }
    finishStep();
    Effect& effect = effectOf(id);
    effect.load = ++state.loads; // what's still loading is older
    Vector<render::MaterialHandle> materials(memoryTag);
    acquireMaterials(data, materials);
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
            for (const render2d::SpriteInstance& sprite : emitter.sprites())
            {
                const Vector3 from = sprite.origin - camera;
                const float depth = dot(from, forward);
                const float area = (sprite.localMax.x - sprite.localMin.x) * (sprite.localMax.y - sprite.localMin.y);
                if (depth >= 0.05f)
                {
                    const float reach = 0.5f * std::sqrt(area) / depth;
                    covered += static_cast<double>(within(dot(from, right) / (depth * slopes.x), reach / slopes.x) *
                                                   within(dot(from, up) / (depth * slopes.y), reach / slopes.y));
                }
            }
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
    ecs::registerComponent<ParticleEffect2D>("Crucible.Particles.ParticleEffect2D");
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
    render2d::addSpriteRunSource(sprites);
    assets::registerLoadStarter(startParticleLoads);
    ecs::addWorldReleased(worldReleased);
    startRibbons();
}

void stopParticles()
{
    stopRibbons();
    ecs::removeWorldReleased(worldReleased);
    render::removeParticleBatchSource(source);
    render2d::removeSpriteRunSource(sprites);
    loop::unregisterSystem(stepSystemName);
    loop::unregisterSystem(timeSystemName);
    forgetAll(true);
}

} // namespace crucible::particles
