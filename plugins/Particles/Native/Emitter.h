#pragma once

// One emitter's particles (ADR 0185): made, moved, and turned into quads,
// with nothing of the renderer's or the ECS's, so a job can run it and a test
// can too.

#include "ParticlesFile.h"

#include <crucible/Math.h>
#include <crucible/ParticleBatches.h>
#include <crucible/SpriteRuns.h>
#include <crucible/Vector.h>
#include <crucible/Wind.h>

#include <cstdint>
#include <span>

namespace crucible::particles {

inline constexpr MemoryTag memoryTag = MemoryTag::Render;

// An imported effect's emitters.
struct EffectData
{
    Vector<EmitterInfo> emitters{memoryTag};
    Vector<EmitterBurst> bursts{memoryTag};
    Vector<LifeRow> life{memoryTag};
    Vector<Emitter2DInfo> flat{memoryTag}; // one per emitter in a 2D effect; none in a 3D one

    // False if the file isn't a sound one of this version.
    bool read(std::span<const uint8_t> bytes);
    // Whether what's here is.
    bool isSound() const;
    std::span<const EmitterBurst> burstsOf(size_t emitter) const
    {
        return bursts.span().subspan(emitters[emitter].firstBurst, emitters[emitter].burstCount);
    }
    std::span<const LifeRow> lifeOf(size_t emitter) const
    {
        return life.span().subspan(emitter * lifeRows, lifeRows);
    }
};

struct Particle
{
    Vector3 position; // in the world, or the effect's space (EmitterSpace)
    float age;        // 0 to 1
    Vector3 velocity;
    float aging; // of its life, a second
    float size;
    float turn;
    float spin;
    float random;
    Vector3 color;
    float mirrored; // 2D, left behind in the world: -1 if its effect was flipped, else 1
};
static_assert(sizeof(Particle) == 64);

struct EmitterStep
{
    const EmitterInfo* info;
    std::span<const EmitterBurst> bursts;
    std::span<const LifeRow> life;
    Matrix4x4 from; // where the effect was at the last step
    Matrix4x4 to;   // and is
    double time;    // since the effect began, at the last step
    float seconds;
    uint64_t seed; // the effect's and the emitter's
    bool emitting; // until it's stopped
    render::BlowingWind wind;
    Vector3 forward; // the last view's, to sort for
    // A 2D effect's: it makes sprites() rather than quads().
    const Emitter2DInfo* flat = nullptr;
    Vector2 picture{}; // one frame's size in meters; zero until its texture has loaded
};

class Emitter
{
public:
    // Moves its particles on, makes new ones, and makes their quads.
    void step(const EmitterStep& step);
    // Farthest along `forward` first. Does nothing if they are already.
    void sort(Vector3 forward);
    void clear();
    // Its settings were `before` and are `now`, `time` into the effect: the
    // living go on under the new ones, and new ones come as if they'd always
    // been so. Starts over where the living can't: another space, or none
    // allowed.
    void change(const EmitterInfo& before, const EmitterInfo& now, double time);

    std::span<const render::ParticleQuad> quads() const
    {
        return made.span();
    }
    // Centered on each particle, in the order to draw them, all but their
    // textures: showing() sets that.
    std::span<const render2d::SpriteInstance> sprites() const
    {
        return drawn.span();
    }
    void showing(uint32_t descriptor);
    size_t count() const
    {
        return particles.size();
    }
    // Whether it has nothing more to make, whatever is still alive.
    static bool ended(const EmitterInfo& info, double time)
    {
        return info.looping == 0 && time > static_cast<double>(info.delay) + static_cast<double>(info.duration);
    }

    Vector3 boundsMin{};
    Vector3 boundsMax{};

private:
    void emit(const EmitterStep& step);
    void add(const EmitterStep& step, double born);

    Vector<Particle> particles{memoryTag};
    Vector<render::ParticleQuad> made{memoryTag};
    Vector<render::ParticleQuad> sorted{memoryTag};    // swapped with `made`
    Vector<render2d::SpriteInstance> drawn{memoryTag}; // 2D's
    uint32_t shown = 0;                                // the texture they were given
    Vector<uint32_t> keys{memoryTag};
    Vector<uint32_t> order{memoryTag};
    Vector<uint32_t> spare{memoryTag};
    uint64_t number = 0;   // of particles ever made
    uint64_t steadily = 0; // of those, by the rate
    size_t old = 0;        // how many weren't made in this step
    Vector3 sortedFor{};
};

// How much larger a transform makes things: its axes' average.
float scaleOf(const Matrix4x4& m);
// In 2D, of its X and Y.
float scaleOf2D(const Matrix4x4& m);

} // namespace crucible::particles
