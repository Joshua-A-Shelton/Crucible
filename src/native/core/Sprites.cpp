// Sprites (ADR 0104, 0106) and the runs plugins add (ADR 0138): the
// components, the sorting layers that y-sort and that draw behind the 3D, the textures sprites show (acquired on first
// use, released when unused), and the Sprites render step: each frame the
// world's sprites gathered and sorted by sorting layer, order in layer, and
// (where the layer y-sorts) height. Without a pixel camera they're drawn in
// one instanced draw over the finished image. Through one, they're drawn at
// its resolution, snapped to its grid, into two small images (behind the 3D
// and in front of it), which are scaled up over the finished image: the one
// behind only where the 3D drew nothing. The editor's Pick step draws them
// again into its entity IDs.

#include "RenderInternal.h"
#include "SpriteAnimation.h"
#include "StateMachine.h"

#include <crucible/AssetLoads.h>
#include <crucible/Ecs.h>
#include <crucible/HashMap.h>
#include <crucible/Light2D.h>
#include <crucible/Log.h>
#include <crucible/Render.h>
#include <crucible/Sprite.h>
#include <crucible/SpriteRuns.h>
#include <crucible/Transform.h>

#include <slag/Slag.h>

#include <algorithm>
#include <array>
#include <cmath>
#include <cstring>

namespace crucible::render2d {

namespace {

uint32_t ySorted = 0;
uint32_t behind3D = 0;
uint32_t unlit = 0;

} // namespace

void setYSortLayers(uint32_t mask)
{
    ySorted = mask;
}

uint32_t ySortLayers()
{
    return ySorted;
}

void setBehind3DLayers(uint32_t mask)
{
    behind3D = mask;
}

uint32_t behind3DLayers()
{
    return behind3D;
}

void setUnlitLayers(uint32_t mask)
{
    unlit = mask;
}

uint32_t unlitLayers()
{
    return unlit;
}

} // namespace crucible::render2d

