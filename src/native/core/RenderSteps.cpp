// The default render steps (ADR 0048, 0051 to 0055): DepthPrepass draws the
// draw list's depth into SceneDepth; LightClustering lists each cluster's
// lights; Shadows draws the sun's cascades and the atlas tiles that changed;
// Opaque clears SceneColor to renderFrame's color and draws each submesh with
// its material, testing against the prepass's depth; Outlines draws outlined
// materials' inverted hulls; Sky fills what's left;
// Transparent blends what's see-through, farthest first; Bloom filters a glow
// from SceneColor; Tonemap finishes each sample (exposure, bloom,
// tonemapping, grading) and averages them into the backbuffer. SceneColor
// and SceneDepth are MSAA transients at msaaSamples().

#include "RenderInternal.h"

#include <crucible/DebugLines.h>
#include <crucible/Lights.h>
#include <crucible/Log.h>
#include <crucible/Render.h>
#include <crucible/Shader.h>

#include <algorithm>
#include <array>
#include <cstdio>
#include <cstring>

namespace crucible::render {

namespace {

uint32_t samples = 4;

} // namespace

// The pipeline built from an embedded shader's entry points.
Result<slag::Pipeline*> createStepPipeline(slag::GraphicsDevice& device, const char* shader, const char* vertexEntry,
                                           const char* pixelEntry, slag::GraphicsPipelineDesc desc)
{
    Result<ShaderFile*> file = loadShaderFile(engineShader(shader));
    if (!file)
    {
        log::warning("the embedded %s shader can't be read", shader);
        return file.status();
    }
    const int32_t vertex = findShaderEntry(*file.value(), vertexEntry);
    const int32_t pixel = findShaderEntry(*file.value(), pixelEntry);
    if (vertex < 0 || pixel < 0)
    {
        destroyShaderFile(file.value());
        return Status::InvalidData;
    }
    shaderStage(*file.value(), static_cast<uint32_t>(vertex), desc.vertex);
    shaderStage(*file.value(), static_cast<uint32_t>(pixel), desc.pixel);
    slag::Result<slag::Pipeline*> pipeline = device.createGraphicsPipeline(desc);
    destroyShaderFile(file.value());
    if (!pipeline)
    {
        return Status::Unsupported;
    }
    return pipeline.value();
}

namespace {

void destroyPipeline(slag::GraphicsDevice& device, void* userData)
{
    auto*& pipeline = *static_cast<slag::Pipeline**>(userData);
    if (pipeline != nullptr)
    {
        device.destroy(pipeline);
        pipeline = nullptr;
    }
}

// One submesh of one batch, with the pipeline it draws with.
struct Draw
{
    const DrawBatch* batch;
    uint32_t submesh;
    slag::Pipeline* pipeline;
    uint32_t material; // byte offset in the material buffer
    float alphaCutoff;
    MaterialOutline outline;
    uint32_t instance = UINT32_MAX;          // one instance (sorted transparency); else the whole batch
    float distance = 0;                      // sorted transparency: the instance's view depth
    slag::Pipeline* pick = nullptr;          // a moving material's own (ADR 0183)
    const ParticleDraw* particles = nullptr; // a particle batch (ADR 0185), and no `batch`
};

enum class Pass : uint8_t
{
    Depth,
    Forward,
    Shadow,
    Transparent,
    Outline,
};

// The draws ordered by pipeline, those with the same one kept in order: a
// counting sort, since a frame has thousands of draws and few pipelines.
void groupByPipeline(Vector<Draw>& draws)
{
    struct Group
    {
        slag::Pipeline* pipeline;
        uint32_t count;
    };
    static Vector<Group> groups{MemoryTag::Render};
    static Vector<Draw> grouped{MemoryTag::Render};
    groups.clear();
    auto groupOf = [](slag::Pipeline* pipeline) {
        return std::find_if(groups.begin(), groups.end(),
                            [pipeline](const Group& group) { return group.pipeline == pipeline; });
    };
    for (const Draw& draw : draws)
    {
        if (Group* group = groupOf(draw.pipeline); group != groups.end())
        {
            ++group->count;
        }
        else
        {
            groups.pushBack({draw.pipeline, 1});
        }
    }
    if (groups.size() < 2)
    {
        return;
    }
    std::sort(groups.begin(), groups.end(), [](const Group& a, const Group& b) { return a.pipeline < b.pipeline; });
    uint32_t first = 0;
    for (Group& group : groups)
    {
        const uint32_t count = group.count;
        group.count = first; // where its next draw goes
        first += count;
    }
    grouped.resize(draws.size());
    for (const Draw& draw : draws)
    {
        grouped[groupOf(draw.pipeline)->count++] = draw;
    }
    std::copy(grouped.begin(), grouped.end(), draws.begin());
}

// Every batch's submeshes, ordered by pipeline so the GPU switches state as
// little as possible; kept per step, reused frame to frame.
void gatherDraws(const DrawList& draws, Pass kind, Vector<Draw>& out)
{
    out.clear();
    for (const DrawBatch& batch : draws.batches)
    {
        if (kind == Pass::Transparent && batch.placings != 0)
        {
            continue; // no blended mesh batches (ADR 0183); DrawList.cpp warned
        }
        const MeshData& model = *batch.model;
        const assets::MeshEntry& mesh = model.meshes[batch.mesh];
        const assets::MeshLod& lod = model.lods[mesh.lodOffset + batch.lod];
        for (uint32_t submesh = 0; submesh < mesh.submeshCount; ++submesh)
        {
            const assets::MeshRange& range = model.ranges[lod.rangeOffset + submesh];
            if (range.indexCount == 0)
            {
                continue;
            }
            const MaterialHandle handle =
                batch.materialOverride.generation != 0 ? batch.materialOverride
                : range.material >= 0 && static_cast<size_t>(range.material) < batch.materials.size()
                    ? batch.materials[static_cast<size_t>(range.material)]
                    : MaterialHandle{};
            const MaterialDraw material = materialDraw(handle);
            slag::Pipeline* pipeline = kind == Pass::Depth         ? material.pipelines->depth
                                       : kind == Pass::Forward     ? material.pipelines->forward
                                       : kind == Pass::Shadow      ? material.pipelines->shadow
                                       : kind == Pass::Transparent ? material.pipelines->transparent
                                                                   : material.pipelines->outline;
            if (pipeline != nullptr)
            {
                out.pushBack({&batch, submesh, pipeline, material.offset, material.alphaCutoff, material.outline,
                              UINT32_MAX, 0, material.pipelines->pick});
            }
        }
    }
    groupByPipeline(out);
}

// A particle batch, its pipeline bound (ADR 0185). DrawConstants as
// material.slang's particleVertexMain reads them.
void recordParticles(slag::CommandBuffer* commands, const DrawList& draws, const ParticleDraw& particles)
{
    DrawConstants constants{};
    constants.instances = draws.particleQuads;
    constants.positions = particles.first;
    constants.materials = materialBufferDescriptor;
    constants.material = particles.material;
    constants.data = {static_cast<float>(particles.columns), static_cast<float>(particles.rows),
                      static_cast<float>(particles.facing), particles.strip ? 1.0f : 0.0f};
    commands->pushConstants(&constants, sizeof(constants));
    // Six vertices each rather than instances of four: hardware fills its
    // vertex batches badly with instances that small.
    commands->draw(particles.count * 6, 1);
}

void recordDraws(slag::CommandBuffer* commands, const DrawList& draws, const Vector<Draw>& list)
{
    slag::Pipeline* bound = nullptr;
    const MeshData* indexed = nullptr; // whose indices are bound, and their size
    uint32_t indexSize = 0;
    for (const Draw& draw : list)
    {
        if (draw.pipeline != bound)
        {
            commands->bindPipeline(draw.pipeline);
            bound = draw.pipeline;
        }
        if (draw.particles != nullptr)
        {
            recordParticles(commands, draws, *draw.particles);
            continue;
        }
        const DrawBatch& batch = *draw.batch;
        const MeshData& model = *batch.model;
        const assets::MeshEntry& mesh = model.meshes[batch.mesh];
        const assets::MeshRange& range =
            model.ranges[model.lods[mesh.lodOffset + batch.lod].rangeOffset + draw.submesh];
        if (&model != indexed || mesh.indexSize != indexSize)
        {
            commands->bindIndexBuffer(model.buffer, model.indices.offset, model.indices.size,
                                      mesh.indexSize == 2 ? slag::IndexFormat::Uint16 : slag::IndexFormat::Uint32);
            indexed = &model;
            indexSize = mesh.indexSize;
        }
        const uint64_t first = mesh.vertexOffset;
        const bool skinned = batch.deformedOffset != UINT32_MAX && draws.deformed != 0;
        const bool floatUv0 = (model.info.floatUvs & 1) != 0;
        const bool floatUv1 = (model.info.floatUvs & 2) != 0;
        DrawConstants constants{};
        constants.model = model.descriptor;
        constants.positions = static_cast<uint32_t>(model.positions.offset + first * 12);
        constants.normals = static_cast<uint32_t>(model.normals.offset + first * 4);
        constants.tangents = static_cast<uint32_t>(model.tangents.offset + first * 8);
        constants.uv0 = static_cast<uint32_t>(model.uv0.offset + first * (floatUv0 ? 8 : 4));
        constants.uv1 = static_cast<uint32_t>(model.uv1.offset + first * (floatUv1 ? 8 : 4));
        constants.colors = static_cast<uint32_t>(model.colors.offset + first * 4);
        constants.attributes = mesh.attributes;
        constants.floatUvs = model.info.floatUvs;
        // A mesh batch's own placings (ADR 0183), or the frame's instances.
        constants.instances = batch.placings != 0 ? batch.placings : draws.instances;
        constants.transforms = batch.placings != 0 ? 0 : draws.transforms;
        constants.entity = batch.entity;
        constants.data = batch.data;
        constants.shrinkEnd = batch.shrinkEnd;
        constants.shrinkScale = batch.shrinkScale;
        constants.materials = materialBufferDescriptor;
        constants.material = draw.material;
        constants.alphaCutoff = draw.alphaCutoff;
        constants.outlineNormals = static_cast<uint32_t>(model.outlineNormals.offset + first * 4);
        constants.outlineWidth = draw.outline.width;
        constants.outlineColor = draw.outline.color;
        constants.outlineTint = draw.outline.tint;
        if (skinned)
        {
            // Those four streams from the skinned vertices (ADR 0080).
            const uint32_t count = draws.skinnedVertexCount;
            const uint64_t at = batch.deformedOffset;
            constants.deformed = draws.deformed;
            constants.positions = static_cast<uint32_t>(at * 12);
            constants.normals = static_cast<uint32_t>(skinnedNormalsOffset(count) + at * 4);
            constants.tangents = static_cast<uint32_t>(skinnedTangentsOffset(count) + at * 8);
            constants.outlineNormals = static_cast<uint32_t>(skinnedOutlineNormalsOffset(count) + at * 4);
        }
        commands->pushConstants(&constants, sizeof(constants));
        const bool one = draw.instance != UINT32_MAX;
        commands->drawIndexed(range.indexCount, one ? 1 : batch.instanceCount, range.indexByteOffset / mesh.indexSize,
                              0, one ? draw.instance : batch.firstInstance);
    }
}

uint32_t viewSize()
{
    return (sizeof(ViewConstants) + slag::alignment::constantBuffer - 1) / slag::alignment::constantBuffer *
           slag::alignment::constantBuffer;
}

// ---------------------------------------------------------------------------
// Skinning (ADR 0080)
// ---------------------------------------------------------------------------

// A pass drawing meshes reads the skinned vertices, when there are any, so
// the graph orders it after Skinning's writes.
void useSkinned(RenderStepContext& context, slag::rendergraph::PassBuilder& pass)
{
    const slag::rendergraph::RenderGraphBuffer skinned = publishedBuffer(context, skinnedVerticesKey());
    if (skinned.index != UINT32_MAX)
    {
        pass.use(skinned, slag::rendergraph::Usage::ShaderRead);
    }
}

slag::Pipeline* skinningPipeline = nullptr;

Result<void> prepareSkinning(slag::GraphicsDevice& device, void*)
{
    Result<ShaderFile*> file = loadShaderFile(engineShader("skinning"));
    if (!file)
    {
        return file.status();
    }
    const int32_t entry = findShaderEntry(*file.value(), "skinVertices");
    if (entry < 0)
    {
        destroyShaderFile(file.value());
        return Status::InvalidData;
    }
    slag::ShaderStage stage;
    shaderStage(*file.value(), static_cast<uint32_t>(entry), stage);
    slag::Result<slag::Pipeline*> pipeline = device.createComputePipeline({.compute = stage, .debugName = "Skinning"});
    destroyShaderFile(file.value());
    if (!pipeline)
    {
        return Status::Unsupported;
    }
    skinningPipeline = pipeline.value();
    return {};
}

// Every skinned instance the view or its shadows draw, deformed by its
// palette into the frame's skinned vertices: one dispatch each.
void addSkinning(RenderStepContext& context, void*)
{
    const DrawList& draws = context.draws;
    if (draws.skinned.empty() || draws.skinnedVertexCount == 0)
    {
        return;
    }
    const uint32_t count = draws.skinnedVertexCount;
    const slag::rendergraph::RenderGraphBuffer skinned =
        context.graph.createTransientBuffer({.size = skinnedVerticesSize(count), .debugName = "SkinnedVertices"});
    context.publish(skinnedVerticesKey(), skinned);
    const uint32_t rwSlot = surfaceDescriptor(context, rwSkinnedVerticesDescriptor);
    const uint32_t readSlot = surfaceDescriptor(context, skinnedVerticesDescriptor);
    const std::span<const SkinnedInstance> instances = draws.skinned;
    const uint32_t palettes = draws.palettes;
    slag::GraphicsDevice* device = &context.device;
    context.graph.addPass(
        "Skinning", slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) { pass.use(skinned, slag::rendergraph::Usage::ShaderWrite); },
        [=](slag::rendergraph::PassContext& pass, slag::CommandBuffer* commands) {
            const uint32_t frame = pass.frameSlot();
            const slag::RawBufferDescriptor view{.buffer = pass.buffer(skinned), .size = skinnedVerticesSize(count)};
            device->writeRWRawBuffer(rwSlot + frame, view);
            device->writeRawBuffer(readSlot + frame, view);
            struct SkinConstants
            {
                uint32_t model, palettes, output, paletteOffset, vertexCount, influences, attributes;
                uint32_t positions, normals, tangents, outlineNormals, bones, weights;
                uint32_t outPositions, outNormals, outTangents, outOutlineNormals;
            };
            static_assert(sizeof(SkinConstants) <= 128);
            commands->bindPipeline(skinningPipeline);
            for (const SkinnedInstance& instance : instances)
            {
                const MeshData& model = *instance.model;
                const assets::MeshEntry& mesh = model.meshes[instance.mesh];
                const uint64_t first = mesh.vertexOffset;
                const uint32_t influences = model.skinInfluences;
                const uint64_t at = instance.deformedOffset;
                const SkinConstants constants{
                    .model = model.descriptor,
                    .palettes = palettes,
                    .output = rwSlot + frame,
                    .paletteOffset = instance.paletteOffset,
                    .vertexCount = instance.vertexCount,
                    .influences = influences,
                    .attributes = mesh.attributes,
                    .positions = static_cast<uint32_t>(model.positions.offset + first * 12),
                    .normals = static_cast<uint32_t>(model.normals.offset + first * 4),
                    .tangents = static_cast<uint32_t>(model.tangents.offset + first * 8),
                    .outlineNormals = static_cast<uint32_t>(model.outlineNormals.offset + first * 4),
                    .bones = static_cast<uint32_t>(model.boneIndices.offset + first * influences * 2),
                    .weights = static_cast<uint32_t>(model.boneWeights.offset + first * influences),
                    .outPositions = static_cast<uint32_t>(at * 12),
                    .outNormals = static_cast<uint32_t>(skinnedNormalsOffset(count) + at * 4),
                    .outTangents = static_cast<uint32_t>(skinnedTangentsOffset(count) + at * 8),
                    .outOutlineNormals = static_cast<uint32_t>(skinnedOutlineNormalsOffset(count) + at * 4)};
                commands->pushConstants(&constants, sizeof(constants));
                commands->dispatch((instance.vertexCount + 63) / 64, 1, 1);
            }
        });
}

// ---------------------------------------------------------------------------
// DepthPrepass
// ---------------------------------------------------------------------------

Vector<Draw> depthDraws{MemoryTag::Render};

void addDepthPrepass(RenderStepContext& context, void*)
{
    const slag::rendergraph::RenderGraphTexture depth =
        context.graph.createTransientTexture2D({.format = sceneDepthFormat,
                                                .width = context.width,
                                                .height = context.height,
                                                .sampleCount = samples,
                                                .usage = slag::TextureUsage::DepthStencil,
                                                .debugName = "SceneDepth"});
    context.publish(sceneDepthKey(), depth);
    const slag::rendergraph::RenderGraphBuffer view = context.buffer(viewKey());
    gatherDraws(context.draws, Pass::Depth, depthDraws);
    const DrawList* draws = &context.draws;
    context.graph.addPass(
        "DepthPrepass", slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) {
            useSkinned(context, pass);
            pass.use(view, slag::rendergraph::Usage::ConstantBuffer);
            // Reverse-Z (ADR 0050): far is 0.
            pass.depthStencil(depth, slag::LoadOp::Clear, slag::StoreOp::Store, {.depth = 0.0f});
        },
        [draws, view](slag::rendergraph::PassContext& pass, slag::CommandBuffer* commands) {
            commands->setConstantBuffer(pass.buffer(view)->gpuAddress(), viewSize());
            recordDraws(commands, *draws, depthDraws);
        });
}

