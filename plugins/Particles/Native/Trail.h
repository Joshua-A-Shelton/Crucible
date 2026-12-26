#pragma once

// One ribbon's trail (ADR 0185): where its entity was, and the strips drawn
// through that, with nothing of the renderer's or the ECS's, so a job can
// build them and a test can too.

#include "Particles.h"

#include <crucible/Math.h>
#include <crucible/ParticleBatches.h>
#include <crucible/SpriteRuns.h>
#include <crucible/Vector.h>

#include <cstdint>
#include <limits>
#include <span>

namespace crucible::particles {

// What either component says, which is all that a trail knows of them.
struct RibbonSettings
{
    RibbonSettings() = default;
    RibbonSettings(const Ribbon& ribbon);
    RibbonSettings(const Ribbon2D& ribbon);

    bool is2D = false;
    int axis = -1; // the entity's that its width lies along; -1 for the camera's way, or in 2D across the path
    float duration = 0;
    float width = 0;         // in meters; in 2D, in pixels
    float textureLength = 0; // as the width
    Vector4 color{1, 1, 1, 1};
    Vector4 tint{1, 1, 1, 1};
    bool emitting = false;
    uint32_t window = 0;
    animation::SmallCurve widthOverLife{};
    animation::SmallCurve opacityOverLife{};
    animation::SmallColorRamp colorOverLife{};
    assets::AssetId material{};
    // 2D's.
    animation::SmallCurve materialDataOverLife{};
    assets::AssetId texture{};
    bool useSpriteLayer = false;
    uint32_t sortingLayer = 0;
    int32_t orderInLayer = 0;
    bool unlit = false;
};

// Where the entity was at one moment, on its world's ribbon clock.
struct TrailPoint
{
    Vector3 position;
    Vector3 across; // the axis its width lies along; zero facing the camera, or in 2D across the path
    double time;
    double distance = 0; // along the trail since it began
    double scaled = 0;   // the same, over the scale it was laid at
    float scale = 1;     // the entity's, which the width and the texture's length grow with
    float width = 0;     // the ribbon's as it was then
    Vector4 color{1, 1, 1, 1};
    uint32_t layer = 0; // the sorting layer it was in then, in 2D
};

// What was laid without a break, facing one way.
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
        bool flat;      // its width along an axis, not turned to the camera
        uint32_t layer; // the sorting layer it's in, in 2D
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

    // Makes its strips, as they are at `now`. `pixel`: how long one of the
    // texture's is, in meters, for a 2D ribbon.
    void build(const RibbonSettings& ribbon, double now, float random, float pixel = 1);
    std::span<const Strip> strips() const
    {
        return built.span();
    }
    std::span<const render::ParticleQuad> pointsOf(const Strip& strip) const
    {
        return made.span().subspan(strip.first, strip.count);
    }
    // A 2D ribbon's, without their texture.
    std::span<render2d::SpriteInstance> pointsOf2D(const Strip& strip)
    {
        return made2D.span().subspan(strip.first, strip.count);
    }

private:
    Vector<TrailPiece> pieces{MemoryTag::Render};
    Vector<Strip> built{MemoryTag::Render};
    Vector<render::ParticleQuad> made{MemoryTag::Render};
    Vector<render2d::SpriteInstance> made2D{MemoryTag::Render};
};

// The trail an entity at `place` would have left, moving at 5 m/s on a gentle
// curve: the editor's sample of its settings.
void layRibbonSample(Trail& trail, const RibbonSettings& ribbon, const Matrix4x4& place);

// Where the entity is, and what the ribbon is like, at `time`.
TrailPoint ribbonPoint(const RibbonSettings& ribbon, const Matrix4x4& place, double time);

// The axis of `place` a ribbon's width lies along; zero facing the camera, or
// in 2D across its path.
Vector3 ribbonAcross(const RibbonSettings& ribbon, const Matrix4x4& place);

} // namespace crucible::particles
