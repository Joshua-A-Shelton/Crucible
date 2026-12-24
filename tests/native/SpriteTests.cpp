// Sprites (ADR 0104): drawn over the finished image with their texture's
// exact colors, by region, pivot, flips, and pixels per unit; sorted by
// sorting layer, order in layer, and height where the layer y-sorts; tinted;
// and picked by the editor where they show. Read back on every backend.

#include "RenderInternal.h"
#include "TestModels.h"

#include "Tilemap.h"
#include "TilemapFile.h"
#include <crucible/Camera.h>
#include <crucible/Ecs.h>
#include <crucible/Light2D.h>
#include <crucible/MeshInstance.h>
#include <crucible/Platform.h>
#include <crucible/Render.h>
#include <crucible/RenderCommands.h>
#include <crucible/Sprite.h>
#include <crucible/Transform.h>

#include <doctest/doctest.h>
#include <slag/Slag.h>

#include <vector>

using namespace crucible;
using namespace crucible::ecs;

namespace {

using render2d::Sprite;
using test::Bgra;
using test::library;
using test::readPixels;
using test::readTestAsset;
using test::Scene;

constexpr uint32_t width = 64, height = 64;

// An sRGB RGBA8 sprite texture with its pixels per unit, rows top to bottom.
std::vector<uint8_t> spriteTexture(uint32_t w, uint32_t h, const std::vector<uint8_t>& rgba, float pixelsPerUnit)
{
    binary::Writer* writer = binary::createWriter(assets::textureFileKind, assets::textureFileVersion);
    test::addSection(writer, binary::tag("INFO"),
                     std::vector<assets::TextureInfo>{{assets::TextureFormat::Rgba8, w, h, 1, 1}});
    REQUIRE(binary::addSection(*writer, assets::textureMipTag(0), 1, rgba, 16));
    test::addSection(writer, binary::tag("SPRT"), std::vector<float>{pixelsPerUnit});
    return test::fileBytes(writer);
}

// An orthographic camera 8 m tall over 64 pixels, looking down +Z from z =
// -10: 8 pixels a meter, x from -4 m (left) to 4 m, y from -4 m (bottom).
Entity camera(Scene& scene)
{
    const ComponentId set[] = {componentIdOf<render::Camera>, componentIdOf<scenes::LocalTransform>,
                               componentIdOf<scenes::WorldTransform>};
    const Entity entity = createEntity(*scene.world, set);
    *get<render::Camera>(*scene.world, entity) = {.projection = render::CameraProjection::Orthographic,
                                                  .orthographicHeight = 8,
                                                  .nearPlane = 0.1f,
                                                  .farPlane = 100};
    *get<scenes::LocalTransform>(*scene.world, entity) = {{0, 0, -10}, {0, 0, 0, 1}, {1, 1, 1}};
    return entity;
}

Entity sprite(Scene& scene, const Sprite& value, Vector2 position)
{
    const ComponentId set[] = {componentIdOf<Sprite>, componentIdOf<scenes::Transform2D>,
                               componentIdOf<scenes::WorldTransform>};
    const Entity entity = createEntity(*scene.world, set);
    *get<Sprite>(*scene.world, entity) = value;
    *get<scenes::Transform2D>(*scene.world, entity) = {position, 0, {1, 1}, 0};
    return entity;
}

Sprite showing(uint8_t texture)
{
    return {.texture = test::idOf(texture), .pivot = {0, 0}, .tint = {1, 1, 1, 1}};
}

// The pixel at column x, row y (from the top), as RGBA.
std::array<uint8_t, 4> at(const std::vector<uint8_t>& pixels, uint32_t x, uint32_t y)
{
    const size_t i = (size_t{y} * width + x) * 4;
    return {pixels[i + 2], pixels[i + 1], pixels[i], pixels[i + 3]}; // BGRA back to RGBA
}

// Frames until every sprite's texture has loaded and drawn.
std::vector<uint8_t> renderSettled(Scene& scene, render::SurfaceHandle surface)
{
    for (int frame = 0; frame < 4; ++frame)
    {
        scene.render(surface);
    }
    return readPixels(surface, width, height);
}

// Four columns, two rows: red, green, blue, white over yellow, cyan,
// magenta, and a clear texel.
const std::vector<uint8_t> grid = {200, 10,  20, 255, 30, 190, 40,  255, 50,  60, 180, 255, 255, 255, 255, 255,
                                   210, 220, 0,  255, 0,  230, 240, 255, 250, 5,  245, 255, 0,   0,   0,   0};

// A pixel camera at `position`: 16x16 virtual pixels at 4 a meter, a 4 m
// square, whatever `fit`.
Entity pixelCamera(Scene& scene, Vector2 position, render2d::PixelFit fit, uint32_t virtualWidth = 16,
                   uint32_t virtualHeight = 16)
{
    const ComponentId set[] = {componentIdOf<render2d::PixelCamera>, componentIdOf<scenes::Transform2D>,
                               componentIdOf<scenes::WorldTransform>};
    const Entity entity = createEntity(*scene.world, set);
    *get<render2d::PixelCamera>(*scene.world, entity) = {virtualWidth, virtualHeight, 4, fit};
    *get<scenes::Transform2D>(*scene.world, entity) = {position, 0, {1, 1}, 0};
    return entity;
}

// The pixels of a w x h surface.
std::array<uint8_t, 4> pixelAt(const std::vector<uint8_t>& pixels, uint32_t w, uint32_t x, uint32_t y)
{
    const size_t i = (size_t{y} * w + x) * 4;
    return {pixels[i + 2], pixels[i + 1], pixels[i], pixels[i + 3]};
}

// Whether every pixel of each `size` x `size` block from (x0, y0) to (x1,
// y1) is the same: the art scaled up by whole pixels.
bool blocky(const std::vector<uint8_t>& pixels, uint32_t w, uint32_t x0, uint32_t y0, uint32_t x1, uint32_t y1,
            uint32_t size)
{
    for (uint32_t y = y0; y < y1; ++y)
    {
        for (uint32_t x = x0; x < x1; ++x)
        {
            if (pixelAt(pixels, w, x, y) !=
                pixelAt(pixels, w, x0 + (x - x0) / size * size, y0 + (y - y0) / size * size))
            {
                return false;
            }
        }
    }
    return true;
}

} // namespace

