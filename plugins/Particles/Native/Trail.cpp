#include "Trail.h"
#include "Emitter.h"

#include <algorithm>
#include <cmath>

namespace crucible::particles {

namespace {

constexpr float still = 1.0e-4f;    // meters: closer than this, it hasn't moved
constexpr float bend = 0.9962f;     // the cosine of 5 degrees: a turn worth a point
constexpr double pointsATrail = 32; // on a straight one
constexpr float stepAngle = 0.1f;   // radians between the points drawn of a curve

Vector3 normalizedOr(Vector3 v, Vector3 other)
{
    const float size = length(v);
    return size > 1.0e-12f ? v / size : other;
}

// Where a path turns back on itself, its ends would swing wide.
Vector3 noLonger(Vector3 slope)
{
    const float size = length(slope);
    return size > 1.2f ? slope * (1.2f / size) : slope;
}

float angleBetween(Vector3 a, Vector3 b) // both normalized
{
    return std::acos(std::clamp(dot(a, b), -1.0f, 1.0f));
}

// Linear to sRGB, within half a percent and without pow().
float encoded(float value)
{
    const float x = std::clamp(value, 0.0f, 1.0f);
    if (x < 0.0031308f)
    {
        return x * 12.92f;
    }
    const float a = std::sqrt(x), b = std::sqrt(a), c = std::sqrt(b);
    return 0.662002687f * a + 0.684122060f * b - 0.323583601f * c - 0.0225411470f * x;
}

// A curve made ready: its slopes, as Curve.cs makes them. C# checks the points.
class Life
{
public:
    explicit Life(const animation::SmallCurve& curve)
        : points(curve.points)
        , count(std::min<size_t>(curve.count, std::size(curve.points)))
    {
        if (count < 2)
        {
            return;
        }
        slopes[0] = rise(0);
        slopes[count - 1] = rise(count - 2);
        for (size_t i = 1; i + 1 < count; ++i)
        {
            const float before = rise(i - 1), after = rise(i);
            if (before * after > 0)
            {
                const float a = span(i) * 2 + span(i - 1), b = span(i) + span(i - 1) * 2;
                slopes[i] = (a + b) / (a / before + b / after);
            }
        }
    }

    float at(float time) const
    {
        if (count == 0)
        {
            return 1;
        }
        if (!(time > points[0].time))
        {
            return points[0].value;
        }
        if (time >= points[count - 1].time)
        {
            return points[count - 1].value;
        }
        size_t after = 1;
        while (points[after].time <= time)
        {
            ++after;
        }
        const animation::CurvePoint a = points[after - 1], b = points[after];
        const float width = b.time - a.time, t = (time - a.time) / width, u = 1 - t;
        return a.value * (1 + 2 * t) * u * u + b.value * (3 - 2 * t) * t * t +
               width * (slopes[after - 1] * t * u * u - slopes[after] * t * t * u);
    }

    // More than a straight line from end to end.
    bool bends() const
    {
        return count > 2 || (count > 0 && (points[0].time > 0 || points[count - 1].time < 1));
    }

private:
    float span(size_t i) const
    {
        return points[i + 1].time - points[i].time;
    }
    float rise(size_t i) const
    {
        return (points[i + 1].value - points[i].value) / span(i);
    }

