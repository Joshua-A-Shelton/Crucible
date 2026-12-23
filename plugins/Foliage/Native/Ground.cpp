#include "Ground.h"

#include <crucible/BinaryFile.h>
#include <crucible/MeshFile.h>

#include <algorithm>
#include <cmath>
#include <cstring>

namespace crucible::foliage {

namespace {

constexpr MemoryTag tag = MemoryTag::Render;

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

} // namespace

bool MeshGround::read(std::span<const uint8_t> file, uint32_t mesh)
{
    Result<binary::File*> opened = binary::parseFile(file, assets::meshFileKind, assets::meshFileVersion);
    if (!opened)
    {
        return false;
    }
    Vector<assets::MeshEntry> meshes(tag);
    Vector<assets::MeshLod> lods(tag);
    Vector<assets::MeshRange> ranges(tag);
    Vector<Vector3> points(tag);
    Vector<uint8_t> bytes(tag);
    const bool good = readTable(*opened.value(), "MSHS", meshes) && readTable(*opened.value(), "LODS", lods) &&
                      readTable(*opened.value(), "RNGS", ranges) && readTable(*opened.value(), "POSN", points) &&
                      readTable(*opened.value(), "INDX", bytes);
    binary::closeFile(opened.value());
    if (!good || mesh >= meshes.size())
    {
        return false;
    }
    const assets::MeshEntry& entry = meshes[mesh];
    if (uint64_t{entry.vertexOffset} + entry.vertexCount > points.size() || entry.lodOffset >= lods.size() ||
        uint64_t{lods[entry.lodOffset].rangeOffset} + entry.submeshCount > ranges.size())
    {
        return false;
    }
    positions.assign(points.span().subspan(entry.vertexOffset, entry.vertexCount));
    indices.clear();
    for (uint32_t s = 0; s < entry.submeshCount; ++s)
    {
        const assets::MeshRange& range = ranges[lods[entry.lodOffset].rangeOffset + s];
        if (uint64_t{range.indexByteOffset} + uint64_t{range.indexCount} * entry.indexSize > bytes.size())
        {
            return false;
        }
        for (uint32_t i = 0; i < range.indexCount; ++i)
        {
            uint32_t index = 0;
            std::memcpy(&index, bytes.data() + range.indexByteOffset + size_t{i} * entry.indexSize, entry.indexSize);
            if (index >= entry.vertexCount)
            {
                return false;
            }
            indices.pushBack(index);
        }
    }
    bin();
    return true;
}

void MeshGround::build(std::span<const Vector3> points, std::span<const uint32_t> corners)
{
    positions.assign(points);
    indices.assign(corners);
    bin();
}

void MeshGround::bin()
{
    starts.clear();
    binned.clear();
    columns = rows = 0;
    const size_t triangles = indices.size() / 3;
    if (triangles == 0)
    {
        return;
    }
    min = max = positions[indices[0]];
    for (uint32_t index : indices)
    {
        const Vector3 p = positions[index];
        min = {std::min(min.x, p.x), std::min(min.y, p.y), std::min(min.z, p.z)};
        max = {std::max(max.x, p.x), std::max(max.y, p.y), std::max(max.z, p.z)};
    }
    const float width = max.x - min.x, depth = max.z - min.z;
    // Square cells, about one for every two triangles.
    const float widest = std::max({width, depth, 1e-3f});
    cellSize = std::max(std::sqrt(width * depth * 2 / static_cast<float>(triangles)), widest / 1024);
    columns = static_cast<uint32_t>(width / cellSize) + 1;
    rows = static_cast<uint32_t>(depth / cellSize) + 1;
    auto forCells = [&](size_t triangle, auto&& body) {
        const Vector3 a = positions[indices[triangle * 3]], b = positions[indices[triangle * 3 + 1]],
                      c = positions[indices[triangle * 3 + 2]];
        auto column = [&](float x) {
            return std::min(static_cast<uint32_t>(std::max((x - min.x) / cellSize, 0.0f)), columns - 1);
        };
        auto row = [&](float z) {
            return std::min(static_cast<uint32_t>(std::max((z - min.z) / cellSize, 0.0f)), rows - 1);
        };
        const uint32_t x0 = column(std::min({a.x, b.x, c.x})), x1 = column(std::max({a.x, b.x, c.x}));
        const uint32_t z0 = row(std::min({a.z, b.z, c.z})), z1 = row(std::max({a.z, b.z, c.z}));
        for (uint32_t z = z0; z <= z1; ++z)
        {
            for (uint32_t x = x0; x <= x1; ++x)
            {
                body(z * columns + x);
            }
        }
    };
    // Counted, then filled.
    starts.resize(size_t{columns} * rows + 1);
    std::memset(starts.data(), 0, starts.size() * sizeof(uint32_t));
    for (size_t t = 0; t < triangles; ++t)
    {
        forCells(t, [&](uint32_t cell) { ++starts[cell + 1]; });
    }
    for (size_t i = 1; i < starts.size(); ++i)
    {
        starts[i] += starts[i - 1];
    }
    binned.resize(starts[starts.size() - 1]);
    Vector<uint32_t> next(tag);
    next.assign(starts.span());
    for (size_t t = 0; t < triangles; ++t)
    {
        forCells(t, [&](uint32_t cell) { binned[next[cell]++] = static_cast<uint32_t>(t * 3); });
    }
}

bool MeshGround::surfaceAt(float x, float z, SurfacePoint& point) const
{
    if (columns == 0 || x < min.x || z < min.z || x > max.x || z > max.z)
    {
        return false;
    }
    const uint32_t column = std::min(static_cast<uint32_t>((x - min.x) / cellSize), columns - 1);
    const uint32_t row = std::min(static_cast<uint32_t>((z - min.z) / cellSize), rows - 1);
    const uint32_t cell = row * columns + column;
    bool found = false;
    for (uint32_t i = starts[cell]; i < starts[cell + 1]; ++i)
    {
        const Vector3 a = positions[indices[binned[i]]], b = positions[indices[binned[i] + 1]],
                      c = positions[indices[binned[i] + 2]];
        const Vector3 u = b - a, v = c - a;
        const float area = u.x * v.z - u.z * v.x; // seen from above
        if (std::fabs(area) < 1e-12f)
        {
            continue; // on edge
        }
        const float s = ((x - a.x) * v.z - (z - a.z) * v.x) / area;
        const float t = (u.x * (z - a.z) - u.z * (x - a.x)) / area;
        // A little over, so a point on a shared edge isn't in neither.
        constexpr float over = 1e-5f;
        if (s < -over || t < -over || s + t > 1 + over)
        {
            continue;
        }
        const float height = a.y + u.y * s + v.y * t;
        if (found && height <= point.height)
        {
            continue;
        }
        Vector3 normal = cross(u, v);
        if (normal.y < 0)
        {
            normal = normal * -1.0f;
        }
        point = {height, normal};
        found = true;
    }
    return found;
}

bool MeshGround::raycast(Vector3 origin, Vector3 direction, float& distance) const
{
    if (columns == 0)
    {
        return false;
    }
    // The part of the ray inside the bounds, a little over for level ground.
    float enter = 0, leave = INFINITY;
    const float over = std::max({max.x - min.x, max.y - min.y, max.z - min.z, 1e-3f}) * 1e-4f;
    auto clip = [&](float from, float way, float low, float high) {
        low -= over;
        high += over;
        if (std::fabs(way) < 1e-20f)
        {
            return from >= low && from <= high;
        }
        const float a = (low - from) / way, b = (high - from) / way;
        enter = std::max(enter, std::min(a, b));
        leave = std::min(leave, std::max(a, b));
        return enter <= leave;
    };
    if (!clip(origin.x, direction.x, min.x, max.x) || !clip(origin.y, direction.y, min.y, max.y) ||
        !clip(origin.z, direction.z, min.z, max.z) || !std::isfinite(leave))
    {
        return false;
    }
    // Cell by cell along it, seen from above, until the nearest hit is
    // before the next cell.
    const Vector3 start = origin + direction * enter;
    auto cellOf = [&](float at, float low, uint32_t count) {
        return std::clamp(static_cast<int32_t>(std::floor((at - low) / cellSize)), 0, static_cast<int32_t>(count) - 1);
    };
    int32_t column = cellOf(start.x, min.x, columns), row = cellOf(start.z, min.z, rows);
    const int32_t stepX = direction.x < 0 ? -1 : 1, stepZ = direction.z < 0 ? -1 : 1;
    auto edge = [&](int32_t cell, int32_t step, float low, float from, float way) {
        const float at = low + static_cast<float>(cell + (step > 0 ? 1 : 0)) * cellSize;
        return std::fabs(way) < 1e-20f ? INFINITY : (at - from) / way;
    };
    float nearest = INFINITY;
    while (column >= 0 && row >= 0 && column < static_cast<int32_t>(columns) && row < static_cast<int32_t>(rows))
    {
        const uint32_t cell = static_cast<uint32_t>(row) * columns + static_cast<uint32_t>(column);
        for (uint32_t i = starts[cell]; i < starts[cell + 1]; ++i)
        {
            const Vector3 a = positions[indices[binned[i]]], b = positions[indices[binned[i] + 1]],
                          c = positions[indices[binned[i] + 2]];
            const Vector3 u = b - a, v = c - a, p = cross(direction, v);
            const float facing = dot(u, p);
            if (std::fabs(facing) < 1e-20f)
            {
                continue; // along it
            }
            const Vector3 from = origin - a, q = cross(from, u);
            const float s = dot(from, p) / facing, t = dot(direction, q) / facing, at = dot(v, q) / facing;
            constexpr float edgeOver = 1e-5f;
            if (s >= -edgeOver && t >= -edgeOver && s + t <= 1 + edgeOver && at >= 0 && at < nearest)
            {
                nearest = at;
            }
        }
        const float nextX = edge(column, stepX, min.x, origin.x, direction.x);
        const float nextZ = edge(row, stepZ, min.z, origin.z, direction.z);
        if (nearest <= std::min(nextX, nextZ) || std::min(nextX, nextZ) > leave)
        {
            break;
        }
        (nextX < nextZ ? column : row) += nextX < nextZ ? stepX : stepZ;
    }
    distance = nearest;
    return std::isfinite(nearest);
}

} // namespace crucible::foliage
