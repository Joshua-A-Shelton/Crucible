#include "Trampling.h"

#include <crucible/Memory.h>

#include <algorithm>
#include <bit>
#include <cmath>

namespace crucible::foliage {

namespace {

constexpr float patchSize = trampledCellSize * trampledPatchCells;
// Reaching further than this would press down a tile at a time.
constexpr float largestRadius = 16;
// Heights are kept in 16 bits this far above and below the camera.
constexpr float heightRange = 64;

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

void Trampling::step(float seconds)
{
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

void Trampling::press(Vector3 center, float radius, float recovery)
{
    // Cells are whole numbers, so nothing out where those run out.
    constexpr float furthest = 1.0e7f;
    if (!(radius > 0) || !(std::fabs(center.x) < furthest) || !(std::fabs(center.z) < furthest) ||
        !std::isfinite(center.y))
    {
        return;
    }
    // However small, it presses the cell it's in.
    const float reach = std::clamp(radius, trampledCellSize * 0.75f, largestRadius);
    const float rate = 1.0f / std::max(recovery, 1.0e-3f);
    const int32_t lowX = floorInt((center.x - reach) / trampledCellSize);
    const int32_t highX = floorInt((center.x + reach) / trampledCellSize);
    const int32_t lowZ = floorInt((center.z - reach) / trampledCellSize);
    const int32_t highZ = floorInt((center.z + reach) / trampledCellSize);
    for (int32_t z = lowZ; z <= highZ; ++z)
    {
        for (int32_t x = lowX; x <= highX; ++x)
        {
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
            if (pressed < cell.pressed)
            {
                continue;
            }
            // Plants already down stay as they lie: they were pushed ahead of
            // what walks, and passing over them doesn't turn them back.
            const float turned = (pressed - cell.pressed) / pressed;
            const float unit = distance > 1.0e-4f ? 1 / distance : 0;
            cell.awayX += (awayX * unit - cell.awayX) * turned;
            cell.awayZ += (awayZ * unit - cell.awayZ) * turned;
            cell.pressed = pressed;
            cell.bottom = center.y - radius;
            cell.top = center.y + radius;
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
    const int32_t startX = floorInt(camera.x / patchSize + 0.5f) - trampledWindow / 2;
    const int32_t startZ = floorInt(camera.z / patchSize + 0.5f) - trampledWindow / 2;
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
        if (x < startX || x >= startX + trampledWindow || z < startZ || z >= startZ + trampledWindow)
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
    if (near.size() > mostTrampledPatches)
    {
        near.resize(mostTrampledPatches);
    }

    constexpr uint32_t table = trampledWindow * trampledWindow;
    constexpr uint32_t patchWords = trampledPatchCells * trampledPatchCells * 2;
    words.resize(trampledHeader + table + near.size() * patchWords);
    std::fill(words.data(), words.data() + words.size(), 0u);
    words[0] = std::bit_cast<uint32_t>(static_cast<float>(startX) * patchSize);
    words[1] = std::bit_cast<uint32_t>(static_cast<float>(startZ) * patchSize);
    words[2] = std::bit_cast<uint32_t>(camera.y);
    uint32_t next = trampledHeader + table;
    for (const Near& one : near)
    {
        words[trampledHeader + (one.z - startZ) * trampledWindow + one.x - startX] = next;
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
