// Materials at runtime (ADR 0052): records loaded into the material buffer,
// their textures acquired, and their pipelines made while loading, never
// while drawing. A model's generated materials are made when it loads and
// freed with it.

#include "RenderInternal.h"

#include <crucible/Log.h>
#include <crucible/MaterialFile.h>
#include <crucible/Render.h>
#include <crucible/Shader.h>

#include "default.g.h" // DefaultMaterial

#include <slag/Slag.h>

#include <crucible/HashMap.h>

#include <algorithm>
#include <cstdio>
#include <cstring>

namespace crucible::render {

namespace {

using assets::AlphaMode;
using assets::MaterialInfo;
using assets::MaterialTexture;

// Room for tens of thousands of materials; a full buffer fails the load.
constexpr uint32_t materialBufferSize = 4u << 20;
constexpr uint32_t materialAlignment = 16;

// What decides a material's pipelines: its shader (zero for the engine's)
// and material type, its alpha mode, whether both faces are drawn, and
// whether it's outlined.
struct PipelineKey
{
    assets::AssetId shader;
    uint32_t type;
    AlphaMode alphaMode;
    bool doubleSided;
    bool outlined; // an outline width above 0 (ADR 0055)
    bool sprite;   // a sprite material (ADR 0171)
    assets::SpriteBlendMode blendMode;