namespace crucible::render {

namespace {

using assets::AssetId;
using render2d::PixelCamera;
using render2d::Sprite;
using scenes::WorldTransform;

// A texture no sprite has shown for this many frames is released.
constexpr uint64_t unusedTextureFrames = 240;

struct AssetIdHash
{
    uint64_t operator()(const AssetId& id) const
    {
        uint64_t low, high;
        std::memcpy(&low, id.bytes, 8);
        std::memcpy(&high, id.bytes + 8, 8);
        return Hash<uint64_t>()(low ^ (high * 0x9e3779b97f4a7c15ull));
    }
};

bool isZero(const AssetId& id)
{
    for (uint8_t byte : id.bytes)
    {
        if (byte != 0)
        {
            return false;
        }
    }
    return true;
}

// A sprite material acquired for sprites and tilemaps (ADR 0171).
struct CachedMaterial
{
    MaterialHandle handle{}; // generation 0: it failed to load, tried again once expired
    uint64_t lastUsed = 0;
};

// A texture acquired for sprites.
struct CachedTexture
{
    TextureHandle handle{}; // generation 0: it failed to load, tried again once expired
    uint64_t lastUsed = 0;  // the gather that last showed it
};

// The GPU's view of a sprite (SpriteRuns.h).
using render2d::SpriteInstance;

// The GPU's view of a 2D light (ADR 0113): light2d.slang's Light2DInstance.
struct Light2DInstance
{
    Vector2 position;  // in the world
    Vector2 direction; // a spot's, unit length; zero for a point light
    Vector3 color;     // times its intensity
    float range;
    float cosInner; // a spot's half angles' cosines
    float cosOuter;
    uint32_t bands;
    uint32_t pad;
};
static_assert(sizeof(Light2DInstance) == 48);

// A transform's row as a unit 2D direction; zero if it has none.
Vector2 unitAxis(Vector4 row)
{
    const float length = std::sqrt(row.x * row.x + row.y * row.y);
    return length > 0 ? Vector2{row.x / length, row.y / length} : Vector2{};
}

// Whether a sprite or tile in a sorting layer is lit.
bool litIn(uint32_t layer, bool unlitItself)
{
    return !unlitItself && !(layer < 32 && (render2d::unlitLayers() >> layer & 1) != 0);
}

// A gathered sprite, or a source's run (ADR 0138), before sorting.
struct Gathered
{
    uint32_t layer;
    int32_t order;
    float height; // the pivot's y (a run's bottom), for layers that y-sort
    uint32_t entity;
    bool behind; // through a pixel camera, in a layer behind the 3D
    SpriteInstance instance;
    uint32_t run = UINT32_MAX; // into State::runs; the instance is its placing
    bool behindSprite = false; // a run's, against its entity's sprite
    // Its material's pipelines (ADR 0171); null for the engine's look.
    const MaterialPipelines* pipelines = nullptr;
    assets::SpriteBlendMode blendMode = assets::SpriteBlendMode::Alpha;
};

// A draw: sorted sprites [first, first + count) sharing a material type and
// blend mode (ADR 0171).
struct SpriteDraw
{
    uint32_t first;
    uint32_t count;
    const MaterialPipelines* pipelines; // null: the engine's look
    assets::SpriteBlendMode blendMode;
    bool behind; // through a pixel camera, behind the 3D
    bool picked; // the editor's Pick step draws it
};

// A run's quads, each placed by its gathered placing.
struct Run
{
    const SpriteInstance* instances;
    uint32_t count;
    bool ownPlacing;
    bool strip;
};

// sprite.slang's SpriteConstants and pixelComposite.slang's CompositeConstants.
struct SpriteConstants
{
    uint32_t sprites;
    uint32_t first;
    uint32_t light; // the light buffer's slot; 0: none, `ambient` everywhere (ADR 0113)
    uint32_t blend; // the draw's SpriteBlendMode (ADR 0171)
    Vector4 ambient;
    Matrix4x4 viewProjection;
    uint32_t materials; // the material buffer's slot
    float time;         // ViewConstants::time
    uint32_t pad0;
    uint32_t pad1;
};
static_assert(sizeof(SpriteConstants) == 112);

// The light buffer's: light past 1 (up to 2) is kept, and it's smooth.
constexpr slag::PixelFormat lightBufferFormat = slag::PixelFormat::R16G16B16A16Float;

// light2d.slang's Light2DConstants.
struct Light2DConstants
{
    uint32_t lights;
    uint32_t pad0;
    uint32_t pad1;
    uint32_t pad2;
    Matrix4x4 viewProjection;
};
static_assert(sizeof(Light2DConstants) == 80);

struct CompositeConstants
{
    uint32_t source;
    uint32_t depth;
    uint32_t depthSamples;
    uint32_t bars;
    Vector2 sourceSize;
    Vector2 offset;
    float scale;
    float pad0;
    float pad1;
    float pad2;
};
static_assert(sizeof(CompositeConstants) == 48);

// A surface's sprites this frame: the sorted instances (through a pixel
// camera, the ones behind the 3D first), and how they're drawn.
struct FrameSprites
{
    uint64_t frame = 0;
    uint32_t count = 0;
    uint32_t behind = 0; // the first `behind` instances are behind the 3D
    bool pixel = false;  // through a pixel camera
    PixelCamera camera{};
    Matrix4x4 viewProjection = Matrix4x4::identity();
    float scale = 1;  // window pixels a virtual pixel
    Vector2 offset{}; // where the scaled image starts, in window pixels
    // 2D lights (ADR 0113): the ambient (white without an AmbientLight2D),
    // and how many point and spot lights add to it in the light buffer.
    Vector3 ambient{1, 1, 1};
    uint32_t lights = 0;
};

// Each surface's upload buffers, one per frame slot, grown as needed.
struct SurfaceBuffers
{
    std::array<slag::Buffer*, framesInFlight> buffers{};
    std::array<uint32_t, framesInFlight> capacity{};
    std::array<slag::Buffer*, framesInFlight> lightBuffers{}; // the 2D lights'
    std::array<uint32_t, framesInFlight> lightCapacity{};
};

struct State
{
    HashMap<AssetId, CachedTexture, AssetIdHash> textures{MemoryTag::Render};
    HashMap<AssetId, CachedMaterial, AssetIdHash> materials{MemoryTag::Render};
    uint64_t gathers = 0;
    Vector<Gathered> gathered{MemoryTag::Render};
    Vector<AssetId> expired{MemoryTag::Render};
    // The last gather's sorted sprites, by surface (the Sprites and Pick
    // steps of one frame share them).
    std::array<FrameSprites, 8> frames{};
    std::array<Vector<SpriteInstance>, 8> sorted{
        Vector<SpriteInstance>(MemoryTag::Render), Vector<SpriteInstance>(MemoryTag::Render),
        Vector<SpriteInstance>(MemoryTag::Render), Vector<SpriteInstance>(MemoryTag::Render),
        Vector<SpriteInstance>(MemoryTag::Render), Vector<SpriteInstance>(MemoryTag::Render),
        Vector<SpriteInstance>(MemoryTag::Render), Vector<SpriteInstance>(MemoryTag::Render)};
    std::array<Vector<SpriteDraw>, 8> draws{
        Vector<SpriteDraw>(MemoryTag::Render), Vector<SpriteDraw>(MemoryTag::Render),
        Vector<SpriteDraw>(MemoryTag::Render), Vector<SpriteDraw>(MemoryTag::Render),
        Vector<SpriteDraw>(MemoryTag::Render), Vector<SpriteDraw>(MemoryTag::Render),
        Vector<SpriteDraw>(MemoryTag::Render), Vector<SpriteDraw>(MemoryTag::Render)};
    std::array<SurfaceBuffers, 8> surfaces{};
    Vector<Run> runs{MemoryTag::Render};                          // this gather's
    Vector<render2d::SpriteRunSource> sources{MemoryTag::Render}; // ADR 0138
    slag::Pipeline* pipeline = nullptr;
    slag::Pipeline* pickPipeline = nullptr;
    slag::Pipeline* pixelPipeline = nullptr;     // into a pixel camera's small images
    slag::Pipeline* compositePipeline = nullptr; // scaling them up
    slag::Pipeline* lightPipeline = nullptr;     // 2D lights into the light buffer
    Vector<Light2DInstance> lights{MemoryTag::Render};
};

State state;

// The texture's handle, acquired on first use.
TextureHandle resolve(const AssetId& id)
{
    if (isZero(id))
    {
        return {};
    }
    if (CachedTexture* found = state.textures.find(id))
    {
        found->lastUsed = state.gathers;
        return found->handle;
    }
    CachedTexture cached{.lastUsed = state.gathers};
    if (Result<TextureHandle> acquired = acquireTexture(id))
    {
        cached.handle = acquired.value();
    }
    else
    {
        log::warning("a sprite shows a texture that couldn't be loaded (status %d)",
                     static_cast<int>(acquired.status()));
    }
    state.textures.insertOrAssign(id, cached);
    return cached.handle;
}

// The material's handle, acquired on first use; generation 0 for none.
MaterialHandle resolveMaterial(const AssetId& id)
{
    if (isZero(id))
    {
        return {};
    }
    if (CachedMaterial* found = state.materials.find(id))
    {
        found->lastUsed = state.gathers;
        return found->handle;
    }
    CachedMaterial cached{.lastUsed = state.gathers};
    if (Result<MaterialHandle> acquired = acquireMaterial(id))
    {
        cached.handle = acquired.value();
        if (spriteMaterialDraw(cached.handle).pipelines == nullptr)
        {
            log::warning("a sprite names a material that isn't a sprite material; it draws as without one");
        }
    }
    else
    {
        log::warning("a sprite's material couldn't be loaded (status %d)", static_cast<int>(acquired.status()));
    }
    state.materials.insertOrAssign(id, cached);
    return cached.handle;
}

// A gathered item's material: its pipelines and blend mode, and the
// instance's parameters offset and data.
void applyMaterial(Gathered& gathered, const AssetId& id, Vector4 data)
{
    const SpriteMaterialDraw draw = spriteMaterialDraw(resolveMaterial(id));
    gathered.pipelines = draw.pipelines;
    gathered.blendMode = draw.pipelines != nullptr ? draw.blendMode : assets::SpriteBlendMode::Alpha;
    gathered.instance.material = draw.pipelines != nullptr ? draw.offset : 0;
    gathered.instance.data = data;
}

void expireMaterials()
{
    state.expired.clear();
    for (auto& entry : state.materials)
    {
        if (state.gathers - entry.value.lastUsed > unusedTextureFrames)
        {
            state.expired.pushBack(entry.key);
        }
    }
    for (const AssetId& id : state.expired)
    {
        if (const CachedMaterial* cached = state.materials.find(id); cached->handle.generation != 0)
        {
            releaseMaterial(cached->handle);
        }
        state.materials.erase(id);
    }
}

void expireTextures()
{
    state.expired.clear();
    for (auto& entry : state.textures)
    {
        const CachedTexture& cached = entry.value;
        if (state.gathers - cached.lastUsed > unusedTextureFrames &&
            (cached.handle.generation == 0 || !isTextureLoading(cached.handle)))
        {
            state.expired.pushBack(entry.key);
        }
    }
    for (const AssetId& id : state.expired)
    {
        if (const CachedTexture* cached = state.textures.find(id); cached->handle.generation != 0)
        {
            releaseTexture(cached->handle);
        }
        state.textures.erase(id);
    }
}

// The sprite as the GPU draws it; false while its texture isn't ready.
bool instanceOf(const Sprite& sprite, const WorldTransform& transform, uint32_t entityIndex, SpriteInstance& out)
{
    const TextureHandle texture = resolve(sprite.texture);
    if (texture.generation == 0 || !isTextureReady(texture))
    {
        return false;
    }
    const TextureSize size = textureSize(texture);
    if (size.width == 0 || size.height == 0)
    {
        return false;
    }
    render2d::SpriteRegion region = sprite.region;
    if (region.width == 0 || region.height == 0)
    {
        region = {0, 0, size.width, size.height};
    }
    const float pixelsPerUnit = texturePixelsPerUnit(texture);
    const float width = static_cast<float>(region.width) / pixelsPerUnit;
    const float height = static_cast<float>(region.height) / pixelsPerUnit;
    const Matrix4x4& matrix = transform.matrix;
    out.axisX = {matrix.rows[0].x, matrix.rows[0].y};
    out.axisY = {matrix.rows[1].x, matrix.rows[1].y};
    out.origin = {matrix.rows[3].x, matrix.rows[3].y, matrix.rows[3].z};
    out.localMin = {-sprite.pivot.x * width, -sprite.pivot.y * height};
    out.localMax = {out.localMin.x + width, out.localMin.y + height};
    const float invWidth = 1.0f / static_cast<float>(size.width);
    const float invHeight = 1.0f / static_cast<float>(size.height);
    Vector2 uvMin{static_cast<float>(region.x) * invWidth, static_cast<float>(region.y) * invHeight};
    Vector2 uvMax{static_cast<float>(region.x + region.width) * invWidth,
                  static_cast<float>(region.y + region.height) * invHeight};
    if (sprite.flipX)
    {
        std::swap(uvMin.x, uvMax.x);
    }
    if (sprite.flipY)
    {
        std::swap(uvMin.y, uvMax.y);
    }
    out.uvMin = uvMin;
    out.uvMax = uvMax;
    out.tint = sprite.tint;
    out.texture = textureDescriptor(texture);
    out.entity = entityIndex + 1;
    return true;
}

slag::Buffer* uploadSprites(slag::GraphicsDevice& device, uint32_t surface, uint32_t frameSlot, uint32_t slot,
                            const Vector<SpriteInstance>& sprites);

// The pixel camera drawing the world (the lowest entity with one), unless
// the surface has a camera of its own (the editor's scene view); false if
// there's none. Its position, snapped so its bottom-left corner is on the
// grid, is `center`.
bool pixelCameraOf(const RenderStepContext& context, PixelCamera& camera, Vector2& center)
{
    if (context.world == nullptr || surfaceHasOwnCamera(context.surface) ||
        ecs::componentIdOf<PixelCamera> == ecs::invalidComponent)
    {
        return false;
    }
    struct Found
    {
        bool any = false;
        uint32_t entity = UINT32_MAX;
        PixelCamera camera{};
        Vector2 position{};
    } found;
    const ecs::ComponentId required[] = {ecs::componentIdOf<PixelCamera>, ecs::componentIdOf<WorldTransform>};
    ecs::Query* query = ecs::createQuery(*context.world, {.required = required});
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void* data) {
            auto& found = *static_cast<Found*>(data);
            const std::span<const PixelCamera> cameras = ecs::readColumn<PixelCamera>(view);
            const std::span<const WorldTransform> transforms = ecs::readColumn<WorldTransform>(view);
            const ecs::Entity* entities = ecs::entitiesOf(view);
            for (size_t i = 0; i < cameras.size(); ++i)
            {
                if (ecs::indexOf(entities[i]) < found.entity && cameras[i].width > 0 && cameras[i].height > 0 &&
                    cameras[i].pixelsPerUnit > 0)
                {
                    found = {true,
                             ecs::indexOf(entities[i]),
                             cameras[i],
                             {transforms[i].matrix.rows[3].x, transforms[i].matrix.rows[3].y}};
                }
            }
        },
        &found);
    ecs::destroyQuery(query);
    if (!found.any)
    {
        return false;
    }
    camera = found.camera;
    const float ppu = camera.pixelsPerUnit;
    const Vector2 half{static_cast<float>(camera.width) / (2 * ppu), static_cast<float>(camera.height) / (2 * ppu)};
    center = {std::round((found.position.x - half.x) * ppu) / ppu + half.x,
              std::round((found.position.y - half.y) * ppu) / ppu + half.y};
    return true;
}

