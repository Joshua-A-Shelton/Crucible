#pragma once

// What plants stand on (ADR 0183): a mesh's surface seen from above, asked
// for its height and slope at a point. Read from the imported model, so no
// collider or physics is needed. Internal until a terrain is a second kind.

#include "FoliageFile.h"

#include <crucible/Math.h>
#include <crucible/Vector.h>

#include <cstdint>
#include <span>

namespace crucible::foliage {

// A point on the surface, in the model's space.
struct SurfacePoint
{
    float height;   // Y
    Vector3 normal; // not normalized; up, or level at least
};

// One mesh of a model: level 0's triangles, binned by where they are seen
// from above. Never changed once made: any thread may ask.
class MeshGround
{
public:
    explicit MeshGround(MemoryTag tag)
        : positions(tag)
        , indices(tag)
        , starts(tag)
        , binned(tag)
    {}

    // From a MESH file's bytes; false if they're wrong or have no such mesh.
    bool read(std::span<const uint8_t> file, uint32_t mesh);
    // From triangles (tests).
    void build(std::span<const Vector3> points, std::span<const uint32_t> corners);

    // The topmost surface at a point; false where there's none.
    bool surfaceAt(float x, float z, SurfacePoint& point) const;
    // The nearest surface along a ray, from either side, in the model's
    // space: how many of `direction` away; false where there's none.
    bool raycast(Vector3 origin, Vector3 direction, float& distance) const;

    Vector3 min{};
    Vector3 max{};

private:
    void bin();

    Vector<Vector3> positions;
    Vector<uint32_t> indices;
    uint32_t columns = 0;
    uint32_t rows = 0;
    float cellSize = 1;
    Vector<uint32_t> starts; // each cell's first in `binned`, and the end
    Vector<uint32_t> binned; // triangles, by their first index
};

} // namespace crucible::foliage