// ---------------------------------------------------------------------------
// LightClustering
// ---------------------------------------------------------------------------

slag::Pipeline* clusterPipeline = nullptr;

Result<void> prepareLightClustering(slag::GraphicsDevice& device, void*)
{
    Result<ShaderFile*> file = loadShaderFile(engineShader("clusters"));
    if (!file)
    {
        return file.status();
    }
    const int32_t entry = findShaderEntry(*file.value(), "buildClusters");
    if (entry < 0)
    {
        destroyShaderFile(file.value());
        return Status::InvalidData;
    }
    slag::ShaderStage stage;
    shaderStage(*file.value(), static_cast<uint32_t>(entry), stage);
    slag::Result<slag::Pipeline*> pipeline =
        device.createComputePipeline({.compute = stage, .debugName = "LightClustering"});
    destroyShaderFile(file.value());
    if (!pipeline)
    {
        return Status::Unsupported;
    }
    clusterPipeline = pipeline.value();
    return {};
}

// One buffer: each cluster's light count, then each cluster's list.
constexpr uint64_t clusterListsOffset = uint64_t{clusterCount} * sizeof(uint32_t);
constexpr uint64_t clusterBufferSize = clusterListsOffset + uint64_t{clusterCount} * maxLightsPerCluster * 4;

