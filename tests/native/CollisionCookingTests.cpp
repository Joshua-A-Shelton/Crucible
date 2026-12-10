// Collision cooked at import (ADR 0086, 0156): the Physics plugin's import
// extension cooks each of the Walker's meshes, from the triangles the
// importer hands it, into a COLM or COLH section, one entry per mesh,
// Box3D's format; added to the model and served as an asset, its colliders
// collide. Imported without it, a collider with Generate If Missing builds
// the same at load, and one without makes no shape. (The extension's C#
// half is Physics.Tests'.)

#include "CollisionTestSupport.h"
#include "MeshTestSupport.h"
#include "PhysicsTestSupport.h"

#include <crucible/AssetSource.h>

#include <map>

using namespace crucible;
using namespace crucible::importers;
using namespace crucible::importers::testing;
using namespace crucible::physics;
using namespace crucible::physics::testing;

namespace {

enum class Cook
{
    None,
    Mesh,
    Convex,
};

// The import as a MESH file, with the extension's section if cooked,
// served as asset `n`.
assets::AssetId serve(uint8_t n, MeshImport& mesh, Cook cook = Cook::None)
{
    static std::map<uint8_t, std::vector<uint8_t>> files;
    binary::Writer* writer = binary::createWriter(assets::meshFileKind, assets::meshFileVersion);
    for (uint32_t i = 0; i < meshSectionCount(mesh); ++i)
    {
        const MeshSectionInfo info = meshSection(mesh, i);
        std::vector<uint8_t> bytes(info.size);
        copyMeshSection(mesh, i, bytes);
        REQUIRE(binary::addSection(*writer, info.tag, info.version, bytes, 16));
    }
    if (cook != Cook::None)
    {
        const std::vector<uint8_t> section = physics::testing::collisionSection(mesh, cook == Cook::Convex);
        REQUIRE(binary::addSection(*writer, binary::tag(cook == Cook::Mesh ? "COLM" : "COLH"), 1, section, 16));
    }
    Vector<std::byte> out(MemoryTag::General);
    REQUIRE(binary::writeToMemory(*writer, binary::Compression::None, out));
    binary::destroyWriter(writer);
    const auto* data = reinterpret_cast<const uint8_t*>(out.data());
    files[n] = {data, data + out.size()};
    assets::installAssetSource({[](const assets::AssetId* id, void* context, assets::AssetDelivery deliver) {
        const auto found = files.find(id->bytes[0]);
        if (found == files.end() || id->bytes[1] != 0xc0)
        {
            return -1;
        }
        deliver(context, found->second.data(), found->second.size());
        return 0;
    }});
    assets::AssetId id{};
    id.bytes[0] = n;
    id.bytes[1] = 0xc0;
    return id;
}

} // namespace

TEST_CASE("The import extension cooks each mesh in Box3D's format")
{
    {
        const Imported none(importWalker(settings()));
        CHECK(none.sections.count(binary::tag("COLM")) == 0);
        CHECK(none.sections.count(binary::tag("COLH")) == 0);
    }
    for (const bool hull : {false, true})
    {
        CAPTURE(hull);
        Result<MeshImport*> walker = importWalker(settings());
        REQUIRE(walker);
        const std::vector<uint8_t> section = physics::testing::collisionSection(*walker.value(), hull);
        destroyMeshImport(walker.value());
        REQUIRE(section.size() >= sizeof(assets::CollisionEntry));
        assets::CollisionEntry entry;
        std::memcpy(&entry, section.data(), sizeof(entry)); // the Walker has one mesh
        CHECK(entry.size > 0);
        CHECK(entry.offset % 16 == 0);
        CHECK(entry.offset + entry.size <= section.size());
    }
}

TEST_CASE("Cooked colliders collide when their model is served")
{
    Result<MeshImport*> asMesh = importWalker(settings());
    Result<MeshImport*> asHull = importWalker(settings());
    REQUIRE(asMesh);
    REQUIRE(asHull);
    const assets::AssetId meshModel = serve(1, *asMesh.value(), Cook::Mesh);
    const assets::AssetId hullModel = serve(2, *asHull.value(), Cook::Convex);
    destroyMeshImport(asMesh.value());
    destroyMeshImport(asHull.value());

    Scene scene;
    ground(scene);
    // The Walker's mesh as level geometry: a ball lands on its head (the
    // head box's top at 1.89 m).
    scene.add({ShapeKind::Mesh, {}, {}, 0.6f, 0, false, meshModel, 0}, {5, 0, 0});
    const RigidBody body = dynamic();
    const ecs::Entity ball = scene.add(sphere(0.05f), {5, 3, 0}, &body);
    // Its hull, falling: it lands and comes to rest (a 32-vertex hull of the
    // whole figure simplifies its small feet, so not to the centimetre).
    const ecs::Entity figure = scene.add({ShapeKind::Convex, {}, {}, 0.6f, 0, false, hullModel, 0}, {0, 1, 0}, &body);
    scene.seconds(3.0);
    CHECK(bodyPose(*scene.world, ball).position.y == doctest::Approx(1.89f + 0.05f).epsilon(0.02));
    const float standing = bodyPose(*scene.world, figure).position.y;
    CHECK(standing > -0.05f);
    CHECK(standing < 0.2f);
    CHECK(length(ecs::read<RigidBody>(*scene.world, figure)->linearVelocity) < 0.05f);
    (void)reloadCollisionAsset(meshModel);
    (void)reloadCollisionAsset(hullModel);
}

TEST_CASE("Generate If Missing builds collision at load from a model imported without it")
{
    Result<MeshImport*> plain = importWalker(settings());
    REQUIRE(plain);
    const assets::AssetId model = serve(3, *plain.value());
    destroyMeshImport(plain.value());

    Scene scene;
    ground(scene);
    const RigidBody body = dynamic();
    // Built at load: a ball lands on the head, and the hull comes to rest.
    scene.add({ShapeKind::Mesh, {}, {}, 0.6f, 0, false, model, 0, true}, {5, 0, 0});
    const ecs::Entity landing = scene.add(sphere(0.05f), {5, 3, 0}, &body);
    const ecs::Entity figure = scene.add({ShapeKind::Convex, {}, {}, 0.6f, 0, false, model, 0, true}, {0, 1, 0}, &body);
    // Not asked to: no shape, so a ball falls through to the ground, even
    // though the data was built for the others.
    scene.add({ShapeKind::Mesh, {}, {}, 0.6f, 0, false, model, 0, false}, {-5, 0, 0});
    const ecs::Entity falling = scene.add(sphere(0.05f), {-5, 3, 0}, &body);
    scene.seconds(3.0);
    CHECK(bodyPose(*scene.world, landing).position.y == doctest::Approx(1.89f + 0.05f).epsilon(0.02));
    const float standing = bodyPose(*scene.world, figure).position.y;
    CHECK(standing > -0.05f);
    CHECK(standing < 0.2f);
    CHECK(bodyPose(*scene.world, falling).position.y < 0.2f);
    (void)reloadCollisionAsset(model);
}
