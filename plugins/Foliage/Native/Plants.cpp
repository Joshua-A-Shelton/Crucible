#include "Plants.h"

#include <crucible/BinaryFile.h>

#include <algorithm>
#include <cmath>
#include <cstring>

namespace crucible::foliage {

namespace {

constexpr MemoryTag tag = MemoryTag::Render;
constexpr float pi = 3.14159265f;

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

// A place's own random numbers: always the same for the same place.
struct Random
{
    uint64_t state;

    Random(uint64_t seed, int32_t x, int32_t z)
        : state(mix(seed ^ mix(uint64_t{static_cast<uint32_t>(x)} << 32 | static_cast<uint32_t>(z))))
    {}
    uint32_t bits()
    {
        state += 0x9e3779b97f4a7c15ull;
        return static_cast<uint32_t>(mix(state) >> 32);
    }
    float unit() // 0 to just under 1
    {
        return static_cast<float>(bits() >> 8) * (1.0f / 16777216.0f);
    }
};

float between(float a, float b, float t)
{
    return a + (b - a) * t;
}

// What a clump's plants share.
struct Clump
{
    float height;
    float color;
    float turn;
    Vector3 lean; // how far their tops move over, level, for each meter up
};

// The nearest of the points scattered one to a square, `size` apart.
Clump clumpAt(uint64_t seed, float x, float z, float size)
{
    const auto column = static_cast<int32_t>(std::floor(x / size));
    const auto row = static_cast<int32_t>(std::floor(z / size));
    float nearest = INFINITY;
    Clump clump{};
    for (int32_t j = row - 1; j <= row + 1; ++j)
    {
        for (int32_t i = column - 1; i <= column + 1; ++i)
        {
            Random random(seed, i, j);
            const float dx = (static_cast<float>(i) + random.unit()) * size - x;
            const float dz = (static_cast<float>(j) + random.unit()) * size - z;
            const float distance = dx * dx + dz * dz;
            if (distance < nearest)
            {
                nearest = distance;
                clump.height = random.unit();
                clump.color = random.unit();
                clump.turn = random.unit() * 2 * pi;
                // Up to about 30 degrees, any way.
                const float way = random.unit() * 2 * pi, much = 0.25f + random.unit() * 0.33f;
                clump.lean = {std::cos(way) * much, 0, std::sin(way) * much};
            }
        }
    }
    return clump;
}

} // namespace

uint64_t layerKey(std::string_view name)
{
    uint64_t hash = 14695981039346656037ull;
    for (const char c : name)
    {
        hash = (hash ^ static_cast<uint8_t>(c)) * 1099511628211ull;
    }
    return hash;
}

bool LayerSet::read(std::span<const uint8_t> file)
{
    layers.clear();
    Result<binary::File*> opened = binary::parseFile(file, foliageFileKind, foliageFileVersion);
    if (!opened)
    {
        return false;
    }
    Vector<FoliageLayer> read(tag);
    Vector<char> names(tag);
    bool good = readTable(*opened.value(), "LAYR", read) && readTable(*opened.value(), "NAME", names);
    binary::closeFile(opened.value());
    for (size_t i = 0; good && i < read.size(); ++i)
    {
        const FoliageLayer& layer = read[i];
        good = uint64_t{layer.nameOffset} + layer.nameLength <= names.size() && layer.density > 0 &&
               layer.clumpSize > 0 && layer.viewDistance > 0;
        if (good)
        {
            layers.pushBack({layer, layerKey({names.data() + layer.nameOffset, layer.nameLength})});
        }
    }
    if (!good)
    {
        layers.clear();
    }
    return good;
}

bool DensityMap::read(std::span<const uint8_t> file)
{
    Result<binary::File*> opened = binary::parseFile(file, densityFileKind, densityFileVersion);
    if (!opened)
    {
        return false;
    }
    Vector<DensityInfo> infos(tag);
    Vector<DensityLayer> layers(tag);
    Vector<char> names(tag);
    bool good = readTable(*opened.value(), "INFO", infos) && infos.size() == 1 &&
                readTable(*opened.value(), "LAYR", layers) && readTable(*opened.value(), "NAME", names) &&
                readTable(*opened.value(), "TEXL", texels);
    binary::closeFile(opened.value());
    good = good && layers.size() == infos[0].layerCount && infos[0].texelSize > 0 &&
           texels.size() == uint64_t{infos[0].width} * infos[0].height * infos[0].layerCount;
    keys.clear();
    for (size_t i = 0; good && i < layers.size(); ++i)
    {
        good = uint64_t{layers[i].nameOffset} + layers[i].nameLength <= names.size();
        if (good)
        {
            keys.pushBack(layerKey({names.data() + layers[i].nameOffset, layers[i].nameLength}));
        }
    }
    if (good)
    {
        info = infos[0];
    }
    return good;
}

int32_t DensityMap::layerOf(uint64_t key) const
{
    for (size_t i = 0; i < keys.size(); ++i)
    {
        if (keys[i] == key)
        {
            return static_cast<int32_t>(i);
        }
    }
    return -1;
}

float DensityMap::at(int32_t layer, float x, float z) const
{
    const float u = (x - info.originX) / info.texelSize, v = (z - info.originZ) / info.texelSize;
    if (layer < 0 || !(u >= 0) || !(v >= 0) || u >= static_cast<float>(info.width) ||
        v >= static_cast<float>(info.height))
    {
        return 0;
    }
    // Between texels' middles, the edge ones reaching to the edge.
    const float s = std::max(u - 0.5f, 0.0f), t = std::max(v - 0.5f, 0.0f);
    const auto x0 = static_cast<uint32_t>(s), z0 = static_cast<uint32_t>(t);
    const uint32_t x1 = std::min(x0 + 1, info.width - 1), z1 = std::min(z0 + 1, info.height - 1);
    const uint8_t* from = texels.data() + size_t{info.width} * info.height * static_cast<uint32_t>(layer);
    auto texel = [&](uint32_t i, uint32_t j) {
        return static_cast<float>(from[size_t{j} * info.width + i]);
    };
    const float across = s - static_cast<float>(x0), down = t - static_cast<float>(z0);
    return between(between(texel(x0, z0), texel(x1, z0), across), between(texel(x0, z1), texel(x1, z1), across), down) /
           255.0f;
}

bool DensityMap::write(uint64_t key, uint32_t left, uint32_t top, uint32_t across, uint32_t down,
                       std::span<const uint8_t> from)
{
    if (uint64_t{left} + across > info.width || uint64_t{top} + down > info.height ||
        from.size() != uint64_t{across} * down)
    {
        return false;
    }
    const size_t size = size_t{info.width} * info.height;
    int32_t layer = layerOf(key);
    if (layer < 0)
    {
        layer = static_cast<int32_t>(keys.size());
        keys.pushBack(key);
        const size_t before = texels.size();
        texels.resize(before + size);
        std::memset(texels.data() + before, 0, size);
        ++info.layerCount;
    }
    uint8_t* into = texels.data() + size * static_cast<uint32_t>(layer);
    for (uint32_t row = 0; across > 0 && row < down; ++row)
    {
        std::memcpy(into + size_t{top + row} * info.width + left, from.data() + size_t{row} * across, across);
    }
    return true;
}

GroundFrame groundFrame(const Matrix4x4& world)
{
    auto size = [&](int row) {
        return std::max(length(Vector3{world.rows[row].x, world.rows[row].y, world.rows[row].z}), 1e-6f);
    };
    return {world, size(0), size(2)};
}

bool onPlan(const GroundFrame& frame, Vector3 point, float& x, float& z)
{
    const Matrix4x4& m = frame.world;
    const Vector3 axisX{m.rows[0].x, m.rows[0].y, m.rows[0].z}, axisY{m.rows[1].x, m.rows[1].y, m.rows[1].z},
        axisZ{m.rows[2].x, m.rows[2].y, m.rows[2].z};
    const float volume = dot(axisX, cross(axisY, axisZ));
    if (std::fabs(volume) < 1e-12f)
    {
        return false;
    }
    const Vector3 from = point - Vector3{m.rows[3].x, m.rows[3].y, m.rows[3].z};
    x = dot(from, cross(axisY, axisZ)) / volume * frame.scaleX;
    z = dot(from, cross(axisX, axisY)) / volume * frame.scaleZ;
    return true;
}

void placeTile(const LayerSet& set, const DensityMap* density, const MeshGround& ground, const GroundFrame& frame,
               int32_t tileX, int32_t tileZ, Vector<render::MeshPlacing>& placings, Vector<LayerRun>& runs)
{
    const Matrix4x4& m = frame.world;
    const Vector3 axisX{m.rows[0].x, m.rows[0].y, m.rows[0].z}, axisY{m.rows[1].x, m.rows[1].y, m.rows[1].z},
        axisZ{m.rows[2].x, m.rows[2].y, m.rows[2].z}, origin{m.rows[3].x, m.rows[3].y, m.rows[3].z};
    // A normal's way through the matrix, right for any scale.
    const Vector3 normalX = cross(axisY, axisZ), normalY = cross(axisZ, axisX), normalZ = cross(axisX, axisY);
    const float handed = dot(axisX, normalX) < 0 ? -1.0f : 1.0f;

    struct Ranked
    {
        uint32_t rank;
        uint32_t at;
    };
    Vector<Ranked> order(tag);
    Vector<render::MeshPlacing> found(tag);
    for (const Layer& layer : set.layers)
    {
        const FoliageLayer& values = layer.values;
        LayerRun run{static_cast<uint32_t>(placings.size()), 0, 0, {}, {}};
        const int32_t mapped = density != nullptr ? density->layerOf(layer.key) : -1;
        if (density != nullptr && mapped < 0)
        {
            runs.pushBack(run); // nothing painted of it
            continue;
        }
        found.clear();
        order.clear();
        // One place to a square of this side; the tile has those whose
        // middles are in it.
        const float side = 1 / std::sqrt(values.density);
        auto firstOf = [&](int32_t tile) {
            return static_cast<int32_t>(std::ceil(static_cast<float>(tile) * tileSize / side - 0.5f));
        };
        const float steepest = std::cos(std::clamp(values.maxSlope, 0.0f, 90.0f) * pi / 180) - 1e-4f;
        for (int32_t j = firstOf(tileZ); j < firstOf(tileZ + 1); ++j)
        {
            for (int32_t i = firstOf(tileX); i < firstOf(tileX + 1); ++i)
            {
                Random random(layer.key, i, j);
                const float x = (static_cast<float>(i) + random.unit()) * side;
                const float z = (static_cast<float>(j) + random.unit()) * side;
                const float localX = x / frame.scaleX, localZ = z / frame.scaleZ;
                const float threshold = random.unit();
                if (density != nullptr && threshold >= density->at(mapped, localX, localZ))
                {
                    continue;
                }
                SurfacePoint point{};
                if (!ground.surfaceAt(localX, localZ, point))
                {
                    continue;
                }
                const Vector3 normal = normalize(
                    (normalX * point.normal.x + normalY * point.normal.y + normalZ * point.normal.z) * handed);
                if (!(normal.y >= steepest))
                {
                    continue;
                }
                const Clump clump = clumpAt(layer.key ^ 0x636c756d70ull, x, z, values.clumpSize);
                const uint32_t rank = random.bits();
                const float height = between(random.unit(), clump.height, values.clumpHeight);
                const float color = between(random.unit(), clump.color, values.clumpColor);
                const float turn = clump.turn + (random.unit() - 0.5f) * 2 * pi * (1 - values.clumpTurn);
                const Vector3 lean = clump.lean * (values.clumpLean * (0.6f + 0.4f * random.unit()));
                const float scale = between(values.minScale, values.maxScale, height);
                const Vector3 position = axisX * localX + axisY * point.height + axisZ * localZ + origin;
                const Vector3 up = values.followSlope != 0 ? normal : Vector3{0, 1, 0};
                auto channel = [&](int c) {
                    return between(values.colorA[c], values.colorB[c], color);
                };
                order.pushBack({rank, static_cast<uint32_t>(found.size())});
                const Vector2 own{random.unit(), random.unit()};
                found.pushBack(render::placing({.position = position,
                                                .up = normalize(up + lean),
                                                .ground = normal,
                                                .turn = turn,
                                                .scale = scale,
                                                .random = own,
                                                .color = {channel(0), channel(1), channel(2)}}));
                if (run.count++ == 0)
                {
                    run.boundsMin = run.boundsMax = position;
                }
                run.boundsMin = {std::min(run.boundsMin.x, position.x), std::min(run.boundsMin.y, position.y),
                                 std::min(run.boundsMin.z, position.z)};
                run.boundsMax = {std::max(run.boundsMax.x, position.x), std::max(run.boundsMax.y, position.y),
                                 std::max(run.boundsMax.z, position.z)};
                run.largestScale = std::max(run.largestScale, scale);
            }
        }
        std::sort(order.data(), order.data() + order.size(),
                  [](const Ranked& a, const Ranked& b) { return a.rank != b.rank ? a.rank < b.rank : a.at < b.at; });
        placings.reserve(placings.size() + found.size());
        for (const Ranked& ranked : order)
        {
            placings.pushBack(found[ranked.at]);
        }
        runs.pushBack(run);
    }
}

float keptAt(float distance, float viewDistance)
{
    // All of them to a third of the way, then fewer and fewer.
    const float from = viewDistance / 3;
    return std::clamp((viewDistance - distance) / (viewDistance - from), 0.0f, 1.0f);
}

} // namespace crucible::foliage