void addLightClustering(RenderStepContext& context, void*)
{
    const slag::rendergraph::RenderGraphBuffer clusters =
        context.graph.createTransientBuffer({.size = clusterBufferSize, .debugName = "LightClusters"});
    context.publish(lightClustersKey(), clusters);
    const slag::rendergraph::RenderGraphBuffer view = context.buffer(viewKey());
    const slag::rendergraph::RenderGraphBuffer lights = context.buffer(lightsKey());
    // The surface's slots for this frame slot: the transient buffer differs
    // from frame to frame, so its views are written while recording.
    const uint32_t ranges = surfaceDescriptor(context, clusterRangesDescriptor);
    const uint32_t lists = surfaceDescriptor(context, clusterLightsDescriptor);
    const uint32_t rwRanges = surfaceDescriptor(context, rwClusterRangesDescriptor);
    const uint32_t rwLists = surfaceDescriptor(context, rwClusterLightsDescriptor);
    slag::GraphicsDevice* device = &context.device;
    context.graph.addPass(
        "LightClustering", slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) {
            pass.use(view, slag::rendergraph::Usage::ConstantBuffer);
            pass.use(lights, slag::rendergraph::Usage::ShaderRead);
            pass.use(clusters, slag::rendergraph::Usage::ShaderWrite);
        },
        [=](slag::rendergraph::PassContext& pass, slag::CommandBuffer* commands) {
            const uint32_t slot = pass.frameSlot();
            slag::Buffer* buffer = pass.buffer(clusters);
            const slag::StructuredBufferDescriptor countsView{
                .buffer = buffer, .count = clusterCount, .stride = sizeof(uint32_t)};
            const slag::StructuredBufferDescriptor listsView{.buffer = buffer,
                                                             .offset = clusterListsOffset,
                                                             .count = clusterCount * maxLightsPerCluster,
                                                             .stride = sizeof(uint32_t)};
            device->writeStructuredBuffer(ranges + slot, countsView);
            device->writeStructuredBuffer(lists + slot, listsView);
            device->writeRWStructuredBuffer(rwRanges + slot, countsView);
            device->writeRWStructuredBuffer(rwLists + slot, listsView);
            const uint32_t constants[2] = {rwRanges + slot, rwLists + slot};
            commands->bindPipeline(clusterPipeline);
            commands->setConstantBuffer(pass.buffer(view)->gpuAddress(), viewSize());
            commands->pushConstants(constants, sizeof(constants));
            commands->dispatch((clusterCount + 63) / 64, 1, 1);
        });
}

// ---------------------------------------------------------------------------
// Shadows
// ---------------------------------------------------------------------------

// Clears an atlas tile before it's drawn again: the rest of the atlas keeps
// what it holds.
slag::Pipeline* clearTilePipeline = nullptr;

Result<void> prepareShadowStep(slag::GraphicsDevice& device, void*)
{
    const slag::PixelFormat format = shadowFormat();
    if (format == slag::PixelFormat::Undefined)
    {
        return {};
    }
    Result<ShaderFile*> file = loadShaderFile(engineShader("mesh"));
    if (!file)
    {
        return file.status();
    }
    const int32_t entry = findShaderEntry(*file.value(), "clearTileVertex");
    if (entry < 0)
    {
        destroyShaderFile(file.value());
        return Status::InvalidData;
    }
    slag::GraphicsPipelineDesc desc{
        .depthStencil = {.depthTest = true, .depthWrite = true, .depthCompareOp = slag::CompareOp::Always},
        .depthStencilFormat = format,
        .debugName = "Shadows (clear tile)"};
    shaderStage(*file.value(), static_cast<uint32_t>(entry), desc.vertex);
    slag::Result<slag::Pipeline*> pipeline = device.createGraphicsPipeline(desc);
    destroyShaderFile(file.value());
    if (!pipeline)
    {
        return Status::Unsupported;
    }
    clearTilePipeline = pipeline.value();
    return {};
}

// Each pass's draws, kept frame to frame (the passes record in parallel).
Vector<Vector<Draw>*> shadowDraws{MemoryTag::Render};

Vector<Draw>& shadowDrawsAt(size_t index)
{
    while (shadowDraws.size() <= index)
    {
        shadowDraws.pushBack(create<Vector<Draw>>(MemoryTag::Render, MemoryTag::Render));
    }
    return *shadowDraws[index];
}

void addShadows(RenderStepContext& context, void*)
{
    const ShadowFrame& frame = shadowFrame(context);
    const slag::PixelFormat format = shadowFormat();
    size_t used = 0;
    if (!frame.cascades.empty())
    {
        const slag::rendergraph::RenderGraphTexture cascades =
            context.graph.createTransientTexture2DArray({.format = format,
                                                         .width = frame.cascadeSize,
                                                         .height = frame.cascadeSize,
                                                         .layerCount = shadowCascadeCount,
                                                         .usage = slag::TextureUsage::DepthStencil,
                                                         .debugName = "ShadowCascades"});
        context.publish(shadowCascadesKey(), cascades);
        for (const ShadowPass& cascade : frame.cascades)
        {
            Vector<Draw>& draws = shadowDrawsAt(used++);
            gatherDraws(cascade.draws, Pass::Shadow, draws);
            const ShadowPass* pass = &cascade;
            const Vector<Draw>* list = &draws;
            context.graph.addPass(
                "ShadowCascade", slag::CommandQueueType::Graphics,
                [&](slag::rendergraph::PassBuilder& builder) {
                    useSkinned(context, builder);
                    // Conventional depth: far is 1.
                    builder.depthStencil(cascades, slag::LoadOp::Clear, slag::StoreOp::Store, {.depth = 1.0f}, false, 0,
                                         cascade.layer, 1);
                },
                [pass, list](slag::rendergraph::PassContext&, slag::CommandBuffer* commands) {
                    commands->setConstantBuffer(pass->constants, viewSize());
                    recordDraws(commands, pass->draws, *list);
                });
        }
    }
    if (frame.atlas != nullptr)
    {
        const slag::rendergraph::RenderGraphTexture atlas =
            context.graph.importTexture(frame.atlas, {.initialLayout = frame.atlasLayout,
                                                      .finalLayout = slag::TextureLayout::ShaderRead,
                                                      .attachmentView = frame.atlasView});
        context.publish(shadowAtlasKey(), atlas);
        if (!frame.tiles.empty())
        {
            const size_t first = used;
            for (const ShadowPass& tile : frame.tiles)
            {
                gatherDraws(tile.draws, Pass::Shadow, shadowDrawsAt(used++));
            }
            const std::span<const ShadowPass> tiles = frame.tiles;
            context.graph.addPass(
                "ShadowAtlas", slag::CommandQueueType::Graphics,
                [&](slag::rendergraph::PassBuilder& builder) {
                    useSkinned(context, builder);
                    builder.depthStencil(atlas, slag::LoadOp::Load, slag::StoreOp::Store);
                },
                [tiles, first](slag::rendergraph::PassContext&, slag::CommandBuffer* commands) {
                    for (size_t t = 0; t < tiles.size(); ++t)
                    {
                        const ShadowPass& tile = tiles[t];
                        const slag::Viewport viewport{static_cast<float>(tile.rect.x), static_cast<float>(tile.rect.y),
                                                      static_cast<float>(tile.rect.width),
                                                      static_cast<float>(tile.rect.height)};
                        commands->setViewports({&viewport, 1});
                        commands->setScissors({&tile.rect, 1});
                        commands->bindPipeline(clearTilePipeline);
                        commands->draw(3, 1);
                        commands->setConstantBuffer(tile.constants, viewSize());
                        recordDraws(commands, tile.draws, *shadowDraws[first + t]);
                    }
                });
        }
    }
}

void releaseShadows(slag::GraphicsDevice& device, void* userData)
{
    destroyPipeline(device, userData);
    for (Vector<Draw>* draws : shadowDraws)
    {
        destroy(MemoryTag::Render, draws);
    }
    shadowDraws.clear();
}

// ---------------------------------------------------------------------------
// Opaque
// ---------------------------------------------------------------------------

// What the lighting loop reads (ADR 0053, 0054), for Opaque and Transparent.
struct Lighting
{
    slag::rendergraph::RenderGraphBuffer view;
    slag::rendergraph::RenderGraphBuffer lights;
    slag::rendergraph::RenderGraphBuffer clusters;
    slag::rendergraph::RenderGraphTexture cascades; // when the view says there are any this frame
    slag::rendergraph::RenderGraphTexture atlas;

    void declare(slag::rendergraph::PassBuilder& pass) const
    {
        pass.use(view, slag::rendergraph::Usage::ConstantBuffer);
        pass.use(lights, slag::rendergraph::Usage::ShaderRead);
        pass.use(clusters, slag::rendergraph::Usage::ShaderRead);
        if (cascades.index != UINT32_MAX)
        {
            pass.use(cascades, slag::rendergraph::Usage::ShaderRead);
        }
        if (atlas.index != UINT32_MAX)
        {
            pass.use(atlas, slag::rendergraph::Usage::ShaderRead);
        }
    }
};

Lighting readLighting(RenderStepContext& context)
{
    Lighting lighting{
        context.buffer(viewKey()), context.buffer(lightsKey()), context.buffer(lightClustersKey()), {}, {}};
    if (context.view.cascadeMap != 0)
    {
        lighting.cascades = context.texture(shadowCascadesKey());
    }
    if (context.view.shadowAtlas != 0)
    {
        lighting.atlas = context.texture(shadowAtlasKey());
    }
    return lighting;
}

Vector<Draw> opaqueDraws{MemoryTag::Render};

void addOpaque(RenderStepContext& context, void*)
{
    const slag::rendergraph::RenderGraphTexture color =
        context.graph.createTransientTexture2D({.format = sceneColorFormat,
                                                .width = context.width,
                                                .height = context.height,
                                                .sampleCount = samples,
                                                .usage = slag::TextureUsage::RenderTarget,
                                                .debugName = "SceneColor"});
    context.publish(sceneColorKey(), color);
    const slag::rendergraph::RenderGraphTexture depth = context.texture(sceneDepthKey());
    const slag::rendergraph::RenderGraphBuffer view = context.buffer(viewKey());
    const Lighting lighting = readLighting(context);
    const slag::rendergraph::RenderGraphTexture cascades = lighting.cascades;
    const uint32_t cascadeSlot = context.view.cascadeMap;
    slag::GraphicsDevice* device = &context.device;
    slag::ClearValue clear{};
    for (int c = 0; c < 4; ++c)
    {
        clear.color[c] = context.clearColor[c];
    }
    gatherDraws(context.draws, Pass::Forward, opaqueDraws);
    const DrawList* draws = &context.draws;
    context.graph.addPass(
        "Opaque", slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) {
            useSkinned(context, pass);
            lighting.declare(pass);
            pass.renderTarget(color, slag::LoadOp::Clear, slag::StoreOp::Store, clear);
            pass.depthStencil(depth, slag::LoadOp::Load, slag::StoreOp::Store, {}, true);
        },
        [draws, view, cascades, cascadeSlot, device](slag::rendergraph::PassContext& pass,
                                                     slag::CommandBuffer* commands) {
            if (cascades.index != UINT32_MAX)
            {
                // A transient, different from frame to frame: its view is
                // written while recording, in this frame slot's slot.
                device->writeTexture(cascadeSlot, {.texture = pass.texture(cascades),
                                                   .viewType = slag::TextureViewType::Texture2DArray,
                                                   .plane = slag::TexturePlane::Depth});
            }
            commands->setConstantBuffer(pass.buffer(view)->gpuAddress(), viewSize());
            recordDraws(commands, *draws, opaqueDraws);
        });
}