slag::Buffer* uploadSprites(slag::GraphicsDevice& device, uint32_t surface, uint32_t frameSlot, uint32_t slot,
                            const Vector<SpriteInstance>& sprites);

// The frame being gathered, for addSpriteRun.
struct RunGather
{
    render2d::SpriteGather gather;
    uint32_t behindLayers;
};

// Every source's runs, to sort with the sprites (ADR 0138).
void gatherRuns(ecs::World& world, bool pixel, float pixelsPerUnit, uint32_t behindLayers)
{
    state.runs.clear();
    RunGather gathering{{&world, pixel, pixelsPerUnit}, behindLayers};
    for (const render2d::SpriteRunSource& source : state.sources)
    {
        source.gather(gathering.gather, source.user);
    }
}

// Moved onto a pixel camera's grid: the quad's first corner on a whole pixel
// (exactly, when it isn't turned).
void snapToGrid(SpriteInstance& instance, float ppu)
{
    const Vector2 corner{
        instance.origin.x + instance.localMin.x * instance.axisX.x + instance.localMin.y * instance.axisY.x,
        instance.origin.y + instance.localMin.x * instance.axisX.y + instance.localMin.y * instance.axisY.y};
    instance.origin.x += std::round(corner.x * ppu) / ppu - corner.x;
    instance.origin.y += std::round(corner.y * ppu) / ppu - corner.y;
}

void gatherLights(ecs::World& world, FrameSprites& frame);
slag::Buffer* uploadLights(slag::GraphicsDevice& device, uint32_t surface, uint32_t frameSlot, uint32_t slot);