TEST_SUITE("gpu")
{
    TEST_CASE("Sprites draw their texture's exact colors by region pivot flips and pixels per unit on every backend")
    {
        scenes::registerTransforms();
        render::registerCamera();
        render2d::registerSprite();
        library[41] = spriteTexture(4, 2, grid, 8); // a texel a pixel
        library[42] = spriteTexture(4, 2, grid, 4); // two pixels a texel
        assets::setAssetReader(reinterpret_cast<uint64_t>(&readTestAsset));
        REQUIRE(platform::initialize());
        for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
        {
            if (!slag::isBackendAvailable(backend) || !render::initialize(backend))
            {
                continue;
            }
            CAPTURE(static_cast<int>(backend));
            Result<render::SurfaceHandle> created = render::createOffscreenSurface(width, height);
            REQUIRE(created);
            const render::SurfaceHandle surface = created.value();
            {
                Scene scene;
                camera(scene);
                // At the origin, pivot bottom-left: columns 32 to 35, rows 30 (the
                // texture's top) and 31.
                const Entity whole = sprite(scene, showing(41), {0, 0});
                std::vector<uint8_t> pixels = renderSettled(scene, surface);
                CHECK(at(pixels, 32, 30) == std::array<uint8_t, 4>{200, 10, 20, 255});
                CHECK(at(pixels, 35, 30) == std::array<uint8_t, 4>{255, 255, 255, 255});
                CHECK(at(pixels, 33, 31) == std::array<uint8_t, 4>{0, 230, 240, 255});
                CHECK(at(pixels, 35, 31)[0] == 0); // the clear texel shows the black behind it
                CHECK(at(pixels, 31, 30)[0] == 0);
                CHECK(at(pixels, 36, 30)[0] == 0);
                CHECK(at(pixels, 32, 29)[0] == 0);

                // Flipped across: the white column comes first.
                get<Sprite>(*scene.world, whole)->flipX = true;
                pixels = renderSettled(scene, surface);
                CHECK(at(pixels, 32, 30) == std::array<uint8_t, 4>{255, 255, 255, 255});
                CHECK(at(pixels, 35, 30) == std::array<uint8_t, 4>{200, 10, 20, 255});
                get<Sprite>(*scene.world, whole)->flipX = false;

                // A region, the bottom row's middle two, centered on (-2, 2) m.
                Sprite part = showing(41);
                part.region = {1, 1, 2, 1};
                part.pivot = {0.5f, 0.5f};
                sprite(scene, part, {-2, 2});
                pixels = renderSettled(scene, surface);
                // x -2 m is column 16, so columns 15 and 16; y 2 m is row 16, half a texel up and down.
                CHECK(at(pixels, 15, 15) == std::array<uint8_t, 4>{0, 230, 240, 255});
                CHECK(at(pixels, 16, 15) == std::array<uint8_t, 4>{250, 5, 245, 255});
                CHECK(at(pixels, 14, 15)[1] == 0);
                CHECK(at(pixels, 17, 15)[1] == 0);

                // Four pixels a meter: twice the size, at (2, -2) m: columns 48 to 55, rows 44 to 47.
                sprite(scene, showing(42), {2, -2});
                pixels = renderSettled(scene, surface);
                CHECK(at(pixels, 48, 44) == std::array<uint8_t, 4>{200, 10, 20, 255});
                CHECK(at(pixels, 49, 45) == std::array<uint8_t, 4>{200, 10, 20, 255});
                CHECK(at(pixels, 55, 47)[3] == 255);
                CHECK(at(pixels, 50, 46) == std::array<uint8_t, 4>{0, 230, 240, 255});
            }
            render::destroySurface(surface);
            render::shutdown();
        }
        assets::setAssetReader(0);
        platform::shutdown();
    }

    // A TMAP file (TilemapFile.h): its textures, its layers' ranges, its cells.
    std::vector<uint8_t> tilemapFile(const std::vector<assets::AssetId>& textures,
                                     const std::vector<tilemaps::TilemapLayer>& layers,
                                     const std::vector<tilemaps::TilemapCell>& cells)
    {
        binary::Writer* writer = binary::createWriter(tilemaps::tilemapFileKind, tilemaps::tilemapFileVersion);
        test::addSection(writer, binary::tag("INFO"),
                         std::vector<tilemaps::TilemapInfo>{
                             {2, 1, 0.25f, 0.125f, static_cast<uint32_t>(textures.size()),
                              static_cast<uint32_t>(layers.size()), static_cast<uint32_t>(cells.size()), 0, 0, 0}});
        test::addSection(writer, binary::tag("TXTR"), textures);
        test::addSection(writer, binary::tag("LAYR"), layers);
        test::addSection(writer, binary::tag("CELL"), cells);
        return test::fileBytes(writer);
    }

    TEST_CASE("A tilemap draws its cells from its sheet with flips on every backend")
    {
        tilemaps::startDrawing(); // the plugin's module, as its start does (ADR 0138)
        scenes::registerTransforms();
        render::registerCamera();
        render2d::registerSprite();
        library[41] = spriteTexture(4, 2, grid, 8); // a texel a pixel
        // 2x1 tiles of the grid's top row: tile 0 red and green, tile 1 blue
        // and white; a quarter by an eighth of a meter each.
        const std::vector<tilemaps::TilemapCell> cells = {
            {0, 0, 0, 0, 0, 0},
            {1, 0, 2, 0, static_cast<uint32_t>(tilemaps::TileFlip::X), 0},
            {0, 1, 0, 0, 0, 0},
        };
        assets::setAssetReader(reinterpret_cast<uint64_t>(&readTestAsset));
        REQUIRE(platform::initialize());
        for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
        {
            if (!slag::isBackendAvailable(backend) || !render::initialize(backend))
            {
                continue;
            }
            CAPTURE(static_cast<int>(backend));
            // The whole map, each backend (the last painted it down to one cell).
            library[43] = tilemapFile({test::idOf(41)}, {{0, 0, 3, 0, 0, 0}}, cells);
            Result<render::SurfaceHandle> created = render::createOffscreenSurface(width, height);
            REQUIRE(created);
            const render::SurfaceHandle surface = created.value();
            {
                Scene scene;
                camera(scene);
                const ComponentId set[] = {componentIdOf<tilemaps::Tilemap>, componentIdOf<scenes::Transform2D>,
                                           componentIdOf<scenes::WorldTransform>};
                const Entity map = createEntity(*scene.world, set);
                *get<tilemaps::Tilemap>(*scene.world, map) = {.map = test::idOf(43), .tint = {1, 1, 1, 1}};
                *get<scenes::Transform2D>(*scene.world, map) = {{0, 0}, 0, {1, 1}, 0};
                std::vector<uint8_t> pixels = renderSettled(scene, surface);
                // Cell (0, 0) at columns 32 and 33, row 31; (1, 0) flipped beside it.
                CHECK(at(pixels, 32, 31) == std::array<uint8_t, 4>{200, 10, 20, 255});
                CHECK(at(pixels, 33, 31) == std::array<uint8_t, 4>{30, 190, 40, 255});
                CHECK(at(pixels, 34, 31) == std::array<uint8_t, 4>{255, 255, 255, 255});
                CHECK(at(pixels, 35, 31) == std::array<uint8_t, 4>{50, 60, 180, 255});
                // Cell (0, 1) above; (1, 1) is empty.
                CHECK(at(pixels, 32, 30) == std::array<uint8_t, 4>{200, 10, 20, 255});
                CHECK(at(pixels, 34, 30)[3] == 255);
                CHECK(at(pixels, 34, 30)[0] == 0);
                CHECK(at(pixels, 31, 31)[0] == 0);

                // Read again after painting: the flipped cell gone.
                library[43] = tilemapFile({test::idOf(41)}, {{0, 0, 1, 0, 0, 0}}, {cells[0]});
                CHECK(tilemaps::reloadTilemap(test::idOf(43)));
                pixels = renderSettled(scene, surface);
                CHECK(at(pixels, 32, 31) == std::array<uint8_t, 4>{200, 10, 20, 255});
                CHECK(at(pixels, 34, 31)[2] == 0);
            }
            render::destroySurface(surface);
            render::shutdown();
        }
        assets::setAssetReader(0);
        platform::shutdown();
    }

    TEST_CASE("A tilemap's layers draw apart and a layer mixes tilesets' textures on every backend")
    {
        tilemaps::startDrawing(); // the plugin's module, as its start does (ADR 0138)
        scenes::registerTransforms();
        render::registerCamera();
        render2d::registerSprite();
        library[41] = spriteTexture(4, 2, grid, 8);
        library[42] = spriteTexture(2, 1, {255, 0, 255, 255, 0, 255, 255, 255}, 8); // magenta, cyan
        // Layer 0: tile 0 of the grid at (0, 0). Layer 5 (its id): the
        // grid's tile 0 at (0, 1) and the other texture's at (1, 1).
        const std::vector<tilemaps::TilemapCell> cells = {
            {0, 0, 0, 0, 0, 0},
            {0, 1, 0, 0, 0, 0},
            {1, 1, 0, 0, 0, 1},
        };
        library[47] = tilemapFile({test::idOf(41), test::idOf(42)}, {{0, 0, 1, 0, 0, 0}, {5, 1, 2, 0, 0, 0}}, cells);
        assets::setAssetReader(reinterpret_cast<uint64_t>(&readTestAsset));
        REQUIRE(platform::initialize());
        for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
        {
            if (!slag::isBackendAvailable(backend) || !render::initialize(backend))
            {
                continue;
            }
            CAPTURE(static_cast<int>(backend));
            Result<render::SurfaceHandle> created = render::createOffscreenSurface(width, height);
            REQUIRE(created);
            const render::SurfaceHandle surface = created.value();
            {
                Scene scene;
                camera(scene);
                const ComponentId set[] = {componentIdOf<tilemaps::Tilemap>, componentIdOf<scenes::Transform2D>,
                                           componentIdOf<scenes::WorldTransform>};
                const Entity ground = createEntity(*scene.world, set);
                *get<tilemaps::Tilemap>(*scene.world, ground) = {.map = test::idOf(47), .tint = {1, 1, 1, 1}};
                *get<scenes::Transform2D>(*scene.world, ground) = {{0, 0}, 0, {1, 1}, 0};
                std::vector<uint8_t> pixels = renderSettled(scene, surface);
                // Layer 0 alone: its cell, and nothing of layer 5's.
                CHECK(at(pixels, 32, 31) == std::array<uint8_t, 4>{200, 10, 20, 255});
                CHECK(at(pixels, 32, 30)[0] == 0);
                CHECK(at(pixels, 34, 30)[0] == 0);

                // Layer 5 on another entity: both its cells, each from its texture.
                const Entity upper = createEntity(*scene.world, set);
                *get<tilemaps::Tilemap>(*scene.world,
                                        upper) = {.map = test::idOf(47), .tint = {1, 1, 1, 1}, .layer = 5};
                *get<scenes::Transform2D>(*scene.world, upper) = {{0, 0}, 0, {1, 1}, 0};
                pixels = renderSettled(scene, surface);
                CHECK(at(pixels, 32, 31) == std::array<uint8_t, 4>{200, 10, 20, 255});
                CHECK(at(pixels, 32, 30) == std::array<uint8_t, 4>{200, 10, 20, 255});
                CHECK(at(pixels, 34, 30) == std::array<uint8_t, 4>{255, 0, 255, 255});
                CHECK(at(pixels, 35, 30) == std::array<uint8_t, 4>{0, 255, 255, 255});

                // A layer the map hasn't draws nothing.
                get<tilemaps::Tilemap>(*scene.world, upper)->layer = 9;
                pixels = renderSettled(scene, surface);
                CHECK(at(pixels, 34, 30)[0] == 0);
            }
            render::destroySurface(surface);
            render::shutdown();
        }
        assets::setAssetReader(0);
        platform::shutdown();
    }

    // 2D lights (ADR 0113): a gray sprite filling the view, lit.
    TEST_CASE("2D lights multiply lit sprites by ambient and point and spot light up to twice on every backend")
    {
        scenes::registerTransforms();
        render::registerCamera();
        render2d::registerSprite();
        library[49] = spriteTexture(1, 1, {120, 120, 120, 255}, 0.125f); // one texel, 8 m square
        assets::setAssetReader(reinterpret_cast<uint64_t>(&readTestAsset));
        REQUIRE(platform::initialize());
        for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
        {
            if (!slag::isBackendAvailable(backend) || !render::initialize(backend))
            {
                continue;
            }
            CAPTURE(static_cast<int>(backend));
            Result<render::SurfaceHandle> created = render::createOffscreenSurface(width, height);
            REQUIRE(created);
            const render::SurfaceHandle surface = created.value();
            {
                Scene scene;
                camera(scene);
                const Entity gray = sprite(scene, showing(49), {-4, -4});
                std::vector<uint8_t> pixels = renderSettled(scene, surface);
                CHECK(at(pixels, 10, 10) == std::array<uint8_t, 4>{120, 120, 120, 255}); // no lights: as drawn

                // A dim ambient darkens everything lit, each channel by its own.
                const ComponentId ambientSet[] = {componentIdOf<render2d::AmbientLight2D>};
                const Entity ambient = createEntity(*scene.world, ambientSet);
                *get<render2d::AmbientLight2D>(*scene.world, ambient) = {{0.25f, 0.5f, 1}, 1};
                pixels = renderSettled(scene, surface);
                const std::array<uint8_t, 4> dim = at(pixels, 10, 10);
                CHECK((dim[0] < dim[1] && dim[1] < dim[2] && dim[2] == 120 && at(pixels, 50, 50) == dim));

                // A point light at the origin, 2 m: bright at the middle, the ambient past 2 m.
                const ComponentId pointSet[] = {componentIdOf<render2d::PointLight2D>,
                                                componentIdOf<scenes::Transform2D>,
                                                componentIdOf<scenes::WorldTransform>};
                const Entity point = createEntity(*scene.world, pointSet);
                *get<render2d::PointLight2D>(*scene.world, point) = {{1, 1, 1}, 1, 2, 0};
                *get<scenes::Transform2D>(*scene.world, point) = {{0, 0}, 0, {1, 1}, 0};
                pixels = renderSettled(scene, surface);
                const std::array<uint8_t, 4> middle = at(pixels, 32, 32), halfway = at(pixels, 32, 40);
                CHECK(middle[0] > halfway[0]);
                CHECK(halfway[0] > dim[0]);
                CHECK(at(pixels, 32, 52) == dim); // 2.5 m down: past its range
                CHECK(middle[2] > 120);           // blue: ambient 1 plus the light, brighter than drawn

                // Bands: flat rings, so two pixels a little apart in one ring match.
                get<render2d::PointLight2D>(*scene.world, point)->bands = 2;
                pixels = renderSettled(scene, surface);
                CHECK(at(pixels, 32, 33) == at(pixels, 33, 34));
                CHECK(at(pixels, 32, 33)[0] > at(pixels, 32, 44)[0]); // the inner ring over the outer

                // Up to twice: more intensity than that changes nothing.
                get<render2d::PointLight2D>(*scene.world, point)->bands = 0;
                get<render2d::PointLight2D>(*scene.world, point)->intensity = 10;
                pixels = renderSettled(scene, surface);
                const std::array<uint8_t, 4> capped = at(pixels, 32, 32);
                get<render2d::PointLight2D>(*scene.world, point)->intensity = 40;
                pixels = renderSettled(scene, surface);
                CHECK(at(pixels, 32, 32) == capped);
                CHECK(capped[0] > middle[0]);

                // An unlit sprite is as drawn, lights or not.
                get<Sprite>(*scene.world, gray)->unlit = true;
                pixels = renderSettled(scene, surface);
                CHECK(at(pixels, 32, 32) == std::array<uint8_t, 4>{120, 120, 120, 255});
                CHECK(at(pixels, 10, 10) == std::array<uint8_t, 4>{120, 120, 120, 255});
                get<Sprite>(*scene.world, gray)->unlit = false;

                // So is one in an Unlit sorting layer.
                render2d::setUnlitLayers(1u << 0);
                pixels = renderSettled(scene, surface);
                CHECK(at(pixels, 10, 10) == std::array<uint8_t, 4>{120, 120, 120, 255});
                render2d::setUnlitLayers(0);

                // A spot at (0, 2) shining down (its local -Y), a 60° cone:
                // below it lit, above it and off to the side not.
                destroyEntity(*scene.world, point);
                const ComponentId spotSet[] = {componentIdOf<render2d::SpotLight2D>, componentIdOf<scenes::Transform2D>,
                                               componentIdOf<scenes::WorldTransform>};
                const Entity spot = createEntity(*scene.world, spotSet);
                *get<render2d::SpotLight2D>(*scene.world, spot) = {{1, 1, 1}, 1, 3, 0.6f, 1.0472f, 0};
                *get<scenes::Transform2D>(*scene.world, spot) = {{0, 2}, 0, {1, 1}, 0};
                pixels = renderSettled(scene, surface);
                CHECK(at(pixels, 32, 24)[0] > dim[0]); // 1 m below it
                CHECK(at(pixels, 32, 8) == dim);       // 1 m above it
                CHECK(at(pixels, 44, 16) == dim);      // 1.5 m to its side, outside the cone
                // Turned half a turn, it shines up.
                get<scenes::Transform2D>(*scene.world, spot)->angle = 3.14159265f;
                pixels = renderSettled(scene, surface);
                CHECK(at(pixels, 32, 24) == dim);
                CHECK(at(pixels, 32, 8)[0] > dim[0]);
            }
            render::destroySurface(surface);
            render::shutdown();
        }
        assets::setAssetReader(0);
        platform::shutdown();
    }

    TEST_CASE("2D light through a pixel camera changes a virtual pixel at a time on every backend")
    {
        scenes::registerTransforms();
        render::registerCamera();
        render2d::registerSprite();
        library[50] = spriteTexture(1, 1, {120, 120, 120, 255}, 0.25f); // one texel, 4 m square
        assets::setAssetReader(reinterpret_cast<uint64_t>(&readTestAsset));
        REQUIRE(platform::initialize());
        for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
        {
            if (!slag::isBackendAvailable(backend) || !render::initialize(backend))
            {
                continue;
            }
            CAPTURE(static_cast<int>(backend));
            Result<render::SurfaceHandle> created = render::createOffscreenSurface(width, height);
            REQUIRE(created);
            const render::SurfaceHandle surface = created.value();
            {
                Scene scene;
                camera(scene);
                pixelCamera(scene, {0, 0}, render2d::PixelFit::Exact); // 16 virtual pixels over 64: 4 a pixel
                sprite(scene, showing(50), {-2, -2});
                const ComponentId pointSet[] = {componentIdOf<render2d::PointLight2D>,
                                                componentIdOf<scenes::Transform2D>,
                                                componentIdOf<scenes::WorldTransform>};
                const Entity point = createEntity(*scene.world, pointSet);
                *get<render2d::PointLight2D>(*scene.world, point) = {{1, 1, 1}, 1, 1.5f, 0};
                *get<scenes::Transform2D>(*scene.world, point) = {{0.3f, 0.1f}, 0, {1, 1}, 0};
                const ComponentId ambientSet[] = {componentIdOf<render2d::AmbientLight2D>};
                *get<render2d::AmbientLight2D>(*scene.world,
                                               createEntity(*scene.world, ambientSet)) = {{0.3f, 0.3f, 0.3f}, 1};
                std::vector<uint8_t> pixels = renderSettled(scene, surface);
                CHECK(blocky(pixels, width, 0, 0, width, height, 4)); // the light too, a virtual pixel at a time
                CHECK(at(pixels, 33, 33)[0] > at(pixels, 4, 4)[0]);
            }
            render::destroySurface(surface);
            render::shutdown();
        }
        assets::setAssetReader(0);
        platform::shutdown();
    }

    TEST_CASE("Sprites sort by layer then order in layer then height where the layer y-sorts on every backend")
    {
        scenes::registerTransforms();
        render::registerCamera();
        render2d::registerSprite();
        library[43] = spriteTexture(1, 1, {255, 0, 0, 255}, 1); // a 1 m red square
        library[44] = spriteTexture(1, 1, {0, 0, 255, 255}, 1); // and a blue one
        assets::setAssetReader(reinterpret_cast<uint64_t>(&readTestAsset));
        REQUIRE(platform::initialize());
        for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
        {
            if (!slag::isBackendAvailable(backend) || !render::initialize(backend))
            {
                continue;
            }
            CAPTURE(static_cast<int>(backend));
            Result<render::SurfaceHandle> created = render::createOffscreenSurface(width, height);
            REQUIRE(created);
            const render::SurfaceHandle surface = created.value();
            {
                Scene scene;
                camera(scene);
                // Overlapping where both show: from (0.5, 0.5) m to (1, 1) m, around column 38, row 26.
                Sprite red = showing(43);
                Sprite blue = showing(44);
                red.sortingLayer = 1; // a later layer, made first
                const Entity redEntity = sprite(scene, red, {0, 0});
                const Entity blueEntity = sprite(scene, blue, {0.5f, 0.5f});
                auto overlap = [&] {
                    return at(renderSettled(scene, surface), 38, 26);
                };
                CHECK(overlap()[0] == 255); // red's layer draws later

                // One layer: order in layer decides.
                get<Sprite>(*scene.world, redEntity)->sortingLayer = 0;
                get<Sprite>(*scene.world, blueEntity)->orderInLayer = 1;
                CHECK(overlap()[2] == 255);
                get<Sprite>(*scene.world, redEntity)->orderInLayer = 2;
                CHECK(overlap()[0] == 255);

                // Equal orders in a layer that y-sorts: the lower one (red, at 0 m) draws on top.
                get<Sprite>(*scene.world, redEntity)->orderInLayer = 0;
                get<Sprite>(*scene.world, blueEntity)->orderInLayer = 0;
                render2d::setYSortLayers(1);
                CHECK(overlap()[0] == 255);
                // Moved below red, blue is now in front.
                get<scenes::Transform2D>(*scene.world, blueEntity)->position = {0.5f, -0.5f};
                const std::vector<uint8_t> lower = renderSettled(scene, surface);
                CHECK(at(lower, 38, 34)[2] == 255); // the overlap, now from 0 to 0.5 m
                render2d::setYSortLayers(0);
            }
            render::destroySurface(surface);
            render::shutdown();
        }
        assets::setAssetReader(0);
        platform::shutdown();
    }

    TEST_CASE("A sprite's tint multiplies its colors and its alpha blends it on every backend")
    {
        scenes::registerTransforms();
        render::registerCamera();
        render2d::registerSprite();
        library[45] = spriteTexture(1, 1, {255, 255, 255, 255}, 1);
        assets::setAssetReader(reinterpret_cast<uint64_t>(&readTestAsset));
        REQUIRE(platform::initialize());
        for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
        {
            if (!slag::isBackendAvailable(backend) || !render::initialize(backend))
            {
                continue;
            }
            CAPTURE(static_cast<int>(backend));
            Result<render::SurfaceHandle> created = render::createOffscreenSurface(width, height);
            REQUIRE(created);
            const render::SurfaceHandle surface = created.value();
            {
                Scene scene;
                camera(scene);
                Sprite tinted = showing(45);
                tinted.tint = {1, 0, 0, 1};
                const Entity entity = sprite(scene, tinted, {0, 0});
                CHECK(at(renderSettled(scene, surface), 36, 28) == std::array<uint8_t, 4>{255, 0, 0, 255});
                // Half transparent over black: half the red in linear light, sRGB-encoded.
                get<Sprite>(*scene.world, entity)->tint = {1, 0, 0, 0.5f};
                const uint8_t red = at(renderSettled(scene, surface), 36, 28)[0];
                CHECK(red > 180);
                CHECK(red < 200);
            }
            render::destroySurface(surface);
            render::shutdown();
        }
        assets::setAssetReader(0);
        platform::shutdown();
    }

    TEST_CASE("Sprite materials draw with their data offsets blend modes and own light on every backend")
    {
        tilemaps::startDrawing();
        scenes::registerTransforms();
        render::registerCamera();
        render2d::registerSprite();
        library[60] = spriteTexture(1, 1, {255, 255, 255, 255}, 1); // white, 1 m
        library[61] = spriteTexture(1, 1, {255, 0, 0, 255}, 1);     // red, 1 m
        const std::vector<uint8_t> shader = test::readFile(CRUCIBLE_SHADER_DIR "/TestSpriteMaterials.crshader");
        const test::TypeLayout paint = test::typeNamed(shader, "Paint");
        const test::TypeLayout shift = test::typeNamed(shader, "Shift");
        const test::TypeLayout glow = test::typeNamed(shader, "Glow");
        library[62] = shader;
        using assets::SpriteBlendMode;
        library[63] = test::materialFile(test::idOf(62), paint.index, paint.defaults);
        library[64] = test::materialFile(test::idOf(62), paint.index, paint.defaults, assets::AlphaMode::Opaque, false,
                                         {}, SpriteBlendMode::Additive);
        library[65] = test::materialFile(test::idOf(62), paint.index, paint.defaults, assets::AlphaMode::Opaque, false,
                                         {}, SpriteBlendMode::Multiply);
        library[66] = test::materialFile(test::idOf(62), shift.index, shift.defaults);
        library[67] = test::materialFile(test::idOf(62), glow.index, glow.defaults);
        // A tilemap layer of one cell: tile 0, red then green.
        library[41] = spriteTexture(4, 2, grid, 8);
        library[68] = tilemapFile({test::idOf(41)}, {{0, 0, 1, 0, 0, 0}}, {{0, 0, 0, 0, 0, 0}});
        assets::setAssetReader(reinterpret_cast<uint64_t>(&readTestAsset));
        REQUIRE(platform::initialize());
        for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
        {
            if (!slag::isBackendAvailable(backend) || !render::initialize(backend))
            {
                continue;
            }
            CAPTURE(static_cast<int>(backend));
            Result<render::SurfaceHandle> created = render::createOffscreenSurface(width, height);
            REQUIRE(created);
            const render::SurfaceHandle surface = created.value();
            {
                Scene scene;
                camera(scene);
                auto with = [](uint8_t texture, uint8_t material, Vector4 data = {}, int32_t order = 0) {
                    Sprite value = showing(texture);
                    value.material = test::idOf(material);
                    value.materialData = data;
                    value.orderInLayer = order;
                    return value;
                };
                // One material, two sprites' data: full green, then half
                // (in linear light, sRGB-encoded), in one draw.
                sprite(scene, with(60, 63, {1, 0, 0, 0}), {-4, 0});
                sprite(scene, with(60, 63, {0.5f, 0, 0, 0}), {-2, 0});
                // Moved a meter right by offset(): 8 pixels.
                sprite(scene, with(60, 66), {0, -4});
                // Additive green over red: yellow. Multiply green over white: green.
                sprite(scene, showing(61), {2, 0});
                sprite(scene, with(60, 64, {1, 0, 0, 0}, 1), {2, 0});
                sprite(scene, showing(60), {2, -2});
                sprite(scene, with(60, 65, {1, 0, 0, 0}, 1), {2, -2});
                // The layer painted green: each tile's own texels, times green.
                const ComponentId mapSet[] = {componentIdOf<tilemaps::Tilemap>, componentIdOf<scenes::Transform2D>,
                                              componentIdOf<scenes::WorldTransform>};
                const Entity map = createEntity(*scene.world, mapSet);
                *get<tilemaps::Tilemap>(*scene.world, map) = {.map = test::idOf(68),
                                                              .tint = {1, 1, 1, 1},
                                                              .material = test::idOf(63),
                                                              .materialData = {1, 0, 0, 0}};
                *get<scenes::Transform2D>(*scene.world, map) = {{0, 0}, 0, {1, 1}, 0};
                std::vector<uint8_t> pixels = renderSettled(scene, surface);
                CHECK(at(pixels, 33, 31) == std::array<uint8_t, 4>{0, 190, 0, 255});
                CHECK(at(pixels, 32, 31) == std::array<uint8_t, 4>{0, 10, 0, 255});
                CHECK(at(pixels, 4, 28) == std::array<uint8_t, 4>{0, 255, 0, 255});
                const std::array<uint8_t, 4> half = at(pixels, 20, 28);
                CHECK((half[0] == 0 && half[1] > 180 && half[1] < 200));
                CHECK(at(pixels, 44, 60) == std::array<uint8_t, 4>{255, 255, 255, 255});
                CHECK(at(pixels, 36, 60) != std::array<uint8_t, 4>{255, 255, 255, 255});
                CHECK(at(pixels, 52, 28) == std::array<uint8_t, 4>{255, 255, 0, 255});
                CHECK(at(pixels, 52, 44) == std::array<uint8_t, 4>{0, 255, 0, 255});

                // Under a dim ambient: the engine's look darkens, a material
                // taking the light itself doesn't.
                sprite(scene, showing(60), {-4, -2});
                sprite(scene, with(60, 67), {-2, -2});
                const ComponentId ambientSet[] = {componentIdOf<render2d::AmbientLight2D>};
                *get<render2d::AmbientLight2D>(*scene.world,
                                               createEntity(*scene.world, ambientSet)) = {{0.25f, 0.25f, 0.25f}, 1};
                pixels = renderSettled(scene, surface);
                CHECK(at(pixels, 4, 44)[0] < 200);
                CHECK(at(pixels, 20, 44) == std::array<uint8_t, 4>{255, 255, 255, 255});
            }
            render::destroySurface(surface);
            render::shutdown();
        }
        assets::setAssetReader(0);
        library.clear();
        platform::shutdown();
    }

    TEST_CASE("The SpriteEffects plugin's flash outline and dissolve draw as they should on every backend")
    {
        scenes::registerTransforms();
        render::registerCamera();
        render2d::registerSprite();
        // 4x4 texels at 4 a meter: a red 2x2 middle in a clear border.
        std::vector<uint8_t> picture(4 * 4 * 4, 0);
        for (uint32_t y = 1; y < 3; ++y)
        {
            for (uint32_t x = 1; x < 3; ++x)
            {
                const size_t i = (size_t{y} * 4 + x) * 4;
                picture[i] = 255;
                picture[i + 3] = 255;
            }
        }
        library[70] = spriteTexture(4, 4, picture, 4);
        const std::vector<uint8_t> shader = test::readFile(CRUCIBLE_SHADER_DIR "/SpriteEffects.crshader");
        const test::TypeLayout flash = test::typeNamed(shader, "SpriteFlash");
        const test::TypeLayout outline = test::typeNamed(shader, "SpriteOutline");
        const test::TypeLayout dissolve = test::typeNamed(shader, "SpriteDissolve");
        library[71] = shader;
        library[72] = test::materialFile(test::idOf(71), flash.index, flash.defaults);
        library[73] = test::materialFile(test::idOf(71), outline.index, outline.defaults);
        library[74] = test::materialFile(test::idOf(71), dissolve.index, dissolve.defaults);
        assets::setAssetReader(reinterpret_cast<uint64_t>(&readTestAsset));
        REQUIRE(platform::initialize());
        for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
        {
            if (!slag::isBackendAvailable(backend) || !render::initialize(backend))
            {
                continue;
            }
            CAPTURE(static_cast<int>(backend));
            Result<render::SurfaceHandle> created = render::createOffscreenSurface(width, height);
            REQUIRE(created);
            const render::SurfaceHandle surface = created.value();
            {
                Scene scene;
                camera(scene);
                auto with = [](uint8_t material, float amount) {
                    Sprite value = showing(70);
                    value.material = test::idOf(material);
                    value.materialData = {amount, 0, 0, 0};
                    return value;
                };
                // Each 1 m square is 8x8 pixels, a texel 2x2: the middle
                // from 2 to 6, the border around it.
                sprite(scene, with(72, 0), {-4, 0}); // no flash: red
                sprite(scene, with(72, 1), {-2, 0}); // a full flash: white
                sprite(scene, with(73, 0), {0, 0});  // outlined in white
                sprite(scene, with(74, 0), {2, 0});  // not dissolved: red
                sprite(scene, with(74, 1), {2, -2}); // all gone
                const std::vector<uint8_t> pixels = renderSettled(scene, surface);
                CHECK(at(pixels, 4, 28) == std::array<uint8_t, 4>{255, 0, 0, 255});
                CHECK(at(pixels, 20, 28) == std::array<uint8_t, 4>{255, 255, 255, 255});
                CHECK(at(pixels, 36, 28) == std::array<uint8_t, 4>{255, 0, 0, 255});
                CHECK(at(pixels, 33, 28) == std::array<uint8_t, 4>{255, 255, 255, 255}); // beside the middle
                CHECK(at(pixels, 33, 25) != std::array<uint8_t, 4>{255, 255, 255, 255}); // a corner: past its reach
                CHECK(at(pixels, 52, 28) == std::array<uint8_t, 4>{255, 0, 0, 255});
                CHECK(at(pixels, 52, 44) != std::array<uint8_t, 4>{255, 0, 0, 255});
            }
            render::destroySurface(surface);
            render::shutdown();
        }
        assets::setAssetReader(0);
        library.clear();
        platform::shutdown();
    }

    TEST_CASE("The editor picks a sprite where it shows over the meshes behind it on every backend")
    {
        scenes::registerTransforms();
        scenes::registerMeshInstance();
        render::registerCamera();
        render::registerLights();
        render2d::registerSprite();
        library[46] = spriteTexture(4, 2, grid, 8);
        library[47] = test::quadModel({.baseColor = {0, 1, 0, 1}});
        assets::setAssetReader(reinterpret_cast<uint64_t>(&readTestAsset));
        REQUIRE(platform::initialize());
        for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
        {
            if (!slag::isBackendAvailable(backend) || !render::initialize(backend))
            {
                continue;
            }
            CAPTURE(static_cast<int>(backend));
            REQUIRE(render::addEditorSteps(0));
            Result<render::SurfaceHandle> created = render::createOffscreenSurface(width, height);
            REQUIRE(created);
            const render::SurfaceHandle surface = created.value();
            {
                Scene scene;
                scene.defaultLighting();
                camera(scene);
                const Entity behind = scene.quad(test::idOf(47), {0.25f, 0.125f, 1}, 2);
                const Entity front = sprite(scene, showing(46), {0, 0});
                auto pickAt = [&](uint32_t x, uint32_t y) {
                    const uint64_t asked = render::framesSubmitted(surface) + 1;
                    render::requestPick(surface, x, y);
                    for (int frame = 0; frame < 8; ++frame)
                    {
                        scene.render(surface);
                        if (render::pickResult(surface).frame >= asked)
                        {
                            break;
                        }
                    }
                    return render::pickResult(surface);
                };
                CHECK(pickAt(32, 30).entity == front);
                // Its clear texel shows the quad behind, and so picks it.
                CHECK(pickAt(35, 31).entity == behind);
            }
            render::destroySurface(surface);
            for (const char* step : {"Grid", "Pick", "Overdraw", "SelectionOutline"})
            {
                REQUIRE(render::removeStep(0, step));
            }
            render::shutdown();
        }
        assets::setAssetReader(0);
        platform::shutdown();
    }
}