// ---------------------------------------------------------------------------
// Outlines
// ---------------------------------------------------------------------------

Vector<Draw> outlineDraws{MemoryTag::Render};

// Inverted hulls (ADR 0055): every outlined material's submeshes again,
// pushed out and front faces culled, after Opaque and before Sky.
void addOutlines(RenderStepContext& context, void*)
{
    gatherDraws(context.draws, Pass::Outline, outlineDraws);
    if (outlineDraws.empty())
    {
        return;
    }
    const slag::rendergraph::RenderGraphTexture color = context.texture(sceneColorKey());
    const slag::rendergraph::RenderGraphTexture depth = context.texture(sceneDepthKey());
    const slag::rendergraph::RenderGraphBuffer view = context.buffer(viewKey());
    const DrawList* draws = &context.draws;
    context.graph.addPass(
        "Outlines", slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) {
            useSkinned(context, pass);
            pass.use(view, slag::rendergraph::Usage::ConstantBuffer);
            pass.renderTarget(color, slag::LoadOp::Load, slag::StoreOp::Store);
            pass.depthStencil(depth, slag::LoadOp::Load, slag::StoreOp::Store);
        },
        [draws, view](slag::rendergraph::PassContext& pass, slag::CommandBuffer* commands) {
            commands->setConstantBuffer(pass.buffer(view)->gpuAddress(), viewSize());
            recordDraws(commands, *draws, outlineDraws);
        });
}

// ---------------------------------------------------------------------------
// Sky
// ---------------------------------------------------------------------------

slag::Pipeline* skyPipeline = nullptr;

Result<void> prepareSky(slag::GraphicsDevice& device, void*)
{
    const slag::PixelFormat formats[] = {sceneColorFormat};
    // Reverse-Z: drawn at depth 0, it passes only where the depth is still
    // the cleared 0.
    Result<slag::Pipeline*> pipeline = createStepPipeline(
        device, "sky", "skyVertex", "skyPixel",
        {.rasterizer = {.cullMode = slag::CullMode::None},
         .depthStencil = {.depthTest = true, .depthWrite = false, .depthCompareOp = slag::CompareOp::GreaterEqual},
         .colorFormats = formats,
         .depthStencilFormat = sceneDepthFormat,
         .sampleCount = samples,
         .debugName = "Sky"});
    if (!pipeline)
    {
        return pipeline.status();
    }
    skyPipeline = pipeline.value();
    return {};
}

void addSky(RenderStepContext& context, void*)
{
    if (context.view.sky == 0)
    {
        return; // the clear color shows
    }
    const slag::rendergraph::RenderGraphTexture color = context.texture(sceneColorKey());
    const slag::rendergraph::RenderGraphTexture depth = context.texture(sceneDepthKey());
    const slag::rendergraph::RenderGraphBuffer view = context.buffer(viewKey());
    const slag::rendergraph::RenderGraphBuffer lights = context.buffer(lightsKey());
    context.graph.addPass(
        "Sky", slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) {
            pass.use(view, slag::rendergraph::Usage::ConstantBuffer);
            pass.use(lights, slag::rendergraph::Usage::ShaderRead);
            pass.renderTarget(color, slag::LoadOp::Load, slag::StoreOp::Store);
            pass.depthStencil(depth, slag::LoadOp::Load, slag::StoreOp::Store, {}, true);
        },
        [view](slag::rendergraph::PassContext& pass, slag::CommandBuffer* commands) {
            commands->bindPipeline(skyPipeline);
            commands->setConstantBuffer(pass.buffer(view)->gpuAddress(), viewSize());
            commands->draw(3, 1);
        });
}

// ---------------------------------------------------------------------------
// Transparent
// ---------------------------------------------------------------------------

Vector<Draw> transparentDraws{MemoryTag::Render};

// Every blended submesh of every visible instance, one draw each (ADR 0055),
// and every particle batch, one draw for all of it (ADR 0185), farthest
// first.
void gatherSorted(const DrawList& draws, std::span<const float> distances, Vector<Draw>& out)
{
    gatherDraws(draws, Pass::Transparent, out);
    const size_t batchDraws = out.size();
    for (size_t d = 0; d < batchDraws; ++d)
    {
        const Draw draw = out[d];
        for (uint32_t i = 0; i < draw.batch->instanceCount; ++i)
        {
            Draw one = draw;
            one.instance = draw.batch->firstInstance + i;
            one.distance = one.instance < distances.size() ? distances[one.instance] : 0.0f;
            out.pushBack(one);
        }
    }
    // Keep only the per-instance draws, sorted; equal distances keep their
    // submeshes in order.
    for (size_t d = batchDraws; d < out.size(); ++d)
    {
        out[d - batchDraws] = out[d];
    }
    out.resize(out.size() - batchDraws);
    for (const ParticleDraw& particles : draws.particles)
    {
        Draw draw{};
        draw.pipeline = particles.pipeline;
        draw.distance = particles.depth;
        draw.particles = &particles;
        out.pushBack(draw);
    }
    std::stable_sort(out.data(), out.data() + out.size(),
                     [](const Draw& a, const Draw& b) { return a.distance > b.distance; });
}

void addTransparent(RenderStepContext& context, void*)
{
    gatherSorted(context.draws, instanceDistances(frameDrawState(context)), transparentDraws);
    if (transparentDraws.empty())
    {
        return;
    }
    const slag::rendergraph::RenderGraphTexture color = context.texture(sceneColorKey());
    const slag::rendergraph::RenderGraphTexture depth = context.texture(sceneDepthKey());
    const Lighting lighting = readLighting(context);
    const slag::rendergraph::RenderGraphBuffer view = lighting.view;
    const DrawList* draws = &context.draws;
    const uint32_t depthSlot = context.view.sceneDepth;
    slag::GraphicsDevice* device = &context.device;
    context.graph.addPass(
        "Transparent", slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) {
            useSkinned(context, pass);
            lighting.declare(pass);
            pass.renderTarget(color, slag::LoadOp::Load, slag::StoreOp::Store);
            pass.depthStencil(depth, slag::LoadOp::Load, slag::StoreOp::Store, {}, true);
            pass.use(depth, slag::rendergraph::Usage::ShaderRead); // softEdge()
        },
        [draws, view, depth, depthSlot, device](slag::rendergraph::PassContext& pass, slag::CommandBuffer* commands) {
            // A transient, different from frame to frame, as Opaque's cascades.
            device->writeTexture(depthSlot, {.texture = pass.texture(depth),
                                             .viewType = samples > 1 ? slag::TextureViewType::Texture2DMS
                                                                     : slag::TextureViewType::Texture2D});
            commands->setConstantBuffer(pass.buffer(view)->gpuAddress(), viewSize());
            recordDraws(commands, *draws, transparentDraws);
        });
}

// ---------------------------------------------------------------------------
// Bloom
// ---------------------------------------------------------------------------

struct BloomPipelines
{
    slag::Pipeline* prefilter = nullptr;
    slag::Pipeline* downsample = nullptr;
    slag::Pipeline* upsample = nullptr; // added onto the level
} bloomPipelines;
slag::PixelFormat bloomFormat = slag::PixelFormat::R16G16B16A16Float;

Result<void> prepareBloom(slag::GraphicsDevice& device, void*)
{
    // R11G11B10Float where it can be drawn, filtered, and blended: half the
    // bandwidth, and the glow needs no alpha.
    constexpr slag::FormatSupport needed = slag::FormatSupport::Sampled | slag::FormatSupport::LinearFilter |
                                           slag::FormatSupport::RenderTarget | slag::FormatSupport::Blend;
    bloomFormat = (device.formatSupport(slag::PixelFormat::R11G11B10Float) & needed) == needed
                      ? slag::PixelFormat::R11G11B10Float
                      : slag::PixelFormat::R16G16B16A16Float;
    const slag::PixelFormat formats[] = {bloomFormat};
    slag::GraphicsPipelineDesc desc{
        .rasterizer = {.cullMode = slag::CullMode::None}, .colorFormats = formats, .debugName = "Bloom"};
    const char* entries[3] = {"bloomPrefilterPixel", "bloomDownsamplePixel", "bloomUpsamplePixel"};
    slag::Pipeline** out[3] = {&bloomPipelines.prefilter, &bloomPipelines.downsample, &bloomPipelines.upsample};
    for (int i = 0; i < 3; ++i)
    {
        if (i == 2)
        {
            desc.blend.targets[0] = {.blendEnable = true,
                                     .srcColorFactor = slag::BlendFactor::One,
                                     .destColorFactor = slag::BlendFactor::One,
                                     .srcAlphaFactor = slag::BlendFactor::One,
                                     .destAlphaFactor = slag::BlendFactor::One};
        }
        Result<slag::Pipeline*> pipeline = createStepPipeline(device, "bloom", "bloomVertex", entries[i], desc);
        if (!pipeline)
        {
            return pipeline.status();
        }
        *out[i] = pipeline.value();
    }
    return {};
}

void releaseBloom(slag::GraphicsDevice& device, void*)
{
    destroyPipeline(device, &bloomPipelines.prefilter);
    destroyPipeline(device, &bloomPipelines.downsample);
    destroyPipeline(device, &bloomPipelines.upsample);
}