// The surface's sprites this frame, gathered, sorted, and uploaded once for
// its steps, on the main thread (passes record on workers).
const FrameSprites& frameSprites(const RenderStepContext& context)
{
    const uint32_t surface = context.surface - 1;
    FrameSprites& frame = state.frames[surface];
    Vector<SpriteInstance>& sorted = state.sorted[surface];
    if (frame.frame == context.frame)
    {
        return frame;
    }
    frame = {.frame = context.frame, .viewProjection = context.view.viewProjection};
    sorted.clear();
    state.gathered.clear();
    Vector2 center{};
    frame.pixel = pixelCameraOf(context, frame.camera, center);
    if (frame.pixel)
    {
        // Looking along +Z from 1000 m before the camera's position, at its
        // resolution's size in meters.
        const float ppu = frame.camera.pixelsPerUnit;
        const Matrix4x4 view = Matrix4x4::translation({-center.x, -center.y, 1000});
        const Matrix4x4 projection = Matrix4x4::orthographicReverseZ(
            static_cast<float>(frame.camera.width) / ppu, static_cast<float>(frame.camera.height) / ppu, 1, 2000);
        frame.viewProjection = view * projection;
        // Filling the window: the largest scale that fits (whole numbers
        // only when Exact), centered.
        const float fits = std::min(static_cast<float>(context.width) / static_cast<float>(frame.camera.width),
                                    static_cast<float>(context.height) / static_cast<float>(frame.camera.height));
        frame.scale = frame.camera.fit == render2d::PixelFit::Exact && fits >= 1 ? std::floor(fits) : fits;
        frame.offset = {
            std::floor((static_cast<float>(context.width) - static_cast<float>(frame.camera.width) * frame.scale) / 2),
            std::floor((static_cast<float>(context.height) - static_cast<float>(frame.camera.height) * frame.scale) /
                       2)};
    }
    if (context.world == nullptr || ecs::componentIdOf<Sprite> == ecs::invalidComponent)
    {
        return frame;
    }
    ++state.gathers;
    struct Gathering
    {
        bool pixel;
        float pixelsPerUnit;
        uint32_t behind;
    } gathering{frame.pixel, frame.camera.pixelsPerUnit, render2d::behind3DLayers()};
    const ecs::ComponentId required[] = {ecs::componentIdOf<Sprite>, ecs::componentIdOf<WorldTransform>};
    ecs::Query* query = ecs::createQuery(*context.world, {.required = required});
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void* data) {
            const auto& gathering = *static_cast<const Gathering*>(data);
            const std::span<const Sprite> sprites = ecs::readColumn<Sprite>(view);
            const std::span<const WorldTransform> transforms = ecs::readColumn<WorldTransform>(view);
            const ecs::Entity* entities = ecs::entitiesOf(view);
            for (size_t i = 0; i < sprites.size(); ++i)
            {
                const uint32_t layer = sprites[i].sortingLayer;
                Gathered gathered{.layer = layer,
                                  .order = sprites[i].orderInLayer,
                                  .height = transforms[i].matrix.rows[3].y,
                                  .entity = ecs::indexOf(entities[i]),
                                  .behind = gathering.pixel && layer < 32 && (gathering.behind >> layer & 1) != 0};
                if (!instanceOf(sprites[i], transforms[i], gathered.entity, gathered.instance))
                {
                    continue;
                }
                gathered.instance.lit = litIn(layer, sprites[i].unlit) ? 1 : 0;
                applyMaterial(gathered, sprites[i].material, sprites[i].materialData);
                if (gathering.pixel)
                {
                    snapToGrid(gathered.instance, gathering.pixelsPerUnit);
                }
                state.gathered.pushBack(gathered);
            }
        },
        &gathering);
    ecs::destroyQuery(query);
    gatherRuns(*context.world, gathering.pixel, gathering.pixelsPerUnit, gathering.behind);
    expireTextures();
    expireMaterials();

    // Behind the 3D first, then layer, then order in layer, then (where the
    // layer y-sorts) higher first, so lower on screen draws on top; the
    // entity breaks ties, so equal sprites keep their order frame to frame;
    // an entity's runs are over its sprite, in the order they were added, but
    // for those that go behind it.
    const uint32_t ySort = render2d::ySortLayers();
    std::sort(state.gathered.begin(), state.gathered.end(), [ySort](const Gathered& a, const Gathered& b) {
        if (a.behind != b.behind)
        {
            return a.behind;
        }
        if (a.layer != b.layer)
        {
            return a.layer < b.layer;
        }
        if (a.order != b.order)
        {
            return a.order < b.order;
        }
        if (a.layer < 32 && (ySort >> a.layer & 1) != 0 && a.height != b.height)
        {
            return a.height > b.height;
        }
        if (a.entity != b.entity)
        {
            return a.entity < b.entity;
        }
        if (a.behindSprite != b.behindSprite)
        {
            return a.behindSprite;
        }
        return a.run + 1 < b.run + 1; // UINT32_MAX, no run, becomes 0
    });
    // A draw per run of one material type and blend mode, split where the
    // sprites behind the 3D end (ADR 0171).
    Vector<SpriteDraw>& draws = state.draws[surface];
    draws.clear();
    auto drawOf = [&](const Gathered& gathered, uint32_t count, bool picked) {
        if (!draws.empty() && draws.back().pipelines == gathered.pipelines &&
            draws.back().blendMode == gathered.blendMode && draws.back().behind == gathered.behind &&
            draws.back().picked == picked)
        {
            draws.back().count += count;
            return;
        }
        draws.pushBack({static_cast<uint32_t>(sorted.size()), count, gathered.pipelines, gathered.blendMode,
                        gathered.behind, picked});
    };
    for (const Gathered& gathered : state.gathered)
    {
        if (gathered.run == UINT32_MAX)
        {
            drawOf(gathered, 1, true);
            sorted.pushBack(gathered.instance);
            frame.behind += gathered.behind ? 1 : 0;
            continue;
        }
        // A run's quads, each placed as the run is.
        const Run& run = state.runs[gathered.run];
        drawOf(gathered, run.count, !run.ownPlacing && !run.strip);
        frame.behind += gathered.behind ? run.count : 0;
        if (run.strip)
        {
            for (uint32_t i = 0; i < run.count; ++i)
            {
                SpriteInstance point = run.instances[i];
                point.strip = i + 1 < run.count ? 1 : 2;
                point.entity = 0;
                point.lit = gathered.instance.lit;
                point.material = gathered.instance.material;
                sorted.pushBack(point);
            }
            continue;
        }
        if (run.ownPlacing)
        {
            for (uint32_t i = 0; i < run.count; ++i)
            {
                SpriteInstance quad = run.instances[i];
                quad.entity = 0;
                quad.lit = gathered.instance.lit;
                quad.material = gathered.instance.material;
                if (frame.pixel)
                {
                    snapToGrid(quad, frame.camera.pixelsPerUnit);
                }
                sorted.pushBack(quad);
            }
            continue;
        }
        for (uint32_t i = 0; i < run.count; ++i)
        {
            SpriteInstance tile = run.instances[i];
            tile.axisX = gathered.instance.axisX;
            tile.axisY = gathered.instance.axisY;
            tile.origin = gathered.instance.origin;
            tile.tint = gathered.instance.tint;
            tile.entity = gathered.instance.entity;
            tile.lit = gathered.instance.lit;
            tile.material = gathered.instance.material;
            tile.data = gathered.instance.data;
            sorted.pushBack(tile);
        }
    }
    if (!sorted.empty() &&
        uploadSprites(context.device, context.surface, frameSlotOf(context),
                      surfaceDescriptor(context, spritesDescriptor) + frameSlotOf(context), sorted) == nullptr)
    {
        sorted.clear();
        draws.clear();
        frame.behind = 0;
    }
    frame.count = static_cast<uint32_t>(sorted.size());
    gatherLights(*context.world, frame);
    if (frame.lights > 0 &&
        uploadLights(context.device, context.surface, frameSlotOf(context),
                     surfaceDescriptor(context, lights2DDescriptor) + frameSlotOf(context)) == nullptr)
    {
        frame.lights = 0;
    }
    return frame;
}

