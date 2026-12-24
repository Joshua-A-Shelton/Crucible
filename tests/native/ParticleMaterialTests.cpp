// The Particles plugin's materials (ADR 0185), ParticleUnlit and
// ParticleToon, on one quad: a dot without a texture, a flipbook blended or
// not, how it fades, and how each is lit.

#include "TestModels.h"

#include <crucible/Camera.h>
#include <crucible/Ecs.h>
#include <crucible/ParticleBatches.h>
#include <crucible/Platform.h>
#include <crucible/Render.h>
#include <crucible/Transform.h>

#include <doctest/doctest.h>
#include <slag/Slag.h>

#include <cmath>
#include <cstring>
#include <optional>
#include <string>
#include <vector>

using namespace crucible;
using render::ParticleFacing;

namespace {

constexpr uint32_t width = 240, height = 160;
const assets::AssetId shaderId = test::idOf(61), materialId = test::idOf(62), textureId = test::idOf(63);

struct Puff
{
    Vector4 color{0.4f, 0.4f, 0.4f, 1}; // the material's
    std::vector<uint8_t> texture;       // a row of texels, a frame each; none for the dot
    float brightness = 1, additive = 0;
    float rounding = 0, translucency = 0;
    uint32_t smoothFrames = 0;
    float dissolve = 0, softDistance = 0, nearDistance = 0;

    render::ParticleQuadDesc quad{.size = {2, 2}};
    ParticleFacing facing = ParticleFacing::Camera;
    std::optional<Vector3> towardSun;
    bool twice = false;        // another behind it, its center above this one's
    std::optional<float> wall; // meters behind it
};

const std::vector<uint8_t> white{255, 255, 255, 255};

// What it looks like from 4 m in front, over black: linear brightness, by
// place across the quad, -1 to 1, up and to the right.
struct Seen
{
    std::vector<uint8_t> pixels;

    Vector3 at(float x, float y) const
    {
        const float meter = static_cast<float>(height) / (2 * 4 * std::tan(0.3f));
        const auto px = static_cast<uint32_t>(static_cast<float>(width) / 2 + x * meter);
        const auto py = static_cast<uint32_t>(static_cast<float>(height) / 2 - y * meter);
        const uint8_t* bgra = &pixels[(static_cast<size_t>(py) * width + px) * 4];
        auto linear = [](uint8_t byte) {
            const float c = static_cast<float>(byte) / 255.0f;
            return c <= 0.04045f ? c / 12.92f : std::pow((c + 0.055f) / 1.055f, 2.4f);
        };
        return {linear(bgra[2]), linear(bgra[1]), linear(bgra[0])};
    }
};

Seen see(render::SurfaceHandle surface, const std::string& type, const Puff& puff)
{
    const test::TypeLayout layout = test::typeNamed(test::library[61], type);
    std::vector<uint8_t> values = layout.defaults;
    auto set = [&](const char* name, const auto& value) {
        std::memcpy(values.data() + layout.offsetOf(name), &value, sizeof(value));
    };
    set("color", puff.color);
    set("smoothFrames", puff.smoothFrames);
    set("dissolve", puff.dissolve);
    set("softDistance", puff.softDistance);
    set("nearDistance", puff.nearDistance);
    if (type == "ParticleUnlit")
    {
        set("brightness", puff.brightness);
        set("additive", puff.additive);
    }
    else
    {
        set("rounding", puff.rounding);
        set("translucency", puff.translucency);
    }
    std::vector<assets::MaterialTexture> textures;
    if (!puff.texture.empty())
    {
        test::library[63] = test::rowTexture(puff.texture);
        assets::MaterialTexture texture{};
        texture.offset = layout.offsetOf("baseColor");
        std::memcpy(texture.texture, textureId.bytes, sizeof(texture.texture));
        textures.push_back(texture);
    }
    test::library[62] = test::materialFile(shaderId, layout.index, values, assets::AlphaMode::Blend, true, textures);
    test::library[64] = test::quadModel({.baseColor = {0, 0, 0, 1}});

    Result<render::MaterialHandle> material = render::acquireMaterial(materialId);
    REQUIRE(material);
    const render::Camera camera{
        .projection = render::CameraProjection::Perspective, .fieldOfViewY = 0.6f, .nearPlane = 0.1f};
    REQUIRE(render::setSurfaceCamera(surface, {0, 0, -4}, {0, 0, 0, 1}, camera));

    std::vector<render::ParticleQuad> quads;
    if (puff.twice)
    {
        render::ParticleQuadDesc behind = puff.quad;
        behind.position = {0, 1, 0.5f};
        quads.push_back(render::particleQuad(behind));
    }
    quads.push_back(render::particleQuad(puff.quad));
    render::ParticleBatch batch{};
    batch.material = material.value();
    batch.quads = quads;
    batch.facing = puff.facing;
    batch.boundsMin = {-9, -9, -9};
    batch.boundsMax = {9, 9, 9};
    batch.columns = static_cast<uint32_t>(std::max<size_t>(puff.texture.size() / 4, 1));
    const render::ParticleBatchSource source{
        .gather = [](render::ParticleBatchGather& gather,
                     void* user) { render::addParticleBatch(gather, *static_cast<render::ParticleBatch*>(user)); },
        .release = nullptr,
        .user = &batch};
    render::addParticleBatchSource(source);
    Seen seen;
    {
        test::Scene scene;
        scene.ambient({0.1f, 0.1f, 0.1f}, {0.1f, 0.1f, 0.1f});
        if (puff.towardSun)
        {
            scene.sun(*puff.towardSun, {0.8f, 0.8f, 0.8f}, 1);
        }
        if (puff.wall)
        {
            scene.quad(test::idOf(64), {0, 0, *puff.wall}, 20);
        }
        for (int i = 0; i < 3; ++i)
        {
            scene.render(surface);
        }
        CHECK(render::drawStats().particles == quads.size());
        seen.pixels = test::readPixels(surface, width, height);
    }
    render::removeParticleBatchSource(source);
    render::releaseMaterial(material.value());
    render::stopDrawing(); // the material and texture change with the next
    return seen;
}

} // namespace