struct BloomPass
{
    slag::Pipeline* pipeline;
    uint32_t source; // slot
    uint32_t samples;
    float sourceTexel[2];
};

void addBloom(RenderStepContext& context, void*)
{
    const uint32_t levels = context.view.bloomLevels;
    if (levels == 0)
    {
        return;
    }
    const uint32_t width = std::max(context.width / 2, 1u);
    const uint32_t height = std::max(context.height / 2, 1u);
    const slag::rendergraph::RenderGraphTexture chain =
        context.graph.createTransientTexture2D({.format = bloomFormat,
                                                .width = width,
                                                .height = height,
                                                .mipCount = levels,
                                                .usage = slag::TextureUsage::RenderTarget,
                                                .debugName = "Bloom"});
    context.publish(bloomKey(), chain);
    const slag::rendergraph::RenderGraphTexture scene = context.texture(sceneColorKey());
    const slag::rendergraph::RenderGraphBuffer view = context.buffer(viewKey());
    const uint32_t sourceSlot = surfaceDescriptor(context, bloomSourceDescriptor);
    const uint32_t levelSlots = surfaceDescriptor(context, bloomLevelsDescriptor);
    slag::GraphicsDevice* device = &context.device;
    auto levelSize = [&](uint32_t level) {
        return std::array<float, 2>{static_cast<float>(std::max(width >> level, 1u)),
                                    static_cast<float>(std::max(height >> level, 1u))};
    };

    // Level 0 from SceneColor; the views of SceneColor and every level are
    // written here (transients differ from frame to frame).
    context.graph.addPass(
        "BloomPrefilter", slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) {
            pass.use(view, slag::rendergraph::Usage::ConstantBuffer);
            pass.use(scene, slag::rendergraph::Usage::ShaderRead);
            pass.renderTarget(chain, slag::LoadOp::Discard, slag::StoreOp::Store, {}, 0);
        },
        [=](slag::rendergraph::PassContext& pass, slag::CommandBuffer* commands) {
            const uint32_t slot = pass.frameSlot();
            device->writeTexture(sourceSlot + slot, {.texture = pass.texture(scene),
                                                     .viewType = samples > 1 ? slag::TextureViewType::Texture2DMS
                                                                             : slag::TextureViewType::Texture2D});
            for (uint32_t level = 0; level < levels; ++level)
            {
                device->writeTexture(levelSlots + level * framesInFlight + slot,
                                     {.texture = pass.texture(chain), .baseMip = level, .mipCount = 1});
            }
            const BloomPass constants{nullptr, sourceSlot + slot, samples, {0, 0}};
            commands->bindPipeline(bloomPipelines.prefilter);
            commands->setConstantBuffer(pass.buffer(view)->gpuAddress(), viewSize());
            commands->pushConstants(&constants.source, 16);
            commands->draw(3, 1);
        });

    // Down the chain, then back up it, each level reading its neighbour.
    for (uint32_t step = 0; step + 1 < levels * 2 - 1; ++step)
    {
        const bool down = step + 1 < levels;
        const uint32_t target = down ? step + 1 : levels * 2 - 3 - step;
        const uint32_t source = down ? target - 1 : target + 1;
        const std::array<float, 2> size = levelSize(source);
        const BloomPass constants{down ? bloomPipelines.downsample : bloomPipelines.upsample,
                                  levelSlots + source * framesInFlight,
                                  1,
                                  {1.0f / size[0], 1.0f / size[1]}};
        context.graph.addPass(
            down ? "BloomDownsample" : "BloomUpsample", slag::CommandQueueType::Graphics,
            [&](slag::rendergraph::PassBuilder& pass) {
                pass.use(chain, slag::rendergraph::Usage::ShaderRead, {.baseMip = source, .mipCount = 1});
                pass.renderTarget(chain, down ? slag::LoadOp::Discard : slag::LoadOp::Load, slag::StoreOp::Store, {},
                                  target);
            },
            [constants](slag::rendergraph::PassContext& pass, slag::CommandBuffer* commands) {
                BloomPass shader = constants;
                shader.source += pass.frameSlot();
                commands->bindPipeline(shader.pipeline);
                commands->pushConstants(&shader.source, 16);
                commands->draw(3, 1);
            });
    }
}

// ---------------------------------------------------------------------------
// Tonemap
// ---------------------------------------------------------------------------

slag::Pipeline* tonemapPipeline = nullptr;

Result<void> prepareTonemap(slag::GraphicsDevice& device, void*)
{
    const slag::PixelFormat formats[] = {backbufferFormat};
    Result<slag::Pipeline*> pipeline = createStepPipeline(
        device, "tonemap", "fullscreenVertex", "tonemapPixel",
        {.rasterizer = {.cullMode = slag::CullMode::None}, .colorFormats = formats, .debugName = "Tonemap"});
    if (!pipeline)
    {
        return pipeline.status();
    }
    tonemapPipeline = pipeline.value();
    return {};
}

void addTonemap(RenderStepContext& context, void*)
{
    const slag::rendergraph::RenderGraphTexture source = context.texture(sceneColorKey());
    const slag::rendergraph::RenderGraphTexture backbuffer = context.texture(backbufferKey());
    const slag::rendergraph::RenderGraphBuffer view = context.buffer(viewKey());
    slag::rendergraph::RenderGraphTexture bloom{};
    if (context.view.bloomLevels > 0)
    {
        bloom = context.texture(bloomKey());
    }
    // The surface's slot for this frame slot: the transient texture differs
    // from frame to frame, so it's written while recording.
    const uint32_t firstSlot = surfaceDescriptor(context, tonemapDescriptor);
    const uint32_t bloomSlot = surfaceDescriptor(context, bloomLevelsDescriptor);
    slag::GraphicsDevice* device = &context.device;
    context.graph.addPass(
        "Tonemap", slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) {
            pass.use(view, slag::rendergraph::Usage::ConstantBuffer);
            pass.use(source, slag::rendergraph::Usage::ShaderRead);
            if (bloom.index != UINT32_MAX)
            {
                pass.use(bloom, slag::rendergraph::Usage::ShaderRead, {.baseMip = 0, .mipCount = 1});
            }
            pass.renderTarget(backbuffer, slag::LoadOp::Discard, slag::StoreOp::Store);
        },
        [=](slag::rendergraph::PassContext& pass, slag::CommandBuffer* commands) {
            const uint32_t slot = firstSlot + pass.frameSlot();
            device->writeTexture(slot, {.texture = pass.texture(source),
                                        .viewType = samples > 1 ? slag::TextureViewType::Texture2DMS
                                                                : slag::TextureViewType::Texture2D});
            const uint32_t constants[3] = {slot, samples, bloomSlot + pass.frameSlot()};
            commands->bindPipeline(tonemapPipeline);
            commands->setConstantBuffer(pass.buffer(view)->gpuAddress(), viewSize());
            commands->pushConstants(constants, sizeof(constants));
            commands->draw(3, 1);
        });
}

// ---------------------------------------------------------------------------
// DebugLines (ADR 0079)
// ---------------------------------------------------------------------------

slag::Pipeline* debugLinePipeline = nullptr;

// Each surface's line vertices, one upload buffer per frame slot, made the
// first time the surface draws lines and kept until the renderer stops.
struct DebugVertex
{
    Vector3 position;
    uint32_t color; // RGBA8
};
std::array<std::array<slag::Buffer*, framesInFlight>, 8> debugLineBuffers{};

Result<void> prepareDebugLines(slag::GraphicsDevice& device, void*)
{
    const slag::PixelFormat formats[] = {backbufferFormat};
    slag::GraphicsPipelineDesc desc{.topology = slag::PrimitiveTopology::LineList,
                                    .rasterizer = {.cullMode = slag::CullMode::None},
                                    .colorFormats = formats,
                                    .debugName = "DebugLines"};
    desc.blend.targets[0] = {.blendEnable = true,
                             .srcColorFactor = slag::BlendFactor::SrcAlpha,
                             .destColorFactor = slag::BlendFactor::InvSrcAlpha,
                             .srcAlphaFactor = slag::BlendFactor::Zero,
                             .destAlphaFactor = slag::BlendFactor::One};
    Result<slag::Pipeline*> pipeline =
        createStepPipeline(device, "debugLines", "debugLineVertex", "debugLinePixel", desc);
    if (!pipeline)
    {
        return pipeline.status();
    }
    debugLinePipeline = pipeline.value();
    return {};
}

void releaseDebugLines(slag::GraphicsDevice& device, void* userData)
{
    for (auto& buffers : debugLineBuffers)
    {
        for (slag::Buffer*& buffer : buffers)
        {
            if (buffer != nullptr)
            {
                device.destroy(buffer);
                buffer = nullptr;
            }
        }
    }
    destroyPipeline(device, userData);
}

uint32_t packColor(const Vector4& color)
{
    auto channel = [](float value) {
        return static_cast<uint32_t>(std::clamp(value, 0.0f, 1.0f) * 255.0f + 0.5f);
    };
    return channel(color.x) | channel(color.y) << 8 | channel(color.z) << 16 | channel(color.w) << 24;
}