// The world's 2D lights (ADR 0113): the ambient (the AmbientLight2D of the
// lowest entity index; white without one), and each point and spot light
// with some light in it, into state.lights.
void gatherLights(ecs::World& world, FrameSprites& frame)
{
    state.lights.clear();
    frame.ambient = {1, 1, 1};
    frame.lights = 0;
    if (ecs::componentIdOf<render2d::AmbientLight2D> == ecs::invalidComponent)
    {
        return;
    }
    struct Ambient
    {
        uint32_t index = UINT32_MAX;
        Vector3 color{1, 1, 1};
    } ambient;
    const ecs::ComponentId ambients[] = {ecs::componentIdOf<render2d::AmbientLight2D>};
    ecs::Query* query = ecs::createQuery(world, {.required = ambients});
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void* data) {
            auto& found = *static_cast<Ambient*>(data);
            const std::span<const render2d::AmbientLight2D> lights = ecs::readColumn<render2d::AmbientLight2D>(view);
            const ecs::Entity* entities = ecs::entitiesOf(view);
            for (size_t i = 0; i < lights.size(); ++i)
            {
                if (ecs::indexOf(entities[i]) < found.index)
                {
                    found.index = ecs::indexOf(entities[i]);
                    found.color = lights[i].color * lights[i].intensity;
                }
            }
        },
        &ambient);
    ecs::destroyQuery(query);
    frame.ambient = ambient.color;

    const ecs::ComponentId points[] = {ecs::componentIdOf<render2d::PointLight2D>, ecs::componentIdOf<WorldTransform>};
    query = ecs::createQuery(world, {.required = points});
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void*) {
            const std::span<const render2d::PointLight2D> lights = ecs::readColumn<render2d::PointLight2D>(view);
            const std::span<const WorldTransform> transforms = ecs::readColumn<WorldTransform>(view);
            for (size_t i = 0; i < lights.size(); ++i)
            {
                const render2d::PointLight2D& light = lights[i];
                if (light.range <= 0 || light.intensity <= 0)
                {
                    continue;
                }
                const Vector4 at = transforms[i].matrix.rows[3];
                state.lights.pushBack({.position = {at.x, at.y},
                                       .color = light.color * light.intensity,
                                       .range = light.range,
                                       .cosInner = -2,
                                       .cosOuter = -2,
                                       .bands = static_cast<uint32_t>(std::max(light.bands, 0))});
            }
        },
        nullptr);
    ecs::destroyQuery(query);
    const ecs::ComponentId spots[] = {ecs::componentIdOf<render2d::SpotLight2D>, ecs::componentIdOf<WorldTransform>};
    query = ecs::createQuery(world, {.required = spots});
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void*) {
            const std::span<const render2d::SpotLight2D> lights = ecs::readColumn<render2d::SpotLight2D>(view);
            const std::span<const WorldTransform> transforms = ecs::readColumn<WorldTransform>(view);
            for (size_t i = 0; i < lights.size(); ++i)
            {
                const render2d::SpotLight2D& light = lights[i];
                if (light.range <= 0 || light.intensity <= 0 || light.outerConeAngle <= 0)
                {
                    continue;
                }
                const Matrix4x4& matrix = transforms[i].matrix;
                const Vector2 up = unitAxis(matrix.rows[1]);
                const float outer = std::min(light.outerConeAngle, 6.28318f) * 0.5f;
                const float inner = std::clamp(light.innerConeAngle * 0.5f, 0.0f, outer);
                state.lights.pushBack({.position = {matrix.rows[3].x, matrix.rows[3].y},
                                       .direction = {-up.x, -up.y},
                                       .color = light.color * light.intensity,
                                       .range = light.range,
                                       .cosInner = std::cos(inner),
                                       .cosOuter = std::cos(outer),
                                       .bands = static_cast<uint32_t>(std::max(light.bands, 0))});
            }
        },
        nullptr);
    ecs::destroyQuery(query);
    frame.lights = static_cast<uint32_t>(state.lights.size());
}

// The frame slot's buffer of the 2D lights, written into the surface's slot;
// null if it couldn't be made.
slag::Buffer* uploadLights(slag::GraphicsDevice& device, uint32_t surface, uint32_t frameSlot, uint32_t slot)
{
    SurfaceBuffers& buffers = state.surfaces[surface - 1];
    slag::Buffer*& buffer = buffers.lightBuffers[frameSlot];
    uint32_t& capacity = buffers.lightCapacity[frameSlot];
    if (buffer == nullptr || capacity < state.lights.size())
    {
        const uint32_t wanted = std::max<uint32_t>(64, static_cast<uint32_t>(state.lights.size()) * 3 / 2);
        if (buffer != nullptr)
        {
            device.destroy(buffer);
        }
        slag::Result<slag::Buffer*> created =
            device.createBuffer({.size = uint64_t{wanted} * sizeof(Light2DInstance),
                                 .placement = slag::Placement::automatic(slag::MemoryKind::Upload),
                                 .debugName = "crucible 2D lights"});
        buffer = created ? created.value() : nullptr;
        capacity = created ? wanted : 0;
        if (buffer == nullptr)
        {
            return nullptr;
        }
    }
    std::memcpy(buffer->mappedData(), state.lights.data(), state.lights.size() * sizeof(Light2DInstance));
    device.writeStructuredBuffer(slot, {.buffer = buffer, .count = capacity, .stride = sizeof(Light2DInstance)});
    return buffer;
}

// The frame slot's upload buffer, holding the sprites, written into the
// surface's slot; null if it couldn't be made. The slot's previous frame is
// done with it by now, so it can be replaced.
slag::Buffer* uploadSprites(slag::GraphicsDevice& device, uint32_t surface, uint32_t frameSlot, uint32_t slot,
                            const Vector<SpriteInstance>& sprites)
{
    SurfaceBuffers& buffers = state.surfaces[surface - 1];
    slag::Buffer*& buffer = buffers.buffers[frameSlot];
    uint32_t& capacity = buffers.capacity[frameSlot];
    if (buffer == nullptr || capacity < sprites.size())
    {
        const uint32_t wanted = std::max<uint32_t>(256, static_cast<uint32_t>(sprites.size()) * 3 / 2);
        if (buffer != nullptr)
        {
            device.destroy(buffer);
        }
        slag::Result<slag::Buffer*> created =
            device.createBuffer({.size = uint64_t{wanted} * sizeof(SpriteInstance),
                                 .placement = slag::Placement::automatic(slag::MemoryKind::Upload),
                                 .debugName = "crucible sprites"});
        buffer = created ? created.value() : nullptr;
        capacity = created ? wanted : 0;
        if (buffer == nullptr)
        {
            return nullptr;
        }
    }
    std::memcpy(buffer->mappedData(), sprites.data(), sprites.size() * sizeof(SpriteInstance));
    device.writeStructuredBuffer(slot, {.buffer = buffer, .count = capacity, .stride = sizeof(SpriteInstance)});
    return buffer;
}

