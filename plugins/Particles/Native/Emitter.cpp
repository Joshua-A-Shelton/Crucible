#include "Emitter.h"

#include <crucible/Jobs.h>

#include <algorithm>
#include <cmath>

namespace crucible::particles {

namespace {

constexpr float pi = 3.14159265f;
constexpr float gravityPerSecond = 9.81f;
constexpr uint32_t particlesPerJob = 2048;

template <class T>
bool readTable(const binary::File& file, const char (&name)[5], Vector<T>& out)
{
    const int32_t index = binary::findSection(file, binary::tag(name));
    if (index < 0)
    {
        return false;
    }
    const uint64_t size = binary::sectionInfo(file, static_cast<uint32_t>(index)).size;
    if (size % sizeof(T) != 0)
    {
        return false;
    }
    out.resize(static_cast<size_t>(size / sizeof(T)));
    return static_cast<bool>(binary::readSection(
        file, static_cast<uint32_t>(index), std::span(reinterpret_cast<uint8_t*>(out.data()), out.size() * sizeof(T))));
}

uint64_t mix(uint64_t x)
{
    x ^= x >> 30;
    x *= 0xbf58476d1ce4e5b9ull;
    x ^= x >> 27;
    x *= 0x94d049bb133111ebull;
    return x ^ (x >> 31);
}

// A particle's own random numbers, by its number and nothing else: the frame
// rate doesn't change them.
struct Random
{
    uint64_t state;