void addDebugLines(RenderStepContext& context, void*)
{
    const std::span<const debug::DebugLine> lines = debug::debugLines();
    if (lines.empty() || context.surface < 1 || context.surface > debugLineBuffers.size())
    {
        return;
    }
    const slag::rendergraph::RenderGraphTexture backbuffer = context.texture(backbufferKey());
    const slag::rendergraph::RenderGraphBuffer view = context.buffer(viewKey());
    const uint32_t firstSlot = surfaceDescriptor(context, debugLinesDescriptor);
    std::array<slag::Buffer*, framesInFlight>* buffers = &debugLineBuffers[context.surface - 1];
    slag::GraphicsDevice* device = &context.device;
    context.graph.addPass(
        "DebugLines", slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) {
            pass.use(view, slag::rendergraph::Usage::ConstantBuffer);
            pass.renderTarget(backbuffer, slag::LoadOp::Load, slag::StoreOp::Store);
        },
        [=](slag::rendergraph::PassContext& pass, slag::CommandBuffer* commands) {
            constexpr uint32_t capacity = debug::maxDebugLines * 2;
            slag::Buffer*& buffer = (*buffers)[pass.frameSlot()];
            if (buffer == nullptr)
            {
                slag::Result<slag::Buffer*> created =
                    device->createBuffer({.size = uint64_t{capacity} * sizeof(DebugVertex),
                                          .placement = slag::Placement::automatic(slag::MemoryKind::Upload),
                                          .debugName = "crucible debug lines"});
                if (!created)
                {
                    return;
                }
                buffer = created.value();
            }
            const uint32_t slot = firstSlot + pass.frameSlot();
            device->writeStructuredBuffer(slot, {.buffer = buffer, .count = capacity, .stride = sizeof(DebugVertex)});
            auto* vertices = static_cast<DebugVertex*>(buffer->mappedData());
            for (size_t i = 0; i < lines.size(); ++i)
            {
                const uint32_t color = packColor(lines[i].color);
                vertices[2 * i] = {lines[i].from, color};
                vertices[2 * i + 1] = {lines[i].to, color};
            }
            const uint32_t constants[4] = {slot, 0, 0, 0};
            commands->bindPipeline(debugLinePipeline);
            commands->setConstantBuffer(pass.buffer(view)->gpuAddress(), viewSize());
            commands->pushConstants(constants, sizeof(constants));
            commands->draw(static_cast<uint32_t>(lines.size() * 2), 1);
        });
}

// A new schedule's first step (ADR 0066): the backbuffer cleared to
// renderFrame's color, for schedules without the scene's steps.
void addClear(RenderStepContext& context, void*)
{
    const slag::rendergraph::RenderGraphTexture backbuffer = context.texture(backbufferKey());
    slag::ClearValue clear{};
    for (int c = 0; c < 4; ++c)
    {
        clear.color[c] = context.clearColor[c];
    }
    context.graph.addPass(
        "Clear", slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) {
            pass.renderTarget(backbuffer, slag::LoadOp::Clear, slag::StoreOp::Store, clear);
        },
        [](slag::rendergraph::PassContext&, slag::CommandBuffer*) {});
}

// ---------------------------------------------------------------------------
// The editor's steps (ADR 0067): Grid, Pick, Overdraw, SelectionOutline. They sit in
// the scene's schedule and draw only on surfaces that ask, each with its
// state here, by surface.
// ---------------------------------------------------------------------------

constexpr uint32_t editorSurfaces = 8; // as many as the renderer has
// The ID's pixel at 0, the depth's at 512 (D3D12 places copies on 512-byte boundaries); rows 256 apart.
constexpr uint32_t readbackRow = 256;
constexpr uint32_t readbackDepthOffset = 512;
constexpr uint32_t readbackSize = 1024;

struct EditorView
{
    bool grid = false;
    bool overdraw = false;
    // The outlined entities (ADR 0149): a bit each, by index plus one, and
    // per frame slot the buffer the outline reads them from.
    Vector<uint32_t> selectedBits{MemoryTag::Render};
    bool anySelected = false;
    std::array<slag::Buffer*, framesInFlight> bits{};
    std::array<uint32_t, framesInFlight> bitsCapacity{};
    bool pickWanted = false;
    Vector<uint32_t> excluded{MemoryTag::Render}; // entity indices picking looks through
    uint32_t pickX = 0;
    uint32_t pickY = 0;
    // Per frame slot: the pixel copied there, from which frame and world.
    struct Pending
    {
        uint64_t frame = 0;
        ecs::World* world = nullptr;
    };
    std::array<Pending, framesInFlight> pending{};
    std::array<slag::Buffer*, framesInFlight> readback{};
    PickResult result{};
};

std::array<EditorView, editorSurfaces> editorViews;

EditorView* editorView(uint32_t surface)
{
    return surface >= 1 && surface <= editorSurfaces ? &editorViews[surface - 1] : nullptr;
}

// A slot's pixel, read into the result if it's newer, freeing the slot. Its
// frame must have finished on the GPU.
void readPick(EditorView& editor, uint32_t slot)
{
    EditorView::Pending& pending = editor.pending[slot];
    if (pending.frame > editor.result.frame && editor.readback[slot] != nullptr)
    {
        uint32_t id = 0;
        float depth = 0;
        const auto* data = static_cast<const std::byte*>(editor.readback[slot]->mappedData());
        std::memcpy(&id, data, sizeof(id));
        std::memcpy(&depth, data + readbackDepthOffset, sizeof(depth));
        const ecs::Entity entity =
            id != 0 && pending.world != nullptr ? ecs::entityAtIndex(*pending.world, id - 1) : ecs::nullEntity;
        editor.result = {pending.frame, entity, entity != ecs::nullEntity, entity != ecs::nullEntity ? depth : 0.0f};
    }
    pending = {};
}

BlackboardKey entityIdsKey()
{
    static const BlackboardKey key = registerBlackboardKey("EntityIds");
    return key;
}

slag::Pipeline* gridPipeline = nullptr;
slag::Pipeline* pickPipeline = nullptr;
slag::Pipeline* outlinePipeline = nullptr;
struct OverdrawPipelines
{
    slag::Pipeline* count = nullptr;
    slag::Pipeline* sprites = nullptr;
    slag::Pipeline* show = nullptr;
} overdrawPipelines;
Vector<Draw> pickDraws{MemoryTag::Render};

void destroyEditorPipeline(slag::GraphicsDevice& device, void* data)
{
    auto** pipeline = static_cast<slag::Pipeline**>(data);
    if (*pipeline != nullptr)
    {
        device.destroy(*pipeline);
        *pipeline = nullptr;
    }
}

Result<void> prepareGrid(slag::GraphicsDevice& device, void*)
{
    const slag::PixelFormat formats[] = {sceneColorFormat};
    slag::GraphicsPipelineDesc desc{
        .rasterizer = {.cullMode = slag::CullMode::None},
        // Its own depth (the ground's), tested against the scene, not written.
        .depthStencil = {.depthTest = true, .depthWrite = false, .depthCompareOp = slag::CompareOp::GreaterEqual},
        .colorFormats = formats,
        .depthStencilFormat = sceneDepthFormat,
        .sampleCount = samples,
        .debugName = "Grid"};
    desc.blend.targets[0] = {.blendEnable = true,
                             .srcColorFactor = slag::BlendFactor::SrcAlpha,
                             .destColorFactor = slag::BlendFactor::InvSrcAlpha,
                             .srcAlphaFactor = slag::BlendFactor::Zero,
                             .destAlphaFactor = slag::BlendFactor::One};
    Result<slag::Pipeline*> pipeline = createStepPipeline(device, "editorOverlay", "overlayVertex", "gridPixel", desc);
    if (!pipeline)
    {
        return pipeline.status();
    }
    gridPipeline = pipeline.value();
    return {};
}

void addGrid(RenderStepContext& context, void*)
{
    const EditorView* editor = editorView(context.surface);
    if (editor == nullptr || !editor->grid)
    {
        return;
    }
    const slag::rendergraph::RenderGraphTexture color = context.texture(sceneColorKey());
    const slag::rendergraph::RenderGraphTexture depth = context.texture(sceneDepthKey());
    const slag::rendergraph::RenderGraphBuffer view = context.buffer(viewKey());
    context.graph.addPass(
        "Grid", slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) {
            pass.use(view, slag::rendergraph::Usage::ConstantBuffer);
            pass.renderTarget(color, slag::LoadOp::Load, slag::StoreOp::Store);
            pass.depthStencil(depth, slag::LoadOp::Load, slag::StoreOp::Store, {}, true);
        },
        [view](slag::rendergraph::PassContext& pass, slag::CommandBuffer* commands) {
            commands->bindPipeline(gridPipeline);
            commands->setConstantBuffer(pass.buffer(view)->gpuAddress(), viewSize());
            commands->draw(3, 1);
        });
}

Result<void> preparePick(slag::GraphicsDevice& device, void*)
{
    const slag::PixelFormat formats[] = {slag::PixelFormat::R32Uint, slag::PixelFormat::R32Float};
    Result<slag::Pipeline*> pipeline = createStepPipeline(
        device, "editor", "pickVertex", "pickPixel",
        {.depthStencil = {.depthTest = true, .depthWrite = true, .depthCompareOp = slag::CompareOp::GreaterEqual},
         .colorFormats = formats,
         .depthStencilFormat = sceneDepthFormat,
         .debugName = "Pick"});
    if (!pipeline)
    {
        return pipeline.status();
    }
    pickPipeline = pipeline.value();
    return {};
}