void blendStraightAlpha(slag::GraphicsPipelineDesc& desc)
{
    desc.blend.targets[0] = {.blendEnable = true,
                             .srcColorFactor = slag::BlendFactor::SrcAlpha,
                             .destColorFactor = slag::BlendFactor::InvSrcAlpha,
                             .srcAlphaFactor = slag::BlendFactor::Zero,
                             .destAlphaFactor = slag::BlendFactor::One};
}

} // namespace

Result<void> prepareSprites(slag::GraphicsDevice& device, void*)
{
    const slag::PixelFormat formats[] = {backbufferFormat};
    slag::GraphicsPipelineDesc desc{
        .rasterizer = {.cullMode = slag::CullMode::None}, .colorFormats = formats, .debugName = "Sprites"};
    blendStraightAlpha(desc);
    Result<slag::Pipeline*> pipeline = createStepPipeline(device, "sprite", "spriteVertex", "spritePixel", desc);
    if (!pipeline)
    {
        return pipeline.status();
    }
    state.pipeline = pipeline.value();
    // The Pick step's targets: entity IDs and depths, without its depth
    // buffer (sprites draw over the meshes, as in the frame).
    const slag::PixelFormat pickFormats[] = {slag::PixelFormat::R32Uint, slag::PixelFormat::R32Float};
    Result<slag::Pipeline*> pick = createStepPipeline(
        device, "sprite", "spriteVertex", "spritePickPixel",
        {.rasterizer = {.cullMode = slag::CullMode::None}, .colorFormats = pickFormats, .debugName = "SpritePick"});
    if (!pick)
    {
        return pick.status();
    }
    state.pickPipeline = pick.value();
    // A pixel camera's small images: premultiplied, so their alpha is how
    // much the sprites covered and the composite blends them over as is.
    slag::GraphicsPipelineDesc pixel{
        .rasterizer = {.cullMode = slag::CullMode::None}, .colorFormats = formats, .debugName = "PixelSprites"};
    pixel.blend.targets[0] = {.blendEnable = true,
                              .srcColorFactor = slag::BlendFactor::SrcAlpha,
                              .destColorFactor = slag::BlendFactor::InvSrcAlpha,
                              .srcAlphaFactor = slag::BlendFactor::One,
                              .destAlphaFactor = slag::BlendFactor::InvSrcAlpha};
    Result<slag::Pipeline*> pixelPipeline = createStepPipeline(device, "sprite", "spriteVertex", "spritePixel", pixel);
    if (!pixelPipeline)
    {
        return pixelPipeline.status();
    }
    state.pixelPipeline = pixelPipeline.value();
    slag::GraphicsPipelineDesc composite{
        .rasterizer = {.cullMode = slag::CullMode::None}, .colorFormats = formats, .debugName = "PixelComposite"};
    composite.blend.targets[0] = {.blendEnable = true,
                                  .srcColorFactor = slag::BlendFactor::One,
                                  .destColorFactor = slag::BlendFactor::InvSrcAlpha,
                                  .srcAlphaFactor = slag::BlendFactor::Zero,
                                  .destAlphaFactor = slag::BlendFactor::One};
    Result<slag::Pipeline*> compositePipeline =
        createStepPipeline(device, "pixelComposite", "compositeVertex", "compositePixel", composite);
    if (!compositePipeline)
    {
        return compositePipeline.status();
    }
    state.compositePipeline = compositePipeline.value();
    // 2D lights (ADR 0113): added into the light buffer, which starts at the ambient.
    const slag::PixelFormat lightFormats[] = {lightBufferFormat};
    slag::GraphicsPipelineDesc light{
        .rasterizer = {.cullMode = slag::CullMode::None}, .colorFormats = lightFormats, .debugName = "Lights2D"};
    light.blend.targets[0] = {.blendEnable = true,
                              .srcColorFactor = slag::BlendFactor::One,
                              .destColorFactor = slag::BlendFactor::One,
                              .srcAlphaFactor = slag::BlendFactor::Zero,
                              .destAlphaFactor = slag::BlendFactor::One};
    Result<slag::Pipeline*> lightPipeline = createStepPipeline(device, "light2d", "lightVertex", "lightPixel", light);
    if (!lightPipeline)
    {
        return lightPipeline.status();
    }
    state.lightPipeline = lightPipeline.value();
    return {};
}

void releaseSprites(slag::GraphicsDevice& device, void*)
{
    for (SurfaceBuffers& buffers : state.surfaces)
    {
        for (auto* list : {&buffers.buffers, &buffers.lightBuffers})
        {
            for (slag::Buffer*& buffer : *list)
            {
                if (buffer != nullptr)
                {
                    device.destroy(buffer);
                    buffer = nullptr;
                }
            }
        }
        buffers.capacity = {};
        buffers.lightCapacity = {};
    }
    for (slag::Pipeline** pipeline :
         {&state.pipeline, &state.pickPipeline, &state.pixelPipeline, &state.compositePipeline, &state.lightPipeline})
    {
        if (*pipeline != nullptr)
        {
            device.destroy(*pipeline);
            *pipeline = nullptr;
        }
    }
    for (auto& entry : state.textures)
    {
        if (entry.value.handle.generation != 0)
        {
            releaseTexture(entry.value.handle);
        }
    }
    state.textures.clear();
    for (auto& entry : state.materials)
    {
        if (entry.value.handle.generation != 0)
        {
            releaseMaterial(entry.value.handle);
        }
    }
    state.materials.clear();
    for (Vector<SpriteDraw>& draws : state.draws)
    {
        draws.clear();
    }
    state.frames = {};
    for (const render2d::SpriteRunSource& source : state.sources)
    {
        if (source.release != nullptr)
        {
            source.release(source.user);
        }
    }
}

namespace {

// The light buffer (ADR 0113), the size of the image the sprites draw into:
// cleared to the ambient, each light added; none (index UINT32_MAX) when
// there are no point or spot lights, the ambient then a constant.
slag::rendergraph::RenderGraphTexture addLightBuffer(RenderStepContext& context, const FrameSprites& frame,
                                                     uint32_t width, uint32_t height)
{
    if (frame.lights == 0 || state.lightPipeline == nullptr)
    {
        return {};
    }
    const slag::rendergraph::RenderGraphTexture buffer =
        context.graph.createTransientTexture2D({.format = lightBufferFormat,
                                                .width = width,
                                                .height = height,
                                                .usage = slag::TextureUsage::RenderTarget,
                                                .debugName = "LightBuffer"});
    const Light2DConstants constants{.lights = surfaceDescriptor(context, lights2DDescriptor) + frameSlotOf(context),
                                     .viewProjection = frame.viewProjection};
    const slag::ClearValue ambient{.color = {frame.ambient.x, frame.ambient.y, frame.ambient.z, 1}};
    const uint32_t count = frame.lights;
    context.graph.addPass(
        "Lights2D", slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) {
            pass.renderTarget(buffer, slag::LoadOp::Clear, slag::StoreOp::Store, ambient);
        },
        [constants, count](slag::rendergraph::PassContext&, slag::CommandBuffer* commands) {
            commands->bindPipeline(state.lightPipeline);
            commands->pushConstants(&constants, sizeof(constants));
            commands->draw(6, count);
        });
    return buffer;
}