    bool operator==(const PipelineKey&) const = default;
};

// A game's material shader (a .crshader with MTYP), loaded for its
// materials and kept until the renderer stops, with the pipelines made from
// it (shader hot reload, with the editor, will replace them).
struct GameShader
{
    ShaderFile* file = nullptr;
    Vector<uint8_t> types{MemoryTag::Render}; // the MTYP section
};

struct AssetIdHash
{
    uint64_t operator()(const assets::AssetId& id) const
    {
        uint64_t low, high;
        std::memcpy(&low, id.bytes, 8);
        std::memcpy(&high, id.bytes + 8, 8);
        return Hash<uint64_t>()(low ^ (high * 0x9e3779b97f4a7c15ull));
    }
};

struct PipelineEntry
{
    PipelineKey key{};
    MaterialPipelines pipelines{};
};

struct LoadedMaterial
{
    MaterialPipelines* pipelines = nullptr; // into the cache, which never moves an entry
    uint32_t offset = 0;                    // in the material buffer
    uint32_t size = 0;
    float alphaCutoff = 0;
    MaterialOutline outline{};
    assets::AssetId shader{}; // zero for the engine's
    uint32_t type = 0;
    // Acquired by asset ID (counted), rather than made for a model.
    bool acquired = false;
    uint32_t uses = 0;
    assets::AssetId asset{};
    Vector<TextureHandle> textures{MemoryTag::Render};
    // Its shader was reloaded with a type of another size: it draws as the
    // fallback until it's reloaded too (ADR 0072).
    bool mismatched = false;
    bool sprite = false; // a sprite material (ADR 0171)
    float maxOffset = 0; // the furthest it moves a vertex, in meters (ADR 0183)
    assets::SpriteBlendMode blendMode = assets::SpriteBlendMode::Alpha;
};

struct Slot
{
    LoadedMaterial* value = nullptr;
    uint32_t generation = 1;
};

struct FreeRange
{
    uint32_t offset;
    uint32_t size;
};

struct PendingFree
{
    FreeRange range;
    uint64_t after; // the work semaphore's value
};

struct Materials
{
    slag::GraphicsDevice* device = nullptr;
    slag::Buffer* buffer = nullptr;
    Vector<FreeRange> free{MemoryTag::Render};
    Vector<PendingFree> pending{MemoryTag::Render};
    Vector<Slot> slots{MemoryTag::Render};
    Vector<uint32_t> freeSlots{MemoryTag::Render};
    Vector<PipelineEntry*> pipelines{MemoryTag::Render};
    HashMap<assets::AssetId, GameShader*, AssetIdHash> shaders{MemoryTag::Render};
    HashMap<assets::AssetId, MaterialHandle, AssetIdHash> byAsset{MemoryTag::Render};
    MaterialHandle fallback{};
    uint32_t moving = 0; // loaded materials with a maxOffset
};

Materials state;

// ---------------------------------------------------------------------------
// The material buffer
// ---------------------------------------------------------------------------

void collectRanges()
{
    const slag::SemaphoreValue reached = lastWorkSignaled();
    const uint64_t done = reached.semaphore != nullptr ? reached.semaphore->value() : UINT64_MAX;
    for (size_t i = 0; i < state.pending.size();)
    {
        if (state.pending[i].after <= done)
        {
            state.free.pushBack(state.pending[i].range);
            state.pending.removeSwap(i);
        }
        else
        {
            ++i;
        }
    }
}

// First fit; UINT32_MAX when full.
uint32_t allocateRange(uint32_t size)
{
    size = (size + materialAlignment - 1) / materialAlignment * materialAlignment;
    collectRanges();
    for (size_t i = 0; i < state.free.size(); ++i)
    {
        FreeRange& range = state.free[i];
        if (range.size >= size)
        {
            const uint32_t offset = range.offset;
            range.offset += size;
            range.size -= size;
            if (range.size == 0)
            {
                state.free.removeSwap(i);
            }
            return offset;
        }
    }
    return UINT32_MAX;
}

// Frames already submitted may still read it, so it's reused once they're done.
void freeRange(uint32_t offset, uint32_t size)
{
    size = (size + materialAlignment - 1) / materialAlignment * materialAlignment;
    state.pending.pushBack({{offset, size}, lastWorkSignaled().value});
}

// ---------------------------------------------------------------------------
// Pipelines
// ---------------------------------------------------------------------------

Result<slag::Pipeline*> createPipeline(const char* shader, const char* vertexEntry, const char* pixelEntry,
                                       slag::GraphicsPipelineDesc desc)
{
    Result<ShaderFile*> file = loadShaderFile(engineShader(shader));
    if (!file)
    {
        log::warning("the embedded %s shader can't be read", shader);
        return file.status();
    }
    const int32_t vertex = findShaderEntry(*file.value(), vertexEntry);
    const int32_t pixel = pixelEntry != nullptr ? findShaderEntry(*file.value(), pixelEntry) : -1;
    if (vertex < 0 || (pixelEntry != nullptr && pixel < 0))
    {
        destroyShaderFile(file.value());
        return Status::InvalidData;
    }
    shaderStage(*file.value(), static_cast<uint32_t>(vertex), desc.vertex);
    if (pixel >= 0)
    {
        shaderStage(*file.value(), static_cast<uint32_t>(pixel), desc.pixel);
    }
    slag::Result<slag::Pipeline*> pipeline = state.device->createGraphicsPipeline(desc);
    destroyShaderFile(file.value());
    if (!pipeline)
    {
        return Status::Unsupported;
    }
    return pipeline.value();
}

void destroyPipelines(MaterialPipelines& pipelines)
{
    if (pipelines.depth != nullptr)
    {
        state.device->destroy(pipelines.depth);
    }
    if (pipelines.forward != nullptr)
    {
        state.device->destroy(pipelines.forward);
    }
    for (slag::Pipeline* pipeline : {pipelines.shadow, pipelines.transparent, pipelines.outline, pipelines.sprite,
                                     pipelines.spritePixel, pipelines.spritePick, pipelines.pick, pipelines.particle})
    {
        if (pipeline != nullptr)
        {
            state.device->destroy(pipeline);
        }
    }
    pipelines = {};
}

bool isZero(const assets::AssetId& id)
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

// A pipeline from a loaded game shader's entry points; depth only without a
// pixel shader.
Result<slag::Pipeline*> createGamePipeline(const ShaderFile& file, const char* vertexEntry, const char* pixelEntry,
                                           slag::GraphicsPipelineDesc desc)
{
    const int32_t vertex = findShaderEntry(file, vertexEntry);
    const int32_t pixel = pixelEntry != nullptr ? findShaderEntry(file, pixelEntry) : -1;
    if (vertex < 0 || (pixelEntry != nullptr && pixel < 0))
    {
        return Status::InvalidData;
    }
    shaderStage(file, static_cast<uint32_t>(vertex), desc.vertex);
    if (pixel >= 0)
    {
        shaderStage(file, static_cast<uint32_t>(pixel), desc.pixel);
    }
    slag::Result<slag::Pipeline*> pipeline = state.device->createGraphicsPipeline(desc);
    if (!pipeline)
    {
        return Status::Unsupported;
    }
    return pipeline.value();
}

// The name of material type `type` in a game shader's MTYP section, or empty.
std::string_view typeName(const GameShader& shader, uint32_t type, uint32_t* size = nullptr,
                          assets::MaterialKind* kind = nullptr, bool* movesVertices = nullptr,
                          bool* takesParticles = nullptr)
{
    const Vector<uint8_t>& types = shader.types;
    uint32_t count = 0;
    if (types.size() < 8)
    {
        return {};
    }
    std::memcpy(&count, types.data(), 4);
    if (type >= count || 8 + (type + 1) * sizeof(assets::MaterialTypeInfo) > types.size())
    {
        return {};
    }
    assets::MaterialTypeInfo info;
    std::memcpy(&info, types.data() + 8 + type * sizeof(info), sizeof(info));
    if (uint64_t{info.nameOffset} + info.nameLength > types.size())
    {
        return {};
    }
    if (size != nullptr)
    {
        *size = info.size;
    }
    if (kind != nullptr)
    {
        *kind = info.kind;
    }
    if (movesVertices != nullptr)
    {
        *movesVertices = info.movesVertices != 0;
    }
    if (takesParticles != nullptr)
    {
        *takesParticles = info.takesParticles != 0;
    }
    return {reinterpret_cast<const char*>(types.data()) + info.nameOffset, info.nameLength};
}

// Shadow maps (ADR 0054): conventional depth, nearer is less. Depth is
// clamped rather than clipped, so casters between the light and a cascade
// still cast, and biased by the surface's slope against shadow acne.
constexpr slag::DepthStencilState shadowDepth{
    .depthTest = true, .depthWrite = true, .depthCompareOp = slag::CompareOp::LessEqual};
constexpr float shadowDepthBias = 2.0f;
constexpr float shadowSlopeBias = 2.0f;

// A pipeline from the material's own entry points: a game shader's
// `materialVertex` (or `<Type>_vertex`, for a type that moves its vertices)
// and `<Type>_<suffix>` (none: depth only), or default.slang's
// `materialVertex` and `engineEntry`.
Result<slag::Pipeline*> materialPipeline(const PipelineKey& key, const char* suffix, const char* engineEntry,
                                         const slag::GraphicsPipelineDesc& desc)
{
    if (isZero(key.shader))
    {
        return createPipeline("default", "materialVertex", engineEntry, desc);
    }
    GameShader* const* found = state.shaders.find(key.shader);
    if (found == nullptr)
    {
        return Status::InvalidData;
    }
    bool moves = false;
    const std::string_view name = typeName(**found, key.type, nullptr, nullptr, &moves);
    if (name.empty())
    {
        return Status::InvalidData;
    }
    char entry[256], vertex[256];
    std::snprintf(entry, sizeof(entry), "%.*s_%s", static_cast<int>(name.size()), name.data(),
                  suffix != nullptr ? suffix : "");
    std::snprintf(vertex, sizeof(vertex), "%.*s_vertex", static_cast<int>(name.size()), name.data());
    return createGamePipeline(*(*found)->file, moves ? vertex : "materialVertex", suffix != nullptr ? entry : nullptr,
                              desc);
}

// The material's outline entries: `outlineVertex` (or
// `<Type>_outlineVertex`) and `<Type>_outline`, or
// default.slang's `outlineVertex` and `engineEntry`.
Result<slag::Pipeline*> materialOutlinePipeline(const PipelineKey& key, const char* engineEntry,
                                                const slag::GraphicsPipelineDesc& desc)
{
    if (isZero(key.shader))
    {
        return createPipeline("default", "outlineVertex", engineEntry, desc);
    }
    GameShader* const* found = state.shaders.find(key.shader);
    if (found == nullptr)
    {
        return Status::InvalidData;
    }
    bool moves = false;
    const std::string_view name = typeName(**found, key.type, nullptr, nullptr, &moves);
    if (name.empty())
    {
        return Status::InvalidData;
    }
    char entry[256], vertex[256];
    std::snprintf(entry, sizeof(entry), "%.*s_outline", static_cast<int>(name.size()), name.data());
    std::snprintf(vertex, sizeof(vertex), "%.*s_outlineVertex", static_cast<int>(name.size()), name.data());
    return createGamePipeline(*(*found)->file, moves ? vertex : "outlineVertex", entry, desc);
}

// Whether the material moves its vertices (ADR 0183).
bool movesVertices(const PipelineKey& key)
{
    GameShader* const* found = isZero(key.shader) ? nullptr : state.shaders.find(key.shader);
    bool moves = false;
    return found != nullptr && !typeName(**found, key.type, nullptr, nullptr, &moves).empty() && moves;
}

// Whether particles can be drawn with it (ADR 0185).
bool takesParticles(const PipelineKey& key)
{
    GameShader* const* found = isZero(key.shader) ? nullptr : state.shaders.find(key.shader);
    bool takes = false;
    return found != nullptr && !typeName(**found, key.type, nullptr, nullptr, nullptr, &takes).empty() && takes;
}

// Positions only: opaque materials' depth (ADR 0051).
Result<slag::Pipeline*> positionsPipeline(const slag::GraphicsPipelineDesc& desc)
{
    return createPipeline("mesh", "depthVertex", nullptr, desc);
}

// Stores a made pipeline, or reports why it couldn't be.
bool keep(Result<slag::Pipeline*> made, slag::Pipeline*& out, Status& failed)
{
    if (!made)
    {
        failed = made.status();
        return false;
    }
    out = made.value();
    return true;
}

// A sprite material's three (ADR 0171): its `<Type>_spriteVertex` with
// `_spritePixel` over the backbuffer and into a pixel camera's images, and
// with `_spritePick` into the Pick step's IDs and depths.
Result<void> createSpritePipelines(const PipelineKey& key, MaterialPipelines& out)
{
    GameShader* const* found = state.shaders.find(key.shader);
    if (found == nullptr)
    {
        return Status::InvalidData;
    }
    const std::string_view name = typeName(**found, key.type);
    char vertex[256], pixel[256], pick[256];
    std::snprintf(vertex, sizeof(vertex), "%.*s_spriteVertex", static_cast<int>(name.size()), name.data());
    std::snprintf(pixel, sizeof(pixel), "%.*s_spritePixel", static_cast<int>(name.size()), name.data());
    std::snprintf(pick, sizeof(pick), "%.*s_spritePick", static_cast<int>(name.size()), name.data());
    const slag::PixelFormat formats[] = {backbufferFormat};
    slag::GraphicsPipelineDesc direct{
        .rasterizer = {.cullMode = slag::CullMode::None}, .colorFormats = formats, .debugName = "Sprites"};
    spriteBlend(direct, key.blendMode, false);
    slag::GraphicsPipelineDesc small = direct;
    small.debugName = "PixelSprites";
    spriteBlend(small, key.blendMode, true);
    const slag::PixelFormat pickFormats[] = {slag::PixelFormat::R32Uint, slag::PixelFormat::R32Float};
    const slag::GraphicsPipelineDesc picks{
        .rasterizer = {.cullMode = slag::CullMode::None}, .colorFormats = pickFormats, .debugName = "SpritePick"};
    Status failed = Status::Ok;
    if (!keep(createGamePipeline(*(*found)->file, vertex, pixel, direct), out.sprite, failed) ||
        !keep(createGamePipeline(*(*found)->file, vertex, pixel, small), out.spritePixel, failed) ||
        !keep(createGamePipeline(*(*found)->file, vertex, pick, picks), out.spritePick, failed))
    {
        destroyPipelines(out);
        return failed;
    }
    return {};
}

Result<void> createPipelines(const PipelineKey& key, MaterialPipelines& out)
{
    out = {};
    if (key.sprite)
    {
        return createSpritePipelines(key, out);
    }
    const uint32_t samples = msaaSamples();
    // Clockwise front faces (ADR 0024); double-sided materials cull nothing.
    const slag::RasterizerState rasterizer{.cullMode = key.doubleSided ? slag::CullMode::None : slag::CullMode::Back,
                                           .frontCounterClockwise = false};
    slag::RasterizerState shadowRasterizer = rasterizer;
    shadowRasterizer.depthBias = shadowDepthBias;
    shadowRasterizer.depthBiasSlopeScale = shadowSlopeBias;
    shadowRasterizer.depthClip = false;
    const slag::PixelFormat shadows = shadowFormat();
    const slag::PixelFormat formats[] = {sceneColorFormat};
    const bool pbr = isZero(key.shader) && key.type == static_cast<uint32_t>(assets::DefaultMaterialType::Pbr);
    // Reverse-Z (ADR 0050): nearer is greater.
    const slag::GraphicsPipelineDesc prepass{
        .rasterizer = rasterizer,
        .depthStencil = {.depthTest = true, .depthWrite = true, .depthCompareOp = slag::CompareOp::Greater},
        .depthStencilFormat = sceneDepthFormat,
        .sampleCount = samples,
        .debugName = "DepthPrepass"};
    // The prepass wrote the depth; GreaterEqual rather than Equal, so a
    // last-bit difference between the two pipelines' positions can't drop
    // a pixel.
    slag::GraphicsPipelineDesc forward{
        .rasterizer = rasterizer,
        .depthStencil = {.depthTest = true, .depthWrite = false, .depthCompareOp = slag::CompareOp::GreaterEqual},
        .colorFormats = formats,
        .depthStencilFormat = sceneDepthFormat,
        .sampleCount = samples,
        .debugName = "Opaque"};
    const slag::GraphicsPipelineDesc shadow{.rasterizer = shadowRasterizer,
                                            .depthStencil = shadowDepth,
                                            .depthStencilFormat = shadows,
                                            .debugName = "Shadows"};
    // One that moves its vertices can't share the positions-only pipeline.
    const bool moves = movesVertices(key);
    auto depthOnly = [&](const slag::GraphicsPipelineDesc& desc) {
        return moves ? materialPipeline(key, nullptr, nullptr, desc) : positionsPipeline(desc);
    };
    Status failed = Status::Ok;
    bool made = true;
    switch (key.alphaMode)
    {
    case AlphaMode::Opaque:
        made = keep(depthOnly(prepass), out.depth, failed) &&
               keep(materialPipeline(key, "forward", pbr ? "pbrPixel" : "toonPixel", forward), out.forward, failed) &&
               (shadows == slag::PixelFormat::Undefined || keep(depthOnly(shadow), out.shadow, failed));
        break;
    case AlphaMode::Mask:
    {
        // Alpha-to-coverage (ADR 0004): the prepass's coverage decides which
        // samples the surface covers, and Opaque colors exactly those (the
        // same vertex shader, so Equal holds).
        slag::GraphicsPipelineDesc coverage = prepass;
        coverage.blend.alphaToCoverage = true;
        coverage.debugName = "DepthPrepass (alpha-to-coverage)";
        forward.depthStencil.depthCompareOp = slag::CompareOp::Equal;
        slag::GraphicsPipelineDesc clipped = shadow;
        clipped.debugName = "Shadows (alpha-tested)";
        made = keep(materialPipeline(key, "coverage", "coveragePixel", coverage), out.depth, failed) &&
               keep(materialPipeline(key, "forward", pbr ? "pbrPixel" : "toonPixel", forward), out.forward, failed) &&
               (shadows == slag::PixelFormat::Undefined ||
                keep(materialPipeline(key, "mask", "maskPixel", clipped), out.shadow, failed));
        break;
    }
    case AlphaMode::Blend:
    {
        // Transparent (ADR 0055): premultiplied alpha over what's there,
        // tested against the scene's depth but not writing it; no shadows.
        slag::GraphicsPipelineDesc transparent = forward;
        transparent.blend.targets[0] = {.blendEnable = true,
                                        .srcColorFactor = slag::BlendFactor::One,
                                        .destColorFactor = slag::BlendFactor::InvSrcAlpha,
                                        .srcAlphaFactor = slag::BlendFactor::One,
                                        .destAlphaFactor = slag::BlendFactor::InvSrcAlpha};
        transparent.debugName = "Transparent";
        made = keep(
            materialPipeline(key, "transparent", pbr ? "pbrTransparentPixel" : "toonTransparentPixel", transparent),
            out.transparent, failed);
        if (made && takesParticles(key))
        {
            // Its quads face wherever their batch says (ADR 0185).
            const GameShader& shader = **state.shaders.find(key.shader);
            const std::string_view name = typeName(shader, key.type);
            char pixel[256];
            std::snprintf(pixel, sizeof(pixel), "%.*s_particle", static_cast<int>(name.size()), name.data());
            slag::GraphicsPipelineDesc particle = transparent;
            particle.rasterizer.cullMode = slag::CullMode::None;
            particle.debugName = "Transparent (particles)";
            made = keep(createGamePipeline(*shader.file, "particleVertex", pixel, particle), out.particle, failed);
        }
        break;
    }
    }
    if (made && moves && key.alphaMode != AlphaMode::Blend)
    {
        // The Pick step's, as the editor's own (RenderSteps.cpp).
        const std::string_view name = typeName(**state.shaders.find(key.shader), key.type);
        char vertex[256], pixel[256];
        std::snprintf(vertex, sizeof(vertex), "%.*s_pickVertex", static_cast<int>(name.size()), name.data());
        std::snprintf(pixel, sizeof(pixel), "%.*s_pick", static_cast<int>(name.size()), name.data());
        const slag::PixelFormat pickFormats[] = {slag::PixelFormat::R32Uint, slag::PixelFormat::R32Float};
        const slag::GraphicsPipelineDesc picks{
            .depthStencil = {.depthTest = true, .depthWrite = true, .depthCompareOp = slag::CompareOp::GreaterEqual},
            .colorFormats = pickFormats,
            .depthStencilFormat = sceneDepthFormat,
            .debugName = "Pick"};
        made =
            keep(createGamePipeline(*(*state.shaders.find(key.shader))->file, vertex, pixel, picks), out.pick, failed);
    }
    // Inverted-hull outlines (ADR 0055): front faces culled, so only the
    // pushed-out back faces show around the mesh; depth written, so what's
    // drawn later stays behind them.
    if (made && key.outlined)
    {
        slag::GraphicsPipelineDesc outline = forward;
        outline.rasterizer.cullMode = slag::CullMode::Front;
        outline.depthStencil = {.depthTest = true, .depthWrite = true, .depthCompareOp = slag::CompareOp::GreaterEqual};
        outline.debugName = "Outlines";
        made = keep(materialOutlinePipeline(key, pbr ? "pbrOutlinePixel" : "toonOutlinePixel", outline), out.outline,
                    failed);
    }
    if (!made)
    {
        destroyPipelines(out);
        return failed;
    }
    return {};
}

Result<MaterialPipelines*> pipelinesFor(const PipelineKey& key)
{
    for (PipelineEntry* entry : state.pipelines)
    {
        if (entry->key == key)
        {
            return &entry->pipelines;
        }
    }
    auto* entry = create<PipelineEntry>(MemoryTag::Render);
    entry->key = key;
    if (Result<void> made = createPipelines(key, entry->pipelines); !made)
    {
        destroy(MemoryTag::Render, entry);
        return made.status();
    }
    state.pipelines.pushBack(entry);
    return &entry->pipelines;
}

// ---------------------------------------------------------------------------
// The table
// ---------------------------------------------------------------------------

// A game's material shader (.crshader) from its bytes.
Result<GameShader*> makeGameShader(std::span<const uint8_t> bytes)
{
    Result<binary::File*> opened = binary::parseFile(bytes, shaderFileKind, shaderFileVersion);
    if (!opened)
    {
        return opened.status();
    }
    auto* shader = create<GameShader>(MemoryTag::Render);
    const int32_t types = binary::findSection(*opened.value(), assets::shaderMaterialTypesTag);
    Status status = types < 0 ? Status::InvalidData : Status::Ok;
    if (status == Status::Ok)
    {
        shader->types.resize(binary::sectionInfo(*opened.value(), static_cast<uint32_t>(types)).size);
        status = binary::readSection(*opened.value(), static_cast<uint32_t>(types), shader->types.span()).status();
    }
    binary::closeFile(opened.value());
    Result<ShaderFile*> file = status == Status::Ok ? loadShaderFile(bytes) : Result<ShaderFile*>(status);
    if (!file)
    {
        destroy(MemoryTag::Render, shader);
        return file.status();
    }
    shader->file = file.value();
    return shader;
}

void destroyGameShader(GameShader* shader)
{
    destroyShaderFile(shader->file);
    destroy(MemoryTag::Render, shader);
}

// A game's material shader, read through the asset reader on first use.
Result<GameShader*> loadGameShader(const assets::AssetId& id)
{
    if (GameShader** found = state.shaders.find(id))
    {
        return *found;
    }
    Vector<uint8_t> bytes(MemoryTag::Render);
    if (Status read = readAsset(id, bytes); read != Status::Ok)
    {
        log::warning("a material's shader couldn't be read (status %d)", static_cast<int>(read));
        return read;
    }
    Result<GameShader*> made = makeGameShader(bytes.span());
    if (made)
    {
        state.shaders.insertOrAssign(id, made.value());
    }
    return made;
}

LoadedMaterial* find(MaterialHandle handle)
{
    return handle.index < state.slots.size() && state.slots[handle.index].value != nullptr &&
                   state.slots[handle.index].generation == handle.generation
               ? state.slots[handle.index].value
               : nullptr;
}

MaterialHandle add(LoadedMaterial* material)
{
    uint32_t index;
    if (!state.freeSlots.empty())
    {
        index = state.freeSlots.back();
        state.freeSlots.popBack();
    }
    else
    {
        index = static_cast<uint32_t>(state.slots.size());
        state.slots.pushBack({});
    }
    state.slots[index].value = material;
    return {index, state.slots[index].generation};
}

void releaseMaterial(LoadedMaterial* material)
{
    state.moving -= material->maxOffset > 0 ? 1 : 0;
    freeRange(material->offset, material->size);
    for (TextureHandle texture : material->textures)
    {
        releaseTexture(texture);
    }
    destroy(MemoryTag::Render, material);
}

} // namespace

Result<void> startMaterials(slag::GraphicsDevice& device)
{
    state.device = &device;
    slag::Result<slag::Buffer*> buffer =
        device.createBuffer({.size = materialBufferSize,
                             .placement = slag::Placement::automatic(slag::MemoryKind::Upload),
                             .debugName = "crucible materials"});
    if (!buffer)
    {
        return Status::OutOfDeviceMemory;
    }
    state.buffer = buffer.value();
    device.writeRawBuffer(materialBufferDescriptor, {.buffer = state.buffer, .size = materialBufferSize});
    state.free.pushBack({0, materialBufferSize});

    // Slots without a material (or with one out of range) draw white toon.
    shaders::DefaultMaterial white{};
    white.baseColor = {1, 1, 1, 1};
    white.roughness = 1;
    white.normalScale = 1;
    white.occlusionStrength = 1;
    MaterialInfo info{};
    info.type = static_cast<uint32_t>(assets::DefaultMaterialType::Toon);
    info.parameterSize = sizeof(white);
    Result<MaterialHandle> fallback =
        createMaterial(info, {reinterpret_cast<const uint8_t*>(&white), sizeof(white)}, {});
    if (!fallback)
    {
        return fallback.status();
    }
    state.fallback = fallback.value();
    return {};
}

void stopMaterials()
{
    if (state.device == nullptr)
    {
        return;
    }
    destroyMaterial(state.fallback);
    for (Slot& slot : state.slots)
    {
        if (slot.value != nullptr)
        {
            releaseMaterial(slot.value);
        }
    }
    for (PipelineEntry* entry : state.pipelines)
    {
        destroyPipelines(entry->pipelines);
        destroy(MemoryTag::Render, entry);
    }
    for (auto& entry : state.shaders)
    {
        destroyGameShader(entry.value);
    }
    if (state.buffer != nullptr)
    {
        state.device->destroy(state.buffer); // the renderer waited for the GPU
    }
    state = Materials{};
}

Result<MaterialHandle> createMaterial(const MaterialInfo& info, std::span<const uint8_t> parameters,
                                      std::span<const MaterialTexture> textures)
{
    if (state.device == nullptr)
    {
        return Status::Unsupported;
    }
    assets::AssetId shader;
    std::memcpy(shader.bytes, info.shader, 16);
    assets::MaterialKind kind = assets::MaterialKind::Mesh;
    if (isZero(shader))
    {
        // The engine's two types.
        if (info.type > static_cast<uint32_t>(assets::DefaultMaterialType::Pbr) ||
            parameters.size() != sizeof(shaders::DefaultMaterial))
        {
            return Status::InvalidData;
        }
    }
    else
    {
        Result<GameShader*> loaded = loadGameShader(shader);
        if (!loaded)
        {
            return loaded.status();
        }
        uint32_t size = 0;
        if (typeName(*loaded.value(), info.type, &size, &kind).empty() || parameters.size() != size)
        {
            log::warning("a material doesn't match its shader's material type (reimport it)");
            return Status::InvalidData;
        }
    }
    const bool sprite = kind == assets::MaterialKind::Sprite;
    const PipelineKey key = sprite
                                ? PipelineKey{.shader = shader,
                                              .type = info.type,
                                              .alphaMode = AlphaMode::Opaque,
                                              .doubleSided = false,
                                              .outlined = false,
                                              .sprite = true,
                                              .blendMode = info.blendMode}
                                : PipelineKey{.shader = shader,
                                              .type = info.type,
                                              .alphaMode = info.alphaMode,
                                              .doubleSided = info.doubleSided != 0,
                                              .outlined = info.alphaMode != AlphaMode::Blend && info.outlineWidth > 0,
                                              .sprite = false,
                                              .blendMode = assets::SpriteBlendMode::Alpha};
    Result<MaterialPipelines*> pipelines = pipelinesFor(key);
    if (!pipelines)
    {
        return pipelines.status();
    }

    auto* material = create<LoadedMaterial>(MemoryTag::Render);
    material->pipelines = pipelines.value();
    material->size = static_cast<uint32_t>(parameters.size());
    material->alphaCutoff = info.alphaMode == AlphaMode::Mask ? info.alphaCutoff : 0.0f;
    material->outline = {std::max(info.outlineWidth, 0.0f),
                         {info.outlineColor[0], info.outlineColor[1], info.outlineColor[2]},
                         std::clamp(info.outlineTint, 0.0f, 1.0f)};
    material->shader = shader;
    material->type = info.type;
    material->sprite = sprite;
    material->blendMode = key.blendMode;
    material->offset = allocateRange(material->size);
    if (material->offset == UINT32_MAX)
    {
        destroy(MemoryTag::Render, material);
        log::warning("the material buffer is full");
        return Status::OutOfDeviceMemory;
    }
    // Parameters with each texture's slot written in; a texture that can't
    // be had reads as none.
    auto* target = static_cast<uint8_t*>(state.buffer->mappedData()) + material->offset;
    std::memcpy(target, parameters.data(), parameters.size());
    for (const MaterialTexture& texture : textures)
    {
        if (texture.offset + sizeof(uint32_t) > parameters.size())
        {
            continue;
        }
        assets::AssetId id;
        std::memcpy(id.bytes, texture.texture, 16);
        uint32_t slot = 0;
        if (Result<TextureHandle> acquired = acquireTexture(id))
        {
            material->textures.pushBack(acquired.value());
            slot = textureSlot(acquired.value()); // written once it's loaded (ADR 0099)
        }
        std::memcpy(target + texture.offset, &slot, sizeof(slot));
    }
    if (movesVertices(key) && info.maxOffset > 0)
    {
        material->maxOffset = info.maxOffset;
        ++state.moving;
    }
    return add(material);
}

void destroyMaterial(MaterialHandle handle)
{
    if (LoadedMaterial* material = find(handle))
    {
        if (material->acquired)
        {
            state.byAsset.erase(material->asset);
        }
        releaseMaterial(material);
        state.slots[handle.index].value = nullptr;
        ++state.slots[handle.index].generation;
        state.freeSlots.pushBack(handle.index);
    }
}

float materialMaxOffset(MaterialHandle handle)
{
    const LoadedMaterial* material = find(handle);
    return material != nullptr && !material->mismatched ? material->maxOffset : 0.0f;
}

bool anyMaterialMoves()
{
    return state.moving > 0;
}

bool isMaterialReady(MaterialHandle handle)
{
    const LoadedMaterial* material = find(handle);
    if (material == nullptr)
    {
        return false;
    }
    for (TextureHandle texture : material->textures)
    {
        if (!isTextureReady(texture))
        {
            return false;
        }
    }
    return true;
}

MaterialDraw materialDraw(MaterialHandle handle)
{
    const LoadedMaterial* material = find(handle);
    if (material == nullptr || material->mismatched || material->sprite)
    {
        material = find(state.fallback);
    }
    return {material->pipelines, material->offset, material->alphaCutoff, material->outline};
}

SpriteMaterialDraw spriteMaterialDraw(MaterialHandle handle)
{
    const LoadedMaterial* material = find(handle);
    if (material == nullptr || material->mismatched || !material->sprite)
    {
        return {nullptr, 0, assets::SpriteBlendMode::Alpha};
    }
    return {material->pipelines, material->offset, material->blendMode};
}

void spriteBlend(slag::GraphicsPipelineDesc& desc, assets::SpriteBlendMode mode, bool pixel)
{
    slag::ColorTargetBlend& target = desc.blend.targets[0];
    target.blendEnable = true;
    // Alpha is coverage in a pixel camera's images: Alpha adds to it,
    // Additive and Multiply leave it (glow over nothing stays see-through).
    target.srcAlphaFactor =
        pixel && mode == assets::SpriteBlendMode::Alpha ? slag::BlendFactor::One : slag::BlendFactor::Zero;
    target.destAlphaFactor =
        pixel && mode == assets::SpriteBlendMode::Alpha ? slag::BlendFactor::InvSrcAlpha : slag::BlendFactor::One;
    switch (mode)
    {
    case assets::SpriteBlendMode::Alpha:
        target.srcColorFactor = slag::BlendFactor::SrcAlpha;
        target.destColorFactor = slag::BlendFactor::InvSrcAlpha;
        break;
    case assets::SpriteBlendMode::Additive:
        target.srcColorFactor = slag::BlendFactor::SrcAlpha;
        target.destColorFactor = slag::BlendFactor::One;
        break;
    case assets::SpriteBlendMode::Multiply:
        // The shader writes lerp(white, color, alpha) (sprite.slang).
        target.srcColorFactor = slag::BlendFactor::Zero;
        target.destColorFactor = slag::BlendFactor::SrcColor;
        break;
    }
}

Result<void> rebuildMaterialPipelines()
{
    for (PipelineEntry* entry : state.pipelines)
    {
        destroyPipelines(entry->pipelines);
        if (Result<void> made = createPipelines(entry->key, entry->pipelines); !made)
        {
            return made;
        }
    }
    return {};
}

Result<MaterialHandle> createMaterialFromRecords(std::span<const uint8_t> section, uint32_t index)
{
    if (section.size() < uint64_t{index + 1} * sizeof(MaterialInfo))
    {
        return Status::InvalidData;
    }
    MaterialInfo info;
    std::memcpy(&info, section.data() + index * sizeof(info), sizeof(info));
    const uint64_t textureBytes = uint64_t{info.textureCount} * sizeof(MaterialTexture);
    if (uint64_t{info.parameterOffset} + info.parameterSize > section.size() ||
        info.textureOffset + textureBytes > section.size())
    {
        return Status::InvalidData;
    }
    Vector<MaterialTexture> textures(MemoryTag::Render);
    textures.resize(info.textureCount);
    if (textureBytes != 0)
    {
        std::memcpy(textures.data(), section.data() + info.textureOffset, textureBytes);
    }
    return createMaterial(info, section.subspan(info.parameterOffset, info.parameterSize), textures.span());
}

namespace {

// A .crmat's material records (its MTLS section), through the reader.
Status readMaterialRecords(const assets::AssetId& id, Vector<uint8_t>& section)
{
    Vector<uint8_t> bytes(MemoryTag::Render);
    if (Status read = readAsset(id, bytes); read != Status::Ok)
    {
        return read;
    }
    Result<binary::File*> opened =
        binary::parseFile(bytes.span(), assets::materialFileKind, assets::materialFileVersion);
    if (!opened)
    {
        return Status::InvalidData;
    }
    const int32_t index = binary::findSection(*opened.value(), assets::meshMaterialsTag);
    Status status = index < 0 ? Status::InvalidData : Status::Ok;
    if (status == Status::Ok)
    {
        section.resize(binary::sectionInfo(*opened.value(), static_cast<uint32_t>(index)).size);
        status = binary::readSection(*opened.value(), static_cast<uint32_t>(index), section.span()).status();
    }
    binary::closeFile(opened.value());
    return status;
}

} // namespace

Result<MaterialHandle> acquireMaterial(assets::AssetId id)
{
    if (state.device == nullptr)
    {
        return Status::Unsupported;
    }
    if (MaterialHandle* found = state.byAsset.find(id))
    {
        ++find(*found)->uses;
        return *found;
    }
    Vector<uint8_t> section(MemoryTag::Render);
    if (Status read = readMaterialRecords(id, section); read != Status::Ok)
    {
        return read;
    }
    Result<MaterialHandle> made = createMaterialFromRecords(section.span(), 0);
    if (!made)
    {
        return made.status();
    }
    LoadedMaterial& material = *find(made.value());
    material.acquired = true;
    material.uses = 1;
    material.asset = id;
    state.byAsset.insertOrAssign(id, made.value());
    return made.value();
}

void releaseMaterial(MaterialHandle handle)
{
    LoadedMaterial* material = find(handle);
    if (material == nullptr)
    {
        return; // stale or none
    }
    if (!material->acquired)
    {
        log::warning("releaseMaterial on a material that wasn't acquired; ignored");
        return;
    }
    if (--material->uses == 0)
    {
        destroyMaterial(handle);
    }
}

Result<void> setMaterialParameters(MaterialHandle handle, std::span<const uint8_t> parameters)
{
    LoadedMaterial* material = find(handle);
    if (material == nullptr)
    {
        return Status::NotFound;
    }
    if (parameters.size() != material->size)
    {
        return Status::InvalidData;
    }
    // A fresh copy, so frames in flight keep reading the old one, which is
    // freed once they're done.
    const uint32_t offset = allocateRange(material->size);
    if (offset == UINT32_MAX)
    {
        log::warning("the material buffer is full");
        return Status::OutOfDeviceMemory;
    }
    std::memcpy(static_cast<uint8_t*>(state.buffer->mappedData()) + offset, parameters.data(), parameters.size());
    freeRange(material->offset, material->size);
    material->offset = offset;
    return {};
}

uint32_t materialParameters(MaterialHandle handle, std::span<uint8_t> into)
{
    const LoadedMaterial* material = find(handle);
    if (material == nullptr)
    {
        return 0;
    }
    // Upload memory: slow to read, but a material is a few dozen bytes.
    std::memcpy(into.data(), static_cast<const uint8_t*>(state.buffer->mappedData()) + material->offset,
                std::min<size_t>(into.size(), material->size));
    return material->size;
}

assets::AssetId materialShader(MaterialHandle handle)
{
    const LoadedMaterial* material = find(handle);
    return material != nullptr ? material->shader : assets::AssetId{};
}

std::string_view materialTypeName(MaterialHandle handle)
{
    const LoadedMaterial* material = find(handle);
    if (material == nullptr)
    {
        return {};
    }
    if (isZero(material->shader))
    {
        return material->type == static_cast<uint32_t>(assets::DefaultMaterialType::Pbr) ? "DefaultPbr" : "DefaultToon";
    }
    GameShader* const* shader = state.shaders.find(material->shader);
    return shader != nullptr ? typeName(**shader, material->type) : std::string_view();
}

// ---------------------------------------------------------------------------
// Reloading (ADR 0072)
// ---------------------------------------------------------------------------

Result<bool> reloadMaterialAsset(const assets::AssetId& id)
{
    const MaterialHandle* found = state.byAsset.find(id);
    if (found == nullptr)
    {
        return false;
    }
    const MaterialHandle handle = *found;
    Vector<uint8_t> section(MemoryTag::Render);
    if (Status read = readMaterialRecords(id, section); read != Status::Ok)
    {
        return read;
    }
    Result<MaterialHandle> made = createMaterialFromRecords(section.span(), 0);
    if (!made)
    {
        return made.status();
    }
    waitForReload();
    // The new material into the old one's slot, keeping its uses; the slot
    // it was made in goes back.
    LoadedMaterial* fresh = find(made.value());
    LoadedMaterial* old = find(handle);
    fresh->acquired = true;
    fresh->uses = old->uses;
    fresh->asset = id;
    state.slots[handle.index].value = fresh;
    state.slots[made.value().index].value = nullptr;
    ++state.slots[made.value().index].generation;
    state.freeSlots.pushBack(made.value().index);
    releaseMaterial(old);
    return true;
}

Result<bool> reloadGameShader(const assets::AssetId& id)
{
    GameShader** found = state.shaders.find(id);
    if (found == nullptr)
    {
        return false;
    }
    GameShader* old = *found;
    Vector<uint8_t> bytes(MemoryTag::Render);
    if (Status read = readAsset(id, bytes); read != Status::Ok)
    {
        return read;
    }
    Result<GameShader*> made = makeGameShader(bytes.span());
    if (!made)
    {
        return made.status();
    }
    // Every pipeline made from it, made again from the new one before any
    // old one goes, so a shader that fails leaves the old ones drawing.
    state.shaders.insertOrAssign(id, made.value());
    Vector<PipelineEntry*> entries(MemoryTag::Render);
    Vector<MaterialPipelines> fresh(MemoryTag::Render);
    for (PipelineEntry* entry : state.pipelines)
    {
        if (entry->key.shader != id)
        {
            continue;
        }
        MaterialPipelines pipelines{};
        if (Result<void> created = createPipelines(entry->key, pipelines); !created)
        {
            for (MaterialPipelines& unused : fresh)
            {
                destroyPipelines(unused);
            }
            state.shaders.insertOrAssign(id, old);
            destroyGameShader(made.value());
            return created.status();
        }
        entries.pushBack(entry);
        fresh.pushBack(pipelines);
    }
    waitForReload();
    for (size_t i = 0; i < entries.size(); ++i)
    {
        destroyPipelines(entries[i]->pipelines);
        entries[i]->pipelines = fresh[i];
    }
    destroyGameShader(old);
    // Materials whose type changed size can't be read with the new layout
    // until they're reimported and reloaded themselves.
    uint32_t mismatched = 0;
    for (Slot& slot : state.slots)
    {
        if (slot.value != nullptr && slot.value->shader == id)
        {
            uint32_t size = 0;
            slot.value->mismatched =
                typeName(*made.value(), slot.value->type, &size).empty() || size != slot.value->size;
            mismatched += slot.value->mismatched ? 1 : 0;
        }
    }
    if (mismatched > 0)
    {
        log::warning("%u materials no longer match their reloaded shader; they draw as the fallback "
                     "until they're reimported",
                     mismatched);
    }
    return true;
}

} // namespace crucible::render