// The opaque instances' entity indices plus one, at one sample per pixel
// with a depth of their own, published as EntityIds; and, when a pick was
// asked for, that pixel copied into this frame slot's readback buffer.
void addPick(RenderStepContext& context, void*)
{
    EditorView* editor = editorView(context.surface);
    if (editor == nullptr || (!editor->pickWanted && !editor->anySelected))
    {
        return;
    }
    const slag::rendergraph::RenderGraphTexture ids =
        context.graph.createTransientTexture2D({.format = slag::PixelFormat::R32Uint,
                                                .width = context.width,
                                                .height = context.height,
                                                .usage = slag::TextureUsage::RenderTarget,
                                                .debugName = "EntityIds"});
    const slag::rendergraph::RenderGraphTexture depth =
        context.graph.createTransientTexture2D({.format = sceneDepthFormat,
                                                .width = context.width,
                                                .height = context.height,
                                                .usage = slag::TextureUsage::DepthStencil,
                                                .debugName = "PickDepth"});
    const slag::rendergraph::RenderGraphTexture depths =
        context.graph.createTransientTexture2D({.format = slag::PixelFormat::R32Float,
                                                .width = context.width,
                                                .height = context.height,
                                                .usage = slag::TextureUsage::RenderTarget,
                                                .debugName = "PickDepths"});
    context.publish(entityIdsKey(), ids);
    const slag::rendergraph::RenderGraphBuffer view = context.buffer(viewKey());
    gatherDraws(context.draws, Pass::Depth, pickDraws);
    for (Draw& draw : pickDraws)
    {
        draw.pipeline = draw.pick != nullptr ? draw.pick : pickPipeline;
    }
    // Excluded entities: their batches drawn one instance at a time, without them.
    if (!editor->excluded.empty())
    {
        const size_t whole = pickDraws.size();
        for (size_t i = 0; i < whole; ++i)
        {
            const Draw draw = pickDraws[i];
            if (draw.batch->placings != 0)
            {
                // A mesh batch is one entity's.
                if (std::find(editor->excluded.begin(), editor->excluded.end(), draw.batch->entity) !=
                    editor->excluded.end())
                {
                    pickDraws[i].batch = nullptr;
                }
                continue;
            }
            if (context.draws.entities.empty())
            {
                continue;
            }
            const uint32_t first = draw.batch->firstInstance, count = draw.batch->instanceCount;
            bool any = false;
            for (uint32_t at = first; at < first + count && !any; ++at)
            {
                any = std::find(editor->excluded.begin(), editor->excluded.end(), context.draws.entities[at]) !=
                      editor->excluded.end();
            }
            if (!any || draw.instance != UINT32_MAX)
            {
                continue;
            }
            pickDraws[i].batch = nullptr; // replaced by its instances below
            for (uint32_t at = first; at < first + count; ++at)
            {
                if (std::find(editor->excluded.begin(), editor->excluded.end(), context.draws.entities[at]) ==
                    editor->excluded.end())
                {
                    Draw one = draw;
                    one.instance = at;
                    pickDraws.pushBack(one);
                }
            }
        }
        size_t kept = 0;
        for (size_t i = 0; i < pickDraws.size(); ++i)
        {
            if (pickDraws[i].batch != nullptr)
            {
                pickDraws[kept++] = pickDraws[i];
            }
        }
        pickDraws.resize(kept);
    }
    const DrawList* draws = &context.draws;
    context.graph.addPass(
        "Pick", slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) {
            useSkinned(context, pass);
            pass.use(view, slag::rendergraph::Usage::ConstantBuffer);
            pass.renderTarget(ids, slag::LoadOp::Clear, slag::StoreOp::Store, {});
            pass.renderTarget(depths, slag::LoadOp::Clear, slag::StoreOp::Store, {});
            pass.depthStencil(depth, slag::LoadOp::Clear, slag::StoreOp::Discard, {.depth = 0.0f});
        },
        [draws, view](slag::rendergraph::PassContext& pass, slag::CommandBuffer* commands) {
            commands->setConstantBuffer(pass.buffer(view)->gpuAddress(), viewSize());
            recordDraws(commands, *draws, pickDraws);
        });
    // Sprites over the meshes, as the frame draws them (ADR 0104).
    addSpritePicks(context, ids, depths);
    if (!editor->pickWanted)
    {
        return;
    }
    const uint32_t slot = frameSlotOf(context);
    // The slot is free, so its last pixel is done: read before it's replaced.
    // Asked every frame on a GPU slower than the CPU (WARP), a slot is
    // otherwise always replaced before pickResult sees its frame finish.
    if (editor->pending[slot].frame != 0)
    {
        readPick(*editor, slot);
    }
    if (editor->readback[slot] == nullptr)
    {
        slag::Result<slag::Buffer*> buffer =
            context.device.createBuffer({.size = readbackSize,
                                         .placement = slag::Placement::automatic(slag::MemoryKind::Readback),
                                         .debugName = "crucible pick readback"});
        if (!buffer)
        {
            return;
        }
        editor->readback[slot] = buffer.value();
    }
    const slag::rendergraph::RenderGraphBuffer readback = context.graph.importBuffer(editor->readback[slot]);
    const uint32_t x = std::min(editor->pickX, context.width - 1), y = std::min(editor->pickY, context.height - 1);
    context.graph.addPass(
        "PickCopy", slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) {
            pass.use(ids, slag::rendergraph::Usage::CopySource);
            pass.use(depths, slag::rendergraph::Usage::CopySource);
            pass.use(readback, slag::rendergraph::Usage::CopyDest);
        },
        [ids, depths, readback, x, y](slag::rendergraph::PassContext& pass, slag::CommandBuffer* commands) {
            commands->copyTextureToBuffer({pass.buffer(readback), 0, readbackRow},
                                          {.texture = pass.texture(ids), .x = x, .y = y}, 1, 1);
            commands->copyTextureToBuffer({pass.buffer(readback), readbackDepthOffset, readbackRow},
                                          {.texture = pass.texture(depths), .x = x, .y = y}, 1, 1);
        });
    editor->pending[slot] = {context.frame, context.world};
    editor->pickWanted = false;
}

Result<void> prepareOverdraw(slag::GraphicsDevice& device, void*)
{
    const slag::PixelFormat layers[] = {slag::PixelFormat::R16Float};
    slag::GraphicsPipelineDesc count{
        .rasterizer = {.cullMode = slag::CullMode::None}, .colorFormats = layers, .debugName = "Overdraw (count)"};
    count.blend.targets[0] = {.blendEnable = true,
                              .srcColorFactor = slag::BlendFactor::One,
                              .destColorFactor = slag::BlendFactor::One,
                              .srcAlphaFactor = slag::BlendFactor::One,
                              .destAlphaFactor = slag::BlendFactor::One};
    Result<slag::Pipeline*> pipeline = createStepPipeline(device, "overdraw", "overdrawVertex", "overdrawPixel", count);
    if (!pipeline)
    {
        return pipeline.status();
    }
    overdrawPipelines.count = pipeline.value();
    count.debugName = "Overdraw (sprites)";
    pipeline = createStepPipeline(device, "spriteOverdraw", "spriteOverdrawVertex", "spriteOverdrawPixel", count);
    if (!pipeline)
    {
        return pipeline.status();
    }
    overdrawPipelines.sprites = pipeline.value();
    const slag::PixelFormat formats[] = {backbufferFormat};
    pipeline = createStepPipeline(
        device, "overdrawHeat", "heatVertex", "heatPixel",
        {.rasterizer = {.cullMode = slag::CullMode::None}, .colorFormats = formats, .debugName = "Overdraw"});
    if (!pipeline)
    {
        return pipeline.status();
    }
    overdrawPipelines.show = pipeline.value();
    return {};
}

void releaseOverdraw(slag::GraphicsDevice& device, void*)
{
    destroyPipeline(device, &overdrawPipelines.count);
    destroyPipeline(device, &overdrawPipelines.sprites);
    destroyPipeline(device, &overdrawPipelines.show);
}

// Every particle batch's and sprite's squares again, each adding one, then those counts
// as colors over the finished image.
void addOverdraw(RenderStepContext& context, void*)
{
    const EditorView* editor = editorView(context.surface);
    if (editor == nullptr || !editor->overdraw)
    {
        return;
    }
    const slag::rendergraph::RenderGraphTexture layers =
        context.graph.createTransientTexture2D({.format = slag::PixelFormat::R16Float,
                                                .width = context.width,
                                                .height = context.height,
                                                .usage = slag::TextureUsage::RenderTarget,
                                                .debugName = "Overdraw"});
    const slag::rendergraph::RenderGraphBuffer view = context.buffer(viewKey());
    const DrawList* draws = &context.draws;
    context.graph.addPass(
        "OverdrawCount", slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) {
            pass.use(view, slag::rendergraph::Usage::ConstantBuffer);
            pass.renderTarget(layers, slag::LoadOp::Clear, slag::StoreOp::Store, {});
        },
        [draws, view](slag::rendergraph::PassContext& pass, slag::CommandBuffer* commands) {
            commands->bindPipeline(overdrawPipelines.count);
            commands->setConstantBuffer(pass.buffer(view)->gpuAddress(), viewSize());
            for (const ParticleDraw& particles : draws->particles)
            {
                recordParticles(commands, *draws, particles);
            }
        });
    addSpriteOverdraw(context, layers, overdrawPipelines.sprites);
    const slag::rendergraph::RenderGraphTexture backbuffer = context.texture(backbufferKey());
    const uint32_t firstSlot = surfaceDescriptor(context, overdrawDescriptor);
    slag::GraphicsDevice* device = &context.device;
    context.graph.addPass(
        "Overdraw", slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) {
            pass.use(layers, slag::rendergraph::Usage::ShaderRead);
            pass.renderTarget(backbuffer, slag::LoadOp::Load, slag::StoreOp::Store);
        },
        [layers, firstSlot, device](slag::rendergraph::PassContext& pass, slag::CommandBuffer* commands) {
            const uint32_t slot = firstSlot + pass.frameSlot();
            device->writeTexture(slot, {.texture = pass.texture(layers)});
            commands->bindPipeline(overdrawPipelines.show);
            commands->pushConstants(&slot, sizeof(slot));
            commands->draw(3, 1);
        });
}

Result<void> prepareOutline(slag::GraphicsDevice& device, void*)
{
    const slag::PixelFormat formats[] = {backbufferFormat};
    Result<slag::Pipeline*> pipeline = createStepPipeline(
        device, "editorOverlay", "overlayVertex", "outlinePixel",
        {.rasterizer = {.cullMode = slag::CullMode::None}, .colorFormats = formats, .debugName = "SelectionOutline"});
    if (!pipeline)
    {
        return pipeline.status();
    }
    outlinePipeline = pipeline.value();
    return {};
}