// One pass drawing the frame's sprites behind the 3D or in front of it
// (all of them without a pixel camera) into `target` (cleared first if
// `clear`), a draw per material type and blend mode (ADR 0171), lit by
// `light` (the light buffer; none: the ambient). `pixel`: into a pixel
// camera's image.
void addSpritePass(RenderStepContext& context, const char* name, slag::rendergraph::RenderGraphTexture target,
                   bool clear, bool pixel, bool behind, const FrameSprites& frame,
                   slag::rendergraph::RenderGraphTexture light)
{
    const bool lit = light.index != UINT32_MAX;
    SpriteConstants constants{.sprites = surfaceDescriptor(context, spritesDescriptor) + frameSlotOf(context),
                              .light =
                                  lit ? surfaceDescriptor(context, lightBufferDescriptor) + frameSlotOf(context) : 0,
                              .ambient = {frame.ambient.x, frame.ambient.y, frame.ambient.z, 1},
                              .viewProjection = frame.viewProjection,
                              .materials = materialBufferDescriptor,
                              .time = context.view.time};
    const Vector<SpriteDraw>* draws = &state.draws[context.surface - 1];
    slag::GraphicsDevice* device = &context.device;
    context.graph.addPass(
        name, slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) {
            if (lit)
            {
                pass.use(light, slag::rendergraph::Usage::ShaderRead);
            }
            pass.renderTarget(target, clear ? slag::LoadOp::Clear : slag::LoadOp::Load, slag::StoreOp::Store, {});
        },
        [constants, draws, pixel, behind, lit, light, device](slag::rendergraph::PassContext& pass,
                                                              slag::CommandBuffer* commands) mutable {
            if (lit)
            {
                // A transient image, so its slot is written while recording.
                device->writeTexture(constants.light, {.texture = pass.texture(light)});
            }
            slag::Pipeline* bound = nullptr;
            for (const SpriteDraw& draw : *draws)
            {
                if (draw.behind != behind)
                {
                    continue;
                }
                slag::Pipeline* pipeline = draw.pipelines != nullptr
                                               ? (pixel ? draw.pipelines->spritePixel : draw.pipelines->sprite)
                                               : (pixel ? state.pixelPipeline : state.pipeline);
                if (pipeline != bound)
                {
                    commands->bindPipeline(pipeline);
                    bound = pipeline;
                }
                constants.first = draw.first;
                constants.blend = static_cast<uint32_t>(draw.blendMode);
                commands->pushConstants(&constants, sizeof(constants));
                commands->draw(6, draw.count);
            }
        });
}

// A pixel camera's small image scaled up over the backbuffer; with `depth`,
// only where the 3D drew nothing; with `bars`, black around it.
void addComposite(RenderStepContext& context, const char* name, slag::rendergraph::RenderGraphTexture source,
                  uint32_t sourceSlot, slag::rendergraph::RenderGraphTexture depth, bool bars,
                  const FrameSprites& frame)
{
    const slag::rendergraph::RenderGraphTexture backbuffer = context.texture(backbufferKey());
    const uint32_t frameSlot = frameSlotOf(context);
    const uint32_t samples = msaaSamples();
    const bool masked = depth.index != UINT32_MAX;
    CompositeConstants constants{
        .source = surfaceDescriptor(context, sourceSlot) + frameSlot,
        .depth = masked ? surfaceDescriptor(context, pixelDepthDescriptor) + frameSlot : 0,
        .depthSamples = samples,
        .bars = bars ? 1u : 0u,
        .sourceSize = {static_cast<float>(frame.camera.width), static_cast<float>(frame.camera.height)},
        .offset = frame.offset,
        .scale = frame.scale,
    };
    slag::GraphicsDevice* device = &context.device;
    context.graph.addPass(
        name, slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) {
            pass.use(source, slag::rendergraph::Usage::ShaderRead);
            if (masked)
            {
                pass.use(depth, slag::rendergraph::Usage::ShaderRead);
            }
            pass.renderTarget(backbuffer, slag::LoadOp::Load, slag::StoreOp::Store);
        },
        [=](slag::rendergraph::PassContext& pass, slag::CommandBuffer* commands) {
            // The transient images differ from frame to frame, so their
            // slots are written while recording.
            device->writeTexture(constants.source, {.texture = pass.texture(source)});
            if (masked)
            {
                device->writeTexture(constants.depth, {.texture = pass.texture(depth),
                                                       .viewType = samples > 1 ? slag::TextureViewType::Texture2DMS
                                                                               : slag::TextureViewType::Texture2D});
            }
            commands->bindPipeline(state.compositePipeline);
            commands->pushConstants(&constants, sizeof(constants));
            commands->draw(3, 1);
        });
}

} // namespace

void addSprites(RenderStepContext& context, void*)
{
    if (context.surface < 1 || context.surface > state.surfaces.size() || state.pipeline == nullptr)
    {
        return;
    }
    const FrameSprites& frame = frameSprites(context);
    if (!frame.pixel)
    {
        if (frame.count > 0)
        {
            const slag::rendergraph::RenderGraphTexture light =
                addLightBuffer(context, frame, context.width, context.height);
            addSpritePass(context, "Sprites", context.texture(backbufferKey()), false, false, false, frame, light);
        }
        return;
    }
    const slag::rendergraph::RenderGraphTexture light =
        frame.count > 0 ? addLightBuffer(context, frame, frame.camera.width, frame.camera.height)
                        : slag::rendergraph::RenderGraphTexture{};
    // Through a pixel camera: the sprites behind the 3D and those in front
    // of it each into an image at its resolution, scaled up over the
    // finished image (the front one always, for its bars).
    auto small = [&](const char* name) {
        return context.graph.createTransientTexture2D({.format = backbufferFormat,
                                                       .width = frame.camera.width,
                                                       .height = frame.camera.height,
                                                       .usage = slag::TextureUsage::RenderTarget,
                                                       .debugName = name});
    };
    if (frame.behind > 0)
    {
        const slag::rendergraph::RenderGraphTexture behind = small("PixelBehind");
        addSpritePass(context, "PixelSpritesBehind", behind, true, true, true, frame, light);
        addComposite(context, "PixelCompositeBehind", behind, pixelBehindDescriptor, context.texture(sceneDepthKey()),
                     false, frame);
    }
    const slag::rendergraph::RenderGraphTexture front = small("PixelFront");
    addSpritePass(context, "PixelSprites", front, true, true, false, frame, light);
    addComposite(context, "PixelComposite", front, pixelFrontDescriptor, {},
                 frame.camera.fit == render2d::PixelFit::Exact, frame);
}

