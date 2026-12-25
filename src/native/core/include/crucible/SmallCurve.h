#pragma once

// Curves a component can hold (ADR 0185): up to 8 points, in place. In C#
// they're Crucible.Animation.SmallCurve and SmallColorRamp, which make and
// check them.

#include <crucible/Expose.h>
#include <crucible/Math.h>

#include <cstdint>

namespace crucible::animation {

struct CRUCIBLE_EXPOSE_AS("Crucible.Animation.CurvePoint") CurvePoint
{
    float time;
    float value;
};

// A number over a life from 0 to 1: `points` joined smoothly, never going past
// them. Without any it's 1 throughout.
struct CRUCIBLE_EXPOSE_AS("Crucible.Animation.SmallCurve") SmallCurve
{
    CurvePoint points[8]; // each later than the one before
    uint32_t count;
};

struct CRUCIBLE_EXPOSE_AS("Crucible.Animation.ColorStop") ColorStop
{
    float time;
    Vector3 color; // sRGB, 0 to 1
};

// A color over a life from 0 to 1: `stops`, blended straight from each to the
// next. Without any it's white.
struct CRUCIBLE_EXPOSE_AS("Crucible.Animation.SmallColorRamp") SmallColorRamp
{
    ColorStop stops[8]; // each later than the one before
    uint32_t count;
};

} // namespace crucible::animation
