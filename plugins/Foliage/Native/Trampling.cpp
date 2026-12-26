#include "Trampling.h"

#include <crucible/Memory.h>

#include <algorithm>
#include <bit>
#include <cmath>

namespace crucible::foliage {

namespace {

constexpr float patchSize = trampledCellSize * trampledPatchCells;
// Further than this from what presses them, only plants the materials could
// read about are, so a huge one costs no more than what's seen of it.
constexpr float reachAnywhere = 16;
// Heights are kept in 16 bits this far above and below the camera.
constexpr float heightRange = 64;
// Plants turn most of the way round in this many seconds: quick enough to
// keep up with a walk, slow enough not to snap over underfoot.
constexpr float turningTime = 0.08f;

uint64_t keyOf(int32_t x, int32_t z)
{
    return uint64_t{static_cast<uint32_t>(x)} << 32 | static_cast<uint32_t>(z);
}

int32_t patchOf(int32_t cell)
{
    return cell >= 0 ? cell / trampledPatchCells : -((trampledPatchCells - 1 - cell) / trampledPatchCells);
}

int32_t floorInt(float value)
{
    return static_cast<int32_t>(std::floor(value));
}

// `reach` may be endless; what it's cut to is far past any furthest place.
CellBox boxAround(Vector3 middle, float reach)
{
    const float cut = std::min(reach, 3.0e7f);
    return {floorInt((middle.x - cut) / trampledCellSize), floorInt((middle.z - cut) / trampledCellSize),
            floorInt((middle.x + cut) / trampledCellSize), floorInt((middle.z + cut) / trampledCellSize)};
}

// Turns the way a cell's plants lie toward (x, z), 1 long, by `amount` of
// what's left. They sweep around rather than pass through upright.
void turn(TrampledCell& cell, float x, float z, float amount)
{
    if (cell.awayX == 0 && cell.awayZ == 0)
    {
        cell.awayX = x;
        cell.awayZ = z;
        return;
    }
    const float angle = std::atan2(cell.awayX * z - cell.awayZ * x, cell.awayX * x + cell.awayZ * z) * amount;
    const float cosine = std::cos(angle), sine = std::sin(angle);
    const float turnedX = cell.awayX * cosine - cell.awayZ * sine;
    const float turnedZ = cell.awayX * sine + cell.awayZ * cosine;
    const float unit = 1 / std::sqrt(turnedX * turnedX + turnedZ * turnedZ); // so it never drifts
    cell.awayX = turnedX * unit;
    cell.awayZ = turnedZ * unit;
}

uint32_t snorm(float value, float scale, uint32_t mask)
{
    return static_cast<uint32_t>(static_cast<int32_t>(std::lround(std::clamp(value, -1.0f, 1.0f) * scale))) & mask;
}

} // namespace

Trampling::Trampling(MemoryTag memory)
    : patches(memory)
    , memoryTag(memory)
{}

Trampling::~Trampling()
{
    for (auto& entry : patches)
    {
        destroy(memoryTag, entry.value);
    }
}

void Trampling::limit(float distance, uint32_t patchCount)
{
    // Kept to what the settings offer, whatever a file says.
    const float reach = distance >= 8 ? std::min(distance, 128.0f) : 8.0f;
    window = static_cast<int32_t>(std::ceil(reach / patchSize)) * 2;
    mostPatches = std::clamp(patchCount, 1u, 1024u);
}

void Trampling::step(float seconds)
{
    stepped = std::max(seconds, 0.0f);
    Vector<uint64_t> gone(memoryTag);
    for (auto& entry : patches)
    {
        bool any = false;
        for (TrampledCell& cell : entry.value->cells)
        {
            cell.pressed = std::max(cell.pressed - cell.rate * seconds, 0.0f);
            any |= cell.pressed > 0;
        }
        if (!any)
        {
            gone.pushBack(entry.key);
        }
    }
    for (const uint64_t key : gone)
    {
        destroy(memoryTag, *patches.find(key));
        patches.erase(key);
    }
}

void Trampling::press(Vector3 center, float radius, float recovery, Vector3 camera)
{
    press(center, center, radius, recovery, camera);
}

void Trampling::press(Vector3 from, Vector3 to, float radius, float recovery, Vector3 camera)
{
    if (!(radius > 0))
    {
        return;
    }
    // Close enough together that what's flat between them is one path.
    const Vector3 way = to - from;
    const float apart = std::max(radius, trampledCellSize * 0.75f) * 0.5f;
    const float steps = std::ceil(length(way) / apart);
    const int count = steps >= 1 && steps < 1.0e5f ? static_cast<int>(steps) : 1;
    const float turning = 1 - std::exp(-stepped / static_cast<float>(count) / turningTime);
    for (int i = 1; i <= count; ++i)
    {
        press(i == count ? to : from + way * (static_cast<float>(i) / static_cast<float>(count)), radius, recovery,
              camera, turning);
    }
}

void Trampling::press(Vector3 center, float radius, float recovery, Vector3 camera, float turning)
{
    // Cells are whole numbers, so nothing out where those run out.
    constexpr float furthest = 1.0e7f;
    if (!(std::fabs(center.x) < furthest) || !(std::fabs(center.z) < furthest) || !std::isfinite(center.y))
    {
        return;
    }
    // However small, it presses the cell it's in.
    const float reach = std::max(radius, trampledCellSize * 0.75f);
    const float rate = 1.0f / std::max(recovery, 1.0e-3f);
    const CellBox close = boxAround(center, std::min(reach, reachAnywhere));
    pressIn(close, {}, center, radius, reach, rate, turning);
    if (reach > reachAnywhere && std::fabs(camera.x) < furthest && std::fabs(camera.z) < furthest)
    {
        const CellBox seen = boxAround(camera, static_cast<float>(window / 2 + 1) * patchSize),
                      all = boxAround(center, reach);
        pressIn({std::max(seen.lowX, all.lowX), std::max(seen.lowZ, all.lowZ), std::min(seen.highX, all.highX),
                 std::min(seen.highZ, all.highZ)},
                close, center, radius, reach, rate, turning);
    }
}

// The cells of `box` that aren't in `done`.
void Trampling::pressIn(const CellBox& box, const CellBox& done, Vector3 center, float radius, float reach, float rate,
                        float turning)
{
    for (int32_t z = box.lowZ; z <= box.highZ; ++z)
    {
        for (int32_t x = box.lowX; x <= box.highX; ++x)
        {
            if (x >= done.lowX && x <= done.highX && z >= done.lowZ && z <= done.highZ)
            {
                x = done.highX;
                continue;
            }
            const float awayX = (static_cast<float>(x) + 0.5f) * trampledCellSize - center.x;
            const float awayZ = (static_cast<float>(z) + 0.5f) * trampledCellSize - center.z;
            const float distance = std::sqrt(awayX * awayX + awayZ * awayZ);
            const float out = distance / reach;
            // Flat to over half way out, then less and less.
            const float pressed = std::min((1 - out * out) * 1.5f, 1.0f);
            if (pressed <= 0)
            {
                continue;
            }
            const int32_t patchX = patchOf(x), patchZ = patchOf(z);
            const uint64_t key = keyOf(patchX, patchZ);
            TrampledPatch** found = patches.find(key);
            TrampledPatch* patch = found != nullptr ? *found : nullptr;
            if (patch == nullptr)
            {
                patch = create<TrampledPatch>(memoryTag);
                *patch = {};
                patches.insertOrAssign(key, patch);
            }
            TrampledCell& cell =
                patch->cells[(z - patchZ * trampledPatchCells) * trampledPatchCells + x - patchX * trampledPatchCells];
            const float bottom = center.y - radius, top = center.y + radius;
            const bool harder = pressed >= cell.pressed;
            if (!harder && (bottom > cell.top || top < cell.bottom))
            {
                continue; // on a bridge over what's pressed
            }
            // Plants stay turned away from what's among them, as it passes
            // over them too: at once as they go down, then in time. Its edge
            // has less hold on those another presses harder.
            if (distance > 1.0e-4f)
            {
                const float down = harder ? (pressed - cell.pressed) / pressed : 0;
                const float hold = harder ? 1 : pressed / cell.pressed;
                turn(cell, awayX / distance, awayZ / distance, std::max(down, turning * hold));
            }
            if (!harder)
            {
                continue;
            }
            cell.pressed = pressed;
            cell.bottom = bottom;
            cell.top = top;
            cell.rate = rate;
        }
    }
}

const TrampledCell* Trampling::at(float x, float z) const
{
    const int32_t cellX = floorInt(x / trampledCellSize), cellZ = floorInt(z / trampledCellSize);
    const int32_t patchX = patchOf(cellX), patchZ = patchOf(cellZ);
    const auto* found = patches.find(keyOf(patchX, patchZ));
    return found == nullptr ? nullptr
                            : &(*found)->cells[(cellZ - patchZ * trampledPatchCells) * trampledPatchCells + cellX -
                                               patchX * trampledPatchCells];
}

void Trampling::write(Vector3 camera, Vector<uint32_t>& words, Vector<TrampledArea>& areas) const
{
    words.clear();
    areas.clear();
    if (empty() || !std::isfinite(camera.x + camera.y + camera.z) || std::fabs(camera.x) > 1.0e7f ||
        std::fabs(camera.z) > 1.0e7f)
    {
        return;
    }
    const int32_t startX = floorInt(camera.x / patchSize + 0.5f) - window / 2;
    const int32_t startZ = floorInt(camera.z / patchSize + 0.5f) - window / 2;
    struct Near
    {
        float distance;
        int32_t x, z;
        const TrampledPatch* patch;
    };
    Vector<Near> near(memoryTag);
    for (const auto& entry : patches)
    {
        const auto x = static_cast<int32_t>(entry.key >> 32), z = static_cast<int32_t>(entry.key & 0xffffffffu);
        if (x < startX || x >= startX + window || z < startZ || z >= startZ + window)
        {
            continue;
        }
        const float awayX = (static_cast<float>(x) + 0.5f) * patchSize - camera.x;
        const float awayZ = (static_cast<float>(z) + 0.5f) * patchSize - camera.z;
        near.pushBack({awayX * awayX + awayZ * awayZ, x, z, entry.value});
    }
    if (near.empty())
    {
        return;
    }
    std::sort(near.data(), near.data() + near.size(),
              [](const Near& a, const Near& b) { return a.distance < b.distance; });
    if (near.size() > mostPatches)
    {
        near.resize(mostPatches);
    }

    const auto table = static_cast<uint32_t>(window * window);
    constexpr uint32_t patchWords = trampledPatchCells * trampledPatchCells * 2;
    words.resize(trampledHeader + table + near.size() * patchWords);
    std::fill(words.data(), words.data() + words.size(), 0u);
    words[0] = std::bit_cast<uint32_t>(static_cast<float>(startX) * patchSize);
    words[1] = std::bit_cast<uint32_t>(static_cast<float>(startZ) * patchSize);
    words[2] = std::bit_cast<uint32_t>(camera.y);
    words[3] = static_cast<uint32_t>(window);
    uint32_t next = trampledHeader + table;
    for (const Near& one : near)
    {
        words[trampledHeader + (one.z - startZ) * window + one.x - startX] = next;
        for (const TrampledCell& cell : one.patch->cells)
        {
            if (cell.pressed <= 0)
            {
                next += 2; // zeros already
                continue;
            }
            words[next++] = static_cast<uint32_t>(std::clamp(cell.pressed, 0.0f, 1.0f) * 65535.0f + 0.5f) |
                            snorm(cell.awayX, 127, 0xff) << 16 | snorm(cell.awayZ, 127, 0xff) << 24;
            words[next++] = snorm((cell.bottom - camera.y) / heightRange, 32767, 0xffff) |
                            snorm((cell.top - camera.y) / heightRange, 32767, 0xffff) << 16;
        }
        // A cell more on each side: plants just outside read its edge.
        const float x = static_cast<float>(one.x) * patchSize, z = static_cast<float>(one.z) * patchSize;
        areas.pushBack({x - trampledCellSize, z - trampledCellSize, x + patchSize + trampledCellSize,
                        z + patchSize + trampledCellSize});
    }
}

} // namespace crucible::foliage