TEST_SUITE("gpu")
{
    TEST_CASE("A pixel camera draws sprites on its grid scaled up by whole pixels on every backend")
    {
        scenes::registerTransforms();
        render::registerCamera();
        render2d::registerSprite();
        library[48] = spriteTexture(4, 2, grid, 4); // four texels a meter: a texel a virtual pixel
        assets::setAssetReader(reinterpret_cast<uint64_t>(&readTestAsset));
        REQUIRE(platform::initialize());
        for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
        {
            if (!slag::isBackendAvailable(backend) || !render::initialize(backend))
            {
                continue;
            }
            CAPTURE(static_cast<int>(backend));
            Result<render::SurfaceHandle> created = render::createOffscreenSurface(width, height);
            REQUIRE(created);
            const render::SurfaceHandle surface = created.value();
            {
                Scene scene;
                pixelCamera(scene, {0, 0}, render2d::PixelFit::Exact);
                // 16 virtual pixels on 64: four window pixels each. The origin is
                // virtual (8, 8) from the top-left, window (32, 32); the sprite's
                // top row is virtual row 6, window rows 24 to 27.
                const Entity entity = sprite(scene, showing(48), {0, 0});
                std::vector<uint8_t> pixels = renderSettled(scene, surface);
                for (uint32_t y = 24; y < 28; ++y)
                {
                    for (uint32_t x = 32; x < 36; ++x)
                    {
                        CHECK(at(pixels, x, y) == std::array<uint8_t, 4>{200, 10, 20, 255});
                    }
                }
                CHECK(at(pixels, 36, 24) == std::array<uint8_t, 4>{30, 190, 40, 255});
                CHECK(at(pixels, 33, 29) == std::array<uint8_t, 4>{210, 220, 0, 255}); // the second row
                CHECK(at(pixels, 31, 24)[0] == 0);
                CHECK(blocky(pixels, width, 32, 24, 48, 32, 4));

                // Between pixels, it snaps to the grid: the same image.
                get<scenes::Transform2D>(*scene.world, entity)->position = {0.1f, 0.05f};
                CHECK(renderSettled(scene, surface) == pixels);

                // Turned, it stays as coarse as the art: every 4x4 block one color.
                get<scenes::Transform2D>(*scene.world, entity)->angle = 0.6f;
                const std::vector<uint8_t> turned = renderSettled(scene, surface);
                CHECK(turned != pixels);
                CHECK(blocky(turned, width, 0, 0, width, height, 4));
            }
            render::destroySurface(surface);
            render::shutdown();
        }
        assets::setAssetReader(0);
        platform::shutdown();
    }

    TEST_CASE("A pixel camera fits other window sizes exactly with bars or sharply on every backend")
    {
        scenes::registerTransforms();
        render::registerCamera();
        render2d::registerSprite();
        library[49] = spriteTexture(4, 2, grid, 4);
        assets::setAssetReader(reinterpret_cast<uint64_t>(&readTestAsset));
        REQUIRE(platform::initialize());
        for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
        {
            if (!slag::isBackendAvailable(backend) || !render::initialize(backend))
            {
                continue;
            }
            CAPTURE(static_cast<int>(backend));
            // 72x68 holds 16x16 4.25 times: Exact scales by 4 with bars (4 and
            // 2 pixels), Sharp by 4.25.
            constexpr uint32_t w = 72, h = 68;
            Result<render::SurfaceHandle> created = render::createOffscreenSurface(w, h);
            REQUIRE(created);
            const render::SurfaceHandle surface = created.value();
            {
                Scene scene;
                library[50] = spriteTexture(1, 1, {40, 60, 200, 255}, 0.25f); // 4 m: the whole view
                Sprite backdrop = showing(50);
                backdrop.pivot = {0.5f, 0.5f};
                sprite(scene, backdrop, {0, 0});
                Sprite art = showing(49);
                art.orderInLayer = 1;
                sprite(scene, art, {0, 0});
                const Entity camera = pixelCamera(scene, {0, 0}, render2d::PixelFit::Exact);
                auto settled = [&] {
                    for (int frame = 0; frame < 4; ++frame)
                    {
                        scene.render(surface);
                    }
                    return readPixels(surface, w, h);
                };
                std::vector<uint8_t> pixels = settled();
                CHECK(pixelAt(pixels, w, 1, 30) == std::array<uint8_t, 4>{0, 0, 0, 255}); // the bar
                CHECK(pixelAt(pixels, w, 4, 30) == std::array<uint8_t, 4>{40, 60, 200, 255});
                CHECK(pixelAt(pixels, w, 30, 0) == std::array<uint8_t, 4>{0, 0, 0, 255});
                // The art's red texel: virtual (8, 6), window (36 to 39, 26 to 29).
                CHECK(pixelAt(pixels, w, 36, 26) == std::array<uint8_t, 4>{200, 10, 20, 255});
                CHECK(pixelAt(pixels, w, 39, 29) == std::array<uint8_t, 4>{200, 10, 20, 255});
                CHECK(blocky(pixels, w, 4, 2, 68, 66, 4));

                // Sharp: the whole height, 4.25 pixels a virtual pixel from x = 2.
                get<render2d::PixelCamera>(*scene.world, camera)->fit = render2d::PixelFit::Sharp;
                pixels = settled();
                CHECK(pixelAt(pixels, w, 2, 0) == std::array<uint8_t, 4>{40, 60, 200, 255});
                CHECK(pixelAt(pixels, w, 69, 67) == std::array<uint8_t, 4>{40, 60, 200, 255});
                // The red texel spans window x 36 to 40.25: its middle exactly red,
                // and the pixel across its right edge part red, part green.
                CHECK(pixelAt(pixels, w, 37, 28) == std::array<uint8_t, 4>{200, 10, 20, 255});
                const std::array<uint8_t, 4> edge = pixelAt(pixels, w, 40, 28);
                CHECK(edge[0] > 30);
                CHECK(edge[0] < 200);
                CHECK(edge[1] > 10);
                CHECK(edge[1] < 190);
            }
            render::destroySurface(surface);
            render::shutdown();
        }
        assets::setAssetReader(0);
        platform::shutdown();
    }

    TEST_CASE("Sprites in layers behind the 3D show only where the 3D drew nothing on every backend")
    {
        scenes::registerTransforms();
        scenes::registerMeshInstance();
        render::registerCamera();
        render::registerLights();
        render2d::registerSprite();
        library[51] = spriteTexture(1, 1, {40, 60, 200, 255}, 0.25f); // 4 m blue
        library[52] = spriteTexture(1, 1, {200, 10, 20, 255}, 4);     // a quarter-meter red
        library[53] = test::quadModel({.baseColor = {0, 1, 0, 1}});
        assets::setAssetReader(reinterpret_cast<uint64_t>(&readTestAsset));
        REQUIRE(platform::initialize());
        for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
        {
            if (!slag::isBackendAvailable(backend) || !render::initialize(backend))
            {
                continue;
            }
            CAPTURE(static_cast<int>(backend));
            Result<render::SurfaceHandle> created = render::createOffscreenSurface(width, height);
            REQUIRE(created);
            const render::SurfaceHandle surface = created.value();
            {
                Scene scene;
                scene.defaultLighting();
                camera(scene); // the 3D's: 8 m tall over the 64 pixels
                // A green quad 2 m wide on the left: x -4 to -2 m, window columns 0 to 15.
                scene.quad(test::idOf(53), {-3, 0, 0}, 2);
                pixelCamera(scene, {0, 0}, render2d::PixelFit::Exact);
                Sprite backdrop = showing(51); // behind the 3D, layer 0
                backdrop.pivot = {0.5f, 0.5f};
                sprite(scene, backdrop, {0, 0});
                Sprite front = showing(52); // in front, layer 1, over the quad
                front.sortingLayer = 1;
                sprite(scene, front, {-1.5f, 0});
                render2d::setBehind3DLayers(1);
                const std::vector<uint8_t> pixels = renderSettled(scene, surface);
                render2d::setBehind3DLayers(0);
                const std::array<uint8_t, 4> quad = at(pixels, 8, 32);
                CHECK(quad[1] > 100); // the lit quad's green
                CHECK(quad[2] < 60);
                CHECK(at(pixels, 40, 32) ==
                      std::array<uint8_t, 4>{40, 60, 200, 255});                      // the backdrop where the 3D isn't
                CHECK(at(pixels, 9, 31) == std::array<uint8_t, 4>{200, 10, 20, 255}); // the front sprite over the quad
            }
            render::destroySurface(surface);
            render::shutdown();
        }
        assets::setAssetReader(0);
        platform::shutdown();
    }

    TEST_CASE("A surface with its own camera draws sprites directly whatever pixel camera there is on every backend")
    {
        scenes::registerTransforms();
        render::registerCamera();
        render2d::registerSprite();
        library[54] = spriteTexture(4, 2, grid, 8);
        assets::setAssetReader(reinterpret_cast<uint64_t>(&readTestAsset));
        REQUIRE(platform::initialize());
        for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
        {
            if (!slag::isBackendAvailable(backend) || !render::initialize(backend))
            {
                continue;
            }
            CAPTURE(static_cast<int>(backend));
            Result<render::SurfaceHandle> created = render::createOffscreenSurface(width, height);
            REQUIRE(created);
            const render::SurfaceHandle surface = created.value();
            {
                Scene scene;
                pixelCamera(scene, {0, 0}, render2d::PixelFit::Exact);
                sprite(scene, showing(54), {0, 0});
                // The editor's scene view: its own camera, 8 m over 64 pixels.
                REQUIRE(render::setSurfaceCamera(surface, {0, 0, -10}, {0, 0, 0, 1},
                                                 {.projection = render::CameraProjection::Orthographic,
                                                  .orthographicHeight = 8,
                                                  .nearPlane = 0.1f,
                                                  .farPlane = 100}));
                const std::vector<uint8_t> pixels = renderSettled(scene, surface);
                CHECK(at(pixels, 32, 30) == std::array<uint8_t, 4>{200, 10, 20, 255}); // a texel a pixel, as in step 1
                CHECK(at(pixels, 33, 30) == std::array<uint8_t, 4>{30, 190, 40, 255});
                render::clearSurfaceCamera(surface);
            }
            render::destroySurface(surface);
            render::shutdown();
        }
        assets::setAssetReader(0);
        platform::shutdown();
    }
}

TEST_CASE("The Sprites step is named and drawn after Tonemap")
{
    CHECK(std::string_view(render::steps::sprites) == "Sprites");
}
