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

// swirl() in the 2D plane: waves across four directions, no two alike.
Vector3 swirl2D(Vector3 p)
{
    const float a = wave(p.y + 0.25f), b = wave(p.x);
    const float c = wave((p.x * 0.6f + p.y * 0.8f) * 1.7f + 0.4f) * 0.7f;
    const float d = wave((p.x * 0.8f - p.y * 0.6f) * 2.3f + 0.1f) * 0.5f;
    return {a - c * 0.8f + d * 0.6f, b + c * 0.6f + d * 0.8f, 0};
}

// The file's colors are sRGB, a sprite's tint linear. Within 0.003, and
// exact at 0 and 1.
float toLinear(float c)
{
    return c * (c * (c * 0.305306011f + 0.682171111f) + 0.012522878f);
}

// Which way a 2D effect's pictures stand: their up, and whether they're
// flipped.
struct Standing
{
    Vector2 up{0, 1};
    float mirrored = 1;
};

Standing standingOf(const Matrix4x4& m)
{
    const Vector2 x{m.rows[0].x, m.rows[0].y}, y{m.rows[1].x, m.rows[1].y};
    const float size = std::sqrt(y.x * y.x + y.y * y.y);
    return {size > 1.0e-6f ? Vector2{y.x / size, y.y / size} : Vector2{0, 1}, x.x * y.y - x.y * y.x < 0 ? -1.0f : 1.0f};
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

Start startOf2D(const EmitterInfo& info, const Emitter2DInfo& flat, Random& random)
{
    constexpr Vector3 up{0, 1, 0};
    const bool edge = info.surfaceOnly != 0;
    switch (flat.shape)
    {
    case EmitterShape2D::Circle:
    {
        const float around = random.unit() * 2 * pi;
        const Vector3 out{std::cos(around), std::sin(around), 0};
        return {out * (info.radius * (edge ? 1.0f : std::sqrt(random.unit()))), out};
    }
    case EmitterShape2D::Fan:
    {
        const float side = random.unit() * 2 - 1, lean = info.angle * side;
        return {{info.radius * side, 0, 0}, {std::sin(lean), std::cos(lean), 0}};
    }
    case EmitterShape2D::Rectangle:
    {
        const float width = info.boxSize[0], height = info.boxSize[1];
        Vector3 at{random.unit() - 0.5f, random.unit() - 0.5f, 0};
        if (edge)
        {
            // A side, as often as it's long.
            const bool across = random.unit() * (width + height) < width;
            (across ? at.y : at.x) = (across ? at.y : at.x) < 0 ? -0.5f : 0.5f;
        }
        return {{at.x * width, at.y * height, 0}, up};
    }
    case EmitterShape2D::Point:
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
    float scale;   // of what Local particles are drawn at
    Vector3 pull;  // gravity's, in their space
    Vector3 blows; // the wind's, without its gusts
    float swirling;
    float swirlScale;
    Vector3 swirlShift;
    Vector3 up;
    float frames;
    render2d::SpriteInstance* sprites; // a 2D effect's, in place of `quads`
    Standing standing;                 // of what's Local
};

struct Bounds
{
    Vector3 low{1.0e30f, 1.0e30f, 1.0e30f};
    Vector3 high{-1.0e30f, -1.0e30f, -1.0e30f};
};

// What a particle shows, and how: `flipbook` is a frame, with a fraction.
struct Look
{
    Vector3 center;
    Vector3 moving;
    float size;
    float turn;
    float flipbook;
    float opacity;
    float materialData;
    Vector3 color;
};

// A 2D particle as a sprite, and how far it reaches from its center.
render2d::SpriteInstance spriteOf(const Movement& m, const Particle& one, const Look& look, float& reach)
{
    const EmitterInfo& info = *m.step->info;
    const float mirrored = m.local ? m.standing.mirrored : one.mirrored;
    float width = look.size * m.scale * m.step->picture.x, height = look.size * m.scale * m.step->picture.y;
    Vector2 up = m.standing.up;
    const float speed = std::sqrt(look.moving.x * look.moving.x + look.moving.y * look.moving.y);
    if (info.facing != static_cast<uint32_t>(render::ParticleFacing::Along))
    {
        // Clockwise as the picture is seen, so the other way once flipped.
        // Those left behind have their effect's angle in their own turn.
        const float turn = look.turn * mirrored, s = std::sin(turn), c = std::cos(turn);
        const Vector2 from = m.local ? up : Vector2{0, 1};
        up = {from.x * c + from.y * s, from.y * c - from.x * s};
    }
    else if (speed > 1.0e-5f)
    {
        up = {look.moving.x / speed, look.moving.y / speed};
        height += height > 0 ? speed * info.stretch : 0.0f;
    }
    reach = 0.5f * std::sqrt(width * width + height * height);
    const float column = std::fmod(look.flipbook, static_cast<float>(info.columns));
    const float row = std::floor(look.flipbook / static_cast<float>(info.columns));
    const float across = 1 / static_cast<float>(info.columns), down = 1 / static_cast<float>(info.rows);
    return {.axisX = {up.y * mirrored, -up.x * mirrored},
            .axisY = up,
            .origin = look.center,
            .strip = 0,
            .localMin = {width * -0.5f, height * -0.5f},
            .localMax = {width * 0.5f, height * 0.5f},
            .uvMin = {column * across, row * down},
            .uvMax = {(column + 1) * across, (row + 1) * down},
            .tint = {toLinear(look.color.x), toLinear(look.color.y), toLinear(look.color.z), look.opacity},
            .texture = 0,
            .entity = 0,
            .lit = 0,
            .material = 0,
            .data = {look.materialData, one.random, 0, 0}};
}

template <bool flat>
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
            // The gust plants there sway in.
            Vector3 there = m.local ? transformPointBy(one.position, m.step->to) : one.position;
            there.z = flat ? 0 : there.z; // depth only sorts, in 2D
            const float strength = m.step->wind.gusts > 0 ? render::windStrength(m.step->wind, there) : 1.0f;
            moving = moving + m.blows * strength;
        }
        if (m.swirling != 0)
        {
            const Vector3 p = one.position * m.swirlScale + m.swirlShift;
            moving = moving + (flat ? swirl2D(p) : swirl(p) + swirl(p * 2.17f + Vector3{0.31f, 0.67f, 0.13f}) * 0.5f) *
                                  m.swirling;
        }
        one.position = one.position + moving * seconds;
        one.turn += one.spin * now(a.spin, b.spin) * seconds;

        const float size = one.size * now(a.size, b.size);
        const Vector3 center = m.local ? transformPointBy(one.position, m.step->to) : one.position;
        if constexpr (flat)
        {
            Look look{.center = center,
                      .moving = m.local ? transformVectorBy(moving, m.step->to) : moving,
                      .size = size,
                      .turn = one.turn,
                      .flipbook = 0,
                      .opacity = now(a.opacity, b.opacity),
                      .materialData = now(a.materialData, b.materialData),
                      .color = {one.color.x * now(a.color[0], b.color[0]), one.color.y * now(a.color[1], b.color[1]),
                                one.color.z * now(a.color[2], b.color[2])}};
            if (m.frames > 1)
            {
                // Whole frames: a sprite doesn't blend one into the next.
                const float own = info.randomFrame != 0 ? std::floor(one.random * m.frames) : 0.0f;
                const float played = info.frameRate > 0      ? own + one.age / one.aging * info.frameRate
                                     : info.randomFrame != 0 ? own
                                                             : one.age * m.frames;
                look.flipbook = std::min(std::floor(played - std::floor(played / m.frames) * m.frames), m.frames - 1);
            }
            float reach = 0;
            const size_t place = m.step->flat->inFront == EmitterInFront::Oldest ? m.count - 1 - i : i;
            m.sprites[place] = spriteOf(m, one, look, reach);
            found.low = min(found.low, center - Vector3{reach, reach, 0});
            found.high = max(found.high, center + Vector3{reach, reach, 0});
        }
        else
        {
            render::ParticleQuadDesc quad{
                .position = center,
                .size = {size * m.scale, size * m.scale},
                .axis = m.up,
                .turn = one.turn,
                .age = one.age,
                .random = one.random,
                .color = {one.color.x * now(a.color[0], b.color[0]), one.color.y * now(a.color[1], b.color[1]),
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

float scaleOf2D(const Matrix4x4& m)
{
    float sum = 0;
    for (int i = 0; i < 2; ++i)
    {
        sum += std::sqrt(m.rows[i].x * m.rows[i].x + m.rows[i].y * m.rows[i].y);
    }
    return sum / 2;
}

bool EffectData::read(std::span<const uint8_t> bytes)
{
    Result<binary::File*> opened = binary::parseFile(bytes, particlesFileKind, particlesFileVersion);
    const bool is2D = !opened;
    if (is2D)
    {
        opened = binary::parseFile(bytes, particles2DFileKind, particles2DFileVersion);
    }
    if (!opened)
    {
        return false;
    }
    const bool good = readTable(*opened.value(), "EMIT", emitters) && readTable(*opened.value(), "BRST", bursts) &&
                      readTable(*opened.value(), "LIFE", life) && (!is2D || readTable(*opened.value(), "EM2D", flat));
    binary::closeFile(opened.value());
    return good && isSound();
}

bool EffectData::isSound() const
{
    if (life.size() != emitters.size() * lifeRows || (!flat.empty() && flat.size() != emitters.size()))
    {
        return false;
    }
    for (const Emitter2DInfo& info : flat)
    {
        if (info.shape > EmitterShape2D::Rectangle || info.inFront > EmitterInFront::Oldest)
        {
            return false;
        }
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
    drawn.clear();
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
    const Start start = step.flat != nullptr ? startOf2D(info, *step.flat, random) : startOf(info, random);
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
        one.size *= step.flat != nullptr ? scaleOf2D(place) : scaleOf(place);
        if (step.flat != nullptr)
        {
            // Standing as its effect did then, whatever that does after.
            const Standing standing = standingOf(place);
            one.mirrored = standing.mirrored;
            one.turn += std::atan2(standing.up.x, standing.up.y) * standing.mirrored;
        }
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
    const bool flat = step.flat != nullptr;
    if (flat)
    {
        drawn.resize(count);
        shown = 0;
    }
    else
    {
        made.resize(count);
    }
    sortedFor = {};
    if (count == 0)
    {
        return;
    }
    const bool local = info.space == EmitterSpace::Local;
    const float scale = !local ? 1.0f : flat ? scaleOf2D(step.to) : scaleOf(step.to);
    auto space = [&](Vector3 v) {
        return local ? intoSpace(v, step.to, scale) : v;
    };
    const Vector3 up = transformVectorBy({0, 1, 0}, step.to);
    const float upLength = length(up);
    const auto drift = static_cast<float>(std::fmod((step.time + static_cast<double>(step.seconds)) * 0.15, 1000.0));
    const Vector3 wind = step.wind.velocity;
    void (*const moveAll)(const Movement&, size_t, size_t, Bounds&) = flat ? move<true> : move<false>;
    Movement movement{.step = &step,
                      .particles = particles.data(),
                      .quads = made.data(),
                      .count = count,
                      .old = old,
                      .local = local,
                      .scale = scale,
                      .pull = space({0, -gravityPerSecond * info.gravity, 0}),
                      .blows = space(Vector3{wind.x, wind.y, flat ? 0 : wind.z} * info.wind),
                      // Two octaves of swirl(), about 1 on the whole.
                      .swirling = info.turbulence * 0.6f,
                      .swirlScale = 1 / info.turbulenceSize,
                      .swirlShift = {drift, drift * 0.7f, -drift * 0.4f},
                      .up = upLength > 1.0e-6f ? up / upLength : Vector3{0, 1, 0},
                      .frames = static_cast<float>(info.columns * info.rows),
                      .sprites = drawn.data(),
                      .standing = flat ? standingOf(step.to) : Standing{}};
    if (count <= particlesPerJob)
    {
        Bounds bounds;
        moveAll(movement, 0, count, bounds);
        boundsMin = bounds.low;
        boundsMax = bounds.high;
    }
    else
    {
        struct Split
        {
            const Movement* movement;
            decltype(moveAll) run;
            Vector<Bounds> bounds{memoryTag};
        } split{.movement = &movement, .run = moveAll};
        split.bounds.resize((count + particlesPerJob - 1) / particlesPerJob);
        jobs::parallelFor(
            static_cast<uint32_t>(split.bounds.size()), 1,
            [](void* data, uint32_t begin, uint32_t end) {
                auto& all = *static_cast<Split*>(data);
                for (uint32_t part = begin; part < end; ++part)
                {
                    const size_t first = size_t{part} * particlesPerJob;
                    all.run(*all.movement, first, std::min(first + particlesPerJob, all.movement->count),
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
    if (info.sorted != 0 && !flat)
    {
        sort(step.forward);
    }
}

void Emitter::showing(uint32_t descriptor)
{
    if (shown != descriptor)
    {
        shown = descriptor;
        for (render2d::SpriteInstance& sprite : drawn)
        {
            sprite.texture = descriptor;
        }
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
