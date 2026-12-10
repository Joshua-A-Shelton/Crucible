#pragma once

// Collision cooked as the Physics plugin's import extension cooks it (ADR
// 0086, 0156), for the tests of models with collision.

#include "Physics3D.h"

#include <crucible/MeshFile.h>
#include <crucible/importers/Mesh.h>

#include <cstring>
#include <vector>

namespace crucible::physics::testing {

// The section the import extension adds (CollisionExtension.cs): a
// CollisionEntry per mesh, then each mesh's cooked data, 16-byte aligned.
inline std::vector<uint8_t> collisionSection(importers::MeshImport& mesh, bool hull)
{
    const uint32_t count = importers::meshTriangleSetCount(mesh);
    std::vector<uint8_t> section(count * sizeof(assets::CollisionEntry));
    for (uint32_t m = 0; m < count; ++m)
    {
        std::vector<Vector3> positions(importers::meshPositionCount(mesh, m));
        importers::copyMeshPositions(mesh, m, {reinterpret_cast<float*>(positions.data()), positions.size() * 3});
        std::vector<uint32_t> indices(importers::meshIndexCount(mesh, m));
        importers::copyMeshIndices(mesh, m, indices);
        const uint32_t size = cookCollision(positions, indices, hull, 32);
        assets::CollisionEntry entry{0, 0};
        if (size > 0)
        {
            section.resize((section.size() + 15) & ~size_t{15});
            entry = {static_cast<uint32_t>(section.size()), size};
            section.resize(section.size() + size);
            copyCooked({section.data() + entry.offset, size});
        }
        std::memcpy(section.data() + m * sizeof(entry), &entry, sizeof(entry));
    }
    return section;
}

} // namespace crucible::physics::testing