void addSpritePicks(RenderStepContext& context, slag::rendergraph::RenderGraphTexture ids,
                    slag::rendergraph::RenderGraphTexture depths)
{
    if (context.surface < 1 || context.surface > state.surfaces.size() || state.pickPipeline == nullptr)
    {
        return;
    }
    // Picks are the editor's scene view's, which draws sprites directly.
    const FrameSprites& frame = frameSprites(context);
    if (frame.count == 0 || frame.pixel)
    {
        return;
    }
    SpriteConstants constants{.sprites = surfaceDescriptor(context, spritesDescriptor) + frameSlotOf(context),
                              .viewProjection = frame.viewProjection,
                              .materials = materialBufferDescriptor,
                              .time = context.view.time};
    const Vector<SpriteDraw>* draws = &state.draws[context.surface - 1];
    context.graph.addPass(
        "SpritePick", slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) {
            pass.renderTarget(ids, slag::LoadOp::Load, slag::StoreOp::Store);
            pass.renderTarget(depths, slag::LoadOp::Load, slag::StoreOp::Store);
        },
        [constants, draws](slag::rendergraph::PassContext&, slag::CommandBuffer* commands) mutable {
            for (const SpriteDraw& draw : *draws)
            {
                if (!draw.picked)
                {
                    continue;
                }
                commands->bindPipeline(draw.pipelines != nullptr ? draw.pipelines->spritePick : state.pickPipeline);
                constants.first = draw.first;
                commands->pushConstants(&constants, sizeof(constants));
                commands->draw(6, draw.count);
            }
        });
}

void addSpriteOverdraw(RenderStepContext& context, slag::rendergraph::RenderGraphTexture layers,
                       slag::Pipeline* pipeline)
{
    if (context.surface < 1 || context.surface > state.surfaces.size())
    {
        return;
    }
    const FrameSprites& frame = frameSprites(context);
    if (frame.count == 0 || frame.pixel)
    {
        return;
    }
    const SpriteConstants constants{.sprites = surfaceDescriptor(context, spritesDescriptor) + frameSlotOf(context),
                                    .viewProjection = frame.viewProjection,
                                    .materials = materialBufferDescriptor,
                                    .time = context.view.time};
    context.graph.addPass(
        "SpriteOverdraw", slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) {
            pass.renderTarget(layers, slag::LoadOp::Load, slag::StoreOp::Store);
        },
        [constants, pipeline, count = frame.count](slag::rendergraph::PassContext&, slag::CommandBuffer* commands) {
            commands->bindPipeline(pipeline);
            commands->pushConstants(&constants, sizeof(constants));
            commands->draw(6, count);
        });
}

// The load starter (ADR 0099): every sprite's texture acquired, counting
// those still loading. Sources load their own (registerLoadStarter).
uint32_t startSpriteLoads(ecs::World& world)
{
    if (ecs::componentIdOf<Sprite> == ecs::invalidComponent)
    {
        return 0;
    }
    const ecs::ComponentId spriteOnly[] = {ecs::componentIdOf<Sprite>};
    ecs::Query* query = ecs::createQuery(world, {.required = spriteOnly});
    uint32_t waiting = 0;
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void* data) {
            for (const Sprite& sprite : ecs::readColumn<Sprite>(view))
            {
                const TextureHandle handle = resolve(sprite.texture);
                *static_cast<uint32_t*>(data) += handle.generation != 0 && isTextureLoading(handle) ? 1 : 0;
                const MaterialHandle material = resolveMaterial(sprite.material);
                *static_cast<uint32_t*>(data) += material.generation != 0 && !isMaterialReady(material) ? 1 : 0;
            }
        },
        &waiting);
    ecs::destroyQuery(query);
    return waiting;
}

} // namespace crucible::render

namespace crucible::render2d {

void registerSprite()
{
    ecs::registerComponent<Sprite>("Crucible.Render2D.Sprite");
    ecs::registerComponent<PixelCamera>("Crucible.Render2D.PixelCamera");
    ecs::registerComponent<PointLight2D>("Crucible.Render2D.PointLight2D");
    ecs::registerComponent<SpotLight2D>("Crucible.Render2D.SpotLight2D");
    ecs::registerComponent<AmbientLight2D>("Crucible.Render2D.AmbientLight2D");
    registerSpriteAnimator();
    static const bool starter = [] {
        assets::registerLoadStarter(render::startSpriteLoads);
        return true;
    }();
    (void)starter;
}

} // namespace crucible::render2d

namespace crucible::render2d {

void addSpriteRun(SpriteGather& gather, const SpriteRun& run)
{
    if (run.count < (run.strip ? 2u : 1u) || run.instances == nullptr)
    {
        return;
    }
    const auto& gathering = reinterpret_cast<const render::RunGather&>(gather);
    const uint32_t layer = run.sortingLayer;
    render::Gathered gathered{.layer = layer,
                              .order = run.orderInLayer,
                              .height = run.height,
                              .entity = run.entity,
                              .behind = gather.pixel && layer < 32 && (gathering.behindLayers >> layer & 1) != 0,
                              .instance = run.placing};
    render::applyMaterial(gathered, run.material, run.placing.data);
    SpriteInstance& placing = gathered.instance;
    placing.entity = run.entity + 1;
    if (gather.pixel && !run.ownPlacing && !run.strip)
    {
        // The run's origin on the grid, so every quad on whole cells is.
        const float ppu = gather.pixelsPerUnit;
        placing.origin.x = std::round(placing.origin.x * ppu) / ppu;
        placing.origin.y = std::round(placing.origin.y * ppu) / ppu;
    }
    gathered.run = static_cast<uint32_t>(render::state.runs.size());
    gathered.behindSprite = run.behindSprite;
    render::state.runs.pushBack({run.instances, run.count, run.ownPlacing, run.strip});
    render::state.gathered.pushBack(gathered);
}

void addSpriteRunSource(const SpriteRunSource& source)
{
    removeSpriteRunSource(source);
    render::state.sources.pushBack(source);
}

void removeSpriteRunSource(const SpriteRunSource& source)
{
    Vector<SpriteRunSource>& sources = render::state.sources;
    for (size_t i = 0; i < sources.size(); ++i)
    {
        if (sources[i].gather == source.gather && sources[i].user == source.user)
        {
            // Kept in order: sources gather as they were added.
            for (size_t j = i + 1; j < sources.size(); ++j)
            {
                sources[j - 1] = sources[j];
            }
            sources.popBack();
            return;
        }
    }
}

SpriteTexture spriteTexture(assets::AssetId texture)
{
    const render::TextureHandle handle = render::resolve(texture);
    if (handle.generation == 0)
    {
        return {};
    }
    const render::TextureSize size = render::textureSize(handle);
    const bool ready = render::isTextureReady(handle);
    return {.descriptor = render::textureDescriptor(handle),
            .width = size.width,
            .height = size.height,
            .pixelsPerUnit = render::texturePixelsPerUnit(handle),
            .ready = ready && size.width != 0 && size.height != 0,
            .loading = render::isTextureLoading(handle)};
}

bool isLit(uint32_t sortingLayer, bool unlit)
{
    return render::litIn(sortingLayer, unlit);
}

} // namespace crucible::render2d
