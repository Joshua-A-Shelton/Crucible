#include "RenderInternal.h"

#include <crucible/Log.h>
#include <crucible/Memory.h>
#include <crucible/Profiler.h>
#include <crucible/RenderSchedule.h>
#include <crucible/Vector.h>

#include <cstdio>
#include <cstring>

namespace crucible::render {

namespace {

// Registered keys' names, back to back.
struct KeyRegistry
{
    Vector<char> names{MemoryTag::Render};
    Vector<uint32_t> ends{MemoryTag::Render};

    std::string_view name(uint32_t index) const
    {
        const uint32_t begin = index == 0 ? 0 : ends[index - 1];
        return {names.data() + begin, ends[index] - begin};
    }
};

KeyRegistry& keys()
{
    static KeyRegistry registry;
    return registry;
}

} // namespace

// One frame's blackboard and the step running.
struct FrameState
{
    enum class Kind : uint8_t
    {
        None,
        Texture,
        Buffer,
    };
    struct Entry
    {
        Kind kind = Kind::None;
        uint32_t index = UINT32_MAX;
    };
    Vector<Entry> entries{MemoryTag::Render};
    std::string_view step;
    bool failed = false;
    bool stepThrew = false;      // a C# step threw and was left out; the frame went on
    uint32_t descriptorBase = 0; // the surface's reserved resource-heap slots
    const ShadowFrame* shadows = nullptr;
    const DrawState* drawState = nullptr;
    ManagedState* managed = nullptr;
    uint32_t frameSlot = 0;
};

BlackboardKey registerBlackboardKey(std::string_view name)
{
    KeyRegistry& registry = keys();
    for (uint32_t i = 0; i < registry.ends.size(); ++i)
    {
        if (registry.name(i) == name)
        {
            return {i};
        }
    }
    for (char c : name)
    {
        registry.names.pushBack(c);
    }
    registry.ends.pushBack(static_cast<uint32_t>(registry.names.size()));
    return {static_cast<uint32_t>(registry.ends.size() - 1)};
}

std::string_view blackboardKeyName(BlackboardKey key)
{
    return key.value < keys().ends.size() ? keys().name(key.value) : std::string_view();
}

BlackboardKey backbufferKey()
{
    static const BlackboardKey key = registerBlackboardKey("Backbuffer");
    return key;
}

BlackboardKey viewKey()
{
    static const BlackboardKey key = registerBlackboardKey("View");
    return key;
}

BlackboardKey sceneDepthKey()
{
    static const BlackboardKey key = registerBlackboardKey("SceneDepth");
    return key;
}

BlackboardKey sceneColorKey()
{
    static const BlackboardKey key = registerBlackboardKey("SceneColor");
    return key;
}

BlackboardKey skinnedVerticesKey()
{
    static const BlackboardKey key = registerBlackboardKey("SkinnedVertices");
    return key;
}

BlackboardKey lightsKey()
{
    static const BlackboardKey key = registerBlackboardKey("Lights");
    return key;
}

BlackboardKey lightClustersKey()
{
    static const BlackboardKey key = registerBlackboardKey("LightClusters");
    return key;
}

BlackboardKey bloomKey()
{
    static const BlackboardKey key = registerBlackboardKey("Bloom");
    return key;
}

BlackboardKey shadowCascadesKey()
{
    static const BlackboardKey key = registerBlackboardKey("ShadowCascades");
    return key;
}

BlackboardKey shadowAtlasKey()
{
    static const BlackboardKey key = registerBlackboardKey("ShadowAtlas");
    return key;
}

// ---------------------------------------------------------------------------
// RenderStepContext
// ---------------------------------------------------------------------------

namespace {

FrameState::Entry* slot(void* frameState, BlackboardKey key)
{
    FrameState& state = *static_cast<FrameState*>(frameState);
    if (key.value >= keys().ends.size())
    {
        return nullptr;
    }
    if (state.entries.size() <= key.value)
    {
        state.entries.resize(keys().ends.size());
    }
    return &state.entries[key.value];
}

void reportMissing(FrameState& state, BlackboardKey key, const char* kind)
{
    const std::string_view name = blackboardKeyName(key);
    log::warning("render step %.*s reads the %s %.*s from the blackboard, which no earlier step "
                 "published",
                 static_cast<int>(state.step.size()), state.step.data(), kind, static_cast<int>(name.size()),
                 name.data());
    state.failed = true;
}

} // namespace

void RenderStepContext::publish(BlackboardKey key, slag::rendergraph::RenderGraphTexture texture)
{
    if (FrameState::Entry* entry = slot(frameState, key))
    {
        *entry = {FrameState::Kind::Texture, texture.index};
    }
}

void RenderStepContext::publish(BlackboardKey key, slag::rendergraph::RenderGraphBuffer buffer)
{
    if (FrameState::Entry* entry = slot(frameState, key))
    {
        *entry = {FrameState::Kind::Buffer, buffer.index};
    }
}

slag::rendergraph::RenderGraphTexture RenderStepContext::texture(BlackboardKey key)
{
    const FrameState::Entry* entry = slot(frameState, key);
    if (entry == nullptr || entry->kind != FrameState::Kind::Texture)
    {
        reportMissing(*static_cast<FrameState*>(frameState), key, "texture");
        return {};
    }
    return {entry->index};
}

slag::rendergraph::RenderGraphBuffer RenderStepContext::buffer(BlackboardKey key)
{
    const FrameState::Entry* entry = slot(frameState, key);
    if (entry == nullptr || entry->kind != FrameState::Kind::Buffer)
    {
        reportMissing(*static_cast<FrameState*>(frameState), key, "buffer");
        return {};
    }
    return {entry->index};
}

std::string_view RenderStepContext::stepName() const
{
    return static_cast<const FrameState*>(frameState)->step;
}

// Runs every step for one frame, with the backbuffer published.
struct FrameBuilder
{
    static uint32_t descriptorBase(const RenderStepContext& context)
    {
        return static_cast<const FrameState*>(context.frameState)->descriptorBase;
    }

