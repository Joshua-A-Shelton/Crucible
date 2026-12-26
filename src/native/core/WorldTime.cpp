// Each world's time, and the wind blowing in it (ADR 0183).

#include "RenderInternal.h"

#include <crucible/Ecs.h>
#include <crucible/Vector.h>
#include <crucible/Wind.h>
#include <crucible/WorldTime.h>

#include <algorithm>
#include <array>
#include <chrono>
#include <cmath>

namespace crucible::render {

namespace {

using Clock = std::chrono::steady_clock;

// Each step of the chase is this long: a change is nearly all there in a second.
constexpr float windEaseSeconds = 0.25f;

struct WorldRecord
{
    const ecs::World* world;
    double seconds = 0;
    Clock::time_point read; // by the clock: when `seconds` was right
    bool driven = false;    // by advanceWorldTime
    // How far the wind has blown, and when that was: added up as time
    // passes, so changing its speed doesn't make the gusts jump.
    Vector2 travel{};
    double windTime = 0;
    // The wind as it blows, and what it follows: a change to the components
    // is chased by one, chased by the other, so things sway to where it puts
    // them instead of jumping, and start gently.
    std::array<BlowingWind, 2> wind{};
    bool blows = false; // there was a Wind last time
};

Vector<WorldRecord>& records()
{
    static Vector<WorldRecord> all{MemoryTag::Render};
    return all;
}

void forget(const ecs::World& world)
{
    Vector<WorldRecord>& all = records();
    for (size_t i = 0; i < all.size(); ++i)
    {
        if (all[i].world == &world)
        {
            all.removeSwap(i);
            if (all.empty())
            {
                all = Vector<WorldRecord>{MemoryTag::Render}; // its memory too
            }
            return;
        }
    }
}

WorldRecord& recordOf(const ecs::World& world)
{
    Vector<WorldRecord>& all = records();
    for (WorldRecord& one : all)
    {
        if (one.world == &world)
        {
            return one;
        }
    }
    ecs::addWorldReleased(forget);
    return all.emplaceBack(WorldRecord{.world = &world, .read = Clock::now()});
}

double timeOf(WorldRecord& record)
{
    if (!record.driven)
    {
        const Clock::time_point now = Clock::now();
        record.seconds += std::chrono::duration<double>(now - record.read).count();
        record.read = now;
    }
    return record.seconds;
}

struct Sum
{
    Vector3 velocity{};
    float speeds = 0;
    float gusts = 0, gustLength = 0; // each times its wind's speed
    float plainLength = 0;
    uint32_t winds = 0;
};

// Every Wind as one: they push together, so crosswinds go between and
// opposite ones cancel; the gusts are the average, a stronger wind's
// counting for more.
Sum sumOf(ecs::World& world)
{
    Sum sum;
    if (ecs::componentIdOf<Wind> == ecs::invalidComponent)
    {
        return sum;
    }
    const ecs::ComponentId required[] = {ecs::componentIdOf<Wind>};
    ecs::Query* query = ecs::createQuery(world, {.required = required});
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void* data) {
            auto& all = *static_cast<Sum*>(data);
            for (const Wind& wind : ecs::readColumn<Wind>(view))
            {
                const float length = std::sqrt(dot(wind.direction, wind.direction));
                const float speed = length > 1e-6f ? std::abs(wind.speed) : 0;
                const float gustLength = std::max(wind.gustLength, 0.1f);
                if (speed > 0)
                {
                    all.velocity = all.velocity + wind.direction * (wind.speed / length);
                }
                all.speeds += speed;
                all.gusts += std::clamp(wind.gusts, 0.0f, 1.0f) * speed;
                all.gustLength += gustLength * speed;
                all.plainLength += gustLength;
                ++all.winds;
            }
        },
        &sum);
    ecs::destroyQuery(query);
    return sum;
}

void passWorldTime(const loop::SystemContext& context, void*)
{
    if (context.world != nullptr)
    {
        advanceWorldTime(*context.world, std::max(context.deltaSeconds, 0.0));
    }
}

void endWorldTime(const loop::SystemContext& context, void*)
{
    if (context.world != nullptr)
    {
        releaseWorldTime(*context.world);
    }
}

} // namespace

double worldTime(const ecs::World& world)
{
    return timeOf(recordOf(world));
}

void advanceWorldTime(const ecs::World& world, double seconds)
{
    WorldRecord& record = recordOf(world);
    record.seconds = timeOf(record) + seconds;
    record.driven = true;
}

void releaseWorldTime(const ecs::World& world)
{
    WorldRecord& record = recordOf(world);
    record.driven = false;
    record.read = Clock::now();
}

void registerWorldTime()
{
    loop::registerDefaultSystem({.name = "Render.WorldTime",
                                 .phase = "BeginFrame",
                                 .function = passWorldTime,
                                 .gameplay = true,
                                 .stop = endWorldTime});
}

BlowingWind blowingWind(ecs::World& world, double time)
{
    WorldRecord& record = recordOf(world);
    const auto elapsed = static_cast<float>(std::max(time - record.windTime, 0.0));
    record.windTime = std::max(record.windTime, time); // a view's is rounded
    const Sum sum = sumOf(world);
    const bool blew = record.blows;
    record.blows = sum.winds > 0;
    if (!record.blows)
    {
        return {.travel = record.travel};
    }
    BlowingWind now{.velocity = sum.velocity};
    now.gusts = sum.speeds > 0 ? sum.gusts / sum.speeds : 0;
    now.gustLength = sum.speeds > 0 ? sum.gustLength / sum.speeds : sum.plainLength / static_cast<float>(sum.winds);
    // One that just appeared, as a scene opens, blows at once.
    const float share = blew ? 1 - std::exp(-elapsed / windEaseSeconds) : 1;
    for (BlowingWind& one : record.wind)
    {
        one.velocity = one.velocity + (now.velocity - one.velocity) * share;
        one.gusts += (now.gusts - one.gusts) * share;
        one.gustLength += (now.gustLength - one.gustLength) * share;
        now = one;
    }
    record.travel.x += now.velocity.x * elapsed / now.gustLength;
    record.travel.y += now.velocity.z * elapsed / now.gustLength;
    record.travel.x -= std::floor(record.travel.x / windPeriod) * windPeriod;
    record.travel.y -= std::floor(record.travel.y / windPeriod) * windPeriod;
    now.travel = record.travel;
    return now;
}

BlowingWind blowingWind(ecs::World& world)
{
    return blowingWind(world, worldTime(world));
}

} // namespace crucible::render