// The selection's edges, from EntityIds, over the finished image.
void addSelectionOutline(RenderStepContext& context, void*)
{
    EditorView* editor = editorView(context.surface);
    if (editor == nullptr || !editor->anySelected)
    {
        return;
    }
    const slag::rendergraph::RenderGraphTexture ids = context.texture(entityIdsKey());
    const slag::rendergraph::RenderGraphTexture backbuffer = context.texture(backbufferKey());
    const uint32_t firstSlot = surfaceDescriptor(context, entityIdsDescriptor);
    struct OutlineConstants
    {
        uint32_t ids, bits, words, pad;
        float color[4];
    };
    OutlineConstants outline{0, 0, 0, 0, {1.0f, 0.42f, 0.05f, 1.0f}}; // orange, linear
    const uint32_t firstBitsSlot = surfaceDescriptor(context, outlineBitsDescriptor);
    static_assert(sizeof(OutlineConstants) <= 128);
    slag::GraphicsDevice* device = &context.device;
    context.graph.addPass(
        "SelectionOutline", slag::CommandQueueType::Graphics,
        [&](slag::rendergraph::PassBuilder& pass) {
            pass.use(ids, slag::rendergraph::Usage::ShaderRead);
            pass.renderTarget(backbuffer, slag::LoadOp::Load, slag::StoreOp::Store);
        },
        [=](slag::rendergraph::PassContext& pass, slag::CommandBuffer* commands) {
            const uint32_t slot = firstSlot + pass.frameSlot();
            device->writeTexture(slot, {.texture = pass.texture(ids)});
            OutlineConstants constants = outline;
            constants.ids = slot;
            // The bits, into this frame slot's buffer, grown (the old one
            // freed after the frame) when the selection outgrows it.
            const uint32_t words = static_cast<uint32_t>(editor->selectedBits.size());
            slag::Buffer*& bits = editor->bits[pass.frameSlot()];
            uint32_t& capacity = editor->bitsCapacity[pass.frameSlot()];
            if (bits == nullptr || capacity < words)
            {
                if (bits != nullptr)
                {
                    destroyAfterFrame(bits);
                    bits = nullptr;
                }
                const uint32_t wanted = std::max(words, 1024u);
                slag::Result<slag::Buffer*> created =
                    device->createBuffer({.size = uint64_t{wanted} * sizeof(uint32_t),
                                          .placement = slag::Placement::automatic(slag::MemoryKind::Upload),
                                          .debugName = "crucible selection outline"});
                if (!created)
                {
                    capacity = 0;
                    return;
                }
                bits = created.value();
                capacity = wanted;
            }
            std::copy(editor->selectedBits.begin(), editor->selectedBits.end(),
                      static_cast<uint32_t*>(bits->mappedData()));
            const uint32_t bitsSlot = firstBitsSlot + pass.frameSlot();
            device->writeStructuredBuffer(bitsSlot, {.buffer = bits, .count = capacity, .stride = sizeof(uint32_t)});
            constants.bits = bitsSlot;
            constants.words = words;
            commands->bindPipeline(outlinePipeline);
            commands->pushConstants(&constants, sizeof(constants));
            commands->draw(3, 1);
        });
}

} // namespace

void releaseEditorView(uint32_t surface)
{
    if (EditorView* editor = editorView(surface))
    {
        for (slag::Buffer*& buffer : editor->readback)
        {
            if (buffer != nullptr)
            {
                renderDevice()->destroy(buffer);
            }
        }
        for (slag::Buffer*& buffer : editor->bits)
        {
            if (buffer != nullptr)
            {
                renderDevice()->destroy(buffer);
            }
        }
        *editor = EditorView{};
    }
}

Result<void> addEditorStepsTo(RenderSchedule& schedule)
{
    if (Result<void> added = schedule.insertAfter(steps::sky, {.name = steps::grid,
                                                               .addPasses = addGrid,
                                                               .userData = &gridPipeline,
                                                               .prepare = prepareGrid,
                                                               .release = destroyEditorPipeline});
        !added)
    {
        return added;
    }
    if (Result<void> added = schedule.insertAfter(steps::opaque, {.name = steps::pick,
                                                                  .addPasses = addPick,
                                                                  .userData = &pickPipeline,
                                                                  .prepare = preparePick,
                                                                  .release = destroyEditorPipeline});
        !added)
    {
        return added;
    }
    // After the sprites, or they'd be drawn over it.
    if (Result<void> added = schedule.insertAfter(steps::sprites, {.name = steps::overdraw,
                                                                   .addPasses = addOverdraw,
                                                                   .prepare = prepareOverdraw,
                                                                   .release = releaseOverdraw});
        !added)
    {
        return added;
    }
    return schedule.insertAfter(steps::tonemap, {.name = steps::selectionOutline,
                                                 .addPasses = addSelectionOutline,
                                                 .userData = &outlinePipeline,
                                                 .prepare = prepareOutline,
                                                 .release = destroyEditorPipeline});
}

void setSurfaceGrid(SurfaceHandle surface, bool shown)
{
    if (EditorView* editor = editorView(surface.value))
    {
        editor->grid = shown;
    }
}

void setSurfaceOverdraw(SurfaceHandle surface, bool shown)
{
    if (EditorView* editor = editorView(surface.value))
    {
        editor->overdraw = shown;
    }
}

void setSurfaceSelection(SurfaceHandle surface, std::span<const ecs::Entity> entities)
{
    if (EditorView* editor = editorView(surface.value))
    {
        editor->selectedBits.clear();
        editor->anySelected = false;
        for (const ecs::Entity entity : entities)
        {
            if (entity == ecs::nullEntity)
            {
                continue;
            }
            const uint32_t id = ecs::indexOf(entity) + 1;
            if (editor->selectedBits.size() <= id / 32)
            {
                editor->selectedBits.resize(id / 32 + 1); // new words zero
            }
            editor->selectedBits[id / 32] |= 1u << (id % 32);
            editor->anySelected = true;
        }
    }
}

void setSurfacePickExclusion(SurfaceHandle surface, std::span<const ecs::Entity> entities)
{
    if (EditorView* editor = editorView(surface.value))
    {
        editor->excluded.clear();
        for (const ecs::Entity entity : entities)
        {
            if (entity != ecs::nullEntity)
            {
                editor->excluded.pushBack(ecs::indexOf(entity));
            }
        }
    }
}

void requestPick(SurfaceHandle surface, uint32_t x, uint32_t y)
{
    if (EditorView* editor = editorView(surface.value))
    {
        editor->pickWanted = true;
        editor->pickX = x;
        editor->pickY = y;
    }
}

PickResult pickResult(SurfaceHandle surface)
{
    EditorView* editor = editorView(surface.value);
    if (editor == nullptr)
    {
        return {};
    }
    // Each finished frame's pixel, newest last; its slot is free again after.
    const uint64_t done = surfaceFramesDone(surface.value);
    for (uint32_t slot = 0; slot < framesInFlight; ++slot)
    {
        const EditorView::Pending& pending = editor->pending[slot];
        if (pending.frame == 0 || pending.frame > done || editor->readback[slot] == nullptr)
        {
            continue;
        }
        readPick(*editor, slot);
    }
    return editor->result;
}

void addClearStep(RenderSchedule& schedule)
{
    (void)schedule.add({.name = steps::clear, .addPasses = addClear});
}

void addDefaultSteps(RenderSchedule& schedule)
{
    (void)schedule.add({.name = steps::skinning,
                        .addPasses = addSkinning,
                        .userData = &skinningPipeline,
                        .prepare = prepareSkinning,
                        .release = destroyPipeline});
    // Their pipelines are the materials' (Materials.cpp).
    (void)schedule.add({.name = steps::depthPrepass, .addPasses = addDepthPrepass});
    (void)schedule.add({.name = steps::lightClustering,
                        .addPasses = addLightClustering,
                        .userData = &clusterPipeline,
                        .prepare = prepareLightClustering,
                        .release = destroyPipeline});
    (void)schedule.add({.name = steps::shadows,
                        .addPasses = addShadows,
                        .userData = &clearTilePipeline,
                        .prepare = prepareShadowStep,
                        .release = releaseShadows});
    (void)schedule.add({.name = steps::opaque, .addPasses = addOpaque});
    (void)schedule.add({.name = steps::outlines, .addPasses = addOutlines});
    (void)schedule.add({.name = steps::sky,
                        .addPasses = addSky,
                        .userData = &skyPipeline,
                        .prepare = prepareSky,
                        .release = destroyPipeline});
    (void)schedule.add({.name = steps::transparent, .addPasses = addTransparent});
    (void)schedule.add({.name = steps::bloom, .addPasses = addBloom, .prepare = prepareBloom, .release = releaseBloom});
    (void)schedule.add({.name = steps::tonemap,
                        .addPasses = addTonemap,
                        .userData = &tonemapPipeline,
                        .prepare = prepareTonemap,
                        .release = destroyPipeline});
    (void)schedule.add(
        {.name = steps::sprites, .addPasses = addSprites, .prepare = prepareSprites, .release = releaseSprites});
    (void)schedule.add({.name = steps::debugLines,
                        .addPasses = addDebugLines,
                        .userData = &debugLinePipeline,
                        .prepare = prepareDebugLines,
                        .release = releaseDebugLines});
}

Result<void> setMsaaSamples(uint32_t count)
{
    if (count != 1 && count != 2 && count != 4 && count != 8)
    {
        return Status::Unsupported;
    }
    slag::GraphicsDevice* device = renderDevice();
    if (device != nullptr && count > 1)
    {
        const slag::FormatSupport needed = count == 2   ? slag::FormatSupport::Multisample2
                                           : count == 4 ? slag::FormatSupport::Multisample4
                                                        : slag::FormatSupport::Multisample8;
        if ((device->formatSupport(sceneColorFormat) & needed) != needed ||
            (device->formatSupport(sceneDepthFormat) & needed) != needed)
        {
            return Status::Unsupported;
        }
    }
    if (count == samples)
    {
        return {};
    }
    if (device == nullptr)
    {
        samples = count;
        return {};
    }
    // Every step's pipelines again, with the GPU done with the old ones.
    (void)renderQueue()->waitIdle();
    RenderSchedule& schedule = renderSchedule();
    schedule.releaseAll();
    samples = count;
    if (Result<void> rebuilt = rebuildMaterialPipelines(); !rebuilt)
    {
        return rebuilt;
    }
    return schedule.prepareAll(*device);
}

uint32_t msaaSamples()
{
    return samples;
}

} // namespace crucible::render