    float unit() // 0 to just under 1
    {
        state += 0x9e3779b97f4a7c15ull;
        return static_cast<float>(mix(state) >> 40) * (1.0f / 16777216.0f);
    }
    float between(const float (&range)[2])
    {
        return range[0] + (range[1] - range[0]) * unit();
    }
};

// sin of a whole turn's part, within 0.06: smooth, and all drifting needs.
float wave(float turns)
{
    const float t = turns - std::floor(turns + 0.5f);
    return 8.0f * t - 16.0f * t * std::fabs(t);
}

// A field that swirls without bunching particles up or spreading them out:
// every part of it is a wave across the others' directions.
Vector3 swirl(Vector3 p)
{
    return {wave(p.z) + wave(p.y + 0.25f), wave(p.x) + wave(p.z + 0.25f), wave(p.y) + wave(p.x + 0.25f)};
}

Vector3 transformPointBy(Vector3 p, const Matrix4x4& m)
{
    return {p.x * m.rows[0].x + p.y * m.rows[1].x + p.z * m.rows[2].x + m.rows[3].x,
            p.x * m.rows[0].y + p.y * m.rows[1].y + p.z * m.rows[2].y + m.rows[3].y,
            p.x * m.rows[0].z + p.y * m.rows[1].z + p.z * m.rows[2].z + m.rows[3].z};
}

Vector3 transformVectorBy(Vector3 v, const Matrix4x4& m)
{
    return {v.x * m.rows[0].x + v.y * m.rows[1].x + v.z * m.rows[2].x,
            v.x * m.rows[0].y + v.y * m.rows[1].y + v.z * m.rows[2].y,
            v.x * m.rows[0].z + v.y * m.rows[1].z + v.z * m.rows[2].z};
}

// A world direction in the effect's space, where its particles are when Local.
Vector3 intoSpace(Vector3 v, const Matrix4x4& m, float scale)
{
    const float unit = 1 / std::max(scale * scale, 1.0e-12f);
    return Vector3{v.x * m.rows[0].x + v.y * m.rows[0].y + v.z * m.rows[0].z,
                   v.x * m.rows[1].x + v.y * m.rows[1].y + v.z * m.rows[1].z,
                   v.x * m.rows[2].x + v.y * m.rows[2].y + v.z * m.rows[2].z} *
           unit;
}

Matrix4x4 between(const Matrix4x4& a, const Matrix4x4& b, float t)
{
    Matrix4x4 result;
    for (int i = 0; i < 4; ++i)
    {
        result.rows[i] = lerp(a.rows[i], b.rows[i], t);
    }
    return result;
}

struct Start
{
    Vector3 position;
    Vector3 direction;
};

Start startOf(const EmitterInfo& info, Random& random)
{
    constexpr Vector3 up{0, 1, 0};
    const bool surface = info.surfaceOnly != 0;
    switch (info.shape)
    {
    case EmitterShape::Sphere:
    {
        const float y = random.unit() * 2 - 1, around = random.unit() * 2 * pi;
        const float level = std::sqrt(std::max(1 - y * y, 0.0f));
        const Vector3 out{level * std::cos(around), y, level * std::sin(around)};
        return {out * (info.radius * (surface ? 1.0f : std::cbrt(random.unit()))), out};
    }
    case EmitterShape::Cone:
    {
        const float around = random.unit() * 2 * pi, reach = surface ? 1.0f : std::sqrt(random.unit());
        const Vector3 out{std::cos(around), 0, std::sin(around)};
        const float lean = info.angle * reach;
        return {out * (info.radius * reach), out * std::sin(lean) + up * std::cos(lean)};
    }
    case EmitterShape::Box:
    {
        Vector3 at{random.unit() - 0.5f, random.unit() - 0.5f, random.unit() - 0.5f};
        const Vector3 size{info.boxSize[0], info.boxSize[1], info.boxSize[2]};
        if (surface)
        {
            // A face, as often as it's large.
            const float faces[3] = {size.y * size.z, size.z * size.x, size.x * size.y};
            float pick = random.unit() * (faces[0] + faces[1] + faces[2]);
            int axis = 0;
            while (axis < 2 && pick >= faces[axis])
            {
                pick -= faces[axis++];
            }
            at[axis] = at[axis] < 0 ? -0.5f : 0.5f;
        }
        return {at * size, up};
    }
    case EmitterShape::Ring:
    {
        const float around = random.unit() * 2 * pi;
        const Vector3 out{std::cos(around), 0, std::sin(around)};
        return {out * info.radius, out * std::cos(info.angle) + up * std::sin(info.angle)};
    }
    case EmitterShape::Point:
        break;
    }
    return {{0, 0, 0}, up};
}

// What moves every particle of an emitter in a step.
struct Movement
{
    const EmitterStep* step;
    Particle* particles;
    render::ParticleQuad* quads;
    size_t count;
    size_t old;
    bool local;
    float scale;       // of what Local particles are drawn at
    Vector3 pull;      // gravity's, in their space
    Vector3 blows;     // the wind's
    Vector3 gustAlong; // a position times this: gust lengths along the wind
    float swirling;
    float swirlScale;
    Vector3 swirlShift;
    Vector3 up;
    float frames;
};

struct Bounds
{
    Vector3 low{1.0e30f, 1.0e30f, 1.0e30f};
    Vector3 high{-1.0e30f, -1.0e30f, -1.0e30f};
};

void move(const Movement& m, size_t begin, size_t end, Bounds& bounds)
{
    const EmitterInfo& info = *m.step->info;
    const LifeRow* life = m.step->life.data();
    const auto facing = static_cast<render::ParticleFacing>(info.facing);
    const bool along = facing == render::ParticleFacing::Along;
    const float damp = std::exp(-info.drag * m.step->seconds);
    Bounds found;
    for (size_t i = begin; i < end; ++i)
    {
        Particle& one = m.particles[i];
        // One just made has lived for less than the step.
        const bool fresh = i >= m.old;
        const float seconds = fresh ? one.age / one.aging : m.step->seconds;
        const float at = one.age * static_cast<float>(lifeRows - 1);
        const auto row = std::min(static_cast<uint32_t>(at), lifeRows - 2);
        const float t = at - static_cast<float>(row);
        const LifeRow &a = life[row], &b = life[row + 1];
        auto now = [t](float from, float to) {
            return from + (to - from) * t;
        };

        one.velocity = (one.velocity + m.pull * seconds) * (fresh ? std::exp(-info.drag * seconds) : damp);
        Vector3 moving = one.velocity * now(a.speed, b.speed);
        if (info.wind != 0)
        {
            const float roll = dot(one.position, m.gustAlong) - m.step->wind.travel;
            const float gust = wave(roll) * 0.7f + wave(roll * 2.3f + 0.37f) * 0.3f;
            moving = moving + m.blows * (1 + m.step->wind.gusts * gust);
        }
        if (m.swirling != 0)
        {
            const Vector3 p = one.position * m.swirlScale + m.swirlShift;
            moving = moving + (swirl(p) + swirl(p * 2.17f + Vector3{0.31f, 0.67f, 0.13f}) * 0.5f) * m.swirling;
        }
        one.position = one.position + moving * seconds;
        one.turn += one.spin * now(a.spin, b.spin) * seconds;

        const float size = one.size * now(a.size, b.size);
        const Vector3 center = m.local ? transformPointBy(one.position, m.step->to) : one.position;
        render::ParticleQuadDesc quad{.position = center,
                                      .size = {size * m.scale, size * m.scale},
                                      .axis = m.up,
                                      .turn = one.turn,
                                      .age = one.age,
                                      .random = one.random,
                                      .color = {one.color.x * now(a.color[0], b.color[0]),
                                                one.color.y * now(a.color[1], b.color[1]),
                                                one.color.z * now(a.color[2], b.color[2]), now(a.opacity, b.opacity)}};
        if (along)
        {
            const Vector3 going = m.local ? transformVectorBy(moving, m.step->to) : moving;
            const float speed = length(going);
            quad.axis = speed > 1.0e-5f ? going / speed : m.up;
            quad.size.y += speed * info.stretch;
        }
        if (m.frames > 1)
        {
            const float own = info.randomFrame != 0 ? std::floor(one.random * m.frames) : 0.0f;
            const float played = info.frameRate > 0      ? own + one.age / one.aging * info.frameRate
                                 : info.randomFrame != 0 ? own
                                                         : one.age * (m.frames - 1);
            quad.frame = played - std::floor(played / m.frames) * m.frames;
        }
        const float reach = 0.5f * std::sqrt(quad.size.x * quad.size.x + quad.size.y * quad.size.y);
        found.low = min(found.low, center - Vector3{reach, reach, reach});
        found.high = max(found.high, center + Vector3{reach, reach, reach});
        m.quads[i] = render::particleQuad(quad);
    }
    bounds = found;
}

} // namespace

float scaleOf(const Matrix4x4& m)
{
    float sum = 0;
    for (int i = 0; i < 3; ++i)
    {
        sum += std::sqrt(m.rows[i].x * m.rows[i].x + m.rows[i].y * m.rows[i].y + m.rows[i].z * m.rows[i].z);
    }
    return sum / 3;
}

bool EffectData::read(std::span<const uint8_t> bytes)
{
    const Result<binary::File*> opened = binary::parseFile(bytes, particlesFileKind, particlesFileVersion);
    if (!opened)
    {
        return false;
    }
    const bool good = readTable(*opened.value(), "EMIT", emitters) && readTable(*opened.value(), "BRST", bursts) &&
                      readTable(*opened.value(), "LIFE", life);
    binary::closeFile(opened.value());
    return good && isSound();
}

bool EffectData::isSound() const
{
    if (life.size() != emitters.size() * lifeRows)
    {
        return false;
    }
    for (const EmitterInfo& info : emitters)
    {
        if (info.burstCount > bursts.size() || info.firstBurst > bursts.size() - info.burstCount ||
            !(info.lifetime[0] > 0) || !(info.lifetime[1] > 0) || (info.looping != 0 && !(info.duration > 0)) ||
            info.facing > static_cast<uint32_t>(render::ParticleFacing::Flat) || info.columns == 0 || info.rows == 0 ||
            !(info.turbulenceSize > 0))
        {
            return false;
        }
    }
    return true;
}

void Emitter::clear()
{
    particles.clear();
    made.clear();
    number = 0;
    steadily = 0;
    old = 0;
}

void Emitter::change(const EmitterInfo& before, const EmitterInfo& now, double time)
{
    if (before.space != now.space || now.maxParticles == 0)
    {
        clear();
    }
    // emit() counts from the beginning.
    const double lived = time - static_cast<double>(now.delay);
    const double until = now.looping != 0 ? lived : std::min(lived, static_cast<double>(now.duration));
    steadily = static_cast<uint64_t>(std::max(std::ceil(until * static_cast<double>(now.rate)), 0.0));
}

void Emitter::add(const EmitterStep& step, double born)
{
    const EmitterInfo& info = *step.info;
    const uint64_t own = number++; // even one there's no room for: the others stay as they'd be
    if (particles.size() >= info.maxParticles)
    {
        return;
    }
    Random random{mix(step.seed ^ mix(own * 0x9e3779b97f4a7c15ull + 1))};
    const double end = step.time + static_cast<double>(step.seconds);
    const auto lived = static_cast<float>(std::max(end - born, 0.0));
    const Start start = startOf(info, random);
    const float lifetime = random.between(info.lifetime), speed = random.between(info.speed);
    Particle one{};
    one.aging = 1 / lifetime;
    one.age = lived * one.aging;
    one.size = random.between(info.size);
    one.turn = random.between(info.turn);
    one.spin = random.between(info.spin);
    one.random = random.unit();
    one.color = lerp(Vector3{info.colorA[0], info.colorA[1], info.colorA[2]},
                     Vector3{info.colorB[0], info.colorB[1], info.colorB[2]}, random.unit());
    if (one.age >= 1)
    {
        return;
    }
    one.position = start.position;
    one.velocity = start.direction * speed;
    if (info.space == EmitterSpace::World)
    {
        // From where the effect was then, so a fast one leaves no gaps.
        const float t = step.seconds > 0 ? 1 - std::min(lived / step.seconds, 1.0f) : 1.0f;
        const Matrix4x4 place = between(step.from, step.to, t);
        one.position = transformPointBy(one.position, place);
        one.velocity = transformVectorBy(one.velocity, place);
        one.size *= scaleOf(place);
    }
    particles.pushBack(one);
}

void Emitter::emit(const EmitterStep& step)
{
    const EmitterInfo& info = *step.info;
    // On the emitter's own clock, from its delay on.
    const double delay = info.delay, duration = info.duration;
    // This end is the next step's beginning, exactly, so no burst is missed.
    const double begin = step.time - delay, end = step.time + static_cast<double>(step.seconds) - delay;
    if (end <= 0)
    {
        return;
    }
    const bool looping = info.looping != 0;
    if (info.rate > 0)
    {
        const double rate = info.rate, until = looping ? end : std::min(end, duration);
        // The nth is made n / rate in. A stalled frame makes no more than
        // could still be alive.
        const auto before = static_cast<uint64_t>(std::max(std::ceil(until * rate), 0.0));
        if (before > steadily + info.maxParticles)
        {
            number += before - info.maxParticles - steadily;
            steadily = before - info.maxParticles;
        }
        for (; steadily < before; ++steadily)
        {
            add(step, delay + static_cast<double>(steadily) / rate);
        }
    }
    for (const EmitterBurst& burst : step.bursts)
    {
        double at = burst.time;
        if (looping)
        {
            at += std::max(std::floor((begin - at) / duration), 0.0) * duration;
        }
        for (; at < end; at += duration)
        {
            if (at >= begin)
            {
                for (uint32_t i = 0; i < std::min(burst.count, info.maxParticles); ++i)
                {
                    add(step, delay + at);
                }
            }
            if (!looping)
            {
                break;
            }
        }
    }
}

void Emitter::step(const EmitterStep& step)
{
    const EmitterInfo& info = *step.info;
    // The living stay in the order they were made, so what isn't sorted
    // doesn't flicker.
    size_t kept = 0;
    for (Particle& one : particles)
    {
        one.age += one.aging * step.seconds;
        if (one.age < 1)
        {
            particles[kept++] = one;
        }
    }
    particles.resize(kept);
    old = kept;
    if (step.emitting)
    {
        emit(step);
    }

    const size_t count = particles.size();
    made.resize(count);
    sortedFor = {};
    if (count == 0)
    {
        return;
    }
    const bool local = info.space == EmitterSpace::Local;
    const float scale = local ? scaleOf(step.to) : 1.0f;
    auto space = [&](Vector3 v) {
        return local ? intoSpace(v, step.to, scale) : v;
    };
    const Vector3 up = transformVectorBy({0, 1, 0}, step.to);
    const float upLength = length(up);
    const auto drift = static_cast<float>(std::fmod((step.time + static_cast<double>(step.seconds)) * 0.15, 1000.0));
    Movement movement{.step = &step,
                      .particles = particles.data(),
                      .quads = made.data(),
                      .count = count,
                      .old = old,
                      .local = local,
                      .scale = scale,
                      .pull = space({0, -gravityPerSecond * info.gravity, 0}),
                      .blows = space(step.wind.velocity * info.wind),
                      .gustAlong = step.wind.direction * (1 / std::max(step.wind.gustLength, 0.01f)),
                      // Two octaves of swirl(), about 1 on the whole.
                      .swirling = info.turbulence * 0.6f,
                      .swirlScale = 1 / info.turbulenceSize,
                      .swirlShift = {drift, drift * 0.7f, -drift * 0.4f},
                      .up = upLength > 1.0e-6f ? up / upLength : Vector3{0, 1, 0},
                      .frames = static_cast<float>(info.columns * info.rows)};
    if (count <= particlesPerJob)
    {
        Bounds bounds;
        move(movement, 0, count, bounds);
        boundsMin = bounds.low;
        boundsMax = bounds.high;
    }
    else
    {
        struct Split
        {
            const Movement* movement;
            Vector<Bounds> bounds{memoryTag};
        } split{.movement = &movement};
        split.bounds.resize((count + particlesPerJob - 1) / particlesPerJob);
        jobs::parallelFor(
            static_cast<uint32_t>(split.bounds.size()), 1,
            [](void* data, uint32_t begin, uint32_t end) {
                auto& all = *static_cast<Split*>(data);
                for (uint32_t part = begin; part < end; ++part)
                {
                    const size_t first = size_t{part} * particlesPerJob;
                    move(*all.movement, first, std::min(first + particlesPerJob, all.movement->count),
                         all.bounds[part]);
                }
            },
            &split);
        boundsMin = split.bounds[0].low;
        boundsMax = split.bounds[0].high;
        for (const Bounds& part : split.bounds)
        {
            boundsMin = min(boundsMin, part.low);
            boundsMax = max(boundsMax, part.high);
        }
    }
    if (info.sorted != 0)
    {
        sort(step.forward);
    }
}

void Emitter::sort(Vector3 forward)
{
    // A view that turned this little sorts them the same, near enough.
    const float unit = std::sqrt(lengthSquared(forward) * lengthSquared(sortedFor));
    if (made.size() < 2 || lengthSquared(forward) == 0 || (unit > 0 && dot(forward, sortedFor) > 0.9995f * unit))
    {
        return;
    }
    sortedFor = forward;
    const size_t count = made.size();
    float nearest = 1.0e30f, farthest = -1.0e30f;
    for (const render::ParticleQuad& quad : made)
    {
        const float depth = dot(quad.position, forward);
        nearest = std::min(nearest, depth);
        farthest = std::max(farthest, depth);
    }
    // Two passes of a radix sort, over 65,536 depths.
    const float steps = 65535.0f / std::max(farthest - nearest, 1.0e-6f);
    keys.resize(count);
    order.resize(count);
    spare.resize(count);
    uint32_t low[257] = {}, high[257] = {};
    for (size_t i = 0; i < count; ++i)
    {
        const auto key =
            static_cast<uint32_t>(std::clamp((farthest - dot(made[i].position, forward)) * steps, 0.0f, 65535.0f));
        keys[i] = key;
        ++low[(key & 0xff) + 1];
        ++high[(key >> 8) + 1];
    }
    for (int i = 0; i < 256; ++i)
    {
        low[i + 1] += low[i];
        high[i + 1] += high[i];
    }
    for (size_t i = 0; i < count; ++i)
    {
        spare[low[keys[i] & 0xff]++] = static_cast<uint32_t>(i);
    }
    for (size_t i = 0; i < count; ++i)
    {
        order[high[keys[spare[i]] >> 8]++] = spare[i];
    }
    sorted.resize(count);
    for (size_t i = 0; i < count; ++i)
    {
        sorted[i] = made[order[i]];
    }
    std::swap(made, sorted);
}

} // namespace crucible::particles
