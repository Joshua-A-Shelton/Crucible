#pragma once

// One ribbon's trail (ADR 0185): where its entity was, and the strips drawn
// through that, with nothing of the renderer's or the ECS's, so a job can
// build them and a test can too.

#include "Particles.h"

#include <crucible/Math.h>
#include <crucible/ParticleBatches.h>
#include <crucible/Vector.h>

#include <cstdint>
#include <limits>
#include <span>

namespace crucible::particles {

// Where the entity was at one moment, on its world's ribbon clock.
struct TrailPoint
{
    Vector3 position;
    Vector3 across; // the axis its width lies along; zero facing the camera
    double time;
    double distance = 0; // along the trail since it began
};

// What was laid without a break.
struct TrailPiece
{
    Vector<TrailPoint> points{MemoryTag::Render};           // oldest first
    double from = 0;                                        // it began then, between two points or at one
    double until = std::numeric_limits<double>::infinity(); // and ended then

    bool grows() const
    {
        return until == std::numeric_limits<double>::infinity();
    }
};

class Trail
{
public:
    // A strip to draw: `count` of points() from `first`.
    struct Strip
    {
        uint32_t first;
        uint32_t count;
        Vector3 boundsMin;
        Vector3 boundsMax;
    };

    // Begins a piece at `from`; `before`, where the entity was at the last
    // step, bends its start the right way and may be null.
    void begin(double from, const TrailPoint* before);
    // Where the entity is now.
    void add(const TrailPoint& point, double duration);
    // The piece that's growing, if any, ends then.
    void end(double until);
    bool grows() const
    {
        return !pieces.empty() && pieces.back().grows();
    }
    // Forgets what has faded by `now`. False once nothing is left.
    bool expire(double now, double duration);
    void clear();

    // Makes its strips, as they are at `now`.
    void build(const Ribbon& ribbon, double now, float random);
    std::span<const Strip> strips() const
    {
        return built.span();
    }
    std::span<const render::ParticleQuad> pointsOf(const Strip& strip) const
    {
        return made.span().subspan(strip.first, strip.count);
    }

private:
    Vector<TrailPiece> pieces{MemoryTag::Render};
    Vector<Strip> built{MemoryTag::Render};
    Vector<render::ParticleQuad> made{MemoryTag::Render};
};

// The trail an entity at `place` would have left, moving at 5 m/s on a gentle
// curve: the editor's sample of its settings.
void layRibbonSample(Trail& trail, const Ribbon& ribbon, const Matrix4x4& place);

// The axis of `place` a ribbon's width lies along; zero facing the camera.
Vector3 ribbonAcross(const Ribbon& ribbon, const Matrix4x4& place);

} // namespace crucible::particles