    const animation::CurvePoint* points;
    size_t count;
    float slopes[std::size(animation::SmallCurve{}.points)]{};
};

Vector3 colorAt(const animation::SmallColorRamp& ramp, float time)
{
    const size_t count = std::min<size_t>(ramp.count, std::size(ramp.stops));
    if (count == 0)
    {
        return {1, 1, 1};
    }
    if (!(time > ramp.stops[0].time))
    {
        return ramp.stops[0].color;
    }
    if (time >= ramp.stops[count - 1].time)
    {
        return ramp.stops[count - 1].color;
    }
    size_t after = 1;
    while (ramp.stops[after].time <= time)
    {
        ++after;
    }
    const animation::ColorStop &a = ramp.stops[after - 1], &b = ramp.stops[after];
    return lerp(a.color, b.color, (time - a.time) / (b.time - a.time));
}

// Within 0.003, and exact at 0 and 1.
float toLinear(float c)
{
    return c * (c * (c * 0.305306011f + 0.682171111f) + 0.012522878f);
}

Vector2 flatOr(Vector3 v, Vector2 other)
{
    const float size = std::sqrt(v.x * v.x + v.y * v.y);
    return size > 1.0e-6f ? Vector2{v.x / size, v.y / size} : other;
}

} // namespace

RibbonSettings::RibbonSettings(const Ribbon& ribbon)
    : axis(static_cast<int>(ribbon.facing) - 1)
    , duration(ribbon.duration)
    , width(ribbon.width)
    , textureLength(ribbon.textureLength)
    , color(ribbon.color)
    , tint(ribbon.tint)
    , emitting(ribbon.emitting)
    , window(ribbon.animationWindow)
    , widthOverLife(ribbon.widthOverLife)
    , opacityOverLife(ribbon.opacityOverLife)
    , colorOverLife(ribbon.colorOverLife)
    , material(ribbon.material)
{}

RibbonSettings::RibbonSettings(const Ribbon2D& ribbon)
    : is2D(true)
    , axis(static_cast<int>(ribbon.facing) - 1)
    , duration(ribbon.duration)
    , width(ribbon.width)
    , textureLength(ribbon.textureLength)
    , color(ribbon.color)
    , tint(ribbon.tint)
    , emitting(ribbon.emitting)
    , window(ribbon.animationWindow)
    , widthOverLife(ribbon.widthOverLife)
    , opacityOverLife(ribbon.opacityOverLife)
    , colorOverLife(ribbon.colorOverLife)
    , material(ribbon.material)
    , materialDataOverLife(ribbon.materialDataOverLife)
    , texture(ribbon.texture)
    , useSpriteLayer(ribbon.useSpriteLayer)
    , sortingLayer(ribbon.sortingLayer)
    , orderInLayer(ribbon.orderInLayer)
    , unlit(ribbon.unlit)
{}

void Trail::begin(double from, const TrailPoint* before)
{
    end(from);
    TrailPiece& piece = pieces.emplaceBack();
    piece.from = from;
    if (before != nullptr)
    {
        piece.points.pushBack(*before);
        piece.points.back().distance = piece.points.back().scaled = 0;
    }
}

void Trail::add(const TrailPoint& point, double duration)
{
    Vector<TrailPoint>& points = pieces.back().points;
    const size_t count = points.size();
    if (count >= 2)
    {
        const TrailPoint& last = points[count - 1];
        const TrailPoint& kept = points[count - 2];
        const float moved = length(point.position - last.position);
        const float reach = length(last.position - kept.position);
        // The last point only marks where it is, unless it's worth keeping:
        // where the path bends, where a rest ended, or often enough.
        const bool rests = moved <= still;
        const bool rested = reach <= still;
        const bool replace =
            rests ? rested
                  : !rested && point.layer == last.layer && point.time - kept.time <= duration / pointsATrail &&
                        dot(point.position - last.position, last.position - kept.position) >= bend * moved * reach &&
                        (dot(point.across, point.across) == 0 || dot(point.across, kept.across) >= bend);
        if (replace)
        {
            points.popBack();
        }
    }
    TrailPoint added = point;
    if (!points.empty())
    {
        const TrailPoint& before = points.back();
        const auto moved = static_cast<double>(length(point.position - before.position));
        added.distance = before.distance + moved;
        // Its texture's length grows with it; at no scale at all, nothing shows.
        added.scaled = before.scaled + moved / std::max(static_cast<double>(before.scale + point.scale) * 0.5, 1.0e-3);
    }
    points.pushBack(added);
}

void Trail::end(double until)
{
    if (grows())
    {
        pieces.back().until = until;
    }
}

bool Trail::expire(double now, double duration)
{
    const double oldest = now - std::max(duration, 0.0);
    size_t kept = 0;
    for (size_t i = 0; i < pieces.size(); ++i)
    {
        TrailPiece& piece = pieces[i];
        if (piece.until <= oldest)
        {
            continue;
        }
        size_t gone = 0;
        while (gone + 1 < piece.points.size() && piece.points[gone + 1].time <= oldest)
        {
            ++gone;
        }
        if (gone > 0)
        {
            std::copy(piece.points.begin() + gone, piece.points.end(), piece.points.begin());
            piece.points.resize(piece.points.size() - gone);
        }
        if (kept != i)
        {
            std::swap(pieces[kept], piece);
        }
        ++kept;
    }
    while (pieces.size() > kept)
    {
        pieces.popBack();
    }
    return !pieces.empty();
}

void Trail::clear()
{
    pieces.clear();
    built.clear();
    made.clear();
    made2D.clear();
}

void Trail::build(const RibbonSettings& ribbon, double now, float random, float pixel)
{
    built.clear();
    made.clear();
    made2D.clear();
    if (!(ribbon.duration > 0))
    {
        return;
    }
    const double duration = ribbon.duration;
    const Life widths(ribbon.widthOverLife), opacities(ribbon.opacityOverLife), data(ribbon.materialDataOverLife);
    // Drawn straight from point to point, so enough of them for the curves.
    const bool fine =
        widths.bends() || opacities.bends() || ribbon.colorOverLife.count > 1 || (ribbon.is2D && data.bends());
    auto pointsMade = [&] {
        return static_cast<uint32_t>(ribbon.is2D ? made2D.size() : made.size());
    };
    for (const TrailPiece& piece : pieces)
    {
        const std::span<const TrailPoint> points = piece.points.span();
        if (points.size() < 2)
        {
            continue;
        }
        const double from = std::max({piece.from, now - duration, points.front().time});
        const double until = std::min({piece.until, now, points.back().time});
        if (!(from < until))
        {
            continue;
        }

        // As it faced when it was laid, whatever the ribbon does now.
        const bool flat = dot(points.back().across, points.back().across) > 0;

        // The way between two points, over their distance; a rest's goes on
        // as before it.
        const size_t last = points.size() - 1;
        size_t next = 1; // the first way at or after the point there is one to
        auto way = [&](size_t i) {
            return points[i + 1].position - points[i].position;
        };
        while (next < last && length(way(next - 1)) <= still)
        {
            ++next;
        }
        Vector3 ahead = normalizedOr(way(next - 1), {0, 0, 1});
        // Through each point as the circle through it and those beside it
        // goes, near enough.
        auto through = [&](size_t i, Vector3 before, float beforeLength, Vector3 after, float afterLength) {
            if (i == 0 || beforeLength <= still)
            {
                return after;
            }
            if (afterLength <= still)
            {
                return before;
            }
            return (before * afterLength + after * beforeLength) / (beforeLength + afterLength);
        };
        auto shareAt = [&](double time, size_t i) {
            const double span = points[i + 1].time - points[i].time;
            return span > 0 ? std::clamp((time - points[i].time) / span, 0.0, 1.0) : 1.0;
        };

        uint32_t first = pointsMade();
        Strip strip{first, 0, flat, points[1].layer, points.front().position, points.front().position};
        float widest = 0;
        const double repeat = ribbon.textureLength * pixel;
        auto along = [&](const TrailPoint& point) {
            return repeat > 0 ? point.scaled : point.distance;
        };
        double startDistance = 0, endDistance = 0;
        for (size_t i = 0; i < last; ++i)
        {
            const double a = shareAt(from, i), b = shareAt(until, i);
            const double span = along(points[i + 1]) - along(points[i]);
            if (points[i].time <= from)
            {
                startDistance = along(points[i]) + span * a;
            }
            if (points[i].time < until)
            {
                endDistance = along(points[i]) + span * b;
            }
        }
        const double whole = endDistance - startDistance;
        const double base = repeat > 0 ? std::floor(startDistance / repeat) : 0;
        auto textureAt = [&](double distance) {
            if (repeat > 0)
            {
                return static_cast<float>(distance / repeat - base);
            }
            return whole > 0 ? static_cast<float>((distance - startDistance) / whole) : 1.0f;
        };

        Vector3 behind = ahead;
        float behindLength = 0;
        Vector3 leaving{}; // the slope at the point the way starts from
        for (size_t i = 0; i < last; ++i)
        {
            const TrailPoint& p = points[i];
            const TrailPoint& q = points[i + 1];
            const float reach = length(q.position - p.position);
            const Vector3 here = reach > still ? (q.position - p.position) / reach : behind;
            const float afterLength = i + 1 < last ? length(way(i + 1)) : 0;
            const Vector3 after = afterLength > still ? way(i + 1) / afterLength : here;
            Vector3 arriving = through(i + 1, here, reach, after, afterLength);
            if (i == 0)
            {
                leaving = here;
                if (reach > still && afterLength > still)
                {
                    leaving = noLonger(here * 2 - arriving); // on round the same bend, from its first point
                }
            }
            else if (behindLength <= still)
            {
                leaving = here; // off again after a rest
            }
            if (i + 1 == last && i > 0 && reach > still && behindLength > still)
            {
                arriving = noLonger(here * 2 - leaving); // and to its last
            }

            const double a = shareAt(from, i), b = shareAt(until, i);
            if (a < b)
            {
                const Vector3 out = normalizedOr(leaving, here), in = normalizedOr(arriving, here);
                const float turned = std::max(angleBetween(out, here) + angleBetween(here, in),
                                              flat ? angleBetween(p.across, q.across) : 0.0f);
                float parts = turned * static_cast<float>(b - a) / stepAngle;
                if (fine)
                {
                    parts = std::max(parts, static_cast<float>((b - a) * (q.time - p.time) / duration * pointsATrail));
                }
                const int steps = std::clamp(static_cast<int>(std::ceil(parts)), 1, 32);
                if (q.layer != strip.layer)
                {
                    // Another strip from here, its texture going on.
                    if (pointsMade() > first)
                    {
                        strip.count = pointsMade() - first;
                        built.pushBack(strip);
                        first = strip.first = pointsMade();
                    }
                    strip.layer = q.layer;
                }
                for (int step = pointsMade() == first ? 0 : 1; step <= steps; ++step)
                {
                    const double share = a + (b - a) * step / steps;
                    const auto t = static_cast<float>(share);
                    const float u = 1 - t;
                    // A cubic with those slopes at its ends.
                    const Vector3 position = p.position * (u * u * (1 + 2 * t)) + q.position * (t * t * (3 - 2 * t)) +
                                             leaving * (reach * t * u * u) - arriving * (reach * t * t * u);
                    const Vector3 slope =
                        here * (6 * t * u) + leaving * (u * (1 - 3 * t)) + arriving * (t * (3 * t - 2));
                    const double time = p.time + (q.time - p.time) * share;
                    const auto age = static_cast<float>(std::clamp((now - time) / duration, 0.0, 1.0));
                    // As it was laid, times what the ribbon says of its age now.
                    const Vector4 color = lerp(p.color, q.color, t);
                    const Vector4 tint = ribbon.tint;
                    const Vector3 ramp = colorAt(ribbon.colorOverLife, age);
                    const float width =
                        std::max((p.width * p.scale * (1 - t) + q.width * q.scale * t) * widths.at(age), 0.0f) * pixel;
                    widest = std::max(widest, width);
                    if (ribbon.is2D)
                    {
                        const Vector2 forward = flatOr(slope, flatOr(here, {1, 0}));
                        made2D.pushBack(render2d::spriteStripPoint(
                            {.position = position,
                             .along = forward,
                             .across = flat ? flatOr(lerp(p.across, q.across, t), flatOr(q.across, {0, 1}))
                                            : Vector2{-forward.y, forward.x},
                             .width = width,
                             .texture = textureAt(along(p) + (along(q) - along(p)) * share),
                             .repeats = repeat > 0,
                             // A sprite's tint is linear, as the ribbon's are; the ramp isn't.
                             .color = {color.x * tint.x * toLinear(ramp.x), color.y * tint.y * toLinear(ramp.y),
                                       color.z * tint.z * toLinear(ramp.z), color.w * tint.w * opacities.at(age)},
                             .data = {data.at(age), random, 0, 0}}));
                        continue;
                    }
                    made.pushBack(render::particleStripPoint(
                        {.position = position,
                         .along = normalizedOr(slope, here),
                         .across = flat ? normalizedOr(lerp(p.across, q.across, t), q.across) : Vector3{},
                         .width = width,
                         .texture = textureAt(along(p) + (along(q) - along(p)) * share),
                         .age = age,
                         .random = random,
                         .color = {encoded(color.x * tint.x) * ramp.x, encoded(color.y * tint.y) * ramp.y,
                                   encoded(color.z * tint.z) * ramp.z, color.w * tint.w * opacities.at(age)}},
                        flat ? render::ParticleFacing::Flat : render::ParticleFacing::Camera));
                    if (made.size() - first == 1)
                    {
                        strip.boundsMin = strip.boundsMax = position;
                    }
                    strip.boundsMin = min(strip.boundsMin, position);
                    strip.boundsMax = max(strip.boundsMax, position);
                }
            }
            behind = here;
            behindLength = reach;
            leaving = arriving;
        }
        strip.count = pointsMade() - first;
        const float reach = widest * 0.5f;
        strip.boundsMin = strip.boundsMin - Vector3{reach, reach, reach};
        strip.boundsMax = strip.boundsMax + Vector3{reach, reach, reach};
        if (strip.count > 1)
        {
            built.pushBack(strip);
        }
        else if (ribbon.is2D)
        {
            made2D.resize(first);
        }
        else
        {
            made.resize(first);
        }
    }
}

Vector3 ribbonAcross(const RibbonSettings& ribbon, const Matrix4x4& place)
{
    const int axis = ribbon.axis;
    if (axis < 0)
    {
        return {};
    }
    const Vector4 row = place.rows[axis];
    return normalizedOr({row.x, row.y, row.z}, axis == 0   ? Vector3{1, 0, 0}
                                               : axis == 1 ? Vector3{0, 1, 0}
                                                           : Vector3{0, 0, 1});
}

TrailPoint ribbonPoint(const RibbonSettings& ribbon, const Matrix4x4& place, double time)
{
    return {.position = {place.rows[3].x, place.rows[3].y, place.rows[3].z},
            .across = ribbonAcross(ribbon, place),
            .time = time,
            .scale = ribbon.is2D ? scaleOf2D(place) : scaleOf(place),
            .width = ribbon.width,
            .color = ribbon.color,
            .layer = ribbon.sortingLayer};
}

void layRibbonSample(Trail& trail, const RibbonSettings& ribbon, const Matrix4x4& place)
{
    constexpr float speed = 5;
    constexpr int pieces = 16;
    trail.clear();
    if (!(ribbon.duration > 0))
    {
        return;
    }
    auto axis = [&](int i) {
        const Vector4 row = place.rows[i];
        return normalizedOr({row.x, row.y, row.z}, {});
    };
    // Away behind it, or to its side where its width lies that way, bending
    // so that the width stays across it.
    // A 2D one's goes to its left, or down where its width lies that way.
    const Vector3 back =
        ribbon.is2D ? (ribbon.axis == 0 ? -axis(1) : -axis(0)) : (ribbon.axis == 2 ? -axis(0) : -axis(2));
    const Vector3 aside = ribbon.is2D ? (ribbon.axis == 0 ? -axis(0) : -axis(1))
                                      : (ribbon.axis == 0 || ribbon.axis == 2 ? axis(1) : axis(0));
    const TrailPoint here = ribbonPoint(ribbon, place, 0);
    const float reach = ribbon.duration * speed;
    trail.begin(-static_cast<double>(ribbon.duration), nullptr);
    for (int i = 0; i <= pieces; ++i)
    {
        const float share = 1 - static_cast<float>(i) / pieces; // 1 at the tail
        TrailPoint point = here;
        point.position = here.position + back * (reach * share) + aside * (reach * 0.25f * share * share);
        point.time = -static_cast<double>(ribbon.duration * share);
        trail.add(point, ribbon.duration);
    }
}

} // namespace crucible::particles