    static const ShadowFrame& shadows(const RenderStepContext& context)
    {
        return *static_cast<const FrameState*>(context.frameState)->shadows;
    }

    static const DrawState& drawState(const RenderStepContext& context)
    {
        return *static_cast<const FrameState*>(context.frameState)->drawState;
    }

    static slag::rendergraph::RenderGraphBuffer published(const RenderStepContext& context, BlackboardKey key)
    {
        const FrameState::Entry* entry = slot(context.frameState, key);
        return entry != nullptr && entry->kind == FrameState::Kind::Buffer
                   ? slag::rendergraph::RenderGraphBuffer{entry->index}
                   : slag::rendergraph::RenderGraphBuffer{};
    }

    static FrameState& state(const RenderStepContext& context)
    {
        return *static_cast<FrameState*>(context.frameState);
    }

    static Result<void> run(const FrameInputs& inputs)
    {
        FrameState state;
        RenderStepContext context(inputs.graph, inputs.device, inputs.viewConstants, inputs.draws);
        context.world = inputs.world;
        context.surface = inputs.surface;
        state.descriptorBase = inputs.descriptorBase;
        state.shadows = &inputs.shadows;
        state.drawState = &inputs.drawState;
        state.managed = &inputs.managed;
        state.frameSlot = inputs.frameSlot;
        context.width = inputs.width;
        context.height = inputs.height;
        context.frame = inputs.frame;
        std::memcpy(context.clearColor, inputs.clearColor, sizeof(context.clearColor));
        context.frameState = &state;
        context.publish(backbufferKey(), inputs.backbuffer);
        context.publish(viewKey(), inputs.view);
        context.publish(lightsKey(), inputs.lights);
        const RenderSchedule& schedule = inputs.schedule;
        for (uint32_t i = 0; i < schedule.stepCount() && !state.failed; ++i)
        {
            const RenderStep& step = schedule.step(i);
            state.step = schedule.stepName(i);
            // Named only while recording: the name's lookup takes a lock.
            const profiler::Scope scope(profiler::recording() ? profiler::nameId(state.step) : 0);
            step.addPasses(context, step.userData);
        }
        if (inputs.stepThrew != nullptr)
        {
            *inputs.stepThrew = state.stepThrew;
        }
        return state.failed ? Result<void>(Status::InvalidData) : Result<void>();
    }
};

slag::rendergraph::RenderGraphBuffer publishedBuffer(const RenderStepContext& context, BlackboardKey key)
{
    return FrameBuilder::published(context, key);
}

uint32_t surfaceDescriptor(const RenderStepContext& context, uint32_t which)
{
    return FrameBuilder::descriptorBase(context) + which;
}

const ShadowFrame& shadowFrame(const RenderStepContext& context)
{
    return FrameBuilder::shadows(context);
}

const DrawState& frameDrawState(const RenderStepContext& context)
{
    return FrameBuilder::drawState(context);
}

ManagedState& managedState(const RenderStepContext& context)
{
    return *FrameBuilder::state(context).managed;
}

uint32_t frameSlotOf(const RenderStepContext& context)
{
    return FrameBuilder::state(context).frameSlot;
}

void failFrame(RenderStepContext& context)
{
    FrameBuilder::state(context).failed = true;
}

void skipThrownStep(RenderStepContext& context)
{
    FrameBuilder::state(context).stepThrew = true;
}

Result<void> addStepPasses(const FrameInputs& inputs)
{
    return FrameBuilder::run(inputs);
}

// ---------------------------------------------------------------------------
// RenderSchedule
// ---------------------------------------------------------------------------

RenderSchedule::~RenderSchedule()
{
    for (Entry* entry : entries)
    {
        destroy(MemoryTag::Render, entry);
    }
}

int32_t RenderSchedule::find(std::string_view name) const
{
    for (uint32_t i = 0; i < entries.size(); ++i)
    {
        if (stepName(i) == name)
        {
            return static_cast<int32_t>(i);
        }
    }
    return -1;
}

Result<void> RenderSchedule::insert(uint32_t index, const RenderStep& step)
{
    if (step.name == nullptr || step.addPasses == nullptr || find(step.name) >= 0)
    {
        return Status::InvalidData;
    }
    if (device != nullptr && step.prepare != nullptr)
    {
        if (Result<void> prepared = step.prepare(*device, step.userData); !prepared)
        {
            return prepared;
        }
    }
    Entry* entry = create<Entry>(MemoryTag::Render);
    entry->name.assign(std::span<const char>(step.name, std::strlen(step.name) + 1));
    entry->step = step;
    entry->step.name = entry->name.data();
    entries.pushBack(nullptr);
    for (uint32_t i = static_cast<uint32_t>(entries.size()) - 1; i > index; --i)
    {
        entries[i] = entries[i - 1];
    }
    entries[index] = entry;
    return {};
}

Result<void> RenderSchedule::add(const RenderStep& step)
{
    return insert(static_cast<uint32_t>(entries.size()), step);
}

Result<void> RenderSchedule::insertBefore(std::string_view existing, const RenderStep& step)
{
    const int32_t at = find(existing);
    return at < 0 ? Result<void>(Status::NotFound) : insert(static_cast<uint32_t>(at), step);
}

Result<void> RenderSchedule::insertAfter(std::string_view existing, const RenderStep& step)
{
    const int32_t at = find(existing);
    return at < 0 ? Result<void>(Status::NotFound) : insert(static_cast<uint32_t>(at) + 1, step);
}

Result<void> RenderSchedule::replace(std::string_view name, const RenderStep& step)
{
    const int32_t at = find(name);
    if (at < 0)
    {
        return Status::NotFound;
    }
    if (step.name == nullptr || (name != step.name && find(step.name) >= 0))
    {
        return Status::InvalidData;
    }
    Entry* old = entries[static_cast<uint32_t>(at)];
    // Out of the way first, so the replacement may reuse the name.
    for (uint32_t i = static_cast<uint32_t>(at); i + 1 < entries.size(); ++i)
    {
        entries[i] = entries[i + 1];
    }
    entries.resize(entries.size() - 1);
    if (Result<void> inserted = insert(static_cast<uint32_t>(at), step); !inserted)
    {
        // Put the old one back where it was.
        entries.pushBack(nullptr);
        for (uint32_t i = static_cast<uint32_t>(entries.size()) - 1; i > static_cast<uint32_t>(at); --i)
        {
            entries[i] = entries[i - 1];
        }
        entries[static_cast<uint32_t>(at)] = old;
        return inserted;
    }
    if (device != nullptr && old->step.release != nullptr)
    {
        old->step.release(*device, old->step.userData);
    }
    destroy(MemoryTag::Render, old);
    return {};
}

Result<void> RenderSchedule::remove(std::string_view name)
{
    const int32_t at = find(name);
    if (at < 0)
    {
        return Status::NotFound;
    }
    Entry* old = entries[static_cast<uint32_t>(at)];
    for (uint32_t i = static_cast<uint32_t>(at); i + 1 < entries.size(); ++i)
    {
        entries[i] = entries[i + 1];
    }
    entries.resize(entries.size() - 1);
    if (device != nullptr && old->step.release != nullptr)
    {
        old->step.release(*device, old->step.userData);
    }
    destroy(MemoryTag::Render, old);
    return {};
}

uint32_t RenderSchedule::stepCount() const
{
    return static_cast<uint32_t>(entries.size());
}

std::string_view RenderSchedule::stepName(uint32_t index) const
{
    return index < entries.size() ? std::string_view(entries[index]->step.name) : std::string_view();
}

const RenderStep& RenderSchedule::step(uint32_t index) const
{
    return entries[index]->step;
}

Result<void> RenderSchedule::prepareAll(slag::GraphicsDevice& renderDevice)
{
    for (uint32_t i = 0; i < entries.size(); ++i)
    {
        const RenderStep& step = entries[i]->step;
        if (step.prepare == nullptr)
        {
            continue;
        }
        if (Result<void> prepared = step.prepare(renderDevice, step.userData); !prepared)
        {
            // Undo the ones already prepared.
            for (uint32_t j = 0; j < i; ++j)
            {
                if (entries[j]->step.release != nullptr)
                {
                    entries[j]->step.release(renderDevice, entries[j]->step.userData);
                }
            }
            return prepared;
        }
    }
    device = &renderDevice;
    return {};
}

void RenderSchedule::releaseAll()
{
    if (device == nullptr)
    {
        return;
    }
    for (Entry* entry : entries)
    {
        if (entry->step.release != nullptr)
        {
            entry->step.release(*device, entry->step.userData);
        }
    }
    device = nullptr;
}

RenderSchedule& renderSchedule()
{
    static RenderSchedule schedule;
    static const bool defaults = [] {
        addDefaultSteps(schedule);
        return true;
    }();
    (void)defaults;
    return schedule;
}

namespace {

// The schedules made with createSchedule: ID i at index i - 1, null once
// destroyed (IDs aren't reused, so a stale one finds nothing).
Vector<RenderSchedule*>& createdSchedules()
{
    static Vector<RenderSchedule*> schedules{MemoryTag::Render};
    return schedules;
}

} // namespace

uint32_t createSchedule()
{
    RenderSchedule* schedule = create<RenderSchedule>(MemoryTag::Render);
    addClearStep(*schedule);
    if (slag::GraphicsDevice* device = renderDevice())
    {
        (void)schedule->prepareAll(*device); // Clear has nothing to prepare
    }
    createdSchedules().pushBack(schedule);
    return static_cast<uint32_t>(createdSchedules().size());
}

void destroySchedule(uint32_t id)
{
    if (RenderSchedule* schedule = id == 0 ? nullptr : scheduleById(id))
    {
        schedule->releaseAll();
        destroy(MemoryTag::Render, schedule);
        createdSchedules()[id - 1] = nullptr;
    }
}

RenderSchedule* scheduleById(uint32_t id)
{
    if (id == 0)
    {
        return &renderSchedule();
    }
    Vector<RenderSchedule*>& schedules = createdSchedules();
    return id <= schedules.size() ? schedules[id - 1] : nullptr;
}

Result<void> prepareSchedules(slag::GraphicsDevice& device)
{
    if (Result<void> prepared = renderSchedule().prepareAll(device); !prepared)
    {
        return prepared;
    }
    for (RenderSchedule* schedule : createdSchedules())
    {
        if (schedule != nullptr)
        {
            if (Result<void> prepared = schedule->prepareAll(device); !prepared)
            {
                releaseSchedules();
                return prepared;
            }
        }
    }
    return {};
}

void releaseSchedules()
{
    renderSchedule().releaseAll();
    for (RenderSchedule* schedule : createdSchedules())
    {
        if (schedule != nullptr)
        {
            schedule->releaseAll();
        }
    }
}

} // namespace crucible::render