TEST_SUITE("gpu")
{
    TEST_CASE("Particle materials fade and shade a quad on every backend")
    {
        scenes::registerTransforms();
        scenes::registerMeshInstance();
        render::registerCamera();
        render::registerLights();
        test::library[61] = test::readFile(CRUCIBLE_SHADER_DIR "/Particles.crshader");
        assets::setAssetReader(reinterpret_cast<uint64_t>(&test::readTestAsset));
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
            const Vector3 front{0, 0, -1};
            for (const char* type : {"ParticleUnlit", "ParticleToon"})
            {
                CAPTURE(type);
                auto middle = [&](const Puff& puff) {
                    return see(surface, type, puff).at(0, 0).x;
                };

                // Without a texture it's a dot, soft toward its rim; with one, all of the square.
                const Seen dot = see(surface, type, {.towardSun = front});
                const float whole = dot.at(0, 0).x;
                CHECK(whole > 0.15f);
                CHECK(dot.at(0.6f, 0).x < whole * 0.6f);
                CHECK(dot.at(0.6f, 0).x > 0.01f);
                CHECK(dot.at(0.85f, 0.85f).x < 0.001f);
                const Seen square = see(surface, type, {.texture = white, .towardSun = front});
                CHECK(square.at(0.85f, 0.85f).x == doctest::Approx(whole).epsilon(0.05));

                // Halfway from a red frame to a blue one.
                Puff flipbook{.texture = {255, 0, 0, 255, 0, 0, 255, 255}, .towardSun = front};
                flipbook.quad.frame = 0.5f;
                const Vector3 stepped = see(surface, type, flipbook).at(0, 0);
                CHECK(stepped.x > 0.1f);
                CHECK(stepped.z < 0.03f);
                flipbook.smoothFrames = 1;
                const Vector3 blended = see(surface, type, flipbook).at(0, 0);
                CHECK(blended.x == doctest::Approx(blended.z).epsilon(0.05));
                CHECK(blended.x < stepped.x * 0.7f);

                // At half its opacity, see-through all over; dissolving, whole where it's dense and gone where
                // it's thin.
                auto fading = [&](uint8_t shape, float dissolve) {
                    Puff puff{.texture = {255, 255, 255, shape}, .dissolve = dissolve, .towardSun = front};
                    puff.quad.color = {1, 1, 1, 0.5f};
                    return middle(puff);
                };
                CHECK(fading(255, 0) < whole * 0.6f);
                CHECK(fading(255, 0) > whole * 0.3f);
                CHECK(fading(255, 1) == doctest::Approx(whole).epsilon(0.05));
                CHECK(fading(120, 0) > 0.03f);
                CHECK(fading(120, 1) < 0.001f);

                // 4 m from the camera; and half a meter in front of a wall.
                CHECK(middle({.texture = white, .nearDistance = 3.9f, .towardSun = front}) ==
                      doctest::Approx(whole).epsilon(0.05));
                const float nearing = middle({.texture = white, .nearDistance = 8, .towardSun = front});
                CHECK(nearing > whole * 0.3f);
                CHECK(nearing < whole * 0.65f);
                const float touching = middle({.texture = white, .softDistance = 1, .towardSun = front, .wall = 0.5f});
                CHECK(touching > whole * 0.3f);
                CHECK(touching < whole * 0.65f);
                CHECK(middle({.texture = white, .towardSun = front, .wall = 0.5f}) ==
                      doctest::Approx(whole).epsilon(0.05));
            }

            // Unlit: the same in the dark, brighter by its brightness, and added to or covering what's behind.
            auto unlit = [&](const Puff& puff) {
                return see(surface, "ParticleUnlit", puff).at(0, 0.5f).x;
            };
            const float lit = unlit({.texture = white, .towardSun = front});
            CHECK(unlit({.texture = white}) == doctest::Approx(lit).epsilon(0.02));
            CHECK(unlit({.texture = white, .brightness = 1.5f}) > lit * 1.3f);
            const Vector4 dim{0.2f, 0.2f, 0.2f, 1};
            const float covering = unlit({.color = dim, .texture = white, .twice = true});
            const float adding = unlit({.color = dim, .texture = white, .additive = 1, .twice = true});
            CHECK(adding > covering * 1.8f);

            // Toon: rounded, its side toward the sun is the brighter, however it's turned or faces.
            auto sides = [&](const Puff& puff) {
                const Seen seen = see(surface, "ParticleToon", puff);
                return Vector2{seen.at(-0.8f, 0).x, seen.at(0.8f, 0).x};
            };
            const Vector3 right{0.8f, 0, -0.5f};
            const Vector2 flat = sides({.texture = white, .towardSun = right});
            CHECK(flat.x == doctest::Approx(flat.y).epsilon(0.02));
            Puff ball{.texture = white, .rounding = 1, .towardSun = right};
            CHECK(sides(ball).y > sides(ball).x * 1.5f);
            ball.quad.turn = 1.2f;
            CHECK(sides(ball).y > sides(ball).x * 1.5f);
            ball.quad.turn = 0;
            ball.facing = ParticleFacing::Along;
            ball.quad.axis = {0, 1, 0};
            CHECK(sides(ball).y > sides(ball).x * 1.5f);
            ball.facing = ParticleFacing::Flat;
            ball.quad.axis = {0, 0, 1}; // seen from below
            CHECK(sides(ball).y > sides(ball).x * 1.5f);
            // And its top toward one above.
            ball.facing = ParticleFacing::Camera;
            ball.towardSun = Vector3{0, 0.8f, -0.5f};
            const Seen above = see(surface, "ParticleToon", ball);
            CHECK(above.at(0, 0.8f).x > above.at(0, -0.8f).x * 1.5f);

            // The sun behind it glows through; before it, there's nothing to.
            auto toon = [&](float translucency, Vector3 sun) {
                return see(surface, "ParticleToon", {.texture = white, .translucency = translucency, .towardSun = sun})
                    .at(0, 0)
                    .x;
            };
            CHECK(toon(1, {0, 0.2f, 1}) > toon(0, {0, 0.2f, 1}) * 1.5f);
            CHECK(toon(1, front) == doctest::Approx(toon(0, front)).epsilon(0.02));

            render::destroySurface(surface);
            render::shutdown();
        }
        platform::shutdown();
        assets::setAssetReader(0);
        test::library.clear();
    }
}
