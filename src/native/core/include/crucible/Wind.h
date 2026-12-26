#pragma once

// The scene's wind (ADR 0183), which materials that move their vertices
// (IVertexMaterial) sway by. Shared with C# as Crucible.Render.Wind, saved
// in scenes; registered with the lights (registerLights). Several blow as
// one: they push together, and their gusts are averaged, a stronger wind's
// counting for more. With none, it's calm.

#include <crucible/Expose.h>
#include <crucible/Math.h>

#include <cmath>
#include <cstdint>

namespace crucible::ecs {
struct World;
}

namespace crucible::render {

struct CRUCIBLE_EXPOSE Wind
{
    Vector3 direction;                     // where it blows toward, any length; zero is calm
    float speed;                           // meters per second
    CRUCIBLE_HINT_RANGE(0, 1) float gusts; // how far it rises and falls around speed: 0 steady, 1 from none to twice
    float gustLength;                      // meters from one gust to the next
};

// The gusts repeat after this many gust lengths, so their travel can wrap
// there and stay precise.
inline constexpr float windPeriod = 256;

// A world's wind at one moment: every Wind in it, blended, changes eased in.
struct BlowingWind
{
    Vector3 velocity{}; // steady, in meters per second
    float gusts = 0;
    float gustLength = 1;
    Vector2 travel{}; // how far the gusts have rolled over the ground (X, then Z), in gust lengths
};

// Now, by worldTime() (crucible/WorldTime.h). Main thread.
CRUCIBLE_EXPORT BlowingWind blowingWind(ecs::World& world);

namespace detail {

// A lattice point's value from 0 to 1: material.slang's windLattice().
inline float windLattice(int32_t x, int32_t y)
{
    uint32_t h = static_cast<uint32_t>(x & 255) * 0x8da6b343u + static_cast<uint32_t>(y & 255) * 0xd8163841u;
    h = (h ^ (h >> 15)) * 0x2c1b3c6du;
    h = (h ^ (h >> 12)) * 0x297a2d39u;
    return static_cast<float>((h ^ (h >> 15)) & 0xffffu) * (1.0f / 65535.0f);
}

inline float windNoise(float x, float y)
{
    const float cellX = std::floor(x), cellY = std::floor(y);
    const float fx = x - cellX, fy = y - cellY;
    const float sx = fx * fx * (3 - 2 * fx), sy = fy * fy * (3 - 2 * fy);
    const auto cx = static_cast<int32_t>(cellX), cy = static_cast<int32_t>(cellY);
    const float a = windLattice(cx, cy), b = windLattice(cx + 1, cy);
    const float c = windLattice(cx, cy + 1), d = windLattice(cx + 1, cy + 1);
    const float low = a + (b - a) * sx, high = c + (d - c) * sx;
    return low + (high - low) * sy;
}

} // namespace detail

// How many times its velocity it blows with at a place in the world, gusts
// included: material.slang's windAt(), so what's drawn and what's simulated
// feel the same gust. Any thread.
inline float windStrength(const BlowingWind& wind, Vector3 position)
{
    const float scale = 1 / wind.gustLength;
    const float x = position.x * scale - wind.travel.x, y = position.z * scale - wind.travel.y;
    const float gust = detail::windNoise(x, y) * 0.7f + detail::windNoise(x * 2 + 17, y * 2 + 17) * 0.3f;
    return 1 + wind.gusts * (gust * 2 - 1);
}

} // namespace crucible::render
