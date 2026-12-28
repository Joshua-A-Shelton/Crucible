# Naming

Final names chosen by the project owner. Anything not listed here is still
a placeholder (CLAUDE.md §7).

## Code organization (2026-10-26)

| Name | What it is |
|---|---|
| `crucible` | C++ namespace |
| `crucible_core` (`crucible::core`) | The C++ core library target |
| `Crucible` | C# root namespace |
| `Crucible.Engine` | The engine's C# assembly |
| `src/native/`, `src/managed/` | C++ and C# source folders, mirrored under `tests/` |
| `CRUCIBLE_` | Prefix for macros and CMake options |
| `crucible_core_static` | The static form of the core library, for AOT builds |
| `crucible_launcher` | The launcher executable target (shipped games are named after the game) |
| `Crucible.Hosting` | Namespace of the engine's managed entry point |
| `Crucible.BindGen` | The binding generator tool |
| `Crucible.TestGame` | Small test game assembly for hot-reload tests |

## Files and tools (2026-10-28)

Settled in a review of M4's and M5's placeholders (ADR 0047's amendment).

| Name | What it is |
|---|---|
| `.crproject` | The project file |
| `.crmeta` | A source file's sidecar: GUID, importer, settings (`hero.png.crmeta`) |
| `.crscene` | A scene (JSON) |
| `.crprefab` | A prefab (JSON) |
| `.crmesh` | An imported model (binary, kind MESH) |
| `.crtexture` | An imported texture (binary, kind TXTR) |
| `.crshader` | A compiled shader (binary, kind SHDR) |
| `shaderfax` | The build's shader compiler (C++ executable and CMake target) |
| `crucible_add_shader` | The CMake function that runs it |
| `[GpuShared]` | Slang attribute: a struct C++ and C# mirror |
| `CRBN`, `TXTR`, `MESH`, `SHDR`, and section tags | Binary-file magic and tags (ADRs 0039, 0042, 0043, 0047) |

## Rendering (2026-10-28)

| Name | What it is |
|---|---|
| `RenderSchedule` | The frame's ordered render steps (ADR 0048) |
| `RenderStep` | One entry: a named step adding 1..n graph passes |
| `RenderStepContext` | What a step sees while adding its passes |
| `Blackboard`, `BlackboardKey` | Resources steps share by name |
| `Backbuffer` | The built-in blackboard key for the surface's image |
| `renderFrame` / `Render.Api.RenderFrame` | Renders and presents one frame |
| `RenderSystem` | The C# system calling it, in RenderSubmit |
| `Clear`, `Triangle` | The first render steps (temporary, until M5 step 5) |

## GPU assets (2026-10-29)

| Name | What it is |
|---|---|
| `MeshHandle`, `TextureHandle` | A loaded model or texture (ADR 0049); Slag's render graph handles became `RenderGraphTexture` and `RenderGraphBuffer` to keep them apart (Slag 1.1.0) |
| `acquireMesh` / `releaseMesh`, `acquireTexture` / `releaseTexture` | Counted use by asset ID |
| `loadMesh` / `unloadMesh`, `loadTexture` / `unloadTexture` | From bytes, outside the asset system |
| `meshData(MeshHandle)` → `MeshData` | What render steps read to draw a model |
| `textureDescriptor`, `samplerDescriptor` | Resource- and sampler-heap slots for shaders |
| `Sampler`: `LinearRepeat`, `LinearClamp`, `PointClamp` | The fixed samplers |
| `crucible/RenderAssets.h`, `setAssetReader` | The header, and C#'s byte reader |
| `RenderAssets` | The C# class |
| `crucible/MeshFile.h`, `crucible/TextureFile.h` | The imported files' layouts, in the core |
| `AssetId` (C++) | The same 16 bytes as C#'s |

## Transforms and cameras (2026-10-29)

| Name | What it is |
|---|---|
| `crucible/Transform.h`: `LocalTransform`, `WorldTransform` (`matrix`) | Transforms, in `crucible::scenes` / `Crucible.Scenes` (ADR 0050) |
| `updateWorldTransforms`, C# `World.UpdateWorldTransforms` | Propagation on demand |
| `computeWorldTransform`, C# `World.ComputeWorldTransform` | One entity's world matrix now, not stored |
| `SystemContext::lastRunVersion`, C# `FrameContext.LastRunVersion` | The version of a system's previous run (ADR 0034 amendment) |
| `changedSince(world, entity, ...)`, C# `World.ChangedSince` | Per-entity form of `changedSince` |
| `crucible.TransformPropagation` | The propagation system |
| `crucible/Camera.h`: `Camera`, `CameraProjection` (`Perspective`, `Orthographic`) | The camera component, in `crucible::render` / `Crucible.Render` |
| `Camera` fields: `projection`, `fieldOfViewY`, `orthographicHeight`, `nearPlane`, `farPlane`, `priority` | Full vertical angle, full height |
| `ViewConstants`: `view`, `projection`, `viewProjection`, `inverseView`, `inverseProjection`, `inverseViewProjection`, `cameraPosition`, `time`, `viewportSize` | The per-frame view for shaders |
| Blackboard key `View`, `viewKey()` | Where steps find the frame's `ViewConstants` |
| `Matrix4x4::perspectiveReverseZInfinite`, `orthographicReverseZ` | The renderer's projections |

## Drawing meshes (2026-10-29)

| Name | What it is |
|---|---|
| `crucible/MeshInstance.h`: `MeshInstance` (`model`, `mesh`), `LoadedMesh` (`handle`) | The saved instance, and the renderer's resolved handle (ADR 0051) |
| `crucible/DrawList.h`: `DrawList` (`batches`, `instances`, `transforms`), `DrawBatch` (`model`, `mesh`, `lod`, `firstInstance`, `instanceCount`, `baseColorTextures`) | What render steps draw |
| `RenderStepContext`: `world`, `view`, `draws` | What steps get for drawing |
| `DepthPrepass`, `Opaque`, `Resolve` | The default render steps |
| Blackboard keys `SceneDepth`, `SceneColor`; `sceneDepthKey()`, `sceneColorKey()` | The MSAA targets |
| `MeshData::descriptor` | The model buffer's raw-buffer slot |
| `setMsaaSamples`, `msaaSamples`, launcher `--msaa` | The MSAA sample count |
| `renderFrame(..., lastRunVersion, ...)` | The render system's last-run version |
| `shaders/crucible/mesh.slang` (`depthVertex`, `opaqueVertex`, `opaquePixel`), `resolve.slang` (`fullscreenVertex`, `resolvePixel`) | The default steps' shaders |
| `InstanceTransform` (`x`, `y`, `z`), `DrawConstants` | GPU structs: world matrix columns, per-draw push constants |

## Materials (2026-11-02)

| Name | What it is |
|---|---|
| `.crmaterial`, `.crmat` | Authored material (JSON) and its imported binary (ADR 0052; M5 step 6b) |
| `Shader` importer | Material shaders, `.slang` to `.crshader` (6b) |
| Module `crucible.material`: `IMaterial` (`surface`, `shading`, `Shading`), `IShadingModel` (`Data`, `Accumulator`, `begin`, `light`, `ambient`, `finish`) | The interfaces |
| `SurfaceInput` (`toWorld`), `SurfaceData` (`defaults`), `LightSample`, `AmbientSample`, `TextureSlot` | What materials and models see |
| `ToonShading`, `ToonData` (`bands`, `softness`, `shadowTint`, `rimWidth`, `rimColor`), `PbrShading`, `PbrData` | The shading models |
| `sampleTexture`, `linearRepeatSampler`, `linearClampSampler`, `pointClampSampler` | Helpers |
| `MaterialVertex`, `materialVertexMain`, `surfaceInput`, `loadMaterial`, `shadeMaterial`, `clipMaterial` | Engine-side library functions |
| `shaders/crucible/default.slang`: `DefaultMaterial`, `DefaultToon`, `DefaultPbr`; entries `materialVertex`, `toonPixel`, `pbrPixel`, `maskPixel` | The built-in materials |
| `crucible/MaterialFile.h`: `MaterialInfo`, `MaterialTexture`, `AlphaMode`, `DefaultMaterialType`; section `MTLS` | Material records |
| `MeshImportSettings.Shading`, `ShadingModel` (`Toon`, `Pbr`) | Generated materials' shading |
| `MaterialHandle`, `DrawBatch::materials` | Runtime |
| C# per-shader structs named after the Slang type (`Brick`), in `Crucible.Materials`; `RenderAssets.SetMaterial`; C++ `acquireMaterial` / `releaseMaterial`, `setMaterialParameters` | Runtime changes from C# (6b) |

## Game materials (2026-11-02, M5 step 6b)

| Name | What it is |
|---|---|
| `TextureSlot` (Slang `{ index; sample(uv, fallback) }`, C# `{ Index }`) | A texture parameter |
| Field initializers | A material's defaults (no attribute) |
| `IMaterialData` (`ShaderId`, `TypeName`); generated `Defaults`, `<Type><Field>Array` | The generated C# structs, in `Code/Generated/Materials/<Type>.g.cs` |
| `.crmaterial` keys: `$guid`, `Shader`, `Type`, `AlphaMode`, `DoubleSided`, `AlphaCutoff`, `Values`, `Textures` | The authored material |
| `MeshImportSettings.Materials` | Slots remapped to authored materials |
| `MaterialTypeInfo`, `MaterialParameter`, `MaterialParameterKind` (`Float`, `Int`, `Uint`, `Texture`); `shaderMaterialTypesTag` (MTYP), `meshRemappedMaterialsTag` (MRMP), `materialFileKind` (MATR) | Records |
| Library `materialForward<M>`, `materialMask<M>`; entries `<Type>_forward`, `<Type>_mask`, `materialVertex`; `DrawConstants.alphaCutoff` | Specialized entry points |
| `MaterialImporter` (`"Material"`), `ShaderImportSettings`, `MaterialImportSettings`, `ShaderImporter.LibraryFolder`; `ImportContext.ReadImported`, `WriteGeneratedSource`, `AssetsFolder` | Importers |
| `shaderfax --materials`, `crucible_add_shader(... MATERIALS)` | Building material shaders |
| `acquireMaterial`, `releaseMaterial`, `setMaterialParameters`; internal `materialShader`, `materialTypeName`, `createMaterialFromRecords`, `readAsset` | Runtime |
| `compileMaterialShader`, `compiledSectionCount` / `compiledSection` / `copyCompiledSection`, `compiledDependencyCount` / `compiledDependency`, `ShaderSectionInfo` | The importers' compiler API |

## Lighting (2026-11-02)

| Name | What it is |
|---|---|
| `crucible/Lights.h`: `DirectionalLight` (`color`, `intensity`), `PointLight` (+ `range`), `SpotLight` (+ `innerConeAngle`, `outerConeAngle`, full angles), `AmbientLight` (`skyColor`, `groundColor`, `intensity`) | Light components, C# `Crucible.Render.*` (ADR 0053) |
| `maxDirectionalLights` (4), `maxVisibleLights` (1024), `maxLightsPerCluster` (64) | Limits |
| Step `LightClustering`; blackboard keys `Lights`, `LightClusters`; `lightsKey()`, `lightClustersKey()` | The render step |
| `[GpuShared] LightData` (`position`, `range`, `direction`, `spotScale`, `color`, `spotOffset`; `padding0`, `padding1`, `padding2`, which fill it to 64 bytes) | A light as shaders read it |
| `ViewConstants`: `clusterTileSize`, `ambientSky`, `clusterSliceScale`, `ambientGround`, `clusterSliceBias`, `directionalLightCount`, `lightCount`, `lights`, `clusterRanges`, `clusterLights` | The frame's lighting |
| `shaders/crucible/clusters.slang` (`buildClusters`); library `clusterOf`, `pointSample` | Shaders |

## Shadows (2026-11-02)

| Name | What it is |
|---|---|
| `DirectionalLight` `castsShadows`, `shadowDistance`; `PointLight` / `SpotLight` `castsShadows`; `MeshInstance::noShadows` | What casts (ADR 0054); zeroed components cast from meshes, not lights |
| `shadowCascadeCount` (4), `maxShadowedLights` (16) | Limits, in `crucible/Lights.h` |
| `setShadowMapSize` / `shadowMapSize`, `setShadowAtlasSize` / `shadowAtlasSize`; launcher `--shadow-map-size`, `--shadow-atlas-size` | Quality settings |
| Step `Shadows`; graph passes `ShadowCascade`, `ShadowAtlas`; blackboard keys `ShadowCascades`, `ShadowAtlas`; `shadowCascadesKey()`, `shadowAtlasKey()` | The render step |
| `[GpuShared] ShadowView` (`viewProjection`, `rect`, `texelSize`, `normalOffset`, `normalOffsetPerMeter`, `layer`); `LightData::shadowView`, `noShadowView` | Shadow views as shaders read them |
| `ViewConstants`: `shadowViews`, `cascadeMap`, `shadowAtlas`, `cascadeSplits` | The frame's shadows |
| `LightSample::shadow` | What shading models receive |
| `shaders/crucible/shadows.slang`: `sunShadow`, `localShadow`, `shadowComparisonSampler`; mesh.slang `clearTileVertex` | Shaders |

## Sky and transparency (2026-11-02, M5 step 9a)

| Name | What it is |
|---|---|
| `crucible/Sky.h`: `Sky` (`zenithColor`, `horizonColor`, `groundColor`, `intensity`, `sunSize`, `sunIntensity`); registered by `registerLights` | The sky component, C# `Crucible.Render.Sky` (ADR 0055) |
| Steps `Sky`, `Transparent` | Render steps |
| `shaders/crucible/sky.slang` (`skyVertex`, `skyPixel`); `ViewConstants`: `skyZenith`, `skyHorizon`, `skyGround`, `skySunCosine`, `skySunIntensity`, `sky` | The sky's shader and constants |
| Library `materialTransparent<M>`, `materialCoverage<M>`; entries `<Type>_transparent`, `<Type>_coverage`; default.slang `toonTransparentPixel`, `pbrTransparentPixel`, `coveragePixel`; `MaterialPipelines::transparent` | Transparency and alpha-to-coverage |
| `specularAntialiasing(normal, roughness)` | Specular AA helper |

## Finishing and outlines (2026-11-03, M5 step 9b)

| Name | What it is |
|---|---|
| `crucible/PostProcess.h`: `PostProcess` (`exposure`, `tonemapper`, `bloomStrength`, `bloomThreshold`, `contrast`, `saturation`, `temperature`, `tint`, `lift`, `gamma`, `gain`), `Tonemapper` (`PbrNeutral`, `AgX`, `Aces`); registered by `registerCamera` | The camera's finishing, C# `Crucible.Render.PostProcess` (ADR 0055) |
| Steps `Bloom`, `Tonemap` (was `Resolve`), `Outlines`; blackboard key `Bloom` (`bloomKey()`); passes `BloomPrefilter`, `BloomDownsample`, `BloomUpsample` | Render steps |
| `ViewConstants`: `whiteBalance`, `lift`, `contrast`, `gamma`, `saturation`, `gain`, `tonemapper`, `exposureScale`, `bloomStrength`, `bloomThreshold`, `bloomLevels` | The frame's finishing |
| `bloom.slang` (`bloomVertex`, `bloomPrefilterPixel`, `bloomDownsamplePixel`, `bloomUpsamplePixel`); `tonemap.slang` (`fullscreenVertex`, `tonemapPixel`) | Shaders |
| `MaterialInfo::outlineWidth`, `outlineColor`, `outlineTint`; `.crmaterial` and `MeshImportSettings` `Outline { Width, Color, Tint }`, C# `OutlineSettings` | A material's outline |
| `MeshAttribute::OutlineNormals`, stream `ONRM` | Outline normals |
| Library `outlineVertexMain`, `materialOutline<M>`, `worldNormal`, `outlineFadeDistance`; entries `outlineVertex`, `<Type>_outline`, default.slang `toonOutlinePixel`, `pbrOutlinePixel`; `MaterialPipelines::outline`; `DrawConstants` `outlineNormals`, `outlineWidth`, `outlineColor`, `outlineTint` | Hull rendering |

## The M5 demonstration (2026-11-03, M5 step 10)

| Name | What it is |
|---|---|
| `samples/Diorama` (`Crucible.Samples.Diorama`), `make_scene.py`, `run_diorama.cmake`; CTest `samples.diorama` | The demonstration (ADR 0056) |
| `--game-arg` `project`, `frames`, `capture`, `compare`, `measure` | Its options |

## Fonts and text (2026-11-03, M6 step 1)

| Name | What it is |
|---|---|
| `FontImporter` (`"Font"`), `.crfont`, kind `FONT` | The font asset (ADR 0057) |
| `crucible::text` (C# `Crucible.Text`): `FontHandle`, `acquireFont` / `releaseFont`, `loadFont` / `unloadFont`; C# `Fonts.Acquire` / `Fonts.Release` | Fonts |
| `TextLayout`, `TextLayout.Shape(font, style, text, wrapWidth)`; `TextStyle` (`Size`, `Scale`, `LineHeight`, `Rendering`) | A shaped, broken text |
| `GlyphRendering` (`Exact`, `DistanceField`) | Which glyph path a style draws with |
| `GlyphCache` (`GlyphCache.cpp`); `Font.cpp`, `Shaping.cpp` | Native text |
| `FontImportSettings`; section `DATA` | The importer's settings and the font file's one section |
| `shapeText`, `destroyTextLayout`, `TextLayoutHandle` | Native layouts |
| `textMetrics` → `TextMetrics` (`width`, `height`, `lineCount`); `textLine` → `TextLine` (`start`, `end`, `width`, `top`, `baseline`, `height`); `hitTestText`; `textCaret` → `TextCaret` (`x`, `top`, `height`, `line`) | Layout queries |
| `textGlyphs` → `PositionedGlyph` (`glyph`, `x`, `y`, `offset`) | Glyphs for drawing (C++ only) |
| `text::shutdown`, `MemoryTag::Text` | Lifetime and memory accounting |
| C# `Fonts.Load` / `Fonts.Unload`; `TextLayout.Size`, `LineCount`, `Line(index)`, `HitTest(point)`, `Caret(index)`, `Handle` | C# API |

## C# render steps (2026-11-03, M6 step 2)

| Name | What it is |
|---|---|
| `IRenderStep` (`Prepare`, `AddPasses`, `Release`) | A C# render step (ADR 0058) |
| C# `RenderSchedule` (`Add`, `InsertBefore`, `InsertAfter`, `Replace`, `Remove`, `StepNames`) | Placing C# steps among the C++ ones |
| `RenderStepContext` (`Width`, `Height`, `Frame`, `FrameDataDescriptor`, `MsaaSamples`, `Texture`, `Buffer`, `Publish`, `CreateTexture`, `CreateBuffer`, `Upload<T>`, `AddPass`) | What a step sees in `AddPasses` |
| `FrameData<T>` (`Data`, `Offset`, `Size`); the frame data | Per-frame data for shaders |
| `RenderPass` (`Use`, `RenderTarget`, `DepthTarget`, `Commands`); `RenderCommands` (`SetPipeline`, `PushConstants`, `SetConstantBuffer`, `SetViewport`, `SetScissor`, `Draw`, `Dispatch`, `BeginLabel`, `EndLabel`) | A pass and its commands |
| `BlackboardKey.Register`, `Name`, `Backbuffer`, `View`, `SceneDepth`, `SceneColor`, `Bloom` | Blackboard keys from C# |
| `crucible/RenderCommands.h`: `PipelineHandle`, `GraphTexture`, `GraphBuffer`, `RenderFormat`, `BlendMode` (`Opaque`, `Alpha`, `Premultiplied`, `Additive`), `CullMode`, `CompareOp`, `Topology`, `GraphicsPipelineState`, `PassQueue`, `ResourceUsage`, `TextureUsage`, `TransientTextureDesc`, `LoadAction`, `StoreAction` | Exposed types |
| `createGraphicsPipeline`, `createComputePipeline`, `destroyPipeline`, `pipelineCount` | Pipelines from shader assets |
| `StepFrame`, `StepFrameInfo`, `StepMemory`, `StepPlacement`, `StepCall`; `setStepTrampoline`, `insertManagedStep`, `removeStep`, `stepCount`, `stepName`, `stepFrameInfo`, `stepTexture`, `stepBuffer`, `publishTexture`, `publishBuffer`, `createStepTexture`, `createStepBuffer`, `addStepPass`, `useTexture`, `useBuffer`, `passRenderTarget`, `passDepthTarget`, `passCommands`, `uploadFrameData` | The engine's internal step functions |
| `RenderCommandType`, `RenderCommandHeader`; `SetPipelineCommand`, `PushConstantsCommand`, `SetConstantBufferCommand`, `SetViewportCommand`, `SetScissorCommand`, `DrawCommand`, `DispatchCommand`, `BeginLabelCommand` | Command records |
| `Crucible.RenderStepGame`; CTest `launcher.jit.render-steps` | The C# GPU test |

## UI drawing (2026-11-03, M6 step 3)

| Name | What it is |
|---|---|
| `Crucible.UI.Canvas` (`Scale`, `Count`, `Clear`, `FillRect`, `StrokeRect`, `DrawImage`, `DrawNineSlice`, `DrawText`, `DrawLine`, `DrawPolyline`, `DrawShadow`, `PushClip` / `PopClip`, `PushTransform` / `PopTransform`) | The 2D drawing API (ADR 0059), and the step that draws it |
| Step `UI`; pass `GlyphUpload` | The UI's render step, and the glyph pages' copy |
| `text::writeTextQuads` | A layout's glyphs as UI instances |
| `UiInstance` (`rect`, `transform`, `translation`, `kind`, `texture`, `radii`, `color`, `color2`, `uv`, `extra`, `extra2`, `clip`), `uiRect` … `uiShadow`, `uiGradientNone` / `Linear` / `Radial`; `shaders/crucible/ui.slang` | The UI shader's instance |
| `Gradient` (`Linear`, `Radial`; `Kind`, `Start`, `End`, `Radius`, `StartColor`, `EndColor`), `GradientKind` | Gradient fills |
| `GlyphUpload.cpp`: `glyphPageDescriptor`, `glyphPageDescriptors`, `beginGlyphUpload`, `finishGlyphUpload`, `stopGlyphUpload`; `destroyAfterFrame` | The glyph pages on the GPU |
| `createEngineGraphicsPipeline`, `textGlyphCount` | Engine pipelines; a layout's glyph count |
| `CanvasChecks`, CTest `launcher.jit.canvas`, `canvas.png`; `docs/learning/drawing-2d.md` | The canvas test and its note |

## Elements and layout (2026-11-03, M6 step 4)

| Name | What it is |
|---|---|
| `UIElement` (`Measure`, `Arrange`, `MeasureCore`, `ArrangeCore`, `OnDraw`) | An element of the UI tree (ADR 0060) |
| `UIRoot` | A surface's UI, and the `UI` step that draws it |
| `StackPanel`, `Grid`, `DockPanel`, `AnchorPanel` | The panels |
| `UIElement` members: `Width`, `Height`, `MinWidth`, `MinHeight`, `MaxWidth`, `MaxHeight`, `Margin`, `Padding`, `HorizontalAlignment`, `VerticalAlignment`, `Visibility`, `IsHitTestVisible`, `ClipToBounds`, `RenderTransform`, `TransformOrigin`, `Background`, `CornerRadii`, `DesiredSize`, `Bounds`, `ActualSize`, `InvalidateMeasure`, `InvalidateArrange`, `InvalidateVisual`; `Panel` (`Add`, `Insert`, `Remove`, `Clear`) | Element settings and children |
| `Thickness`, `HorizontalAlignment` / `VerticalAlignment` (`Stretch`, `Start`, `Center`, `End`), `Visibility` (`Visible`, `Hidden`, `Collapsed`), `Orientation` | Layout types |
| `GridLength` (`Auto`, `Pixels`, `Star`), `GridUnit`; `Grid.Columns`, `Rows`, `ColumnSpacing`, `RowSpacing`, `DefinitionsChanged`, `SetRow`, `SetColumn`, `SetRowSpan`, `SetColumnSpan`; `StackPanel.Spacing` | Stacks and grids |
| `Dock`, `DockPanel.SetDock`, `LastChildFill`; `Anchors` (`Fill`, `TopLeft` … `BottomRight`, `Center`, `At`, `Inset`), `AnchorPanel.SetAnchors` | Docking and anchors |
| `UIRoot.Content`, `Scale`, `Size`, `UpdateLayout`, `HitTest` | The root |
| `LayoutChecks`, CTest `launcher.jit.layout`, `layout.png`; `docs/learning/ui-layout.md` | The layout test and its note |

## Styling and animation (2026-11-03, M6 step 5)

| Name | What it is |
|---|---|
| `StyledProperty<T>` | A stylable, animatable property (ADR 0061) |
| `Theme`, `Style`, `Selector` | Styles for a UI, one style, and what it matches |
| `.crstyle` | The authored theme file (JSON) |
| `UIState` (`Hover`, `Pressed`, `Focus`, `Disabled`); `UIElement.Animate` | States selectors match; tweens |
| `Invalidates` (`None`, `Measure`, `Visual`), `StyledProperty.Invalidates` | What a property's change invalidates (renamed from `PropertyAffects` / `Affects`) |
| `StyledProperty` members: `Register`, `Find`, `Default`, `Interpolate`, `Owner`; `StyleValues` (`ReadFloat`, `ReadVector2`, `ReadVector4`, `ReadThickness`, `ReadColor`, `ReadAssetId`, `ReadEnum`, `Lerp`, `LerpColor`) | Registering properties; JSON readers and blends |
| `Classes` (`Add`, `Remove`, `Set`, `Contains`; renamed from `ClassList`), `Transition`, `Easing` (`Linear`, `Ease`, `EaseIn`, `EaseOut`, `EaseInOut`, `Evaluate`) | An element's classes; transitions and easing |
| `UIElement.GetValue`, `SetValue`, `ClearValue`, `IsSet`, `Classes`, `State`; `BorderWidth`, `BorderColor`, `Opacity`, `Foreground`, `Font`, `FontSize`, `RenderScale`, `RenderRotation`, `RenderOffset`; `…Property` fields | Element styling members |
| `Theme.Add`, `Clear`, `ReplaceWith`, `Parse`, `Load`, `Version`; `Style.Set`, `Transition`, `Values`, `Transitions`; `Selector.Parse`, `Matches`, `Specificity`; `UIRoot.Theme`, `Now`, `IsAnimating`, `UpdateStyles`; `Canvas.PushOpacity` / `PopOpacity` | Themes, styles, and the root |
| `.crsty` (kind `STYL`, section `JSON`), `StyleImporter` (`"Style"`), `StyleImportSettings`; JSON keys `Styles`, `Selector`, `Set`, `Transitions`, `Duration`, `Easing`; states `:hover`, `:pressed`, `:focus`, `:disabled` | The theme files |
| `StyleChecks`, CTest `launcher.jit.styles`, `styles.png`; `docs/learning/styling-and-animation.md` | The styles test and its note |

## UI input (2026-11-03, M6 step 6)

| Name | What it is |
|---|---|
| `PointerEvent`, `KeyEvent`, `NavigationEvent` | UI event arguments (ADR 0062) |
| `Activate` / `Cancel` (`OnActivate` / `Activated`, `OnCancel` / `Canceled`) | Device-neutral actions |
| `IsFocusScope`, `NavigateUp` / `NavigateDown` / `NavigateLeft` / `NavigateRight`, `UIRoot.FocusedElement`, `UIElement.Focus()` | Focus |
| `UIInputMap`, `UIInputSystem` | Gamepad mapping; the engine system feeding roots |
| Platform events `MouseWheel`, `GamepadAdded` / `GamepadRemoved`, `GamepadButtonDown` / `GamepadButtonUp`, `GamepadAxis`, `DisplayScaleChanged`; `KeyModifiers` (`Shift`, `Ctrl`, `Alt`, `Gui`), `GamepadButton` (`South` … `DpadRight`), `GamepadAxis`, `InputEvent::modifiers`, `windowDisplayScale` | Platform input |
| `UIEvent` (`Handled`, `Source`), `PointerButton`, `PointerEvent` (`Position`, `Button`, `Wheel`, `Modifiers`), `KeyEvent` (`Scancode`, `Modifiers`, `IsRepeat`), `NavigationDirection` (`Up`, `Down`, `Left`, `Right`, `Next`, `Previous`), `UIAction`; `UIInputMap` (`Buttons`, `StickThreshold`, `RepeatDelay`, `RepeatInterval`) | Event types and the gamepad map |
| `UIElement` input: `IsFocusable`, `TabIndex`, `IsFocused`, `IsEnabled`; `OnPointerEnter` / `Leave` / `Move` / `Down` / `Up` / `Wheel`, `OnKeyDown` / `Up`, `OnNavigate`, `OnGotFocus` / `OnLostFocus`; events `PointerEnter` … `PointerWheel`, `KeyDown`, `KeyUp`, `Navigate`, `GotFocus`, `LostFocus` | Element handlers |
| `UIRoot.Window`, `Attached`, `InputMap`, `HandledPointer`, `HandledKeyboard`, `ProcessInput`, `ClearFocus`, `MoveOrNavigate`, `MoveFocus`; `docs/learning/ui-input.md` | Root input; the note |

## Controls (2026-11-03, M6 step 7)

| Name | What it is |
|---|---|
| `Label`, `Button`, `Toggle`, `Slider`, `Image`, `ScrollView`, `ListBox`, `Spinner` (renamed from `Selector`, which the style's `Selector` uses), `ComboBox`, `Popup` | The controls (ADR 0063) |
| `SliderTrack`, `SliderThumb`, `ToggleBox`, `ToggleMark`, `ScrollBar`, `ScrollThumb`, `ListItem`, `SpinnerArrow`, `ComboBoxArrow` | Their parts |
| `ButtonBase` (`Content`, `Text`, `Clicked`, `OnClicked`); `Label` (`Text`, `Wrap`, `TextRendering`, `Layout`); `Toggle` (`IsOn`, `Changed`, `Box`, `Mark`; class `on`) | Text and buttons |
| `Slider` (`Minimum`, `Maximum`, `Value`, `Step`, `ValueChanged`, `Track`, `Thumb`); `Image` (`Texture`, `Stretch`, `SliceInsets`, `SourceSlice`, `Tint`, `NaturalSize`, `Fit`); `Stretch` (`None`, `Fill`, `Uniform`, `UniformToFill`) | Sliders and images |
| `ScrollView` (`Content`, `ScrollsHorizontally`, `ScrollsVertically`, `WheelStep`, `Offset`, `Extent`, `Viewport`, `ScrollTo`, `ScrollBy`, `ScrollIntoView`, `VerticalBar`, `HorizontalBar`; bar classes `vertical`, `horizontal`) | Scrolling |
| `UIRoot.DefaultFont`, `UIRoot.Popups`, `Theme.CreateDefault`, `UIElement.OnAttached` / `OnDetached`; native `textureSize`, `TextureSize` | Support |
| `Popup` (`Content`, `Anchor`, `Open`, `Close`, `Closed`, `IsOpen`); `ListBox` (`ItemCount`, `CreateItem`, `BindItem`, `EstimatedItemHeight`, `SelectedIndex`, `SelectionChanged`, `ItemActivated`, `ItemsChanged`, `ScrollIntoView`, `FocusItem`, `RealizedCount`); `ListItem` (`Index`, `Content`, `List`; class `selected`) | Popups and lists |
| `Spinner` (`Options`, `SelectedIndex`, `SelectedOption`, `Wraps`, `Step`, `SelectionChanged`, `ValueLabel`; arrow classes `previous`, `next`); `ComboBox` (`Options`, `SelectedIndex`, `SelectedOption`, `SelectionChanged`, `Popup`, `List`, `IsOpen`; list class `dropdown`) | Choices |
| `ControlsChecks`, CTest `launcher.jit.controls`, `controls.png`; `docs/learning/controls.md` | The controls test and its note |

## The M6 demonstration (2026-11-03, M6 step 8)

| Name | What it is |
|---|---|
| `samples/UiShowcase` (`Crucible.Samples.UiShowcase`), CTest `samples.ui` | The demonstration (ADR 0064) |
| `--game-arg` `project`, `input`, `capture`, `compare` | Its options |
| `input=none`; `Menu`, `ShowcaseSystem`, `ShowcaseSettings`, `run_ui.cmake`; captures `scale-<s>.png`, `options-<s>.png`; class `probe`, `Showcase.crstyle` | The sample's parts |
| `UIElement.Root` (public) | The root an element is in |
| `docs/learning/testing-a-ui.md` | The demonstration's note |

## Text editing (2026-11-04, M7 step 1)

All settled by the owner (2026-11-04): the fields and their events first,
the rest as drafted.

| Name | What it is |
|---|---|
| `TextField`, `NumberField` | The fields (ADR 0065) |
| `TextChanged`, `Committed` | Every change; an edit done |
| Platform event `TextInput`; `polledText`, `startTextInput` / `stopTextInput`, `clipboardText` / `setClipboardText` | Platform text input and the clipboard |
| `FrameContext.PolledText`; `UIRoot.ProcessInput(events, text)`, `TextTyped`, `DoubleClickTime`, `DoubleClickDistance` | The frame's typed text; the root |
| `TextInputEvent` (`Text`); `UIElement.OnTextInput` / `TextInput`, `AcceptsTextInput`, `OnFocusedTick`; `PointerEvent.ClickCount` | Elements and events |
| `Clipboard` (`Text`) | The UI's clipboard |
| `TextField` (`Text`, `Multiline`, `CaretColor`, `SelectionColor`, `CaretIndex`, `SelectionStart`, `SelectionLength`, `SelectedText`, `Select`, `SelectAll`, `Undo`, `Redo`, `Layout`, `Commit`, `IsEdited`, `OnTextChanged`) | The text field's members |
| `NumberField` (`Value`, `Minimum`, `Maximum`, `Step`, `ValueChanged`, `Format`) | The number field's members |
| `TextFieldChecks`, CTest `launcher.jit.textfields`, `textfields.png`; `docs/learning/text-editing.md` | The test and the note |

## The editor shell (2026-11-04, M7 step 2)

Settled by the owner, the alternatives where offered (`DockSpace`,
`DockGroup`, `EditorPanel`, `Shortcut`); the rest as drafted. Names added
while building (marked *) settled as drafted too.

| Name | What it is |
|---|---|
| `crucible_editor`, `Crucible.Editor`, `--project` | The editor launcher and assembly (ADR 0066) |
| `EditorSettings` (`RecentProjects`, `Layout`, `Load`, `Save`, `AddRecentProject`*, `DefaultPath`*, `MaxRecentProjects`*), `editor.json` | The user's settings |
| `DockSpace` (`Node`*, `Groups`*, `Panels`*, `LargestGroup`*, `Dock`*, `Take`*, `TargetAt`*, `ShowPreview`*), `DockSplit` (`Orientation`, `Sizes`, `Nodes`*, `Insert`*, `Add`*, `Remove`*, `SetSize`*), `DockGroup` (`Panels`*, `ActivePanel`*, `Add`*, `Activate`*, `Space`*), `DockTab` (`Panel`*), `Splitter` (`Thickness`*), `DockTarget` (`Left`, `Right`, `Top`, `Bottom`, `Center`) | Docking |
| `EditorPanel` (`Id`, `Title`, `Group`*), `PanelRegistry` (`Register`*, `Create`*, `Contains`*, `Panels`*), `HierarchyPanel`, `InspectorPanel`, `ViewportPanel`, `AssetsPanel`, `LogPanel` (`Add`*, `LineCount`*), `PlaceholderPanel`* | Panels |
| `EditorWindow` (`Window`*, `Surface`*, `IsMain`*, `Root`*, `DockSpace`*, `MenuBar`*, `StatusBar`*), `StatusBar` (`Text`*), the tab menu's "Dock to Main Window" | Windows |
| `MenuBar` (`Add`*, `Menus`*), `Menu` (`Title`*, `Items`*, `Add`*, `AddSeparator`*, `Close`*, `IsOpen`*), `MenuItem` (`IsChecked`, `Shortcut`, `Title`*, `Command`*, `Submenu`*, `Clicked`*; classes `bar`*, `open`*), `MenuSeparator`, `ContextMenu` (`Open`*), `Popup.Position`* | Menus |
| `Command` (`Id`, `Title`, `Execute`, `CanExecute`, `Shortcut`*, `IsChecked`*), `CommandRegistry` (`Add`*, `Remove`*, `Find`*, `HandleShortcut`*, `Commands`*), `Shortcut` (`Modifiers`*, `Keycode`*, `Matches`*); command IDs `File.OpenProject`*, `File.Quit`*, `Edit.Undo`*, `Edit.Redo`*, `Window.<panel>`*, `Window.ResetLayout`*, `Help.About`* | Commands |
| Platform `InputEvent::keycode`, C# `Keycode` (`A` … `Z`, `D0` … `D9`, `F1` … `F12`, `Return`*, `Escape`*, `Backspace`*, `Tab`*, `Space`*, `Delete`*, `Name`*), `KeyEvent.Keycode` | Keycodes |
| Events `DragMoved`, `DragDropped`, `DragCanceled`, `FileDialogResult`; `WindowDragSupport` (`None`, `DropOnly`, `Full`); `windowDragSupport`, `startWindowDrag`, `stopWindowDrag`, `windowPosition`, `setWindowPosition`, `pointerScreenPosition`, `showOpenFileDialog`, `preferencesPath` | The platform |
| `RenderSchedule` (an object: `Create`, `Default`, `Add`, `InsertBefore`, `InsertAfter`, `Replace`, `Remove`, `SetSurfaceSchedule`, `Dispose`), `setSurfaceSchedule`, `createRenderSchedule`*, `destroyRenderSchedule`*, the step `Clear`* | Render schedules |
| `EditorChecks`, CTest `launcher.jit.editor`, `editor.png`; `DockingTests`, `MenuTests`; `Crucible.Editor.Tests`*; `docs/learning/docking-and-windows.md` | Tests and the note |

## The editor's own window frames (2026-11-04, M7 step 2, ADR 0066 amended)

Settled as drafted: `TitleBar`, `WindowButton` (classes `minimize`,
`maximize`, `close`), `setWindowBordered`, `setWindowResizeBorder`,
`startWindowMove`, `minimizeWindow`, `maximizeWindow`, `restoreWindow`,
`windowMaximized`, `showWindowMenu`. Names added while building (marked *)
settled as drafted too:

| Name | What it is |
|---|---|
| `TitleBar` (`Title`*, `Leading`*, `MinimizeButton`*, `MaximizeButton`*, `CloseButton`*, `OnMoveStarted`*; label class `title`*) | The title bar's members |
| `WindowButton` (`Kind`*), `WindowButtonKind`* (`Minimize`*, `Maximize`*, `Close`*) | Window buttons |
| `EditorWindow.TitleBar`*, the editor's main title "<project> — Crucible" | The editor's frames |
| `TitleBarTests`* | Its tests |
| `setWindowParent`* | A window as another's child (floating windows) |

## The scene viewport (2026-11-04, M7 step 3)

Settled as drafted: `SceneView`, `EditorCamera`, `Selection` (`Selected`,
`Changed`), `TransformHandles`, `HandleMode` (`Move`, `Rotate`, `Scale`),
`HandleSpace` (`Local`, `World`), `setSurfaceCamera`, `clearSurfaceCamera`,
`surfaceTexture`, `resizeOffscreenSurface`, `requestPick`, `pickResult`,
`PickResult` (`frame`, `entity`, `hit`), `setSurfaceSelection`,
`addEditorSteps`, the steps `Grid`, `Pick`, `SelectionOutline`, the command
`File.OpenScene`, `--scene`, `Village.crscene`, `ViewportTests`, CTest
`launcher.jit.viewport`, `viewport.png`, `docs/learning/viewports-and-picking.md`.
Names added while building (marked *) settled as drafted too:

| Name | What it is |
|---|---|
| `setSurfaceGrid`*, `maxOutlined`*, the blackboard key `EntityIds`*, `entityAtIndex`*, `RenderStepContext::surface`* | Native additions |
| `RenderSchedule.AddEditorSteps`*, `World.Handle`* (public) | Engine C# |
| `EditorCamera` (`Pivot`*, `Distance`*, `Yaw`*, `Pitch`*, `FieldOfViewY`*, `NearPlane`*, `FlySpeed`*, `Orbit`*, `Look`*, `Pan`*, `Dolly`*, `Fly`*, `Frame`*, `View`*, `Projection`*, `Project`*, `Ray`*, `WorldSize`*) | The camera's members |
| `SceneView` (`Camera`*, `Handles`*, `ShowsGrid`*, `Surface`*, `LastFrameMilliseconds`*), `ViewportPanel.View`*, `EditorViewportSystem`*, `ViewportChecks`*, `--game-arg check-viewport`*, the shell's `Database`*, `Prefabs`*, `OpenScene`*, `ScenePath`*; the Diorama's `save-scene`* | The editor's parts |

## Undo and the hierarchy (2026-11-04, M7 step 4a)

Settled as drafted: `TreeView`, `TreeRow`, `TreeExpander`, `Dialog`,
`Popup.IsModal`, `EntityName` (`Value`), `UndoHistory`, `UndoStep`,
`BeginGroup`, `EndGroup`, the commands `File.NewScene`, `File.SaveScene`,
`File.SaveSceneAs`, `Edit.Delete`, `Edit.Duplicate`, `Edit.Rename`,
`Hierarchy.CreateEmpty`, `showSaveFileDialog`, `TreeViewTests`,
`UndoTests`, `HierarchyTests`, CTest `launcher.jit.hierarchy`,
`hierarchy.png`, `docs/learning/undo-and-hierarchies.md`. Names added
while building (marked *) settled as drafted too:

| Name | What it is |
|---|---|
| `TreeDrop`* (`Node`*, `Target`*, `Position`*), `TreeDropPosition`* (`Before`*, `After`*, `Inside`*) | A drag's drop |
| `TreeView` (`ChildrenOf`*, `BindRow`*, `Indent`*, `CanDrag`*, `RowCount`*, `RowNode`*, `RowDepth`*, `IndexOf`*, `ScrollView`*, `SelectedNode`*, `SelectionChanged`*, `Renamed`*, `Dropped`*, `ContextRequested`*, `IsExpanded`*, `SetExpanded`*, `Refresh`*, `ScrollIntoView`*, `FocusNode`*, `RowOf`*, `BeginRename`*) | The tree's members |
| `TreeRow` (`Tree`*, `Node`*, `Depth`*, `Text`*, `IsRenaming`*); classes `tree`* (its list rows), `open`* (an expanded expander), `tree-drop`* (the drop indicator), `dialog`*, `dialog-message`* | Rows and style classes |
| `Dialog` (`Message`*, `Chosen`*) | The dialog's members |
| `UndoHistory` (`Limit`*, `CanUndo`*, `CanRedo`*, `NextUndo`*, `NextRedo`*, `UndoCount`*, `RedoCount`*, `IsDirty`*, `Changed`*, `Push`*, `Do`*, `Undo`*, `Redo`*, `MarkSaved`*, `Clear`*), `UndoStep` (`Title`*, `Undo`*, `Redo`*) | Undo's members |
| `HierarchyPanel.Tree`*, `HierarchyChecks`*, `--game-arg check-hierarchy`*; the shell's `History`*, `SceneId`*, `IsDirty`*, `SceneName`*, `SceneChanged`*, `NewScene`*, `SaveScene`*, `SaveSceneAs`*, `WriteScene`*, `ConfirmDiscard`*, `RequestQuit`*, `Rename`*, `CreateEmpty`*, `Duplicate`*, `Delete`*, `Reparent`*, `LabelOf`* | The editor's parts |
| Internal: `SceneIds`*, `ComponentEdit`*, `SubtreeEdit`*, `ParentEdit`*, `Shell.Scene.cs`*, `SceneEdits.cs`* | Undo's insides |
| The menu and dialog text: "New Scene", "Save Scene", "Save Scene As…", "Rename", "Duplicate", "Delete", "Create Empty", the default name "Empty", "Save changes to X before quitting?" with "Save", "Don't Save", "Cancel"; the step titles "Move", "Rotate", "Scale", "Rename", "Create Empty", "Duplicate", "Delete", "Move in Hierarchy"; the title "Village.crscene* — Diorama — Crucible", "Untitled" | Text users see |

## The inspector (2026-11-05, M7 step 4b)

Settled as drafted: `SerializedFields`, `SerializedField` (`Name`,
`Kind`, `Element`, `EnumNames`, `Fields`, `Min`, `Max`, `Tooltip`,
`Header`, `IsColor`), `FieldKind` (the generator's kinds), `[Range]`,
`[Tooltip]`, `[Color]`, `[Header]`, `ColorField`, `ColorPicker`,
`InspectorPanel`, `ComponentSection`, `FieldEditor`, "Add Component",
"Remove Component", "Revert", "Revert All", the class `overridden`,
`InspectorTests`, `FieldTableTests`, `ColorPickerTests`, CTest
`launcher.jit.inspector`, `inspector.png`, ADR 0069,
`docs/learning/inspectors-and-metadata.md`. Names added while building
(marked *) settled as drafted too:

| Name | What it is |
|---|---|
| `SerializedField.HasRange`*; the attributes' `Min`*, `Max`*, `Text`* | Field table extras |
| `ColorField` (`Color`*, `HasAlpha`*, `Picker`*, `ColorChanged`*), `ColorPicker` (`Color`*, `HasAlpha`*, `Hsv`*, `ColorChanged`*, `ToLinear`*, `ToSrgb`*, `Hex`*, `TryParseHex`*); classes `color-picker`*, `color-r`*, `color-g`*, `color-b`*, `color-a`* | The color controls |
| `InspectorPanel` (`Entity`*, `Sections`*, `Pretty`*), `ComponentSection` (`Component`*, `Editors`*), `FieldEditor` (`Field`*, `IsOverridden`*, `Value`*, `Controls`*, `Nested`*, `EulerDegrees`*); classes `inspector-header`*, `inspector-title`*, `component`*, `component-header`*, `component-title`*, `field-name`*, `field-header`* | The inspector's members |
| The shell's `SetComponent`*, `AddComponent`*, `RemoveComponent`*; `InspectorChecks`*, `--game-arg check-inspector`* | The editor's parts |
| Internal: `IconButton`*, `PrefabValues`*, `ComponentSection.Json`* | Insides |
| "Nothing selected", "No fields", "Hex", "Value", "Matrix", "N items", "N entries (read-only)", "None"; step titles "Edit <field>", "Add to <list>", "Remove from <list>", "Add Component", "Remove Component", "Revert", "Revert All" | Text users see |

## Editor hints for C++ components (2026-11-09, ADR 0070)

Settled as drafted: `CRUCIBLE_HINT_COLOR`, `CRUCIBLE_HINT_RANGE(min, max)`,
`CRUCIBLE_HINT_TOOLTIP("…")`, `CRUCIBLE_HINT_HEADER("…")`, ADR 0070
"Editor hints for C++ components", the tests in `FieldTableTests`, the
section "Hints from C++ headers" in `docs/learning/inspectors-and-metadata.md`.
Added while building (placeholders): the binding generator's `FieldHints`*
(internal), the annotations `crucible_hint_color`*, `crucible_hint_range:`*,
`crucible_hint_tooltip:`*, `crucible_hint_header:`*, and the header "Grading"*.

## The asset browser (2026-11-09, M7 step 5)

Settled as drafted: `UIRoot.BeginDrag(payload, preview)`, `CancelDrag`,
`IsDragging`, `DragEvent` (`Payload`, `Position`, `Accepted`),
`UIElement.AllowDrop`, `DragEnter`, `DragOver`, `DragLeave`, `Drop`,
`PickResult.depth`, `setSurfacePickExclusion`, `AssetsPanel`, `AssetTile`,
`AssetWatcher`, `AssetDrag` (`Id`, `Path`), the commands `Assets.Refresh`
("Refresh", Ctrl+R) and `Assets.Reimport` ("Reimport"), the step "Place
<name>", `DragDropTests`, `AssetBrowserTests`, `AssetWatcherTests`, CTest
`launcher.jit.assets`, `assets.png`, ADR 0071,
`docs/learning/drag-drop-and-file-watching.md`. Names added while building
(marked *) settled as drafted too:

| Name | What it is |
|---|---|
| `UIRoot.DragPayload`*, `DragOutside`* (internal), `ContinueDrag`* (internal), `DropAt`* (internal); the On… overrides `OnDragEnter`*, `OnDragOver`*, `OnDragLeave`*, `OnDrop`* | Drag extras |
| `InputEventType.WindowFocusGained`*; `DrawList::entities`*; the pick target "PickDepths"* | Native additions |
| `AssetDatabase.Import(id, force)`* | Forced reimport |
| `AssetsPanel` (`Folder`*, `SelectedAsset`*, `Tiles`*, `Folders`*, `ShowFolder`*), `AssetTile` (`Path`*, `Asset`*, `IsFolder`*, `IsSelected`*, `Kind`*, `CanPlace`*); the kinds "Folder", "Model", "Prefab", "Texture", "Scene", "Shader", "Font", "Style", "Material", "File"*; `AssetWatcher` (`Folder`*, `QuietSeconds`*, `MarkAll`*, `TakeSettled`*) | Browser members |
| The shell's `AssetsChanged`*, `RefreshAssets`*, `Reimport`*, `CanPlace`*, `Placing`*, `Place`*, `PlacementPoint`*; `AssetChecks`*, `--game-arg check-assets`*; classes `asset-crumb`*, `asset-name`*, `drag-preview`* | The editor's parts |
| "Open", "No project open", "(not an asset)", "no importer", "not imported", "Assets / …" | Text users see |

## Play mode and a project's code (2026-11-09, M7 step 6a)

Settled as drafted: `GameBuilder`, the generated project
`Cache/Build/<Project>.Game.csproj` building `<Project>.Game.dll`, the
shell's `Play()`, `Stop()`, `IsPlaying`, `PlayStateChanged`, the command
`Play.Toggle` ("Play", Ctrl+P), `GamePanel` ("Game"), the title's "—
Playing", `GameBuildTests`, `PlayModeTests`, CTest `launcher.jit.play`,
`play.png`, ADR 0072, `docs/learning/play-mode-and-reloading.md` (and, for
6b, `RenderAssets.Reload(AssetId)`, `reloadRenderAsset`). Names added while
building (marked *) settled as drafted too:

| Name | What it is |
|---|---|
| `GameBuilder` (`AssemblyName`*, `ProjectFile`*, `OutputPath`*, `HasCode`*, `IsBuilding`*, `Start`*, `TakeFinished`*, `BuildNow`*, `ProjectText`*), `BuildError`* (`File`*, `Line`*, `Column`*, `Message`*), `GameBuild`* (`Succeeded`*, `Assembly`*, `Errors`*, `Output`*) | Building |
| The shell's `Game`*, `Builder`*, `BuildCode`*, `Shutdown`* (was `Stop`) | The shell |
| `GameView`* (`Surface`*, `HasInput`*, `TakeInput`*), `GamePanel.View`*; `PlayPhaseSystem`* and `PlayBeginFrame`*, `PlayInput`*, `PlayUpdate`*, `PlayAnimation`*, `PlayLateUpdate`*, `PlayRenderPrepare`*, `PlayRenderSubmit`*, `PlayEndFrame`* | Play's parts |
| `Diorama.Spin`* (`Start`*, `PerFrame`*), `Diorama.SpinSystem`*; `PlayChecks`*, `--game-arg check-play`* | Sample and checks |
| "Building <name>…", "Build error: …", "The game didn't build", "Reloaded while playing", "Playing (no game code: nothing runs)", "Stopped: the scene is as it was" | Text users see |

### Part b: GPU assets reloaded in place (2026-11-09, M7 step 6b)

Settled as drafted: `RenderAssets.Reload(AssetId)`, `reloadRenderAsset`,
`RenderAssetReloadTests`, `GpuReloadTests`, the section "Reloading GPU
assets" in `docs/learning/play-mode-and-reloading.md`, the checks in
`launcher.jit.play`, "Reloaded <path> on the GPU", "Can't reload <path>:
<reason>; the last version stays". Names added while building (marked *)
settled as drafted too:

| Name | What it is |
|---|---|
| `reloadMaterialAsset`*, `reloadGameShader`*, `waitForReload`*, `renderAssetReloads`* (RenderInternal.h) | Internal hooks |
| `LoadedMaterial::mismatched`* | A material whose reloaded shader's type changed size |

## Running a project standalone (2026-11-09, M7 step 7a)

Settled as drafted: the launcher's `--project` and `--scene` in the game
launcher (the game arguments `project=` and `scene=`), `ProjectStartup`
(Crucible.Hosting), `StandaloneRun`, `Cache/Run/<Scene>.crscene`, the
command `Play.RunStandalone` ("Run Standalone", Ctrl+Shift+P; "Stop
Standalone" while running), "Running <scene> standalone", "[game] <line>",
"The standalone run ended (exit code N)", ADR 0073 "Running a project
standalone", `docs/learning/running-standalone.md`, `ProjectStartupTests`,
`StandaloneRunTests`, CTest `launcher.jit.standalone` ("StandaloneChecks:
all N checks passed"). `AssetCache` (Crucible.Assets, in the engine)
replaces the drafted `AssetDatabase.OpenImported`, chosen by the owner.
Names added while building (marked *) settled as drafted too:

| Name | What it is |
|---|---|
| `AssetCache` (`Open`*, `Read`*, `FileOf`*, `Prefabs`*, `Count`*, `Root`*, `CacheFolder`*) | The engine's read-only cache |
| `ProjectStartup.Open`*; `LaunchOptions.editor`* | Opening a project in a game |
| `Command.CurrentTitle`* | A command's title that follows its state |
| `StandaloneRun` (`Arguments`*, `LauncherPath`*, `Start`*, `TakeLines`*, `TakeExit`*, `Stop`*, `IsRunning`*); the shell's `RunStandalone`*, `StopStandalone`*, `Standalone`* | The editor's parts |
| `StandaloneChecks`*, `--game-arg check-standalone`* | The check |
| "opened <scene>: N entities at the top"*, "<scene> has <component>, which nothing registered"*, "The standalone run was stopped"*, "Can't run standalone: …"* | Text users see |

## Native modules (2026-11-09, M7 step 7b)

Settled as drafted: the folder `Project/Native` (`Project.NativeFolder`),
the library `<Project>.Native` (in Cache/Build/Native), crucible/Module.h
with `crucibleModuleStart()`, `crucibleModuleStop()`, and
`CRUCIBLE_MODULE_EXPORT`, the core's `loadModule(path)`, the launcher's
`--module <file>`, `NativeBuilder`, "Building Diorama.Native…", "Built
Diorama.Native: restart the editor to load it", `Diorama::Bob` (`height`,
`speed`) and the system "Diorama.Bob", ADR 0074 "Native modules",
`docs/learning/native-modules.md`, `NativeBuildTests`, `ModuleTests`,
CTest `launcher.jit.native` ("NativeChecks: all N checks passed"); and,
asked while building, `linkEngineComponents()` and marking each
declaration `CRUCIBLE_EXPORT`. Names added while building (marked *)
settled as drafted too:

| Name | What it is |
|---|---|
| `stopModules`*, `moduleCount`*, `modulePath`*, `nativeSystemFromModule`* (renamed `nativeSystemIsGameplay` in 7c) | The core |
| `ScheduleBuilder.IncludeModuleSystems`* (renamed `IncludeGameplaySystems` in 7c) | Module systems in the editor's play schedule |
| `CrucibleModule.json`* (`Cmake`*, `Ninja`*, `CxxCompiler`*, `Environment`*, `BuildType`*, `IncludeDirectories`*, `CompileDefinitions`*, `CompileOptions`*, `CoreLibrary`*, `CoreHeaders`*, `Dotnet`*, `Bindgen`*, `Libclang`*, `Clang`*), `ModuleToolkit`* | The engine's build, for module builds |
| The binding generator's `--root-namespace`* | A module's own namespace |
| `NativeBuilder` (`LibraryName`*, `Folder`*, `ProjectFile`*, `OutputPath`*, `BindingsPath`*, `LibraryExtension`*, `ToolkitBeside`*, `HasCode`*, `IsBuilding`*, `Start`*, `TakeFinished`*, `BuildNow`*, `ReadToolkit`*, `ProjectText`*); the shell's `NativeBuilder`*, `BuildNative`*, `ModuleLoaded`*; Cache/Build/Native/Loaded/<process>/* | The editor's parts |
| `diorama::bobbedLastFrame()`* (C#: `Diorama.Api.BobbedLastFrame()`), `Diorama.Interop`* | The sample |
| `NativeChecks`*, `--game-arg check-native`*, `exports.public`*, `crucible_module_tests`*, `crucible_test_module`*, `crucible_not_a_module`* | Tests |
| "Loaded Diorama.Native"*, "Can't load Diorama.Native: …"*, "Diorama.Native didn't build"* | Text users see |
| The shell's `GameReloading`* | A new game build is about to replace the old one |

## Physics and audio contracts (2026-11-09, M7 step 7c)

Settled as drafted: crucible/Physics.h (`crucible::physics`, C#
`Crucible.Physics`): `RigidBody` (`kind`, `mass`, `linearVelocity`,
`angularVelocity`, `gravityScale`, `layer`, then `layers` and `mask`), `BodyKind` (`Static`,
`Kinematic`, `Dynamic`), `Collider` (`shape`, `size`, `offset`, `friction`,
`restitution`, `isTrigger`, `mesh`), `ShapeKind` (`Box`, `Sphere`, `Capsule`,
`Mesh`, `Convex`), `Joint` (`kind`, `other`, anchors, limits), `JointKind`
(`Fixed`, `Hinge`, `BallSocket`, `SwingTwist`, `Distance`),
`CharacterController` (`radius`, `height`, `stepHeight`, `slopeLimit`);
`raycast`, `shapeCast`, `overlap`, `contacts`, `ContactEvent`,
`moveCharacter`, `setLayersCollide` (removed when layers became masks); the systems "Physics.Sync",
"Physics.Step", "Physics.WriteBack"; `installPhysics`, `PhysicsService`.
crucible/Audio.h (`crucible::audio`, C# `Crucible.Audio`): `AudioSource`
(`clip`, `volume`, `pitch`, `loop`, `playOnStart`, `bus`, `spatial`,
`minDistance`, `maxDistance`, `rolloff`, `occlusion`), `AudioListener`;
`playOneShot`, `stop`, `setBusVolume`, `setBusEffects`, `BusEffects`,
`blendToSnapshot`, `playMusic`, `MusicTransition`; the system
"Audio.Update"; `installAudio`, `AudioService`. `SystemDesc::gameplay`,
`nativeSystemIsGameplay`, `ScheduleBuilder.IncludeGameplaySystems`; ADR
0075 "Physics and audio contracts", `docs/learning/subsystem-contracts.md`,
`PhysicsContractTests`, `AudioContractTests`, `SubsystemReplacementTests`.
Names added while building (marked *) settled as drafted too:

| Name | What it is |
|---|---|
| `Joint` (`anchor`*, `otherAnchor`*, `axis`*, `lowerLimit`*, `upperLimit`*, `swingLimit`*, `twistLimit`*); `Collider.meshIndex`* | Fields |
| `QueryShape`* (`kind`*, `size`*), `RayHit`* (`hit`*, `entity`*, `point`*, `normal`*, `distance`*), `ContactKind`* (`Begin`*, `End`*), `ContactEvent` (`kind`*, `trigger`*, `a`*, `b`*, `point`*, `normal`*), `CharacterMove`* (`position`*, `grounded`*, `groundNormal`*), `physicsService`*, `registerPhysics`*; the constants `syncSystemName`*, `stepSystemName`*, `writeBackSystemName`*, `layerCount`*, `allLayers`* | Physics |
| `Rolloff`* (`Linear`*, `Inverse`*, `None`*), `BusEffects` (`lowPassHz`*, `reverbSend`*, `duckedBy`*, `duckAmount`*), `MusicAlign`* (`Now`*, `Beat`*, `Bar`*), `MusicTransition` (`crossfadeSeconds`*, `align`*), `defineSnapshot`*, `audioService`*, `registerAudio`*, `NullAudioCounts`* (`plays`*, `stops`*, `busChanges`*, `snapshots`*, `musicChanges`*, `sourcesStarted`*), `nullAudioCounts`*; the constants `updateSystemName`*, `masterBus`*, `noBus`* | Audio |
| `registerDefaultSystem`* | An engine default a replacement registered first keeps out |
| `crucible_test_subsystems`*, tests/native/SubsystemTestSupport.h* | Tests |

Layers as masks (2026-11-09, after trying 7c by hand), settled as drafted:
`RigidBody.layers` and `mask`, `CharacterController.layers` and `mask`
(replacing `layer`), `CRUCIBLE_HINT_LAYERS` and C# `[Layers]`
(`LayersAttribute`), `LayerMaskField` (Crucible.UI), the project file's
`"PhysicsLayers"`. Names added while building (marked *) settled as
drafted too:

| Name | What it is |
|---|---|
| `LayerMaskField` (`LayerNames`*, `Mask`*, `MaskChanged`*, `IsOpen`*, `List`*, `NameOf`*), `LayerMaskRow`* (`Text`*, `IsChecked`*); the rows "Nothing"*, "Everything"*, "Default"*, "Layer N"* | The control |
| `SerializedField.IsLayers`*, `Project.PhysicsLayers`*, `ProjectFile.PhysicsLayers`* | Carrying it |

## Input, asset, renderer, and loop contracts (2026-11-09, M7 step 7d)

Settled as drafted: `InputSource` (`poll`, `text`), `installInputSource`,
`inputSource`, `platformInputSource`; crucible/AssetSource.h, `AssetSource`
(`read`), `installAssetSource`, `assetSource`; C# `AssetSource.Install`
(replacing `RenderAssets.SetReader`), `PrefabLibrary.FromAssetSource()`;
`render::steps::clear`, `shadows`, … and C# `RenderSteps.Clear`, …;
`ILoopDriver` (`Run`), `[assembly: LoopDriver(typeof(...))]`; ADR 0076
"Input, asset, renderer, and loop contracts", the section in
`docs/learning/subsystem-contracts.md`, `InputSourceTests`,
`AssetSourceTests`, `LoopDriverTests`. Names added while building (marked
*) settled as drafted too:

| Name | What it is |
|---|---|
| `AssetDelivery`*, `assetSourceInstalled`*, `assetSize`*, `copyAsset`* | The asset source's C++ side |
| C# `AssetSource.InstallDefault`*, `IsInstalled`*, `Read`* | Its C# side |
| `render::steps` (`depthPrepass`*, `lightClustering`*, `opaque`*, `outlines`*, `sky`*, `transparent`*, `bloom`*, `tonemap`*, `grid`*, `pick`*, `selectionOutline`*) and the matching C# constants | Step names |
| `ILoopDriver.Schedule`*, `LoopDriverAttribute.DriverType`*, `LoadedGame.CreateLoopDriver`* | The loop driver |

## The M7 demonstration (2026-11-09, M7 step 8)

Settled as drafted: `DemonstrationChecks`, `--game-arg check-demonstration`,
CTest `launcher.jit.demonstration` ("DemonstrationChecks: all N checks
passed"), tests/demonstration/compare_demonstration.cmake, the project "Demo"
with Code/Wobble.cs (`Wobble`, `WobbleSystem`) and Native/Pulse.cpp
(`demo::Pulse`, "Demo.Pulse"), `placed.png`, `playing.png`, ADR 0077 "The M7
demonstration", `docs/learning/end-to-end-checks.md`. Names added while
building (marked *) settled as drafted too:

| Name | What it is |
|---|---|
| `--game-arg demonstration-repo`*, `--game-arg compare`* | The check's arguments |
| `Wobble` (`Amount`*, `Frames`*), `Pulse.rate`*, `demo::pulsesLastFrame`*, Native/Pulse.h*, Code/Pulse.cs* | The Demo project's code |
| The scene `Main.crscene`*, the entities "Sun"* and "Camera"* | Made by the session |

## Skins and animation clips (2026-11-09, M8 step 1)

Settled as drafted: MESH version 3 with the sections `SKIN` (`SkinInfo`),
`BONE` (`BoneEntry`), `BIDX`, `BWGT`, and `MeshAttribute::Skinned`; the clip
file .crclip (kind `CLIP`) with `INFO` (`ClipInfo`), `TRCK` (`ClipTrack`),
`ROTS`, `POSS`, `SCLS`, `NAME`; `MeshSettings::maxInfluences`,
`clipSampleRate`; the sidecar's `"SubAssets"`, `ImportContext.AddSubAsset`;
samples/Walker with make_walker.py, Walker.gltf and its "Walk" clip; ADR 0078
"Skins and animation clips", `docs/learning/skinning-and-clips.md`;
`SkinImportTests`, `ClipImportTests`, `SubAssetTests`. Names added while
building (marked *) settled as drafted too (after the owner tried step 1 by
hand):

| Name | What it is |
|---|---|
| `ClipChannel`* (`Rotation`*, `Translation`*, `Scale`*), `ClipTrack::constant`* | Which of a track's channels are stored once |
| `clipFileKind`*, `clipFileVersion`*, C# `MeshImporter.ClipKind`*, `ClipVersion`*, `ClipExtension`* | The clip file's constants |
| `meshClipCount`*, `meshClipName`*, `meshClipSectionCount`*, `meshClipSection`*, `copyMeshClipSection`* | The importers' clip API |
| C# `MeshImportSettings.MaxInfluences`*, `ClipSampleRate`* | The import settings, as the sidecar shows them |
| `AssetEntry.Parent`*, `SubAssetName`*, `AssetDatabase.SubAssetsOf`* | Sub-assets in the database |
| The "Idle" clip* | The Walker's second clip |

## The pose runtime (2026-11-10, M8 step 2)

Settled as drafted: crucible/Animation.h, namespace `crucible::animation`;
`Animator` (`skeleton`, `clip`, `speed`, `loop`), `PoseHandle` (`pose`); the
system "Animation.Update"; `play`, `setLayer`, `clearLayer`, `LayerDesc`
(`clip`, `weight`, `blend`, `speed`, `loop`, `fadeSeconds`), `LayerBlend`
(`Override`, `Additive`), `MaskEntry` (`bone`, `weight`), `findBone`,
`boneModelTransform`; crucible/DebugLines.h, `debug::drawLine`,
`render::steps::debugLines` and C# `RenderSteps.DebugLines`, C#
`DebugLines.Draw`; the View menu's "Skeletons"; ADR 0079 "The pose runtime",
`docs/learning/poses-and-blending.md`; `PoseTests`, `LayerTests`,
`DebugLineTests`. The C# calls are static methods on `Animator`
(`Animator.Play`, `SetLayer`, `ClearLayer`, `FindBone`,
`BoneModelTransform`), since `Crucible.Animation` is the namespace (owner,
2026-11-10). A layer's mask is a parameter beside `LayerDesc`, since exposed
structs can't hold spans. Names added while building (marked *) settled as
drafted too (after the owner tried step 2 by hand):

| Name | What it is |
|---|---|
| "Animation.Pose"*, `poseSystemName`*, `updateSystemName`* | The system that samples and poses, and the two names' constants |
| `maxLayers`* | Layers per character (8) |
| `drawSkeletons`*, C# `Animator.DrawSkeletons`* | Debug lines along every posed skeleton |
| `reloadAnimationAsset`*, `releasePoses`*, `poseCount`*, `advancePoses`*, `evaluatePoses`*, `registerAnimation`* | The runtime's housekeeping and the systems' bodies |
| `MemoryTag::Animation`* | Skeletons, clips, and poses |
| `debug::DebugLine`*, `maxDebugLines`*, `debugLines`*, `debugLineCount`*, `clearDebugLines`*, `registerDebugLines`*, "DebugLines.Clear"*, C# `DebugLines.Count`* | The debug line list |
| `View.Skeletons`*, `Shell.ShowsSkeletons`* | The editor's command and its state |
| The asset picker's "Models/Walker.gltf: Walk"* | How sub-assets are listed |
| tests/native/AnimationTestSupport.h* | The pose tests' shared support |

## Compute pre-skinning (2026-11-10, M8 step 3)

Settled as drafted: the render step "Skinning" (`render::steps::skinning`,
C# `RenderSteps.Skinning`) and its blackboard key "SkinnedVertices"
(`skinnedVerticesKey()`); shaders/crucible/skinning.slang and its entry
`skinVertices`; `DrawConstants::deformed`, `DrawBatch::deformedOffset`;
`MeshData::boneIndices`, `boneWeights`, `boneReach`;
`animation::poseBones`; ADR 0080 "Compute pre-skinning",
`docs/learning/compute-skinning.md`; `SkinningTests`, `SkinnedCullingTests`.
Names added while building (marked *) settled as drafted too (after the
owner tried step 3 by hand):

| Name | What it is |
|---|---|
| `SkinnedInstance`* (`model`, `mesh`, `paletteOffset`, `boneCount`, `deformedOffset`, `vertexCount`), `DrawList::skinned`*, `palettes`*, `deformed`*, `skinnedVertexCount`* | The frame's skins, as a draw list carries them |
| `skinnedNormalsOffset`*, `skinnedTangentsOffset`*, `skinnedOutlineNormalsOffset`*, `skinnedVerticesSize`* | The skinned vertices' layout |
| `MeshData::skinInfluences`*, `bones`*, `names`*, `boneOrigins`* | A model's skin on the CPU |
| `animation::poseBoneIndex`*, `poseSkeletonKey`* | Matching a mesh's bones to a pose's |
| `firstAssetDescriptor`*, `skinPaletteDescriptor`*, `skinnedVerticesDescriptor`*, `rwSkinnedVerticesDescriptor`* | Resource-heap slots |
| `geometryBuffer`* (material.slang) | Where draws read the four skinned streams from |
| `QuadOptions::skinned`*, `armRest`* | The test models' two-bone skin |


## State machines, events, root motion, and IK (2026-11-10, M8 step 4)

Settled as drafted: the source `.cranimstates` (JSON) imported into
`.cranimmachine` (kind `STAT`) by the importer "AnimationStateMachine" (C#
`AnimationStateMachineImporter`); `Animator.stateMachine`, `Animator.rootMotion`;
the JSON's `"Parameters"` (`"Name"`, `"Type"`: `"Float"`/`"Bool"`/`"Trigger"`,
`"Default"`), `"States"` (`"Name"`, `"Clip"` or `"Blend"` with
`"Parameters"` and `"Clips"` of `"Clip"` and `"At"`, `"Speed"`, `"Loop"`),
`"Start"`, `"Transitions"` (`"From"` or `"Any"`, `"To"`, `"Blend"`,
`"ExitTime"`, `"Conditions"` of `"Parameter"`, `"Op"` (`>`, `<`, `==`,
`!=`), `"Value"`); `animation::setFloat`, `setBool`, `trigger`,
`currentState`, `findState` and C# `Animator.SetFloat`, `SetBool`,
`Trigger`, `CurrentState`, `FindState`; the sidecar's per-clip `"Clips"`
with `"Events"` (`"Name"`, `"Time"`) and `"Windows"` (`"Name"`, `"Start"`,
`"End"`); the clip sections `EVNT` and `WNDW`; `AnimationEvent` (`entity`,
`kind`: `Event`, `WindowOpen`, `WindowClose`; `name`, `clipTime`,
`timestamp`), `animation::events`, `openWindows`, `OpenWindow` (`name`,
`opened`, `closes`), `eventName`; `RootMotion` (`translation`, `rotation`),
`animation::rootMotion`; the Walker's "WalkForward"; `setTwoBoneIk`,
`TwoBoneIkDesc` (`bone`, `target`, `pole`, `usePole`, `weight`,
`fadeSeconds`), `setLookAt`, `LookAtDesc` (`bone`, `target`, `aim`,
`maxAngle`, `weight`, `fadeSeconds`), `clearIk`, `maxIkSlots`, C#
`Animator.SetTwoBoneIk`, `SetLookAt`, `ClearIk`; ADR 0081 "State machines,
events, root motion, and IK", `docs/learning/state-machines-and-events.md`,
`docs/learning/root-motion-and-ik.md`; `AnimationStateMachineTests`,
`BlendSpaceTests`, `AnimationEventTests`, `RootMotionTests`, `IkTests`,
`AnimationStateMachineImporterTests`; `Walker.cranimstates`. Names added while building
(marked *) settled as drafted too (after the owner tried step 4 by hand):

| Name | What it is |
|---|---|
| C# `AnimationEvent.NameOf`* | The hash of a name; `AnimationEvent.Name`, as drafted, clashes with the struct's `Name` field |
| C# `Animator.LastRootMotion`*, `Animator.Events`*, `Animator.OpenWindows`* | The C# side of `rootMotion` (`RootMotion` is the Animator's field), `events`, and `openWindows` |
| crucible/AnimationStateMachineFile.h*: `animationStateMachineFileKind`*, `animationStateMachineFileVersion`*, `maxBlendDimensions`*, `AnimationStateMachineInfo`* (`start`, `parameterCount`, `stateCount`, `transitionCount`), `ParameterType`* (`Float`, `Bool`, `Trigger`), `StateParameter`* (`defaultValue`), `StateEntry`* (`firstMotion`, `motionCount`, `dimensions`, `blendParameters`, `speed`, `loop`), `StateMotion`* (`clip`, `position`), `StateTransition`* (`from`, `to`, `blendSeconds`, `exitTime`, `firstCondition`, `conditionCount`), `ConditionOp`* (`Greater`, `Less`, `Equal`, `NotEqual`, `Set`), `TransitionCondition`* (`parameter`, `op`, `value`); the sections `INFO`, `PARM`, `STAT`, `MOTN`, `TRAN`, `COND`, `NAME`* | The state machine file |
| `ClipEvent`* (`time`, `name`), `ClipWindow`* (`start`, `end`, `name`) | Events and windows in a clip file |
| C# `MeshImportSettings.Clips`*, `ClipImportSettings`* (`Events`, `Windows`), `ClipEventSettings`*, `ClipWindowSettings`*, `MeshImporter.ClipEventSection`*, `ClipWindowSection`*, `ClipInfoSection`* | Clip events in the import settings |
| C# `AnimationStateMachineImportSettings`*, `AnimationStateMachineImporter.Build`* | The importer's settings (none) and its JSON-to-sections step |
| `AnimationEventKind`* | Whether an event is an event or a window opening or closing |
| `loop::SystemContext::frameStartNs`* | The frame's start on the input clock, for native systems |
| `advancePoses`' `frameStartNs`*; the parameters `setting`* (`setFloat`, `setBool`) | Arguments (`value` is reserved by the binding generator) |
| src/native/core/StateMachine.h* and .cpp*, `StateMachine`*, `parseStateMachine`*, `stateClips`*, `chooseTransition`*, `consumeTriggers`*, `StateProgress`*, `ClipWeight`*, `maxStateClips`* | The runtime's state machine half |
| tests/native `markClip`*, `MachineBuilder`*, `worstBone`* (moved), `blendPoses`*, `Character::pose`*, `Character::clock`* | Test support |

## The mixer (2026-11-10, M8 step 5)

Settled as drafted: crucible/SoundFile.h, the sound file `.crsound` (kind
`SOND`, sections `INFO` and `PCMS`), `SoundInfo` (`sampleRate`,
`channels`, `frameCount`, `encoding`, `beatsPerMinute`, `beatsPerBar`),
`SoundEncoding::Pcm16`; src/native/core/Mixer.h and Mixer.cpp,
`mixRate`, `maxVoices`, `maxBuses`, `reverbBus`; `setScheduleDelay`,
`defaultScheduleDelay`, C# `AudioMixer.ScheduleDelay`; `MixerStats`
(`voices`, `lateStarts`, `underruns`, `latencyEstimate`), `mixerStats`,
C# `AudioMixer.Stats`; `startOfflineMixing`, `mixOffline`; `createSound`,
`destroySound`; samples/Metronome; ADR 0082 "The mixer",
`docs/learning/mixing-audio.md`; `MixerTests`, `AudioSchedulingTests`,
`AudioEffectTests`, `SpatialAudioTests`, `MusicTests`. Names added while
building (marked *) settled as drafted too (after the owner listened to
step 5):

| Name | What it is |
|---|---|
| `stopAll`* (crucible/Audio.h, `AudioService::stopAll`*), `NullAudioCounts::stopAlls`* | Stopping every sound (the editor's Stop) |
| `startMixing`*, `stopMixing`*, `scheduleDelay`* | Starting the mixer on a device, stopping it, reading the delay |
| `musicBus`* (1) | The bus music plays on |
| `MixerStats::droppedCommands`* | Commands a full queue turned away |
| `MemoryTag::Audio`* | Sounds and the mixer |
| src/native/core/MixerService.cpp*; `Sound`*, `RingQueue`*, `Command`*, `CommandKind`*, `Feedback`*, `FeedbackKind`*, `Mixer`*, `updateMixerSources`*, `nullAudioService`* | The mixer's internals |
| C# `AudioMixer.CreateSound`*, `DestroySound`*, `MixRate`*, `MaxVoices`*, `MasterBus`*, `MusicBus`*, `ReverbBus`*, `NoBus`* | The C# side |
| The `startOfflineMixing` argument `startNs`* | When offline frame 0 is |
| The Metronome's `MetronomeSystem`*, its options `seconds`* and `check`*, the test `samples.metronome`* | The sample |
| tests/native/AudioTestSupport.h*: `Offline`*, `TestSound`*, `steady`*, `sine`*, `frameOf`*, `centre`*, `here`* | Test support |

## Audio assets (2026-11-10, M8 step 6)

Settled as drafted: the importer "Sound" (C# `SoundImporter`) for `.wav`,
`.flac`, `.ogg`; crucible/importers/Sound.h, `importSound`, `SoundImport`;
`SoundImportSettings` (`Encoding`, `AdpcmAfterSeconds`, `BeatsPerMinute`,
`BeatsPerBar`, `Mono`, `Normalize`, `NormalizePeak`, `TrimSilence`,
`SilenceThreshold`), `SoundImportEncoding` (`Auto`, `Pcm`, `Adpcm`,
`Vorbis`); `SoundEncoding::ImaAdpcm`, `SoundEncoding::Vorbis`,
`SoundInfo::blockFrames`, the sections `ADPC` and `OGGV`;
`MixerStats::starvedBlocks`; tests/native/data/sounds (`tone.wav`,
`tone.flac`, `tone.ogg`, `make_sounds.sh`); ADR 0083 "Audio assets",
`docs/learning/audio-codecs.md`; `SoundImportTests`, `AdpcmTests`,
`VorbisStreamingTests`, `SoundImporterTests`. Names added while building
(marked *) settled as drafted too (after the owner tried step 6 by hand):

| Name | What it is |
|---|---|
| crucible/Adpcm.h*: `audio::adpcm`*, `stepSizes`*, `indexSteps`*, `channelBytes`*, `blockBytes`*, `State`*, `decodeNibble`*, `encodeSample`*, `encodeBlock`*, `decodeBlock`*; `assets::maxAdpcmBlockFrames`* | IMA ADPCM |
| crucible/Vorbis.h*, src/native/core/Vorbis.cpp*: `VorbisDecoder`*, `openVorbis`*, `closeVorbis`*, `vorbisInfo`*, `decodeVorbis`*, `rewindVorbis`* | Decoding Ogg Vorbis |
| `SoundSettings`* (native), `destroySoundImport`*, `soundImportInfo`*, `soundDataTag`*, `soundDataSize`*, `copySoundData`*, `soundWarningCount`*, `soundWarning`*; src/native/importers/Sound.cpp*, DrLibs.c* | The native importer |
| `Stream`*, `streamSeconds`*, `Sound::data`* | The mixer's Vorbis streams |
| CMake `dr_libs`*, `crucible_dr_libs`*, `crucible_stb_vorbis`* | The libraries' targets |
| tests/native/SoundTestSupport.h*: `testSound`*, `defaults`*, `Imported`*, `SoundAssets`*, `asFloats`*; `CRUCIBLE_SOUNDS_DIR`*, `CRUCIBLE_SOUNDS`* | Test support |

## The M8 demonstration (2026-11-11, M8 step 7)

Settled as drafted: the launcher's `--frame-rate N`; the Walker project's
`Walk.crscene`, `Code/Footsteps.cs` with `FootstepSystem` and
`CircleSystem`, `Assets/Sounds/Footstep.wav` and `samples/Walker/make_footstep.py`;
the events `LeftFoot` and `RightFoot`; the game options `check` and
`seconds`; the CTest `samples.walker`; ADR 0084 "The M8 demonstration",
`docs/learning/frame-rate-independence.md`. Names added while building
(marked *) settled as drafted too (after the owner tried step 7 by hand):

| Name | What it is |
|---|---|
| `Footsteps`* (`Sound`*, `Volume`*), `Circle`* (`Radius`*), namespace `Walker`* | The demonstration's components |
| `LaunchOptions::frameRate`*, C# `FrameLoop.FrameRate`* | The frame cap |
| The editor's `WalkerChecks`*, `--game-arg check-walker=<folder>`* | The check |
| `pastExit`*, `catchUp`*, `StateProgress::raw`*, `rate`* | Carrying a frame's time past an exit time |
| The scene's entities "Sky"*, "Sun"*, "Camera"* | Walk.crscene |

## Box3D in the core (2026-11-11, M9 step 1)

Settled as drafted: src/native/core/Box3dPhysics.cpp; "Physics.Interpolate"; `physics::bodyPose` (C#
`RigidBody.Pose`), `physics::drawColliders` (C# `Collider.DrawColliders`);
the editor's View > "Colliders"; `MemoryTag::Physics`; ADR 0085 "Box3D in
the core", `docs/learning/fixed-step-physics.md`; `PhysicsBodyTests`,
`PhysicsSyncTests`, `ContactEventTests`, `PhysicsInterpolationTests`. Names
added while building (marked *) settled as drafted too (after the owner
tried step 1 by hand), `box3d` in place of `crucible_box3d`:

| Name | What it is |
|---|---|
| `interpolateSystemName`* | The system's name constant |
| `BodyPose`* (`found`, `position`, `rotation`) | What `bodyPose` returns |
| `releasePhysics`* | Frees a world's physics (World.Dispose) |
| src/native/core/Box3dPhysics.h*, `box3d::registerSystems`*, `box3d::contacts`* | The backend's entry points |
| `View.Colliders`*, `Shell.ShowsColliders`* | The editor's command and state |
| CMake target `box3d`* (Box3D's own, from its CMake; drafted as `crucible_box3d`, a target of ours, which building through Box3D's CMake made unneeded) | The library |
| tests/native/PhysicsTestSupport.h*: `Scene`*, `tick`*, `step`*, `seconds`*, `events`*, `box`*, `sphere`*, `dynamic`*, `ground`* | Test support |

## Mesh and convex colliders (2026-11-11, M9 step 2)

Settled as drafted: `MeshImportSettings.Collision` (`CollisionImport`:
`None`, `Mesh`, `Convex`), `MaxHullVertices`; the MESH sections `COLM` and
`COLH`, `CollisionEntry` (`offset`, `size`); `physics::cookCollisionMesh`,
`cookCollisionHull`, `createCollisionMesh`, `createCollisionHull`,
`destroyCollisionShape`, C# `Collider.CreateMesh`, `CreateHull`,
`DestroyShape`; ADR 0086 "Mesh and convex colliders",
`docs/learning/collision-meshes.md`; `MeshColliderTests`,
`ConvexColliderTests`, `CollisionCookingTests`,
`MeshImporterTests.TheCollisionSettingCooksEachMesh`. The MESH version
stays 3 (drafted to bump; the sections are optional). Names added while
building (marked *) settled as drafted too, after the owner tried step 2
by hand:

| Name | What it is |
|---|---|
| `reloadCollisionAsset`* (C# `Api.ReloadCollisionAsset`) | Forgetting a reimported model's collision data |
| `MeshSettings::collision`*, `maxHullVertices`* (native) | The importer's settings |
| Box3dPhysics.cpp's `CollisionData`*, `acquireData`*, `releaseData`*, `retire`*, `readCooked`*, `makeMesh`*, `makeHull`*, `adopt`* | The runtime's collision cache |
| The made IDs' "crcoll" prefix* | Telling made data from a model's |

## Editor import settings and messages (2026-11-11, editor usability step 1)

Settled as drafted: crucible/Log.h (`log::info`, `warning`, `error`,
`LogLevel`, `LogSink`, `setSink`); the inspector's "Import Settings"
section with "Apply" and "Revert"; the Collider's "*model* has no *Kind*
collision data" and "Cook *Kind* collision"; ADR 0087 "Editor import
settings and messages", `docs/learning/engine-messages.md`; `LogTests`;
CTest's `launcher.jit.import-settings`. Names added while building (marked
*) settled as drafted too, after the owner tried step 1 by hand:

| Name | What it is |
|---|---|
| `takeMessages`*, `takenLevel`*, `takenText`* | The core's messages taken for C# |
| `Crucible.Log.Api.Pump`*, `Received`* (on `Api`: the generated bindings make `Crucible.Log` a namespace) | The messages in C# |
| "Warning: "*, "Error: "* prefixes; styles `log-warning`*, `log-error`*; `LogPanel.Add`'s `style`* | The Log's lines |
| `Importer.SettingsFields`*, `AssetDatabase.SettingsOf`*, `SettingsFieldsOf`*, `SetSettings`* | Settings in the database |
| `Shell.InspectedAsset`*, `Shell.ApplyImportSettings`* | The inspected asset, and Apply |
| `IFieldOwner`*, `ImportSettingsSection`* (`Asset`, `Editors`, `HasChanges`, `ApplyButton`, `RevertButton`, `Apply`, `Revert`), `InspectorPanel.ImportSettings`* | The inspector |
| `ColliderNotice`* (`Text`, `GenerateButton`), "(replaces *Kind*)"* | The Collider's notice |
| "No import settings"*, "Applied *path*'s import settings"*, "Can't apply *path*'s import settings"* | Text users see |
| `ImportSettingsChecks`*, `--game-arg check-import-settings=` (moved into the Physics plugin as `PhysicsChecks`, `check-physics`, `launcher.jit.physics`, ADR 0156) | The check |

## Generate If Missing and the asset browser (2026-11-11, editor usability step 1, amended)

Settled as drafted: `Collider::generateIfMissing` (C# `GenerateIfMissing`,
"Generate If Missing", its tooltip "Build the collision data at load if the
model wasn't imported with it"); the notice "*model* isn't imported with
*Kind* collision" and its button "Reimport *model* with *Kind* collision"
(replacing "has no *Kind* collision data" and "Cook *Kind* collision"); the
warning "a *Kind* collider's model isn't imported with *Kind* collision (set
its Collision import setting, or the collider's Generate If Missing)"; the
asset browser's "Import Settings…" and "Collision" ▸ "None", "Mesh",
"Convex". Names added while building (marked *) settled as drafted
too, after the owner tried step 1 by hand:

| Name | What it is |
|---|---|
| "built a model's *kind* collision for mesh *n* at load (*t* ms); set its Collision import setting to prepare it at import"* (drafted naming the model's file, which the runtime doesn't know) | The slow-build information |
| "(replaces *Kind*)"* on the button | Reimporting replaces the other kind |
| "a *Kind* collider's model has no mesh *n* to build collision from"* | Generate If Missing finding nothing to build from |
| Box3dPhysics.cpp's `generate`*, `readModel`* (was `readCooked`), `CollisionData::generated`*, `generatedHullVertices`*, `slowGenerationMilliseconds`* | Building at load |
| `AssetsPanel.ShowMenu` returning its `ContextMenu`* | For the check |

## "Generate" wording and the Mesh field's notice (2026-11-11, editor usability step 1, amended again)

Settled as drafted: the model's setting shown as "Generate Collision" (the
key stays `Collision`); the notice "*model* has no *Kind* collision
generated", its button "Generate *Kind* collision for *model*"; the
right-click "Generate Collision" ▸ "None", "Mesh", "Convex"; the warning "a
*Kind* collider's model has no *Kind* collision generated (set the model's
Generate Collision, or the collider's Generate If Missing)". These replace
the "isn't imported with" wording above. Names added while building (marked
*) settled as drafted too, after the owner tried step 1 by hand:

| Name | What it is |
|---|---|
| `[Label]`* (`LabelAttribute`*, `SerializedField.Label`*) | A field's shown name |
| The Collision setting's tooltip "Collision data to generate for Mesh or Convex colliders: Mesh for level geometry, Convex for anything that moves"* | Text users see |
| "generated a model's *kind* collision for mesh *n* at load (*t* ms); set the model's Generate Collision to generate it ahead of time"* | The slow-build information (replaces "built a model's …") |
| `ColliderNotice.GenerateButton`* (was `ReimportButton`), `FieldEditor.Warns`*, the style `field-warning`* | The notice by the Mesh field |

The collider's tooltip also changes, to "Generate the collision data at load
if the model has none generated"* (settled as drafted).

## The play toolbar (2026-11-11, editor usability step 2)

Settled as drafted: commands `Play.Toggle` (kept), `Play.Pause` "Pause"
(Ctrl+Shift+P), `Play.Step` "Step" (Ctrl+Alt+P); the buttons' status-bar
tips "Play (Ctrl+P)" / "Stop (Ctrl+P)", "Pause (Ctrl+Shift+P)", "Step one
tick (Ctrl+Alt+P)"; `Shell.IsPaused`, `Shell.Pause(bool)`, `Shell.Step()`;
`PlayToolbar`; the status "Paused" and "Stepped one tick", the title's
"(paused)"; `audio::pauseAll(bool)` (C# `Audio.Api.PauseAll`); ADR 0088 "The
play toolbar", `docs/learning/pausing-a-game.md`; `AudioPauseTests`,
`PlayToolbarChecks`, CTest's `launcher.jit.play-toolbar`. Names added while
building (marked *) settled as drafted too, after the owner tried step 2 by
hand:

| Name | What it is |
|---|---|
| `audio::advancePaused`* (internal; C# `Audio.Api.AdvancePaused`), `AudioService::pauseAll`*, `advancePaused`* | A step's tick of sound, and the service's entries |
| The mixer's `CommandKind::Pause`*, `Advance`*, `Command::paused`*, `Mixer::paused`*, `advanceFrames`*, `hold`* | The mixer's side |
| `PlayToolbar.PlayButton`*, `PauseButton`*, `StepButton`*; `PlayToolButton`*, `PlayGlyph`* (`Play`, `Stop`, `Pause`, `Step`); `Shell.Toolbar`*; `EditorWindow.AddStrip`* | The toolbar |
| The style classes `play-toolbar`*; the status "Pause off"* | The toolbar's look, and Pause turned off while stopped |
| The capture `play-toolbar.png`*, `--game-arg check-play-toolbar=` | The check |

## Pickers that offer only valid choices (2026-11-11, editor usability step 3)

Settled as drafted: `CRUCIBLE_HINT_ASSET(".crmesh", ...)`,
`CRUCIBLE_HINT_ASSET_SKINNED`, `CRUCIBLE_HINT_ENTITY_WITH(Component)`,
`CRUCIBLE_HINT_MESH_OF(field)`; `[AssetKind(...)]`, `[Skinned]`,
`[EntityWith(typeof(...))]`, `[MeshOf(nameof(...))]`;
`SerializedField.AssetKinds`, `NeedsSkeleton`, `EntityComponents`,
`MeshOf`; `AssetDatabase.KindOf`, `HasSkeleton`; "Choose a model first",
"*Name* (*n*)", "Mesh *n* (missing)"; ADR 0089 "Pickers that offer only
valid choices", `docs/learning/editor-field-hints.md`; `PickerChecks`
(CTest's `launcher.jit.pickers`) and the field table tests. Names added
while building (marked *) settled as drafted too, after the owner tried
step 3 by hand:

| Name | What it is |
|---|---|
| `AssetDatabase.MeshNamesOf`* | A model's meshes' names |
| `ComboBox.Opening`* | Refreshing a drop-down's choices as it opens |
| `IFieldOwner.Entity`*, `IFieldOwner.ValueAt`* | What a field's picker needs from its section |
| "Mesh *n*"* (a mesh without a name) | Text users see |
| `FieldTableTests.PickerHintsComeFromTheAttributes`*, `EngineComponentsCarryPickerHintsFromTheirHeaders`*; `PickerSample`*; `--game-arg check-pickers=` | The tests |

## Physics queries (2026-11-11, M9 step 3)

Settled as drafted: `QueryFilter` (`layers`, `ignore`, `triggers`) replacing
each call's layers parameter, `defaultQueryFilter()`; C# `Physics.Raycast`,
`Physics.ShapeCast`, `Physics.Overlap`, `QueryFilter.Default`; the editor's
View > Queries (`View.Queries`, `Shell.ShowsQueries`); ADR 0090 "Physics
queries", `docs/learning/physics-queries.md`; `RaycastTests`,
`ShapeCastTests`, `OverlapTests`, `QueryFilterTests`, `PhysicsQueryTests`.
Names added while building (marked *) settled as drafted too, after the
owner tried step 3 by hand:

| Name | What it is |
|---|---|
| `recordQueries`*, `drawQueries`* (internal; C# `Api.RecordQueries`, `Api.DrawQueries`) | View > Queries' side in the core |
| Box3dPhysics.cpp's `QueryRecord`*, `queryFilter`*, `admits`*, `Proxy`*, `makeProxy`*, `Closest`* (`hitsAtStart`*), `keepClosest`*, `Overlaps`*, `gather`* | The queries on Box3D |
| The editor's "Queries" menu item; `_queryMissColor`*, `_queryHitColor`* | Text users see, and the view's colors |

The Walker's query scene, added for the owner's try (marked *, settled as
drafted too):

| Name | What it is |
|---|---|
| Queries.crscene*, its entities' names ("Floor"*, "Block"*, "Ball"*, "Target"*, "Trigger Zone"*, and the probes "Ray at the block"* and the rest) | The scene |
| `Walker.Probe`* (`Kind`*, `Direction`*, `Distance`*, `Size`*, `Triggers`*, `Result`*), `ProbeKind`* (`Ray`, `Sphere`, `Box`, `Overlap`), `ProbeSystem`*, `--game-arg probes=`* | Its game code (Code/Probes.cs) |

## The character controller (2026-11-11, M9 step 4)

Settled as drafted: `CharacterController.gravityScale` ("Gravity Scale", 1
by default), `launchCharacter(world, character, upwardSpeed)` (C#
`CharacterController.Launch`), `CharacterMove.fallSpeed`, `physics::gravity`;
ADR 0091 "The character controller", `docs/learning/character-controllers.md`;
`CharacterMoveTests`, `CharacterStepTests`, `CharacterGravityTests`,
`CharacterTests`; the Walker's Characters.crscene. Names added while
building (marked *) settled as drafted too, after the owner tried step 4 by
hand:

| Name | What it is |
|---|---|
| `PhysicsService::launchCharacter`* | The service's entry |
| Box3dPhysics.cpp's `Character`*, `characterCapsule`*, `sameController`*, `syncCharacter`*, `Mover`*, `gatherPlanes`*, `moverAccepts`*, `pushBodies`*, `characterOf`*, `maxCharacterPlanes`*, `moveIterations`*, `groundSkin`* | The characters on Box3D |
| tests/native/PhysicsTestSupport.h's `character`*, `walk`* | Test support |
| Characters.crscene's entities: "Step 1"* to "Step 3"*, "Ramp"*, "Steep Slope"*, "Ball"*, "End Wall"*, "Side Wall"*, "Second Walker"* | The scene |

`CharacterController.stepSmoothing` ("Step Smoothing", seconds; 0.1 by
default in C#) was added after the owner's try, as drafted; Box3dPhysics.cpp's
`settle`* eases the feet up (settled as drafted).

## Joints on Box3D (2026-11-11, M9 step 5)

Settled as drafted: no new public names (the five `JointKind`s and
`Joint`'s fields stay); ADR 0092 "Joints on Box3D", `docs/learning/joints.md`;
`FixedJointTests`, `HingeJointTests`, `DistanceJointTests`,
`SphericalJointTests`, `JointLifetimeTests`, `JointTests`; the Walker's
Joints.crscene. Names added while building (marked *) settled as drafted
too, after the owner tried step 5 by hand:

| Name | What it is |
|---|---|
| Box3dPhysics.cpp's `JointState`*, `PhysicsWorld::joints`*, `ground`*, `sameJoint`*, `frameTurn`*, `b3Frame`*, `groundOf`*, `destroyJoint`*, `makeJoint`*, `syncJoint`*, `minimumLength`*, `drawJoint`*, `drawCross`* | Joints on Box3D, and their drawing |
| tests/native/PhysicsTestSupport.h's `join`*, `tilt`* | Test support |
| Joints.crscene's entities: "Lamp"*, "Door"*, "Hook"*, "Link 1"* to "Link 4"*, "Welded A"*, "Welded B"*, "Beam"*, "Arm"* | The scene |

## 2D physics on Box2D (2026-11-11, M9 step 6a)

Settled as drafted: `Transform2D` (`Position`, `Angle`, `Scale`, `Depth`) in
crucible/Transform.h; crucible/Physics2D.h, `crucible::physics2d` (C#
`Crucible.Physics2D`): `RigidBody2D` (`Kind`, `Mass`, `LinearVelocity`,
`AngularVelocity`, `GravityScale`, `Layers`, `Mask`), `Collider2D` (`Shape`:
`Box`, `Circle`, `Capsule`, `Polygon`; `Size`, `Offset`, `Friction`,
`Restitution`, `IsTrigger`, `Points`, `PointCount`), `QueryShape2D`,
`RayHit2D`, `ContactEvent2D`, `Physics2DService`; `raycast`, `shapeCast`,
`overlap`, `contacts`, `bodyPose`; the systems `Physics2D.Sync`, `.Step`,
`.WriteBack`, `.Interpolate`; C# `Physics2D.Raycast`, `ShapeCast`,
`Overlap`; Box2dPhysics.cpp, CMake target `box2d`; ADR 0093 "2D physics on
Box2D", `docs/learning/physics-2d.md`; `Transform2DTests`,
`Physics2DBodyTests`, `Physics2DQueryTests`, `Physics2DContactTests`,
`Physics2DTests`; the Walker's Physics2D.crscene. Names added while
building (marked *) settled as drafted too (2026-11-16), after the owner
tried step 6a by hand:

| Name | What it is |
|---|---|
| `ShapeKind2D`* (the Shape enum), `BodyPose2D`*, `gravity`* (2D), `maxPolygonPoints`* | The contract's other types and constants |
| `installPhysics2D`*, `physics2DService`*, `registerPhysics2D`*, `releasePhysics2D`*, `drawColliders2D`*, `recordQueries2D`*, `drawQueries2D`* | Its other calls |
| C# `Physics2D.Contacts`*, `RigidBody2D.Pose`*, `Collider2D.DrawColliders`*, `Transform2D.Identity`* | The C# side |
| `FieldKind.FixedArray`*, `SerializedField.FixedLength`*; BindGen's `Names.Namespace`* | Fixed arrays in saving and the inspector; namespaces like Physics2D |
| Box2dPhysics.cpp's `Pose2D`*, `poseOf`*, `lerpAngle`*, and its 3D-named helpers | The backend |
| tests/native/Physics2DTestSupport.h's `Scene2D`*, `box2D`*, `circle2D`*, `dynamic2D`*, `ground2D`* | Test support |
| Physics2D.crscene's entities: "Ground"*, "Ramp"*, "Left Wall"*, "Right Wall"*, "Crate 1"* to "Crate 4"*, "Ball"*, "Pill"*, "Wedge"*, "Bouncer"*, "Sensor Zone"* | The scene |


## 2D joints and characters (2026-11-16, M9 step 6b)

Settled as drafted before building: `Joint2D` (`Kind`: `Fixed`, `Hinge`,
`Distance`, `Slider`; `Other`, `Anchor`, `OtherAnchor`, `Axis`,
`LowerLimit`, `UpperLimit`), `CharacterController2D` (`Radius`, `Height`,
`StepHeight`, `SlopeLimit`, `Layers`, `Mask`, `GravityScale`,
`StepSmoothing`; C# `Move`, `Launch`); ADR 0094 "2D joints and characters".
Names added while building (marked *) settled as drafted too (2026-11-16),
after the owner tried step 6b by hand:

| Name | What it is |
|---|---|
| `JointKind2D`*, `CharacterMove2D`* (`Position`, `Grounded`, `GroundNormal`, `FallSpeed`), `moveCharacter2D`*, `launchCharacter2D`*, the service's `moveCharacter`*, `launchCharacter`* | The contract's other types and calls |
| Box2dPhysics.cpp's `JointState`*, `Character`*, `moverBit`*, `makeJoint`*, `syncJoint`*, `syncCharacter`*, `characterCapsule`*, `Mover`*, `gatherPlanes`*, `pushBodies`*, `moveCharacterBox2D`*, `launchCharacterBox2D`* | The backend |
| `Joint2DTests`*, `CharacterController2DTests`*, `Physics2DCharacterTests`*; Physics2DTestSupport.h's `join2D`*, `character2D`*, `walk2D`* | Tests and test support |
| The Walker's Characters2D.crscene*, Code/Patrol.cs*, `Patroller`* (`Speed`, `Distance`, `Interval`), `PatrolSystem`* | Trying it by hand |
| Characters2D.crscene's entities: "Ground"*, "Step 1"* to "Step 3"*, "Hill"*, "Trigger Zone"*, "Patroller"*, "Pusher"*, "Ball"*, "Gate"*, "Hook"*, "Link 1"* to "Link 3"*, "Cart"*, "Left Wall"*, "Right Wall"* | The scene |

## Chain colliders (2026-11-16, M9 step 6c)

Settled as drafted before building: `ShapeKind2D::Chain`, `Collider2D`'s
`chain` (C# `Chain`); the authored `.crchain` (keys `$guid`, `Points`,
`Loop`) imported into `.crchn` (kind `CHAN`) by the importer "Chain"
(`ChainImporter`, `ChainImportSettings`), crucible/ChainFile.h; the
inspector's "Edit Points" (key P); Assets > Create > "Chain" making
"New Chain.crchain"; undo titles "Move Point", "Insert Point", "Delete
Point"; `ChainHandles`, `ChainHandleChecks`; ADR 0095 "Chain colliders";
`ChainImporterTests`, `Chain2DTests`; the Walker's Chains2D.crscene with
Hills.crchain and Cave.crchain. Names added while building (marked *) settled as drafted too (2026-11-16),
after the owner tried step 6c by hand:

| Name | What it is |
|---|---|
| ChainFile.h's `chainFileKind`*, `chainFileVersion`*, `minChainPointSpacing`*, `ChainInfo`* (`pointCount`, `loop`), sections `INFO`*, `PNTS`*; C# `ChainImporter.Read`*, `Build`*, `MinPointSpacing`*, `Kind`*, `KindVersion`*, `FileExtension`* | The file and its importer |
| `reloadChainAsset`* | Reading a chain again after a reimport |
| Box2dPhysics.cpp's `ChainData`*, `chainData`*, `chainVersions`*, `readChain`*, `chainOf`*, `freeChains`*, `isNone`*, `Body::chain`*, `Body::chainVersion`* | The backend |
| `UndoStep.ChangesScene`*; `ChainHandles`' `ChainEdit`*, `IsEditing`*, `Entity`*, `Points`*, `Selected`*, `CanEdit`*, `Toggle`*, `Start`*, `Stop`*, `DeleteSelected`*, `Format`*; `Shell.Chains`*, `Shell.CreateChain`*, `Reimport`'s `quiet`* | The editor |
| CTest `launcher.jit.chain-handles`*, `chain-handles.png`*; Chains2D.crscene's entities: "Hills"*, "Cave"*, "Cave Ball"*, "Patroller"*, "Ball 1"* to "Ball 3"*, "Crate"*; the folder Assets/Chains* | Tests and the scene |

## Swept hitboxes (2026-11-16, M9 step 7)

Settled as drafted before building: `Socket` (`Joint`, `Position`,
`Rotation`) and its system "Animation.Sockets", renamed by the owner after
the try (below); `Hitbox` (`Shape`, `Size`, `Mask`, `Window`, `Enabled`),
`Hitbox2D`, and the systems "Physics.Hitboxes" (and 2D's, in its
namespace); `HitboxHit` (`Hitbox`, `Owner`, `Target`, `Point`, `Normal`,
`Timestamp`), `physics::hitboxHits`, `HitboxHit2D`,
`physics2d::hitboxHits`, the service's `shapeCastAll` (both namespaces),
C# `Physics.HitboxHits` and `Physics2D.HitboxHits`; ADR 0096 "Swept
hitboxes"; `HitboxTests`, `Hitbox2DTests`; the Walker's Hitboxes.crscene,
Code/Kicks.cs, the window "Kick", and the entities "Kick Hitbox", "Crate
1" onward.

Renamed by the owner after trying step 7 by hand (2026-11-16): `Socket`
becomes `BoneAttachment` (C# `Crucible.Animation.BoneAttachment`, field
`Bone`), its system "Animation.BoneAttachments"
(`boneAttachmentSystemName`), `placeBoneAttachments`,
`BoneAttachmentTests`, and the sample's "Foot Attachment".
`JointAttachment` was tried first, then dropped so "joint" means only a
physics joint; `Attachment`, `JointFollower`, and `Mount` were the other
choices.

With it, the skeleton's joints became bones across the animation module
(the owner, 2026-11-16), renaming names settled in M8 (above, updated in
place): `findJoint`, `jointModelTransform`, `poseJoints`, `poseJointIndex`
(C# `FindJoint`, `JointModelTransform`) became `findBone`,
`boneModelTransform`, `poseBones`, `poseBoneIndex` (`FindBone`,
`BoneModelTransform`); `MaskEntry`, `TwoBoneIkDesc`, and `LookAtDesc`'s
`joint` became `bone`; `JointEntry` became `BoneEntry`; `jointCount`,
`jointIndices`, `jointWeights`, `joints`, `jointOrigins`, `jointReach`
became `bone...`; the MESH sections JNTS, JIDX, JWGT became BONE, BIDX,
BWGT (MESH version 4). glTF's and FBX's own words (`skin.joints`,
`JOINTS_0`) and physics joints (`Joint`, `Joint2D`, `JointKind`) keep
"joint".

Also settled before building (2026-11-16): the hints `CRUCIBLE_HINT_JOINT`
and `CRUCIBLE_HINT_WINDOW` (C# `[JointName]`, `[WindowName]`; the joint
ones renamed `CRUCIBLE_HINT_BONE` and `[BoneName]` after the try), storing
a name as its hash and picked by name. Names added while building (marked
*) settled as drafted after the owner tried step 7 by hand, with the joint
names following the renames (`placeBoneAttachments`,
`placeBoneAttachmentsOf`, `boneNamed`, `BoneNamesOf`, `IsBoneName`):

| Name | What it is |
|---|---|
| `placeBoneAttachments`*, `sweepHitboxes`* (both namespaces), `"Physics2D.Hitboxes"`* | The systems' bodies for tests, and 2D's system |
| C# `Physics.ShapeCastAll`*, `Physics2D.ShapeCastAll`* | `shapeCastAll` in C# |
| Hitboxes.h*'s `registerHitboxes`*, `registerHitboxes2D`*, `hitboxActive`*, `forgetHitboxes`*; Hitboxes.cpp*'s `Kept`*, `WorldHitboxes`*, `FrameSpan`*, `Stretch`*, `Screw`*, `Screw2D`*, `screwBetween`*, `stretchesOf`*, `ownerOf`*, `ownedBy`*, `maxPieceTurn`*, `maxPieces`*, `maxStretches`* | The sweeps |
| TransformParts.h*'s `TransformParts`*; Animation.cpp's `Skeleton::nameHashes`*, `poseAbove`*, `boneNamed`*, `placeBoneAttachmentsOf`* | Shared and internal helpers |
| `AssetDatabase.BoneNamesOf`*, `AssetDatabase.WindowNames`*; `SerializedField.IsBoneName`*, `IsWindowName`*; the inspector's "No Animator above it"*, "#hash (not found)"* | The pickers |
| Code/Kicks.cs's `KickSystem`*; the crates' layer 2*; docs/learning/swept-hitboxes.md* | The sample and the note |

## The M9 demonstration (2026-11-16, M9 step 8)

Settled as drafted before building: `make_level.py`,
Assets/Models/Level.gltf, the scene Level.crscene; the clip "Swing" and
its window "Strike"; Code/Route.cs with `Waypoint` (`Next`),
`RouteFollower` (`First`, `Reach`, `TurnRate`), and `RouteSystem`; the
entities "Level", "Post", and "Waypoint 1" onward; the check
`LevelChecks`, the CTest `samples.walker-level`, the game argument
`check-level`; ADR 0097 "The M9 demonstration";
docs/learning/walking-a-level.md.

Names added while building (marked *) settled as drafted too (after the
owner tried step 8 by hand):

| Name | What it is |
|---|---|
| Assets/Models/Level.cranimstates*, its parameter `Arrived`*, its states `Idle`*, `Swing`*, `Walk`* | The scene's state machine |
| "Strike Hitbox"* | The scene's hitbox entity, under "Foot Attachment" |
| `make_walker.py`'s `swing`*, `KICK`*; Level.bin* | The generators |
| Route.cs's `Progress`*, `Length`*; the reports "Walker.Route: …"* and Kicks' "… ms into its window"* | The game code |
| `LevelChecks.LastRun`*, `Seconds`*, `WindowMs`* | The check |

## Cooking (2026-11-17, M10 step 1)

Settled as drafted before building: the archive `Game.crpak` (extension
`.crpak`, kind tag `PACK`); the import record's `References`, filled by
`ImportContext.Reference(id)`; the project file's "Build" section with
`Scenes` and `Include`; the Build menu with "Build Settings…" (the Build
Settings window) and "Cook"; the editor's `--cook <folder>`; the default
output Build/Cooked; C# `Cooker` and `ArchiveWriter`; `CookerTests`; ADR
0098 "Cooking"; docs/learning/cooking.md.

Names added while building, settled as drafted after the owner tried
step 1 by hand (2026-11-17), with the Build Settings window redesigned
after the first try:

| Name | What it is |
|---|---|
| crucible/PackFile.h's `PackHeader` (`startScene`), `PackEntry`, `packFileKind`, `packFileVersion`, `packAlignment` | The archive's layout, for the reader |
| `ArchiveWriter.StartScene`, `Alignment`, `ReadIndex`, `ReadStartScene` | The writer's extras |
| `CookResult` (`ArchivePath`, `AssetCount`, `Size`, `Errors`, `Succeeded`), `Cooker.ArchiveName` | A cook's outcome |
| `BuildSettings`, `Project.SaveBuild`, `Project.CookedFolder`, `AssetDatabase.ReferencesOf` | Settings and references |
| `BuildSettingsPanel`, its panel ID `BuildSettings`, the commands `Build.Settings` and `Build.Cook` | The editor |
| The window's cards "Scenes", "Always Include", "Cook"; hints "The first one starts the game." and "Assets game code loads by ID, packed whether or not anything names them."; the "Start" tag; drop-downs "Add scene…" and "Add asset or folder…" ("Nothing left to add" when empty); rows' "folder, N assets" and "not found"; "Writes Game.crpak to Build/Cooked."; "Last cook: N assets, S at HH:MM" and "Last cook failed: N problems, see the Log"; the empty lists' "No scenes yet: …" and "Nothing yet: …" | The window's text (redesigned after the owner's first try) |
| `AddPicker` (a drop-down that keeps its label), `FolderDrag` (a folder dragged from the Assets panel), `IconButton.Icon.Up`, `Down`, `Remove`, `Shell.LastCook`; `BuildSettingsChecks`, game argument `check-build-settings=`, CTest `launcher.jit.build-settings` | The redesign's parts |
| the game argument `cook=`; CTest `samples.walker-cook`; `/Build/` in projects' .gitignore | Running it |

## Loading from archives (2026-11-17, M10 step 2)

Settled as drafted before building: ADR 0099 "Loading from archives";
docs/learning/loading-from-archives.md. 2a: crucible/ArchiveReader.h,
`ArchiveReader` (`open`, `read`, `startScene`, `sceneAssets`),
`installArchiveSource`; C# `Archive` (`Open`, `StartScene`,
`SceneAssets`); the archive's per-scene asset lists (pack file version 2);
the launcher's `--archive <file>` (game argument `archive=`);
`AssetSource`'s `threadSafe`; CTest `samples.walker-archive`. 2b:
`isReady` on render handles (C# `IsReady`), the system "Assets.Publish";
tests `AsyncLoadTests`. 2c: C# `Scene.LoadAsync(world, sceneId)`,
`SceneLoadRequest` (`Progress`, `IsDone`, `Result`); CTest
`launcher.jit.scene-loading`.

Names added while building 2a, settled as drafted after the owner tried
it by hand (2026-11-17):

| Name | What it is |
|---|---|
| `PackScene` (`id`, `first`, `count`), `PackHeader::sceneCount` | The scene lists' layout |
| `ArchiveReader::close`, `contains`, `count` | The reader's extras |
| `openArchive`, `closeArchive`, `archiveStartScene`, `archiveAssetCount`, `archiveSceneAssets`, `installArchive` | C#'s internal bindings |
| `Archive.Count`, `Archive.Install`; `ArchiveWriter.SetSceneAssets`, `ReadSceneAssets`; `ProjectStartup.OpenedArchive` | C# |
| `Shell.RunCooked`; LevelChecks' `check-archive=`; tests `TheArchiveReaderFindsWhatTheCookerPacked`, `EachScenesListHasOnlyWhatItReaches`, `ADamagedOrOldArchiveDoesntOpen` | Checks and tests |

Names added while building 2b, settled as drafted after the owner tried
it by hand (2026-11-17):

| Name | What it is |
|---|---|
| crucible/AssetLoads.h: `LoadTask` (`prepare`, `finished`, `publish`), `startLoad`, `publishLoads`, `pendingLoads`, `waitForLoads`, `LoadStarter`, `registerLoadStarter`, `startLoads`, `publishSystemName`, `registerAssetLoads` | The load machinery |
| `isMeshReady`, `isTextureReady`, `isMaterialReady` (C++ names of the settled `isReady`); internal `textureSlot`, `isMeshLoading`, `queueLock`, `startMeshLoads` | The renderer |
| RenderHandles.cs | C#'s `IsReady` properties |
| AsyncLoadTests.cpp's cases, AsyncLoadTestSupport.h's `GatedSource`; RenderAssetsTests' "Models and textures load on jobs and are ready once published on every backend" | Tests |

Names added while building 2c, settled as drafted after the owner tried
it by hand (2026-11-18):

| Name | What it is |
|---|---|
| `SceneLoadSystem` | The engine's system moving scene loads on, in BeginFrame after "Assets.Publish" |
| Scenes/SceneLoadRequest.cs | `SceneLoadRequest` and `SceneLoadSystem` |
| `SceneLoadingChecks`, `check-scene-loading=` | The editor check behind CTest `launcher.jit.scene-loading` |
| `SceneLoadAsyncTests` ("The scene's entities appear together once moved on", "A scene the source doesn't have is not found") | C# tests |

## JIT shipping builds (2026-11-18, M10 step 3)

Settled before building: ADR 0100 "JIT shipping builds";
docs/learning/shipping-a-game.md. The package folder Build/<Platform>
(Build/Linux, Build/Windows), its executable named after the game and its
`Data` folder; the Build menu's "Build" (replacing "Cook"), the editor's
`--build <folder>` (game argument `build=`, replacing `--cook` and
`cook=`); the project file's `ReadyToRun` (Build section) and Build
Settings' "Precompile (ReadyToRun)" checkbox.

Renamed by the owner, everywhere (replacing the names above in earlier
sections):

| Was | Now |
|---|---|
| `<Project>.Game.dll`, Cache/Build/`<Project>.Game.csproj` | `<Project>.dll`, Cache/Build/`<Project>.csproj` |
| `<Project>.Native` (`.dll`, `.so`) | `<Project>.Core` |
| `crucible_core` (the file; `libcrucible_core.so` on Linux) | `Crucible.Core` (`Crucible.Core.dll`, `Crucible.Core.so`) |
| `crucible_importers` (the file) | `Crucible.Importers` |
| `crucible_launcher`, `crucible_editor`, `crucible_launcher_aot` (the files) | `CrucibleLauncher`, `CrucibleEditor`, `CrucibleLauncherAot` |

CMake's target names (`crucible_core`, `crucible_launcher`, …) stay.

Names added while building, settled as drafted after the owner tried
step 3 by hand (2026-11-18):

| Name | What it is |
|---|---|
| `Packager`, `PackageResult` (`Succeeded`, `Folder`, `Errors`, `Cook`, `Size`) | Making a package |
| `Project.PackageFolder`, `PackageDataFolder` | Where a package goes (replacing `CookedFolder`) |
| `GameBuilder.Publish`, `PackageProjectFile` (Cache/Build/Package/`<Project>`.csproj), `RuntimeIdentifier` | Publishing the game |
| `GameLoader.LoadPackaged`, `IsPackaged` | Loading a package's game into the default load context |
| `Shell.Build`, `LastBuild`; the command `Build.Build`; the Build card's hint "Builds the code, cooks, and packages the game with .NET for this platform.", "Writes the package to Build/Linux.", "Last build: N assets, S in all, at HH:MM", "Last build failed: N problems, see the Log" | The editor |
| Log lines "Building Walker into <folder>…", "Publishing Walker with .NET, ReadyToRun…", "Built Walker: N assets, S MiB in all, into <folder>", "Can't build: …", "The build failed (N problems)." | Text users see |
| `<folder>.building` | Where a package is made before it's moved into place |
| CTest `samples.walker-package`, samples/Walker/package_walker.cmake; test `AGameIsNotNamedLikeTheRuntimeOrTheEngine` | Tests |

## AOT shipping builds (2026-11-18, M10 step 4)

Settled before building: ADR 0101 "AOT shipping builds"; the project
file's `Runtime` (Build section), `Jit` or `NativeAot`; Build Settings'
"Runtime" drop-down, "JIT (allows mods)" and "NativeAOT (one executable,
no mods)"; the package folders Build/<Platform>/JIT and
Build/<Platform>/AOT (replacing Build/<Platform>).

Names added while building, settled as drafted after the owner tried
step 4 by hand (2026-11-18):

| Name | What it is |
|---|---|
| `PackageRuntime` (`Jit`, `NativeAot`) | The setting's type |
| `GameLoader.CompiledIn`, `LoadCompiledIn`; the bootstrap `Crucible.Generated.CompiledInGame` (`Register`) in Cache/Build/Aot/Bootstrap.g.cs; the log line "Walker compiled in" | The compiled-in game |
| `GameBuilder.AotFolder` (Cache/Build/Aot), `AotProjectFile`, `AotLinkInputs` (link.rsp), `AotProjectText`, `PublishAot` | Compiling with NativeAOT |
| `NativeBuilder.AotFolder` (Cache/Build/Aot/Link), `AotProjectText`, `LinkAot`; LinkedModule.cpp | Linking the executable |
| crucible/Module.h's `linkModule`, `startLinkedModules` | A module linked in |
| `crucible_launcher_aot_objects`; CrucibleModule.json's `AotObjects`, `AotLibraries`, `AotSystemLibraries`, `AotInstructionSet`; `CRUCIBLE_AOT_NATIVE_LIBRARIES`, `CRUCIBLE_AOT_SYSTEM_LIBRARIES` | The build's side |
| Log lines "Compiling Walker with NativeAOT…", "Linking Walker…" | Text users see |
| `<Game>.debug` (Linux) beside the linked executable | Its debug information |
| tests/packaging/package_game.cmake (replacing samples/Walker/package_walker.cmake); CTests `samples.walker-package-aot`, `samples.diorama-package-aot` | Tests |

## The M10 demonstration (2026-11-18, M10 step 5)

Settled before building: ADR 0102 "The M10 demonstration"; LevelChecks'
game argument `check-packaged=<folder>`; CTest `samples.walker-packaged`.

Names added while building, settled as drafted after the owner tried
step 5 by hand (2026-11-18):

| Name | What it is |
|---|---|
| `Shell.RunPackage` | Runs a package's executable as a player would, for the checks |
| `LevelChecks.Compare`; the copy's folder packaged-project | The check's parts |
| `Packager.UseWindowsSubsystem` | Marks a package's executable a GUI program, so Windows opens no console |

## Logging and shipping builds (2026-11-18, M10 step 6)

Settled before building: ADR 0103 "Logging and shipping builds"; the
CMake preset `shipping`, option and symbol `CRUCIBLE_SHIPPING`,
`CRUCIBLE_SHIPPING_DIR`; the project file's `Configuration` (`Shipping`,
`Development`); Build Settings' "Configuration" drop-down, "Shipping" and
"Development (every message)"; the folders Build/<Platform>/JIT-Development
and AOT-Development; C#'s `Log.Info`, `Log.Warning`, `Log.Error` in
`Crucible.Diagnostics`; the log files `<Game>.log` and
`<Game>-previous.log` in ~/.local/share/<Game>/ and %LOCALAPPDATA%\<Game>\.

Names added while building, settled as drafted after the owner tried
step 6 by hand (2026-11-18):

| Name | What it is |
|---|---|
| `PackageConfiguration` | The setting's type |
| `CRUCIBLE_LOG_INFO` | The C# symbol every build but Shipping defines, which `Log.Info` is conditional on |
| `Log.CatchConsole` | Sends a game's Console output into the log |
| crucible/Log.h's `write`, `setLogFile`; the launcher's `playerDataFolder` | The core's side |
| CrucibleModule.json's `Launcher`, `CoreRuntime`, `EngineDirectory`, `Shipping`, `ShippingToolkit` | What the packager takes from a build |
| `GameBuilder(project, engine)`; Cache/Build/PackageShipping, AotShipping, NativeShipping; `NativeBuilder`'s `variant` | Building a Shipping package |
| `BuildSettingsPanel.ConfigurationChoice` | The check's handle |
| CTests `samples.walker-package-shipping`, `samples.walker-package-aot-shipping` | Tests |

## Sprites (2026-11-18, M11 step 1)

Settled before building: ADR 0104 "Sprites"; docs/learning/sprites.md;
`Sprite` (C++ `crucible::render2d`, C# `Crucible.Render2D`) and its fields
`texture`, `region`, `pivot`, `tint`, `flipX`, `flipY`, `sortingLayer`,
`orderInLayer`; the project file's `SortingLayers` (`Name`, `YSort`); the
texture usage `Sprite` and import setting `PixelsPerUnit`; the render step
`Sprites`; crucible/Sprite.h, Sprites.cpp, sprite.slang. Asked while
building, also settled: `RuntimeSettings` (`Current`, `SortingLayer(name)`,
`Id`), `SortingLayer`, `render2d::setYSortLayers(mask)`.

Names added while building, settled as drafted after the owner tried
step 1 by hand (2026-11-19):

| Name | What it names | What it is |
|---|---|---|
| `SpriteRegion` | Type | The rectangle a sprite shows (x, y, width, height) |
| `render2d::ySortLayers` | C++ function | Which layers y-sort, as set |
| `RuntimeSettings.Install`, `FromJson` | C# methods | Making settings the running game's; reading them from JSON |
| `Project.RuntimeSettings` | C# property | A project's settings as a game gets them |
| `SPRT` | Texture file section | A texture's pixels per unit |
| `CRUCIBLE_HINT_SORTING_LAYER`, `[SortingLayer]`, `SerializedField.IsSortingLayer` | Hint, attribute, property | A field picked as a sorting layer by name |
| `SpriteInstance`, `startSpriteLoads`, `addSpritePicks`, `texturePixelsPerUnit`, `isTextureLoading`, `spritesDescriptor` | Internal C++ | The step's record, load starter, pick pass, and helpers |
| `spriteVertex`, `spritePixel`, `spritePickPixel` | Shader entry points | Drawing sprites, and drawing them for picks |
| "Layer N (not in the project)" | Inspector text | A sprite's layer that the project no longer lists |
| SpriteTests.cpp, SpriteComponentTests | Tests | Native and C# tests |

## A fixed-step clock for checks (2026-11-18)

Settled before building: ADR 0105 "A fixed-step clock for checks"; the
launcher's `--fixed-clock`, `LaunchOptions.fixedClock`,
`platform::useFixedClock(periodNs)`, `platform::advanceFixedClock()`.

Names added while building, settled as drafted by the owner
(2026-11-19):

| Name | What it names | What it is |
|---|---|---|
| `platform::fixedClock()` | C++ function | Whether the clock is fixed |
| `FrameLoop.FixedClock` | C# property | The loop moves a fixed clock on each frame instead of waiting |
| `FixedClockTests`, CTest `launcher.fixed-clock-needs-frame-rate` | Tests | The loop on a fixed clock; the launcher refusing it without a frame rate |

## The pixel camera (2026-11-19, M11 step 2)

Settled before building: ADR 0106 "The pixel camera";
docs/learning/pixel-perfect.md; `PixelCamera` (C++ `crucible::render2d`,
C# `Crucible.Render2D`) and its fields `width`, `height`,
`pixelsPerUnit`, `fit`; `PixelFit` (`Sharp`, `Exact`); a sorting layer's
`Behind3D`.

Names added while building, settled as drafted after the owner tried
step 2 by hand (2026-11-19):

| Name | What it names | What it is |
|---|---|---|
| `render2d::setBehind3DLayers`, `behind3DLayers` | C++ functions | Which sorting layers draw behind the 3D (a mask), set from the runtime settings |
| `surfaceHasOwnCamera` | Internal C++ | Whether a surface draws through a camera of its own (the editor's scene view) |
| `FrameSprites`, `pixelCameraOf`, `addSpritePass`, `addComposite`, `SpriteConstants`, `CompositeConstants` | Internal C++ | The pixel path's frame state, camera lookup, passes, and shader constants |
| `pixelFrontDescriptor`, `pixelBehindDescriptor`, `pixelDepthDescriptor` | Internal C++ | A surface's slots for the small images and the depth |
| shaders/crucible/pixelComposite.slang; `compositeVertex`, `compositePixel` | Shader file and entry points | Scaling a small image up over the finished one |
| PixelSprites, PixelSpritesBehind, PixelComposite, PixelCompositeBehind | Render passes (in GPU captures) | The pixel path's passes |
| `crucible_launcher_files` | CMake target (Windows) | Copies the core, nethost, and the D3D12 runtime beside the launchers once |

## Frame animation (2026-11-19, M11 step 3)

Settled before building: ADR 0107 "Frame animation";
docs/learning/frame-animation.md; the Sprite Sheet Editor; the texture
settings `Slicing` (`Grid`, `Rectangles`), `CellWidth`, `CellHeight`,
`Margin`, `Spacing`, `Frames` (`X`, `Y`, `Width`, `Height`), `Clips`
(`Name`, `Frames` (`Frame`, `Duration`, `Events`), `Loop`);
`.crspriteclip`; `SpriteAnimator` (C++ `crucible::render2d`, C#
`Crucible.Render2D`) and its fields `clip`, `speed`, `stateMachine`; "Edit
Sprite Sheet…".

Names added while building, settled as drafted after the owner tried
step 3 by hand (2026-11-19):

| Name | What it names | What it is |
|---|---|---|
| `SpriteSlicing` | C# enum | The type of `Slicing` (`Grid`, `Rectangles`) |
| `SpriteFrameSettings`, `SpriteClipSettings`, `SpriteClipFrameSettings` | C# classes | The types of a frame, a clip, and a clip's frame in the settings |
| `FramesPerSecond` | Texture setting, per clip | The duration new frames get, as a rate; frames at the old rate follow a change |
| `TextureImporter.FramesOf` | C# function | The frames the settings cut a sheet into |
| crucible/SpriteClipFile.h, `SpriteClipInfo`, `SpriteClipFrame`, kind `SPCL`, sections INFO, FRMS, EVNT | C++ header, structs, file tags | The `.crspriteclip` layout |
| `Canvas.DrawImage(..., pixelated)`, `Image.Pixelated` | C# parameter and property | Drawing an image with the nearest texel, for pixel art zoomed in |
| `SpriteSheetPanel`, panel ID `SpriteSheet` | C# class, layout ID | The Sprite Sheet Editor window |
| "Make Rectangles"*, "Add Clip"*, "Add Selected Frame"*, "Add Every Frame"*, "Remove Clip"*, "Remove Frame"*, "Frames/Second"* | Editor text | The Sprite Sheet Editor's buttons and labels |
| `Shell.ShowSpriteSheet` | C# function | Opens the editor on a texture, or brings it to the front |
| SpriteAnimation.h/.cpp: `advanceSpriteAnimators`, `setSpriteParameter`, `spriteCurrentState`, `spriteFindState`, `reloadSpriteAnimationAsset`, `releaseSpriteAnimators`, `registerSpriteAnimator` | Internal C++ | Playing sprite animators inside "Animation.Update" |
| SpriteAnimationTests.cpp, SpriteSheetChecks, CTest `launcher.jit.sprite-sheet` | Tests | Native playback tests; the editor checking itself |

## Tilemaps (2026-11-19, M11 step 4)

Settled before building: ADR 0108 "Tilemaps"; docs/learning/tilemaps.md;
`.crtileset` and `TilesetImporter`, its fields `Texture`, `TileWidth`,
`TileHeight`, `Margin`, `Spacing`, `Tiles` (`Shapes`, each `Points`);
`.crtilemap` and `TilemapImporter`, its fields `Tileset` and `Cells`;
`Tilemap` (C++ `crucible::render2d`, C# `Crucible.Render2D`) and its fields
`map`, `tint`, `sortingLayer`, `orderInLayer`; `ShapeKind2D::Tilemap`; the
Tileset Editor (Select, Draw Shape, Full, Clear); the Tile Palette (Paint
(B), Erase (E), Fill (G), Pick (I)); Edit Tiles (T); New Tileset and New
Tilemap (Create > Tileset and Create > Tilemap, as Create > Chain).

Names added while building, settled as drafted after the owner tried
map mode (2026-11-20); those a redesign replaced are marked:

| Name | What it names | What it is |
|---|---|---|
| `.crtls`, `.crtmap` | Imported file extensions | A tileset's and a tilemap's imported files |
| crucible/TilemapFile.h, `TilesetInfo`, `TilemapInfo`, `TilemapCell`, `TileFlip` (`X`, `Y`), `TilemapLoop`; kinds `TSET`, `TMAP`; sections CELL, LOOP, PNTS | C++ header, structs, enum, file tags | The imported files' layout |
| A cell in a `.crtilemap` as `[x, y, tile, flips]` (replaced by `[x, y, tileset, tile, flips]`, ADR 0112; still read) | File format | Flips 1 for X, 2 for Y |
| `render2d::reloadTilemap` | C++ function | Forgets a map read before, after painting |
| `TilesetData`, `TilemapData`, `TileCell`; `TilesetImporter.Read`, `Format`; `TilemapImporter.Read`, `Format`, `Outlines` | C# types and functions | Reading, writing, and merging collision |
| `ImportContext.PathOf` | C# function | Another asset's path, to read it as a dependency |
| `TileGridView` | C# class | The zoomable tile grid the Tiles panel shows |
| `TilePainter`, `TileTool`, `TileEdit` (replaced by `MapEditor`, `MapTool`, ADR 0112) | C# classes | Painting the selected map, its tools, and a stroke's undo step |
| `Shell.CreateTileset` (now New Tileset's), `SetTileTool` (replaced by `SetMapTool`) | C# functions | Create > Tileset, and choosing a painting tool |
| `TilemapCache`, `TileRow`, `TileRun`, `gatherTilemaps`, `resolvedCollider`, `makeChain` | Internal C++ | Drawing and colliding with maps |
| TilemapImporterTests, Tilemap2DTests.cpp, TilemapChecks, CTest `launcher.jit.tilemaps` | Tests | C#, native, and the editor checking itself |

Redesigned editing (2026-11-19, after the owner's try): settled before
building: Create > 2D > Tilemap; the Tiles panel and its tabs Paint and
Collision; the tools Paint (B), Rectangle (R), Erase (E), Fill (G), Pick
(I); Flip X and Flip Y; the presets Full, Half, Slope, Shallow Low, Shallow
High, Custom, Clear; Use Another Map; a new map named after its entity
("Tilemap.crtilemap"), in a folder beside the scene ("Level Tilemaps",
"Tilemaps" for an unsaved scene). Replaced: the Tileset Editor, the Tile
Palette, Edit Tiles (T), Create > Tilemap, and their classes.

Names added while building, settled as drafted after the owner tried
map mode (2026-11-20); those a redesign replaced are marked:

| Name | What it names | What it is |
|---|---|---|
| `TilesPanel`, panel ID `Tiles` (replaced by the Palette and Layers, ADR 0112) | C# class, layout ID | The Tiles panel |
| `Shell.CreateTilemapEntity`, `TilemapFolder`, `IsMapShared`, `ShowTileset`, `EditTileset`; replaced by ADR 0112: `CreateTilesetFor`, `ShowTiles`, `SetMapTileset`, `UseMap` | C# functions | Making tilemaps and their files, and the panel's edits |
| `Shell.Delete(entity, deleteMaps)` | C# function | Deleting with its maps, or asking ("Also delete Ground.crtilemap?": Delete File, Keep File, Cancel) |
| `TilePreset` (`Full`, `Half`, `Slope`, `ShallowLow`, `ShallowHigh`) | C# enum | The Collision tab's shapes |
| `TilePainter.IsPainting` (replaced: map mode paints while it's on) | C# property | Painting on, the viewport's left button using the tool |
| `TileGlyph`, `TileGlyphView` | C# enum, class | The tools' symbols |
| "Ground.crtileset" | File name | A tileset made from a dropped texture, named after it, beside it |

## Map mode and layers (2026-11-20, ADR 0112)

Settled before building: ADR 0112 "Map mode and layers"; map mode; Edit
Map and Done; the Layers panel (Add Layer, "Layer 1", Visible, Collides);
the Palette panel; the tools Stamp (B), Rectangle (R), Fill (F), Eraser
(E), Select (S); Collision (the Palette's) and Show Collision (over the
map); the New Tileset dialog (Tile Width, Tile Height, Margin, Spacing,
Create); "Layer 2 has no entity", Re-create, Delete Layer; `Tilemap.layer`;
the `.crtilemap` keys `Tilesets`, `Layers` (`Name`, `Cells`), a cell's
tileset; `MapMode`, `LayersPanel`, `PalettePanel`, `TilesetDialog`;
docs/learning/map-editing.md. Replaced: the Tiles panel and its tabs, Paint
(B), Erase, Fill (G), Pick (I), Use Another Map, Create > Tileset (now
Create > Tileset…, opening New Tileset).

Names added while building, settled as drafted after the owner tried
map mode (2026-11-20); those a redesign replaced are marked:

| Name | What it names | What it is |
|---|---|---|
| `TilemapLayers` (C++ `crucible::render2d`, C# `Crucible.Render2D`), its field `map` | Component | A map whose layers are the entity's children |
| A layer's `Id` in a `.crtilemap`; a cell `[x, y, tileset, tile, flips]` | File format | The id a Tilemap names its layer by; the cell's tileset by its place |
| TMAP version 2: sections `TXTR`, `LAYR`; `TilemapLayer`; `TilemapCell.texture` | C++ file layout | Textures, layers' ranges, a cell's texture |
| `TileLayer`, `TilemapData.Tilesets`, `Layers`, `Layer(id)`, `NewLayerId`; `TileCell.Set` | C# types and members | The map file read |
| `MapEditor` (`Shell.Map`), `MapTool`, `BrushTile`, `MapTileset` | C# classes | Map mode's editing, its tools, a brush's tiles, a tileset as shown |
| `Shell.EnterMapMode`, `ExitMapMode`, `InMapMode`, `FrameMap`, `MapRootOf`, `LayerEntity`, `AddLayer`, `DeleteLayer`, `RenameLayer`, `MoveLayer`, `SetLayerVisible`, `SetLayerCollides`, `MissingLayers`, `RecreateLayerEntity`, `AddTilesetToMap`, `RemoveTilesetFromMap`, `CreateTileset`, `MakeSprite`, `OpenTilesetDialog` | C# functions | Map mode, layers, and tilesets |
| Map mode's panel IDs `Palette`, `Layers` | Layout IDs | Saved layouts |
| "Edit Grid…", "Remove from Map", "New Tileset…" (the + tab's menu), "Image" (the dialog's field), "Save" (editing a grid) | UI text | The Palette's tabs and New Tileset |
| "Convert to Layers" | Undo step | A map from before layers given them |
| "Add a tileset first: the + tab in the Palette", the Palette's and Layers' hints | Status and hint text | What to do next |
| `TabButton`, `LayerName`, `RenameField`, `TileGlyph.Stamp`, `Eraser`, `Select` | C# classes, enum values | The panels' parts and the tools' symbols |
| `ApplyImportSettings(…, openSheet)` | C# parameter | Making a texture a sprite without opening its sheet |
| View > "Leave Map Mode" (command `View.LeaveMapMode`), the Palette's "Map Mode — Done (or Escape) to leave" | Menu item, UI text | Leaving map mode where it's seen; removed by ADR 0119 (map mode's tab has Done and ×) |

## 2D lighting (2026-11-20, ADR 0113)

Names proposed before building, settled as drafted after the owner tried
step 5 by hand (2026-11-20):

| Name | What it names | What it is |
|---|---|---|
| ADR 0113 "2D lighting" | Decision record | M11 step 5 |
| `PointLight2D`: `color`, `intensity`, `range`, `bands` | Component (C++ `crucible::render2d`, crucible/Light2D.h; C# `Crucible.Render2D`) | A circle of 2D light |
| `SpotLight2D`: also `innerConeAngle`, `outerConeAngle` | Component | A cone of 2D light along local down |
| `AmbientLight2D`: `color`, `intensity` | Component | The light everything lit starts from |
| `Sprite.unlit`, `Tilemap.unlit` | Component fields | Not lit |
| `Unlit` on a sorting layer | Project setting | The layer isn't lit |
| Create > 2D > Point Light, Spot Light, Ambient Light | Hierarchy menu | Making lights |
| light2d.slang, `Light2DInstance`, `Light2DConstants`, the `Lights2D` pass, `LightBuffer`, `lights2DDescriptor`, `lightBufferDescriptor`, `SpriteInstance.lit`, `render2d::setUnlitLayers`, `unlitLayers` | Internal | The light buffer and its plumbing |
| `Shell.CreateLight2D`, `Light2DKind`, `DrawLight2D` | C# | The editor's lights |
| Light2DChecks, CTest `launcher.jit.lights-2d` | Tests | The editor checking 2D lights |
| `skipThrownStep`, `FrameInputs.stepThrew` (ADR 0058, amended) | Internal C++ | A thrown C# step left out of a frame that's still shown |
| docs/learning/2d-lighting.md | Learning note | Light buffers, linear light, falloff and bands |

## The M11 demonstration (2026-11-20, ADR 0114)

Names proposed before building, settled as drafted after the owner tried
step 6 by hand (2026-11-23):

| Name | What it names | What it is |
|---|---|---|
| `samples/Crossing`, project "Crossing", `make_crossing.py` | Sample, script | The demonstration and what writes it |
| Crossing.crscene; Hero.png, Tiles.png, Tiles.crtileset, Lamp.png, Crossing.crtilemap, Sea.gltf, Rock.gltf | Assets | The scene, art, map, and 3D |
| Sorting layers "Ground", "Under", "Deck", "Low", "High"; physics layers "Ground", "Bridge" | Project settings | The two floors |
| `Cover` (`Size`) | Game code | Where a hero on the ground is drawn under the deck |
| Map layers "Ground", "Deck", "Railings" | Tilemap layers | What draws and collides on each floor |
| `Hero` (`Speed`, `WalkDown`… `IdleUp`), `HeroSystem` | Game code | Walking the hero from input or the script |
| `FloorTrigger` (`Floor`, `Size`), `FloorSystem` (`FloorOf`, `SetFloor`) | Game code | Switching floors at the stairs |
| `Follow` (`Target`), `FollowSystem`; `Spin` (`RadiansPerSecond`), `SpinSystem` | Game code | The camera following, the rock turning |
| "Crossing.Route", "Crossing.Floor", "Crossing.Under", "Crossing.Over" | Log lines | What the check reads |
| `CrossingChecks`, CTest `samples.crossing`, game args `check-crossing`, `walk-script`; crossing-&lt;width&gt;.png | Tests | The check and its captures |
| ADR 0114 "The M11 demonstration"; docs/learning/floors-and-bridges.md | Docs | Decision record, learning note |

## Importing dropped files (2026-11-23, ADR 0115)

Names proposed before building and added while building, settled as
drafted after the owner tried it by hand (2026-11-23):

| Name | What it names | What it is |
|---|---|---|
| ADR 0115 "Importing dropped files" | Decision record | Files from other programs copied in and imported |
| `InputEventType.FileDragMoved`, `FileDropped`, `FileDragEnded` | Platform events (C++ and C#) | Files over a window, each path dropped, the drag's end |
| `FileDrag` | C# class (editor) | The UI drag payload for files from outside |
| `DropPlacement` | C# record (editor) | Where dropped models and pixel art are placed |
| `Shell.ImportFiles`, `Shell.DropQuestion`, `Shell.Dropping`, `Shell.DropNote`, `Shell.CreateSprite` | C# members | Copying and importing; the open question; a drop in progress; the note; placing pixel art |
| `DropQuestion` (`Answer`, `ForTheRest`, `Suggested`) | C# class (editor) | A drop's question |
| `ImageGuess`, `ImageKind` (`PixelArt`, `Texture`, `Ui`) | C# types (editor) | The image prompt's guess |
| "Drop to import into Textures/" | Note beside the pointer | Where the files will go |
| "… is already there": **Replace**, **Keep Both**, **Skip** | Question | A name taken |
| "Import Grass.png as": **Pixel Art**, **Texture**, **UI** | Question | How an image imports |
| **Do this for the rest** | Checkbox | The same answer for the files after |
| "Copied … : nothing imports .xyz files", "Skipped … : one is already there", "Dropped 3 files into Art/", "Import canceled" | Log and status lines | What a drop did |
| `drop-over` on `AssetTile` and `AssetsPanel` | Style class | The highlight under files dragged in |
| `DropChecks`, CTest `launcher.jit.drops`, game arg `check-drops`; test folders `drops-project`, `drops-source` | Tests | The editor checking drops |
| `Shell.Logged` | C# event (internal) | Log lines, for the checks |
| docs/learning/dropping-files.md | Learning note | OLE, XDND, Wayland offers; guessing pixel art |

## Editor assemblies (2026-11-23, ADR 0116)

Names proposed before building and added while building, settled as
drafted after the owner tried it by hand (2026-11-23):

| Name | What it names | What it is |
|---|---|---|
| ADR 0116 "Editor assemblies" | Decision record | Editor extensions step 1 |
| `Editor/` (any folder of that name under `Code/`) | Project folder | Editor code |
| `<Game>.Editor.dll` (`Walker.Editor.dll`), `Cache/Build/Editor/<Game>.Editor.csproj` | Assembly, project file | The project's editor code |
| `CRUCIBLE_EDITOR` | Compile symbol | Defined in the editor's builds, never in packages |
| `Cache/Build/SymbolCheck/` | Build folder | The game's code built without the symbol |
| "Loaded Walker.dll and Walker.Editor.dll", "Reloaded …" | Log lines | The pair loading |
| "Walker doesn't build without CRUCIBLE_EDITOR: Code/Kicks.cs(12,5): …" | Log warning | The symbol check failing |
| `GameBuilder.EditorFolder`, `EditorAssemblyName`, `EditorProjectFile`, `EditorOutputPath`, `HasEditorCode`, `EditorProjectText` | C# members | The editor assembly's folder name, name, project, output, and whether there is one |
| `GameBuilder.EditorSymbol`, `UsesEditorSymbol`, `SymbolCheckProjectFile`, `StartSymbolCheck`, `TakeSymbolCheck`, `WaitForSymbolCheck` | C# members | The symbol check |
| `GameBuild.EditorAssembly`, `LoadedGame.EditorAssembly` | C# properties | The editor assembly built, and loaded |
| `GameLoader.SharedAssemblies` | C# property (engine) | Assemblies a game's context takes from the editor |
| `Shell.LogWarning`, `Shell.SymbolChecked` | C# members | A warning in the Log; reporting the check |
| `EditorCodeChecks`, CTest `launcher.jit.editor-code`, game arg `check-editor-code`; test folders `editor-code-project`, `editor-code-package` | Tests | The editor checking editor code |
| docs/learning/editor-assemblies.md | Learning note | Separate assemblies and conditional compilation, load contexts, unload leaks |

## Tests in parallel (2026-11-19, ADR 0109)

Names added while building, settled as drafted by the owner (2026-11-20):

| Name | What it names | What it is |
|---|---|---|
| ADR 0109 "Tests in parallel" | Decision record | Removing the sample locks |
| `source-project` | Editor game argument | The sample a check copies, the editor starting with no project |
| `AssetChecks.SourceProjectFile`, `AssetChecks.OpenCopy` | C# functions | The project to copy; copying and opening it |
| `Shell.GameArguments` | C# property | The editor's `--game-arg` values |
| `viewport-project`, `hierarchy-project`, `inspector-project`, `scene-loading-project` | Test folders | The copies those checks work on |

## Skipping up-to-date builds (2026-11-19, ADR 0110)

Names added while building, settled as drafted by the owner (2026-11-20):

| Name | What it names | What it is |
|---|---|---|
| ADR 0110 "Skipping up-to-date builds" | Decision record | The C# build stamp and warm test copies |
| `Cache/Build/<Game>.stamp` | File | Hash of the last good build's inputs and output, and where it was built |
| "`Walker.dll` is up to date" | Log line | Shown instead of "Building Walker…" when the build is skipped |
| "Game up to date" | Status bar text | A code change that changed nothing |
| `GameBuilder.StampFile`, `InputHash`, `IsUpToDate` | C# members | The stamp's path, the inputs' hash, the check |
| `GameBuild.UpToDate` | C# record field | A build that was skipped |
| `NativeBuilder.ClearIfMoved` | C# function | Clearing a CMake folder configured elsewhere |
| `samples.walker-warm`, `samples.diorama-warm` | CTest tests | Warming up a sample |
| `walker-warm`, `diorama-warm` | CTest fixtures | What the checks require |
| `tests/warm/warm_project.cmake` | CMake script | Copying, opening cold, opening warm |
| `<build>/src/native/launcher/warm/<Sample>/` | Test folder | The warm copies |
| `warm-project` | Editor game argument | The warm copy a check copies, Cache and all |
| `AssetChecks.IsWarm` | C# function | Whether the check's source is warm |
| `docs/learning/up-to-date-builds.md` | Learning note | File times versus content hashes |

## Unpaced check runs (2026-11-19, ADR 0111)

Names added while building, settled as drafted by the owner (2026-11-20):

| Name | What it names | What it is |
|---|---|---|
| ADR 0111 "Unpaced check runs" | Decision record | The Walker checks' runs without the pacing wait, and their editor capped at 60 fps |
| `LevelChecks.RunOptions` | C# function (private) | The launcher options each of the Walker checks' runs gets |

## The public editor API (2026-11-23, ADR 0117)

Names proposed before building and added while building, settled as
drafted after the owner tried it by hand (2026-11-23). `EditorPlugin` was
renamed `EditorExtension` by the owner with ADR 0118 (2026-11-23), when
"plugin" came to name a package of runtime and editor code; the
descriptions below say extension where they said plugin:

| Name | What it names | What it is |
|---|---|---|
| ADR 0117 "The public editor API" | Decision record | Editor extensions step 2 |
| `EditorExtension` (was `EditorPlugin`), `Start(EditorContext editor)`, `Stop()` | Abstract class, methods | An editor assembly's entry point, started after each load and stopped before the next |
| `EditorContext` | Class | The facade an extension gets; `Editor` would clash with the namespace |
| `EditorPanels`: `Add(id, title, create)`, `Open(id)`, `Close(id)` | Class (`editor.Panels`), methods | An extension's panels, listed in the Window menu |
| `EditorCommands`: `Add(command, menu = "Tools")` | Class (`editor.Commands`), method | An extension's commands, placed by menu path |
| Tools | Top-level menu | Before Window, shown when something's in it |
| `editor.Selection`, `editor.Undo` | Properties | The existing `Selection` and `UndoHistory` |
| `EditorScene`: `World`, `Edit<T>`, `Add<T>`, `Remove<T>` | Class (`editor.Scene`), members | Component changes as undo steps |
| `EditorAssets`: `Database`, `Write`, `WriteText` | Class (`editor.Assets`), members | Reading assets; whole-file undo steps |
| `editor.Log`, `LogWarning`, `LogError`, `Status` | Members | The Log and the status bar |
| `EditorPanel.SaveState`, `LoadState`; `PanelState`: `Set`, `GetString`, `GetNumber`, `GetBool` | Methods, class | A panel's state across reloads and in the layout |
| `PendingPanel`, "Walker Stats opens when the project's editor code has built" | Internal class, placeholder text | An extension's panel while its code builds |
| `"PanelStates"` (`"Title"`, `"Extension"` (was `"Plugin"`, still read), `"Values"`) | Layout JSON keys | Panels' saved states in the settings |
| "Walker.BakePaths wants Ctrl+S, already used by File.SaveScene; it has no shortcut" | Log warning | A shortcut already in use |
| "Walker.Tools.WalkerTools: Walker.Boom failed: InvalidOperationException: boom" | Log error | Extension code that threw |
| "Undo can't go back past "Extension Step": its step came from the editor code just reloaded (5 steps dropped)" | Log warning | An extension's undo steps dropped on reload |
| `Shell.LogError`, `OpenPanel(id)`, `Extensions` (was `Plugins`); `Menu.Insert`, `Menu.Remove`, `MenuBar.Insert`, `MenuBar.Remove` | C# members (editor, UI) | What the facade is built on |
| `EditorApiChecks`, CTest `launcher.jit.editor-api`, game arg `check-editor-api`, test folder `editor-api-project`; `PanelStateTests` | Tests | The API used by an extension, version by version |
| docs/learning/editor-plugins.md | Learning note | Facades, entry points, state across a reload |

## Plugins (2026-11-23, ADR 0118)

Names proposed before building and added while building, settled as
drafted after the owner tried it by hand (2026-11-23):

| Name | What it names | What it is |
|---|---|---|
| ADR 0118 "Plugins" | Decision record | Editor extensions step 3 |
| `Plugins/<Name>/` | Project folder | A plugin: `Code/` (its `Editor/` folders the editor's) and `Assets/`, or its compiled assemblies instead of `Code/` |
| `<Name>.crplugin`: `"Name"`, `"Version"`, `"Uses"`, `"Crucible"` | Manifest file, JSON keys | What a plugin is; `"Crucible"` stamped when it's built |
| `<Name>.dll`, `<Name>.Editor.dll` | Assemblies | A plugin's runtime and editor code |
| `Dialogue:Icons/Talk.png` | Asset path | A plugin's asset: its name, a colon, its path in the plugin's `Assets/` |
| **File > Build Plugins…** (`File.BuildPlugins`; Build Plugin… until ADR 0191) | Command | Builds source plugins into a chosen folder |
| "Plugins: Waypoints 1.0.0 (source)" | Log message | The project's plugins, as it opens |
| "Old was built for Crucible 0.0; this is 0.1. Rebuild it for 0.1" | Log warning | The version check refusing a plugin |
| "Quests uses Inventory, which isn't in Plugins/", "Journal uses Quests, which can't be used" | Log warnings | A plugin it uses is missing, or left out |
| "Dialogue and Quests use each other" | Log warning | A cycle |
| "Quests is compiled and uses Dialogue, which is source: build Dialogue too" | Log warning | A compiled plugin built on a source one |
| "Plugins/Loose has no Loose.crplugin, so it isn't a plugin", "Renamed.crplugin names the plugin "Other": a plugin's name is its folder's", "Game can't be a plugin's name: it's the game's" | Log warnings | Folders that aren't plugins |
| "Waypoints is a compiled plugin; its assets can't be changed here" | Log warning | Changing a compiled plugin's assets |
| "The compiled plugins changed: open the project again to load them" | Log warning | Plugins/ changed under compiled plugins |
| "Waypoints can't be built into its own folder", "Built Waypoints into …" | Build Plugins' messages | Where it builds |
| `CrucibleVersion`: `Major`, `Minor`, `Patch`, `Text`, `Line`, `LineOf`, `Accepts` | Class (`Crucible.Engine`), members | The version, generated from CMake; which compiled plugins it accepts |
| `GamePluginsAttribute` (`[assembly: GamePlugins(...)]`), `Plugins.g.cs` | Attribute, generated file | The game's plugins in load order, for the game loader |
| `GameFiles`, `LoadedPlugins`, `GameLoader.LoadPlugins`, `PluginNamesOf`; `LoadedGame.Plugins`, `PluginEditorAssemblies` | Engine types and members | Loading source plugins with the game and compiled ones on their own |
| `PluginManifest`, `Plugin`, `ProjectPlugins`, `AssetPaths`; `Project.Plugins`, `PluginProblems`, `RefreshPlugins`, `PluginNamed`, `FileOf`, `AssetPathOf`, `AssetRoots`, `IsReadOnly` | `Crucible.Assets` types and members | Reading plugins, and asset paths across the game's and plugins' |
| `Shell.CanChange`, `CanChangeFile`, `BuildPlugin`; `GameBuilder.BuildPlugin`, `PluginBuild`, `PluginProjectFile`, `PluginEditorProjectFile`; folders `Cache/Build/Plugins/`, `Cache/Build/PluginBuild/` | Editor members, build folders | Building plugins |
| `EditorExtension` (was `EditorPlugin`) | Abstract class | ADR 0117's entry point, renamed by the owner: "plugin" names the package |
| `PluginChecks`, CTest `launcher.jit.plugins`, `samples.plugins-package`, `samples.plugins-package-aot`, game arg `check-plugins`, test folders `plugins-project`, `plugins-shared`, `plugins-compiled-project`; `PluginTests`; package test options `INCLUDE`, `EXPECT` | Tests | Plugins built, loaded, packaged, and refused |
| docs/learning/plugins.md | Learning note | Source and compiled, binary compatibility, ordering, finding plugins |

## Workspaces (2026-11-24, ADR 0119)

Names proposed before building and added while building, settled as
drafted after the owner tried it by hand (2026-11-24):

| Name | What it names | What it is |
|---|---|---|
| ADR 0119 "Workspaces" | Decision record | Editor extensions step 4 |
| `Workspace` | Abstract class (an `EditorPanel`) | A workspace's tab, subclassed by extensions |
| `Workspace.Entity`, `Workspace.Asset` | Properties | What it was opened for |
| `Workspace.Arrange(left, center, right, bottom)` | Method | Its fixed splits, sizes remembered |
| `Workspace.Toolbar` (`WorkspaceToolbar`: `Add(command)`, `Add(control)`) | Property, class | Its tools, above its parts |
| **Done** | Toolbar button | Closes the tab, as its × does |
| `Workspace.Commands` | Property | Its keys, first while focus is in its tab |
| `Workspace.AllowsSeveral` | Property | Several tabs at once, one per subject |
| `Workspace.KeepOpen()`, `Workspace.Closed()` | Methods | Asked each frame whether it goes on; called as it closes |
| `editor.Workspaces` (`EditorWorkspaces`): `Add(id, title, create)`, `Open(id, entity or asset)`, `Close(workspace)` | Facade | Registering and opening workspaces |
| `EditorPanel.Title`'s setter (protected) | Property | A panel changing its tab's text |
| `new SceneView()` (public) | Constructor | A workspace's own view of the scene |
| "Map: Level 1", `MapWorkspace` (internal) | Tab title, class | Map mode's tab |
| `Inspect#2` | Tab ID | A workspace's second tab |
| "Map: Level 1 opens again when what it works on is open" | Placeholder text | A workspace's tab waiting after a restart |
| `"Workspace"` (`"Id"`, `"Entity"`, `"Scene"`, `"Asset"`, `"Columns"`, `"Rows"`) | Layout JSON keys | What the layout keeps of a workspace's tab |
| `Map.Stamp`, `Map.Rectangle`, `Map.Fill`, `Map.Eraser`, `Map.Select`, `Map.FlipX`, `Map.FlipY` | Command IDs | Map mode's keys, its workspace's |
| `WorkspaceChecks`, CTest `launcher.jit.workspaces`, game arg `check-workspaces`, test folder `workspaces-project` | Tests | Workspaces opened, moved, closed, restored, reloaded |
| docs/learning/workspaces.md | Learning note | Modes and documents, views, keys and focus, stable names |

## Opening editors (2026-11-24, ADR 0120)

Names proposed before building and added while building, settled as
drafted after the owner tried it by hand (2026-11-24):

| Name | What it names | What it is |
|---|---|---|
| ADR 0120 "Opening editors" | Decision record | Editor extensions step 5 |
| `editor.Workspaces.OpensAssets(id, kinds…)`, `OpensComponent<T>(id)` | Methods | What a workspace opens: importers' names or file extensions; a component |
| **Open With** ▸ (the editors, ✓ on the remembered one) · **Ask Each Time** | Assets' right-click submenu | Several editors for an asset |
| "Open in Sprite Sheet Editor", "Open in Map", "Open in Notes" | Menu items | One editor, by name: Assets, the Inspector's header, the Hierarchy |
| "Open in Map" / "Open…" | The Inspector's header button | Changed while building from "Open" with a tooltip: the UI has none |
| "Open Grass.png with:", **Always Open With** | Question, its checkbox | Several editors, none remembered |
| "Which map uses Level 1.crtilemap?", "No entity in Walk.crscene uses Level 1.crtilemap" | Question, Log warning | A map's file opened through its entity |
| `"OpenWith"` (kind or component → editor ID) | Editor settings key | Always Open With's choices |
| `Shell.OpenAsset`, `OpenEntity`, `OpenEntityIn`, `EditorsFor`, `AddOpenItems`, `RememberedEditor`, `ForgetEditor` | Editor members | Finding and opening editors |
| "SpriteSheet", "Palette", "Map" | Editor IDs | The editor's own editors, as Always Open With stores them |
| `OpenWithChecks`, CTest `launcher.jit.open-with`, game arg `check-open-with`, test folder `open-with-project` | Tests | Editors found, asked for, remembered |
| docs/learning/opening-editors.md | Learning note | Associations, kinds, several editors, opening through what uses it |

## Viewport tools (2026-11-24, ADR 0121)

Names proposed before building and added while building, settled as
drafted after the owner tried it by hand (2026-11-24):

| Name | What it names | What it is |
|---|---|---|
| ADR 0121 "Viewport tools" | Decision record | Editor extensions step 6 |
| `ViewportTool` (`Id`, `Title`) | Abstract class | A tool an extension writes |
| `Activated(view)`, `Deactivated(view)` | Methods | Turned on and off in a view |
| `PointerDown`, `PointerMove`, `PointerUp`, `Wheel`, `KeyDown` | Methods | Input, each saying whether it took it |
| `ToolPointer` (`Position`, `Button`, `Modifiers`, `Wheel`; `Ctrl`, `Shift`, `Alt`) | Record | An input's position, button, and keys held |
| `Draw(view, canvas)` | Method | Its overlay |
| `ToolView`: `View`, `Camera`, `Size`, `Ray`, `OnPlane`, `Project`, `PickEntity`, `PickSurface`, `Redraw` | Class | What a tool asks of its view |
| `ToolCanvas`: `Canvas`, `Line`, `Rect`, `Circle`, `Image`, `Text`, `WorldLine`, `WorldPoint` | Class | The overlay |
| `editor.Tools` (`EditorTools`): `Add(tool, shortcut)`, `Activate(id)` | Facade | Registering tools, turning one on |
| `SceneView.Tool` | Property | A view's tool |
| Move (W), Rotate (E), Scale (R), Edit Points (P); `Scene.Move`, `Scene.Rotate`, `Scene.Scale`, `Scene.EditPoints`; "Move (W)" | Tools, IDs, button text | The editor's own tools |
| `TransformTool`, `EditPointsTool`, `MapPaintTool` (`Map.Paint`) | Internal classes | The editor's tools, map painting |
| "Marks.Place: KeyDown failed: InvalidOperationException: j" | Log error | Tool code that threw |
| `ViewportToolChecks`, CTest `launcher.jit.viewport-tools`, game arg `check-viewport-tools`, test folder `viewport-tools-project` | Tests | An extension's tools |
| docs/learning/viewport-tools.md | Learning note | One tool at a time, input, overlays, picking |

## Scene edits for extensions (2026-11-24, ADR 0122)

Names proposed before building and added while building, settled as
drafted after the owner tried it by hand (2026-11-24):

| Name | What it names | What it is |
|---|---|---|
| ADR 0122 "Scene edits for extensions" | Decision record | Editor extensions step 7a |
| `editor.Scene.Create(name, parent)`, `Destroy(entity)`, `SetParent(entity, parent, index)`, `Rename(entity, name)` | Methods | Entities made and arranged, each one undo step |
| `editor.Scene.AddCreate(path, create)` | Method | An item in the Hierarchy's Create menu |
| `Duplicating`, `Renaming`, `Deleting` | Events | Before the editor's own operations |
| `Duplicated`, `Renamed`, `Deleted` | Events | After them, in their undo step |
| `SceneChange`: `Entities`, `NewName`, `IsCancelled`, `Cancel()`, `Hold()`, `Then(action)` | Class | What a before event gets |
| `SceneChangeHold`: `Go()`, `Cancel()` | Class | An operation waiting on a question |
| `editor.Assets.Texture(id)` | Method | A texture asset's GPU texture |
| `editor.Ask(message, choices, answered)`, `editor.Root` | Method, property | A question in the editor's dialog; the main window's UI |
| `Shell.DeleteWithChanges`, `DuplicateWithChanges`, `RenameWithChanges`, `AddCreateItems` | Editor members | The editor's operations run past extensions |
| `SceneApiChecks`, CTest `launcher.jit.scene-api`, game arg `check-scene-api`, test folder `scene-api-project` | Tests | An extension's say in the scene |
| docs/learning/scene-changes.md | Learning note | Before and after, holds, groups |

## Official plugins (2026-11-24, ADR 0123)

Names proposed before building and added while building, settled as
drafted after the owner tried it by hand (2026-11-24):

| Name | What it names | What it is |
|---|---|---|
| ADR 0123 "Official plugins" | Decision record | Editor extensions step 7b |
| `Tilemaps` | Official plugin | Map mode, the Palette, the Layers, New Tileset (editor only for now) |
| `plugins/Tilemaps/`, `Tilemaps.crplugin`, `Tilemaps.Editor.csproj` | Source folder, manifest, project | In the repository's root |
| `Tilemaps.Editor.dll`, namespace `Crucible.Tilemaps.Editor` | Assembly | The public API only |
| `Tilemaps.Editor.Checks.dll`, `plugins/Tilemaps/Checks/` | Checks assembly | TilemapChecks moved, given the editor's and the plugin's internals |
| `Plugins/` beside the editor | Folder | Where official plugins are built |
| `"Official"`, `["*"]` | Project file key, its "all" | The official plugins a project uses |
| `OfficialPlugins` (`Folder`, `All`, `Names`, `Read`), `Plugin.IsOfficial`, `Plugin.HasEditorAssembly`, `Project.Official`, `Project.OfficialPlugins` | Crucible.Assets members | Reading them |
| `editor.Assets.AddOpener(id, title, kinds, open)`, `AddCreate(path, create)`, `Changed`, `CanWrite(path)`, `Delete(path, title)` | API | Opening, the Assets Create menu, changes, writability, deleting |
| Added while building: `editor.Assets.Project`, `ApplySettings(asset, settings)`, `Reimport(asset)`; `editor.Scene.Path`, `editor.Scene.AddOpener<T>(id, title, open)` | API | The project, import settings, an import at once; the scene's file; opening from a component |
| `EditorPanel.Tick()` | Virtual method | Every open panel, each frame |
| `SceneView.ShowsOutlines`, `SceneView.TakesToolKeys` | Properties | A view without the selection's outline or the editor's tool keys |
| `TilemapsExtension`, `MapMode` (was the shell's Shell.Tilemaps.cs), `MapFileEdit`, `SceneTree`, `TileGlyphs` | Plugin types | Its extension, map mode's state, a painted map's undo step, the scene's tree, the tool buttons |
| `OfficialPluginChecks`, `Shell.RunCreateItem`, `RunAssetCreateItem`, `AssetChecks.LeaveOutLocalCode` leaving the official plugins out | Editor internals | Checks for official plugins |
| "Official plugins: Tilemaps 0.1.0", "Plugins/X has the name of an official plugin; rename it", "The project uses the official plugin X, which this editor doesn't have" | Text users see | The log's lines |
| docs/learning/official-plugins.md | Learning note | Dogfooding, swappable parts, loading once |
| The layout's panel states' `"Official"`, `PendingPanel.OfficialPlugin`, `EditorContext.OfficialPlugin` | Layout key, editor internals | Whose a saved panel or tab is, to drop it when the project leaves that plugin out |

## Icons and tooltips (2026-11-24, ADR 0124)

Names proposed before building and added while building, settled as
drafted after the owner tried it by hand (2026-11-24):

| Name | What it names | What it is |
|---|---|---|
| ADR 0124 "Icons and tooltips" | Decision record | Editor extensions step 7c |
| `UIElement.ToolTip`, `UIRoot.ToolTipDelay`, `UIRoot.ShownToolTip` (added while building), style class `tooltip`, `tooltip-text` | UI library | Tooltips |
| `Icon` (`IconFont`, `Glyph`; `IconFont` in place of the drafted `Font`), style classes `editor-icon`, `small` | UI control | One character of an icon font loaded in code |
| `EditorIcons` (`Icon(name)`, `Button(name, toolTip)`, `Toggle(name, toolTip)`, `Has`, `Glyph`) | Public editor API | Lucide's icons by name, and buttons holding one |
| `WorkspaceToolbar.Add(command, icon)` | Overload | A command's button as an icon |
| `ViewportTool.Icon` | Virtual property | A tool's icon; null keeps its title |
| `PlayToolButton.IconName` (added while building), `IconButton(name, toolTip)`, `IconButton.Shows` as a name | Editor members | The play and small buttons, on Lucide |
| `Fonts/lucide.ttf`, `Fonts/lucide-codepoints.json`, `Fonts/lucide-LICENSE.txt`, `licenses/lucide.txt` | Files | Lucide 1.79.0 (ISC) |
| `MapEditor.BrushGrab`, `SetBrush(…, grab)`, `TileGridView.SelectionFrom` (added while building) | Plugin members | The brush held where it was grabbed |
| docs/learning/icons-and-tooltips.md | Learning note | Icon fonts, tooltip timing, a brush's handle |

## Preview viewports (2026-11-24, ADR 0125)

Names proposed before building and added while building, settled as
drafted after the owner tried it by hand (2026-11-24):

| Name | What it names | What it is |
|---|---|---|
| ADR 0125 "Preview viewports" | Decision record | Editor extensions step 8 |
| `PreviewView` (`World`, `Camera`, `Frame()`, `Load(asset)`, `Is2D`, `IsRunning`, `Speed`, `Time`, `KeyLight`, `FillLight`, `Dispose()`) | Public editor control | A view with a world of its own |
| `PreviewView.BackgroundColor` (in place of the drafted `Background`, every element's own fill), and added while building `ViewHeight`, `IsDisposed` | Members | What's behind; 2D's height; whether it's freed |
| `Animator.SetTime(world, entity, layer, seconds)`, `Animator.TimeOf(world, entity, layer)`; native `setTime`, `timeOf`; layer -1 for the base | Engine API | Scrubbing |
| `Shell.Previews`, `Shell.Previews.cs`, `AddPreview`, `RemovePreview`, `DisposePreviewsIn` | Editor internals | Previews ticked and freed |
| `PreviewChecks`, CTest `launcher.jit.previews`, game arg `check-previews`, test folder `previews-project`, `previews.png`, the panel `Checks.Preview` | Tests | Previews checking themselves |
| docs/learning/preview-worlds.md | Learning note | Several worlds, clocks, scrubbing, change tracking |

## Custom inspectors (2026-11-24, ADR 0126)

Names proposed before building and added while building, settled as
drafted after the owner tried it by hand (2026-11-25):

| Name | What it names | What it is |
|---|---|---|
| ADR 0126 "Custom inspectors" | Decision record | Editor extensions step 9 |
| `editor.Inspector` (`EditorInspector`): `AddComponentDrawer<T>`, `AddFieldDrawer<T>`, `AddDrawer<T>(name)` | Extension API | Registering drawers |
| `[Drawer("name")]` (`DrawerAttribute`), `SerializedField.Drawer` | Attribute, field table | A field drawn by a named drawer |
| `Drawer<T>` (`Build`, `Update`) | Abstract class | A custom inspector |
| `DrawerContext<T>` (`Value`, `Set`, `BeginChange`, `EndChange`, `Default(field)`, `IsOverridden(field)`, `Entity`, `Editor`, `Label`) | Class | What a drawer draws and changes |
| `ColliderDrawer`, `Collider2DDrawer`, and added while building `ComponentSection.HasDrawer`, `FieldEditor.HasDrawer`, `Shell.Drawers.cs`, `DrawerHost`, `DrawerCodecs` | Editor | Its own drawers; internals |
| `DrawerChecks`, CTest `launcher.jit.drawers`, game arg `check-drawers`, test folder `drawers-project` | Tests | Drawers checking themselves |
| docs/learning/custom-inspectors.md | Learning note | Drawers, defaults, typed values |

## Choosing components (2026-11-25, ADR 0127)

Names proposed before building and added while building, settled as
drafted after the owner tried it by hand (2026-11-25):

| Name | What it names | What it is |
|---|---|---|
| ADR 0127 "Choosing components" | Decision record | Add Component's dialog, and scrolling menus |
| `System.ComponentModel`'s `[Category]`, `[Description]` on components; the categories Scene, Rendering, Lights, Physics, Physics 2D, Animation, Audio, 2D, and a game's assembly name | Attributes, groups | Where a component is listed, and what it says |
| `ComponentPicker` (`Search`, `List`, `Shown`, `Choice`, `Pick`, `Picked`), and added while building `InspectorPanel.AddButton`, `Picker`, the capture `inspector.add-component.png` | Editor dialog | Add Component |
| `Popup.Room` (internal) | UI library | The room a popup is measured against |
| docs/learning/choosing-components.md | Learning note | Long lists, search, groups |

## The character editor (2026-11-25, ADR 0128)

Names proposed before building and added while building, settled as
drafted after the owner tried it by hand (2026-11-25):

| Name | What it names | What it is |
|---|---|---|
| ADR 0128 "The character editor" | Decision record | Editor extensions step 10 |
| Plugin `Characters`, `samples/Walker/Project/Plugins/Characters/` | Source plugin | The demonstration |
| `Character` (`Strength`, `Agility`, `Pace`), category "Characters" | Component | A character's stats |
| `CharacterPaceSystem` | Game system | Pace drives the Animator's speed |
| `CharactersExtension`, `CharacterWorkspace` (id `Characters.Character`, tab "Character: Walker", `Preview`, `Playing`, `Play`), `CharacterDrawer` | Editor code | The workspace and the drawer |
| `CharacterEditorChecks`, CTest `launcher.jit.character-editor`, game arg `check-character-editor`, test folders `character-editor-project`, `character-editor-package`, `character-editor.png` | Tests | The demonstration checking itself |
| docs/learning/a-games-own-editor.md | Learning note | A tour of the pieces |

## The editor's theme (2026-11-25, ADR 0129)

Names proposed before building and added while building, settled as
drafted after the owner tried it by hand (2026-11-25):

| Name | What it names | What it is |
|---|---|---|
| ADR 0129 "The editor's theme" | Decision record | The editor's look, step 1 |
| `SelectorPart` (`Type`, `Classes`, `States`, `Combinator`, `Specificity`, `Matches`) | UI library | One element's part of a selector |
| `Combinator` (`Descendant`, `Child`) | UI library | How the next part sits in a part's element |
| `Selector.Parts` | UI library | A selector's parts, outermost first |
| `.crstyle` `"Tokens"`, `"@name"`, `"@name/50%"` | Theme files | Named values, used at an opacity |
| `Theme.Tokens`, `SetToken`, `TryGetToken`, `Color` | UI library | Tokens from C# |
| `Editor.crstyle` | File beside the editor | The editor's look, read live |
| `EditorTheme` (internal) | Editor | Loads, watches, keeps the last good theme |
| `EditorContext.Theme` | Editor API | The editor's theme, for extensions' drawing |
| Tokens `page`, `panel`, `strip`, `field`, `hover`, `divider`, `text`, `muted`, `accent`, `on-accent`, `selection`, `warning`, `error`, `radius` | Editor.crstyle | The editor's palette and shapes |
| Added while building: tokens `control`, `pressed`, `edge`, `small-radius` | Editor.crstyle | A raised fill, a pressed fill, an outline, a small corner |
| Added while building: class `inspector-sections`; `Shell.ThemeColor` (internal) | Editor | The Inspector's divided list; a token for drawing |
| docs/learning/themes-and-tokens.md | Learning note | Rules, ancestor selectors, tokens |

## Layout and clipping (2026-11-25, ADR 0130)

Names proposed before building and added while building, settled as
drafted after the owner tried it by hand (2026-11-25):

| Name | What it names | What it is |
|---|---|---|
| ADR 0130 "Layout and clipping" | Decision record | The editor's look, step 2 |
| `TextTrimming` (`None`, `End`, `Path`) | UI library | How cut text ends |
| `Label.Trimming` (styled, `"Trimming"`), `Label.IsTrimmed` | UI library | A label's trimming, and whether it's cut |
| `TitleBar.Center` | UI library | Content centered on a title bar |
| `InspectorPanel.NameWidth`, editor.json `"InspectorNameWidth"`, class `name-grip` | Editor | The Inspector's resizable name column |
| `RootOrder` (`Value`, `RootsOf`, `IndexOf`, `Insert`) | Engine (Crucible.Scenes) | Top-level entities' order |
| Added while building: `Label.ShownText`; `TrimmedText`, `NameGrip`, `EditorSettings.DefaultInspectorNameWidth` (internal or editor-only) | UI library, editor | The text as drawn; the shared cutter; the grip |
| docs/learning/text-that-doesnt-fit.md | Learning note | Clipping, wrapping, trimming |

## Component icons (2026-11-25, ADR 0131)

Names proposed before building, added while building, and added after the
owner's try, settled as drafted after the owner tried it by hand
(2026-11-25):

| Name | What it names | What it is |
|---|---|---|
| ADR 0131 "Component icons" | Decision record | The editor's look, step 3 |
| `ComponentIconAttribute` (`[ComponentIcon("…")]`, `Name`) | Engine (Crucible.Scenes) | A component's Lucide icon |
| `CRUCIBLE_HINT_ICON("…")` | C++ hint | The same, on an exposed struct |
| `TreeRow.Icon`, `TreeRow.Mark` (classes `tree-icon`, `tree-mark`) | UI library | A row's icon and mark |
| `Shell.IconOf`, `EditorIcons.OfComponent` | Editor | A row's icon; a type's icon |
| editor.json `"CollapsedCategories"` | Editor settings | Add Component's folded groups |
| Tokens `icon`, `icon-selected`; classes `entity-icon`, `picker-category`, `picker-rule` | Editor.crstyle | Icons' colors; the picker's headings |
| Category paths `"Physics/2D"`, `"2D/Lights"` | Engine components | Groups inside groups |
| The engine's icons (Camera `video`, MeshInstance `box`, … as in ADR 0131's table) | Engine components | Their Lucide names |
| Added while building: `Shell.PrefabIcon` ("package"), `ComponentPicker.Fold`, `ComponentPicker.ShownGroups`, `PickerRow` (private) | Editor | The prefab icon; folding; the check's view |
| Added after the owner's try: token `override` | Editor.crstyle | Prefab overrides' color and edge bar |
| docs/learning/component-icons.md | Learning note | Icons and groups |

## Asset thumbnails (2026-11-25, ADR 0132)

Names proposed before building, dropped while building, and added while
building, settled as drafted after the owner tried it by hand (2026-11-25):

| Name | What it names | What it is |
|---|---|---|
| ADR 0132 "Asset thumbnails" | Decision record | The editor's look, step 4 |
| `MaterialOverride` (`material`; C# `Material`) | Engine component (C++ and C#), "Rendering", icon `paintbrush` | The entity's mesh drawn with this material in every slot |
| `Thumbnails` (internal; `Acquire`, `Release`, `Update`, `Clear`, `Size`, `Sphere`, `EditorAssetsFolder`, `Renders`) and `Thumbnail` | Editor | The queue, the hidden preview, rendering, and the cache; one asset's thumbnail |
| `Cache/Thumbnails/<key>.crtex`, 256px | Project cache | One file per thumbnail (drafted `.png`: see ADR 0132) |
| `EditorAssets/Sphere.gltf` beside the editor, root `Editor:` (`Project.EditorRoot`, `Project.EditorAssetsFolder`) | Editor assets | The mesh materials are shown on (drafted `Sphere.glb`) |
| `AssetsPanel.TileSize`, `MinTileSize`, `MaxTileSize`; editor.json `"AssetTileSize"` (48–160, 64 by default) | Editor | The slider's size |
| Kinds `Sound`, `StateMachine`, `Chain`, `Tilemap`, `Tileset` added to `AssetTile.Kind` | Editor | They showed as File |
| Kind icons (`AssetTile.IconOf`): `folder`, `box` (Model), `package` (Prefab), `image`, `clapperboard` (Scene), `circle-dot` (Material), `code-xml` (Shader), `type` (Font), `palette` (Style), `audio-lines` (Sound), `workflow` (StateMachine), `spline` (Chain), `grid-3x3` (Tilemap), `layout-grid` (Tileset), `file` | Editor | Lucide glyphs |
| Classes `asset-icon`, `asset-badge`, `asset-badge-icon`, `tile-size`; token `badge` | Editor.crstyle | The kind's icon, the corner badge, the slider |
| `ThumbnailChecks` (CTest `launcher.jit.thumbnails`) | Editor check | Rendering, caching, changes, the slider; thumbnails.png and thumbnails-sheet.png |
| docs/learning/asset-thumbnails.md | Learning note | Offscreen rendering, difference matting, caching |
| Dropped while building: `RenderAssets.IsLoading` | — | `Assets.Api.StartLoads` already answers it |
| Added while building: `PreviewView.Capture`, `ContentBounds`, an unlisted constructor (internal); `DrawBatch::materialOverride`, `DrawStats::batches` (internal); `AssetTile.Thumbnail`, `ShowsImage`, `ShowsBadge`, `PictureSize` (internal); `scripts/make-sphere.py` | Editor, renderer | Capturing a preview; overrides in batches; the check's view; the sphere's source |

## Tuning the editor's colors (2026-11-25, ADR 0133)

Names proposed before building and added while building, after each of the owner's looks; settled as drafted when the owner closed the look pass (2026-11-26):

| Name | What it names | What it is |
|---|---|---|
| ADR 0133 "Tuning the editor's colors" | Decision record | The editor's look, step 5 |
| `UIElement.BorderWidth` as a `Thickness` (.crstyle: a number or `[left, top, right, bottom]`) | UI library | A border's width, per side |
| `Thickness.IsUniform`; `Thickness` from a number (implicit) | UI library | Every side the same; one number for every side |
| Tokens `header`, `selection-edge` | Editor.crstyle | Component headers' band; the selection's edge |
| Classes `component-header` (styled now), `component-fields` | Editor.crstyle | A component's header band; its fields, inset |
| docs/learning/dark-palettes.md | Learning note | Surface steps, accents, inputs, borders per side |
| Added after the owner's try: `UIElement.GradientFrom`, `GradientTo`, `GradientDirection` (enum `GradientDirection`: `Down`, `Right`) | UI library | A gradient over the background |
| Added after the owner's second look: `UIElement.GradientLength` (0 to 1, 1 by default) | UI library | How far along the element the gradient reaches its end color |
| Added after the owner's third look: `setWindowTitle` (C# `Platform.Api.SetWindowTitle`) | Platform | The system's title for a window |
| Added after the owner's third look: `EditorPanel.HasUnsavedChanges`, `EditorPanel.TitleToolTip`, `EditorPanel.TitleDetail` (classes `tab-detail`, `tab-separator`); the Hierarchy's detail its scene's file name | Editor API | A dot on a panel's tab; its tab's tooltip |
| Added after the owner's third look: `StatusBar.Project`; classes `tab-unsaved`, `status-project`; token `unsaved` | Editor, Editor.crstyle | The project's name in the status bar; the dot |
| The rest of the pass: `UIElement.ShadowColor`, `ShadowBlur`, `ShadowOffset`; token `shadow` | UI library, Editor.crstyle | A soft shadow under an element; popups' |
| The rest of the pass: a toggle's mark draws a check in its `Foreground`; class `quiet` | UI library, Editor.crstyle | Checkboxes with a check; fill-less icon toggles |
| The rest of the pass: classes `empty-state`, `empty-icon`, `empty-hint`; folder-tree icons `folder`, `puzzle`; `TabStrip` (internal) | Editor | The Inspector's empty state; the folder tree; tabs that give way |
| Closing the pass: the Hierarchy's empty states (`empty-state` classes; `HierarchyPanel.EmptyTitle`, internal); class `selected` on a button (the Sprite Sheet Editor's chosen clip) | Editor | "No project open", "This scene is empty"; a chosen item as a selected row |
| The Log: `TextField.IsReadOnly`; `LogPanel.Lines`, `LogRow` (internal); classes `log-icon`, `log-text`; icons `info`, `triangle-alert`, `circle-x`; menu items Copy Line, Copy All | UI library, editor | Selectable, copyable Log rows |
| Added after the owner's third look: `TextInk` (`left`, `top`, `right`, `bottom`) and `textInk` (internal) | Text | The box a layout's glyph outlines cover, for centering icons |
| Added after the owner's try: tokens `title-glow`, `tab-glow`, `playing`; class `playing` (`EditorWindow.ShowsPlaying`, internal) | Editor.crstyle, editor | The title bar's and active tabs' glow; play mode in the accent |

## Rolling forward (2026-11-26, ADR 0134)

Names proposed before building (marked `*` until settled):

| Name | What it names | What it is |
|---|---|---|
| ADR 0134 "Rolling forward" * | Decision record | The owner's additions, item 1 |
| `CrucibleAotPackVersion` * | MSBuild property (Directory.Build.props) | The AOT compiler's and trimmer's version |
| `CruciblePinAotPacks` * | MSBuild target (Directory.Build.targets) | Applies it before the SDK resolves its packs |
| `DOTNET_SDK_VERSION` * | CI environment variable | The exact SDK CI builds with |
| docs/learning/sdk-roll-forward.md * | Learning note | SDKs, runtimes, and rolling forward |

## Maps on their own (2026-11-26, ADR 0135)

Names proposed before building, settled as drafted after the owner tried it by hand (2026-11-26):

| Name | What it names | What it is |
|---|---|---|
| ADR 0135 "Maps on their own" | Decision record | The owner's additions, item 2 |
| `SceneView.World` | Editor API | The world a view shows; null for the scene's |
| `MapMode.OpenOnItsOwn`, `IsOnItsOwn`, `MapWorld`, `LoadOwn`, `CloseOwn`, `SyncOwnLayers` (internal) | Tilemaps plugin | A map edited in a world of its own |
| "the map editor" | Wording | In place of "map mode" in hints and messages |
| docs/learning/editing-outside-the-scene.md | Learning note | Editing data apart from the scene that shows it |

## The Hierarchy's menu (2026-11-26, ADR 0136)

Names proposed before building, settled as drafted after the owner tried it by hand (2026-11-26):

| Name | What it names | What it is |
|---|---|---|
| ADR 0136 "The Hierarchy's menu" | Decision record | The owner's additions, item 3 |
| `Edit.Cut`, `Edit.Copy`, `Edit.Paste`, `Edit.PasteAsChild` (Ctrl+X, C, V, Shift+V) | Commands | Entities through the system clipboard |
| `Hierarchy.MoveToTopLevel`, `View.Frame`, `Hierarchy.AddComponent`, `Hierarchy.ShowPrefab`, `Hierarchy.ExpandAll`, `Hierarchy.CollapseAll` | Commands | A row's and empty space's actions |
| The Create submenu (Empty; 3D › Camera, Directional Light, Point Light, Spot Light, Sky; 2D › Sprite, Pixel Camera, Lights ›) | Menus | Hierarchy, viewport, Edit |
| `crucible-entities/1` | Clipboard header | Marks entities' scene text |
| `Shell.EntityMenu`, `EmptyMenu`, `CreateMenu`, `Create<T>`, `Copy`, `Cut`, `Paste`, `CanPaste`, `MoveToTopLevel` (internal) | Editor | Where the menus and the clipboard live |
| docs/learning/context-menus.md | Learning note | Context menus |

## Native plugins (2026-11-30, ADR 0137)

Names proposed before building, settled as drafted by the owner (2026-11-30):

| Name | What it names | What it is |
|---|---|---|
| ADR 0137 "Native plugins" | Decision record | The owner's additions, item 4, step A |
| `Plugins/<Name>/Native`, `<Name>.Native` (.so, .dll) | Layout, library | A plugin's C++ and its module |
| `Cache/Build/NativePlugins/<Name>` | Project cache | Where it's built |
| `crucibleModuleStart_<Library>`, `crucibleModuleStop_<Library>` | Linked entry points | Renamed at compile time, dots as underscores |
| `Data/Modules.txt` (`Packager.ModuleListFile`) | JIT package | The modules in load order |
| `NativeModule`, `NativeBuilder.ModulesOf`, `PluginModule`, `GameModule`; `Plugin.NativeFolder`, `Plugin.HasNative` | Editor, assets | A module described; a project's in order |
| `samples.native-plugin-package`, `-aot` | CTests | Packages with a plugin's module |
| docs/learning/native-plugins.md | Learning note | Native plugins |

## Extension points and Tilemaps' runtime (2026-11-30, ADR 0138)

Names proposed before building, settled as drafted by the owner (2026-11-30):

| Name | What it names | What it is |
|---|---|---|
| ADR 0138 "Extension points and Tilemaps' runtime" | Decision record | The owner's additions, item 4, step B |
| `crucible/SpriteRuns.h`; `render2d::SpriteInstance`, `SpriteRun`, `SpriteGather`, `addSpriteRun` | Core header, types, function | What a plugin adds to the 2D drawing |
| `render2d::SpriteRunSource` (`gather`, `release`, `user`), `addSpriteRunSource`, `removeSpriteRunSource` | Callbacks, functions | A plugin's runs each frame |
| `render2d::spriteTexture`, `SpriteTexture`; `render2d::isLit` | Function, type | A texture as sprites draw it; the unlit rule |
| `ShapeKind2D::Outlines` (was `Tilemap`) | Enum value | A collider's loops from a plugin |
| `physics2d::OutlineSource` (`component`, `resolve`, `read`), `addOutlineSource`, `removeOutlineSource` | Callbacks, functions | Where an Outlines collider's loops come from |
| `CRUCIBLE_HINT_FORMERLY` (removed by ADR 0164) | Bindgen hint | An enumerator's earlier name, read as it |
| `[FormerlyNamed]` on component types and enum values | Attribute use | Old saved names still read |
| `Importer.IsText`, `Importer.Icon` | Properties | A text asset with its ID inside; its Assets icon |
| `editor.Assets.AddPreview`, `AssetPreview` | Extension API, type | An extension's kind in the preview and thumbnails |
| `editor.Assets.Reimported` | Event | An asset imported again, for extensions to reload |
| `plugins/Tilemaps/Native`, `Tilemaps.Native`, `Tilemaps.Native.Static` | Layout, libraries | The plugin's C++, shared and static |
| `crucible::tilemaps`, `Crucible.Tilemaps`; `Tilemaps.dll` (`plugins/Tilemaps/Runtime`) | Namespaces, assembly | The plugin's runtime |
| `Crucible.Tilemaps.Tilemap`, `TilemapLayers`, `tilemaps::reloadTilemap` | Components, function | Moved from Render2D |
| `Crucible.Tilemaps.Editor.TilemapImporter`, `TilesetImporter` | Importers | Moved from Crucible.Assets |
| `OfficialModules` (`OfficialModule`: `Plugin`, `Shared`, `Static`), `NativeBuilder.OfficialModule`, `NativeModule.Prebuilt`, `PrebuiltStatic` | Toolkit, editor | Official modules as the engine built them |
| `Tilemaps.Tests` | Test project | The plugin's importers and components |
| docs/learning/extension-points.md | Learning note | Extension points |

## Editor tools as official plugins (2026-11-30, ADR 0139)

Names proposed before building, settled as drafted by the owner (2026-11-30):

| Name | What it names | What it is |
|---|---|---|
| ADR 0139 "Editor tools as official plugins" | Decision record | The owner's additions, item 4, step C |
| `plugins/SpriteSheets`, `SpriteSheets.Editor.dll`, `Crucible.SpriteSheets.Editor` | Official plugin | The Sprite Sheet Editor |
| `plugins/Chains`, `Chains.Editor.dll`, `Crucible.Chains.Editor` | Official plugin | Edit Points, its handles, the Inspector button, Create > Chain (folded into Physics2D, ADR 0159) |
| `plugins/Lights2D`, `Lights2D.Editor.dll`, `Crucible.Lights2D.Editor` | Official plugin | The 2D lights' range and cone gizmos |
| `<Name>.Editor.Checks.dll`; `Lights2DChecks`, `launcher.jit.lights-2d-gizmos` | Checks, CTest | Each plugin's checks |
| `editor.Scene.AddGizmo<T>` | Extension API | `draw(Entity, ToolView, ToolCanvas)` while the selected entity has `T` |
| `editor.Assets.SettingsApplied` (`Action<AssetEntry, JsonObject?>`) | Event | Import settings applied by the person, with the ones before |
| "Open in &lt;title&gt;" (`ImportSettingsSection.OpenButtons`) | Inspector | Each editor opening the selected asset |
| `ToolView.SelectAt` | Tool API | Select what's under a point, as Move's click does |
| `ViewportTool.Delete` | Tool API | Edit > Delete offered to the active tool first |
| `IconButton` (now public) | UI | A small Lucide icon button |
| docs/learning/editor-tools-as-plugins.md | Learning note | Editor tools as plugins |

## Icons (2026-11-30, ADR 0140)

Names proposed before building, settled as drafted by the owner (2026-11-30):

| Name | What it names | What it is |
|---|---|---|
| ADR 0140 "Icons" | Decision record | The owner's additions, item 5 |
| `CrucibleIcon.png` | Source | The owner's art (its checkerboard keyed out) |
| `src/native/launcher/icons/Crucible.ico`, `Crucible.png`, `CrucibleIcons.rc` | Icon files | The editor's ICO (16 to 256 px), its 256 px PNG, the Windows resource script |
| `scripts/make_icons.py` | Script | Makes the ICO and PNG from the art, by hand |
| `crucible.desktop` | Linux | The editor's desktop entry; written by the install as `CrucibleEditor.desktop` since ADR 0166 |
| `BuildSettings.Icon` | Project file | The game's icon, an image; none means Crucible's |
| `Data/Icon.png` (`Packager.IconFile`), `<Game>.desktop`, `<Game>.png` | Package | The windows' icon; Linux's desktop entry and its icon |
| `setWindowIcon(window, pixels, width, height)` | Core (`Platform.h`) | A window's icon from RGBA8 pixels |
| `Packager.SetExecutableIcon`, `Packager.DesktopEntry`, `IconFiles` | Editor | Writing a game's icon into its executable; its desktop entry; its icon files |
| `IconTests` | Tests | The icon files and the executable's icon |
| docs/learning/icons.md | Learning note | Icons |

## Input actions (2026-11-30, ADR 0141)

Names proposed before building, settled as drafted by the owner (2026-11-30),
the handles as built (`InputAction`, `InputActionSet`):

| Name | What it names | What it is |
|---|---|---|
| ADR 0141 "Input actions" | Decision record | The review's findings, order 1: the input layer |
| `.crinput` → `.crinp`, `InputImporter` (kind INPT) | Asset, importer | Action sets, actions, default bindings |
| `ProjectFile.Input`, `Project.Input`, `RuntimeSettings.Input` | Project setting | The game's input asset |
| `crucible/Input.h`, `crucible::input`, C# `Crucible.Input` | Header, namespaces | The layer |
| `InputActionSet`, `InputAction` (were drafted `ActionSet`, `Action`); `actionSet`, `action`, `actionName`, `actionKind`, `actionCount` | Handles, lookups | By name, once |
| `enableActionSet`, `disableActionSet`, `isActionSetEnabled` | Functions | Gameplay vs Menu |
| `ActionKind` (`Digital`, `Axis`, `Vector`) | Enum | What an action gives |
| `isHeld`, `wasPressed`, `wasReleased`, `actionValue`, `actionVector` | Reads | Edges per tick in fixed ticks, per frame otherwise |
| `Binding`, `BindingSource` (`None`, `Key`, `MouseButton`, `MouseMotion`, `MouseWheel`, `GamepadButton`, `GamepadAxis`, `GamepadStick`), `CompositePart` (`None`, `Up`, `Down`, `Left`, `Right`) | Types | What an action is bound to |
| `deadZone`, `outerZone`, `threshold`, `invert`, `scale`, `part`, `modifiers` | Binding fields | The processing |
| `binding`, `bindingCount`, `setBinding`, `resetBindings`, `bindingsVersion` | Functions | Bindings, and saving them |
| `listenForBinding`, `cancelListening`, `isListening` | Functions | Rebinding |
| `Input.json`; `InputBindings` (`ToJson`, `FromJson`, `Save`, `Load`), `InputActionsSystem.PlayerBindingsPath` | File, C# | A player's bindings |
| `DeviceKind` (`KeyboardMouse`, `Gamepad`), `GamepadFamily` (`Generic`, `Xbox`, `PlayStation`, `Nintendo`), `lastDevice`, `lastGamepadFamily`, `bindingName` | Types, functions | For button prompts |
| `markEventHandled`; `UIRoot.ProcessInput(events, text, handled)` | Function, parameter | What the UI used doesn't reach actions |
| `updateActions`, `beginFixedTick`, `endFixedTick` (internal); `InputActionsSystem` | Loop | Updating and fixed ticks |
| `InputFileInfo`, `InputSetRecord`, `InputActionRecord`, `inputFileVersion` | File records | The INPT file |
| `Crossing.crinput` (its `Move`) | Sample | The Crossing hero's |
| `InputActionTests`, `InputImporterTests` | Tests | Native and C# |
| docs/learning/input-actions.md | Learning note | Input actions |

## Title bar icon and Play's input (2026-11-30, with ADR 0140 and 0141)

Recorded as built; the owner kept them as they are:

| Name | What it names | What it is |
|---|---|---|
| `TitleBar.Icon` | UI property | The application's icon, at the title bar's very left |
| `UIRoot.TakesGamepad` | UI property | Off: gamepad events are left to the game |
| `GameInputGate` | Editor system | The editor's input actions see only what the game gets |

## Save games (2026-12-01, ADR 0142)

Names proposed before building, settled as drafted by the owner (2026-12-01):

| Name | What it names | What it is |
|---|---|---|
| ADR 0142 "Save games" | Decision record | The review's findings, order 1: save games |
| `Crucible.Saves` | Namespace | Save games |
| `Saved` | Tag component | An entity a save keeps |
| `SceneOrigin` (`Scene`) | Component | The scene a top-level entity came from, set by `Scene.Load` |
| `SaveGames.Save(slot, summary)`, `SaveGames.Load(slot)` | Functions | Save in the background; load the save's scenes, then its state |
| `SaveGames.List`, `Exists`, `Delete`, `PathOf`, `Folder`, `IsLoading`, `Unpack`, `FormatVersion`, `Extension` | Members | For a load menu, and the editor |
| `SaveTask` (`Slot`, `IsDone`, `Succeeded`, `Error`) | Type | A save or load under way |
| `SaveInfo` (`Slot`, `Header`), `SaveHeader` (`FormatVersion`, `Encoding`, `SaveVersion`, `SavedAt`, `PlaySeconds`, `Summary`) | Types | What a save says about itself |
| `SaveEncoding` (`JsonZstd`) | Enum | The format field |
| `SaveGames.PlaySeconds` | Property | Play time, saved and restored |
| `SaveMigration` (`Version`, `Migrate(JsonObject save, int fromVersion)`), `SaveGames.Migration` | Abstract class, property | A game's save version and whole-save migration |
| `SaveGamesSystem` | System | Save games in BeginFrame |
| `Saves/<slot>.crsave`, `.crsave.bak`, `.crsave.tmp`; SAVE (HEAD, DATA) | Files | The save, its last version, one being written; its sections |
| The player's data folder's `<Game>/Saves`; the project's `Cache/Saves` | Folders | Players' saves apart from development ones |
| Tools > Unpack Save… (`Tools.UnpackSave`) | Editor menu | A save as readable JSON beside it |
| `SaveGameTests` | Tests | Save games |
| docs/learning/save-games.md | Learning note | Save games |

## Layered archives (2026-12-01, ADR 0143)

Names proposed before building, settled as drafted by the owner
(2026-12-01), with those added while building (marked as such).

| Name | What it names | What it is |
|---|---|---|
| ADR 0143 "Layered archives: patches and DLC" | Decision record | The review's findings, order 1: layered archives |
| `packFileVersion` 3; `PackHeader::role`, `gameVersion[3]`, `buildId[16]`, `baseBuildId[16]` | Format | The 96-byte header |
| `PackRole` (`Game`, `Patch`, `Dlc`) | C++ enum | What an archive is to its game |
| `mountArchive`, `unmountArchive` | C++ functions | Layers over the asset source |
| `ArchiveReader::role`, `buildId`, `baseBuildId`, `gameVersion` | C++ members | The header's fields |
| `mountOpenedArchive`, `unmountOpenedArchive`, `archiveRole`, `archiveBuildId`, `archiveBaseBuildId`, `archiveGameVersion` (added while building) | Internal C++ functions | For C#'s `Archive` |
| `ArchiveRole` (`Game`, `Patch`, `Dlc`) | C# enum | As `PackRole` |
| `Archive.Mount`, `Unmount`, `Role`, `BuildId`, `BaseBuildId`, `GameVersion` | C# members | An archive's layer and header |
| `GameArchives` (`Mounted`, `GameVersion`, `AvailableDlc`, `MountDlc`, `UnmountDlc`, `IsMounted`, `SceneAssets`, `PatchFile`, `DlcFolder`) | Static class | A packaged game's archives (`UnmountDlc`, `IsMounted`, `SceneAssets`, and the constants added while building) |
| `MountResult` (`Succeeded`, `Error`) | Record | What mounting a DLC came to |
| `Data/Patch.crpak`, `Data/DLC/<Name>.crpak` | Files | An update's patch; a DLC |
| `Releases/<Version>/Game.crpak`, `Releases/<Version>/Release.crrelease` | Files | A release kept as it shipped, and its record |
| `ReleaseRecord` (`Version`, `BuildId`, `Hashes`, `Of`, `Read`, `Write`, `Mark`, `Hash`, `ParseVersion`, `FileName`) | Class | A release's record (all but `Read` and `Write` added while building) |
| `Project.ReleasesFolder` (added while building) | Property | The project's `Releases/` |
| `BuildSettings.Version`, `PatchFrom`, `Dlc` | Fields | The game's version, the release an update patches, its DLC |
| `DlcBuild` (`Name`, `Scenes`, `Include`) | Class | A DLC's settings |
| `CookResult.Patched`, `CookResult.Dlc` (added while building) | Properties | An update's patch size; each DLC cooked |
| `ArchiveWriter.Role`, `GameVersion`, `BuildId`, `BaseBuildId`, `Contains`, `Stored`, `Ids`, `Remove`, `ReadHeader` (added while building) | Members | Writing and reading the header; a patch keeping what changed |
| Build > Mark as Release (`Build.MarkRelease`) | Editor menu | A full build kept as a release |
| Build Settings' Release card (Version, Patch From, Mark as Release) and DLC card (Name, Add DLC, Remove DLC) | Editor UI | Updates and DLC |
| `ArchiveLayerTests`, `LayeredArchiveTests`, `GameArchivesTests`, `ReleaseChecks` (`check-releases`), CTest `launcher.jit.releases` | Tests | Layered archives |
| docs/learning/layered-archives.md | Learning note | Layered archives |

## Mods (2026-12-01, ADR 0144)

Names proposed before building and approved to build as drafted
(2026-12-01); settled by the owner (2026-12-01). Those added while building
are marked as such.

| Name | What it names | What it is |
|---|---|---|
| ADR 0144 "Mods" | Decision record | The review's findings, order 1: mods |
| `BuildSettings.AllowMods`, `RuntimeSettings.AllowMods`; "Take players' mods" | Field, setting, toggle | Opt-in |
| `PackRole::Mod`, `ArchiveRole.Mod` | Enum values | A mod's archive |
| `Mods/<Name>/`: `<Name>.crmod`, `<Name>.crpak`, `<Name>.dll` | Files | A mod |
| `Mods.json` | File | The player's list and order |
| `Crucible.Mods`; `ModLoader` (`Folder`, `Installed`, `Loaded`, `SetEnabled`, `Move`, `Save`, `ListFile`, `ManifestExtension`) | Namespace, static class | Players' mods (the constants added while building) |
| `ModInfo` (`Name`, `Folder`, `Manifest`, `Version`, `GameVersion`, `Enabled`, `IsLoaded`, `Problem`) | Class | One mod found (`Manifest` added while building) |
| `ModManifest` (`Name`, `Version`, `Game`, `GameVersion`, `Crucible`, `Requires`, `After`, `HasCode`); `ModList`, `ModListEntry` (`Name`, `Enabled`) (added while building) | Types | The manifest's and the list's contents |
| `Scene.Loaded` | Event | After each scene load |
| `PlayerData.Folder` | Property | The player data folder |
| `ProjectStartup.OpenArchives`, `Archive.AssetIds`, `ArchiveReader::assetAt`, `archiveAssetAt` (added while building) | Members | Archives before code; an archive's assets, for conflicts |
| `ModLoaderTests` | Tests | Loading mods |
| Build > Build Mod Kit (`Build.ModKit`, `Shell.BuildModKit`); `Build/ModKit/`: `ModKit.json`, `Assemblies/<Name>/`, `Game.crpak`, `Catalog.json` | Command, folder, files | A game's mod kit (the `Assemblies/<Name>/` layout added while building) |
| `ModKit` (`FileName`, `CatalogFileName`, `AssembliesFolderName`, `Folder`, `File`, `AssembliesFolder`, `ArchivePath`, `CatalogPath`, `Read`, `ReadCatalog`, `Extract`, `ExtractedPath`, `CatalogPathOf`); `ModKitFile` (`Game`, `GameVersion`, `Crucible`, `TakesCode`, `Official`); `ModCatalog`, `ModCatalogEntry` (`Id`, `Path`, `Kind`, `Parent`, `Name`, `References`) (added while building) | Classes | A kit, its file, and its catalog |
| `ProjectFile.ModKit`; `Project.ModKit`, `IsMod`, `GameRoot` (`Game:`), `GameAssetsFolder` (`Cache/Game`), `CreateMod` | Field, members | A mod project (all but `ProjectFile.ModKit` and `Game:` added while building) |
| File > New Mod Project… (`File.NewModProject`, `Shell.NewModProject`) | Command | Making a mod project |
| `Plugin.IsGames`, `AssetEntry.IsGames` (added while building) | Properties | The game's code and assets in a mod project |
| "Replace in Mod", "Replace in Mod…"; `Shell.ReplaceInMod`, `AssetDatabase.ReplaceGameAsset`, `SourceExtensionsOf` (added while building) | Menu items, members | A mod's own copy of a game's asset |
| Build > Build Mod (`Build.Mod`, `Shell.BuildMod`); `Build/Mod/<Name>/` | Command, folder | Building a mod |
| `Cooker.CookModKit`, `Cooker.CookMod`; `GameBuilder.BuildMod`, `ModProjectFile`, `HasOwnCode`; `Shell.RunPackageOf` (added while building) | Methods, properties | Cooking and building them; running another game's package |
| `ModKitTests`; `ModChecks`, `check-mods`, `launcher.jit.mods` (added while building) | Tests | Making and playing a mod |

## Store integration (2026-12-01, ADR 0145)

Names proposed before building and approved to build as drafted
(2026-12-01); settled by the owner (2026-12-01). Those added while building
are marked as such.

| Name | What it names | What it is |
|---|---|---|
| ADR 0145 "Store integration"; `docs/learning/stores.md` | Decision record, learning note | Stores |
| `Crucible.Store`; `Store` (`Current`, `Name`, `IsAvailable`, `Install`) | Namespace, static class | The store the game runs under; a quiet one without |
| `StoreBackend` | Abstract class | What a store implements |
| `Achievements` (`Unlock`, `IsUnlocked`, `ShowProgress`, `Clear`) | Static class | Achievements |
| `Stats` (`GetInt`, `SetInt`, `GetFloat`, `SetFloat`, `Save`) | Static class | Stats |
| `Presence` (`Set`, `Clear`) | Static class | Rich presence |
| `Overlay` (`IsOpen`, `Changed`) | Static class | The store's overlay |
| `TextInput` (`IsAvailable`, `ShowKeyboard`) | Static class | The on-screen keyboard |
| `InputGlyphs.For` | Static method | A prompt's picture |
| `crucible::input::setExternalAction`; `actionSetCount`, `actionSetName` (added while building) | Functions | Another source of actions; the sets by name |
| `plugins/Steam`, `Steam.dll`; `SteamStore`; `SteamSystem`, `PngTexture` (added while building) | Official plugin, classes | Steam as the store |
| `SteamApi` | Internal class | The flat C API's functions |
| `SteamInputSource` | Internal class | Steam Input driving the actions |
| `SteamInputActions`; `game_actions_<AppId>.vdf` in `SteamInput/` | Class, file | Steam Input's in-game actions file (the class in the editor, not the plugin, as built) |
| `BuildSettings.SteamAppId`, `RuntimeSettings.SteamAppId`; Build Settings' "Steam" card | Fields, card | The game's app ID |
| `EditorSettings.SteamworksSdk`; "Steamworks SDK" in the Steam card (as built: the editor has no settings window) | Setting | This machine's SDK |
| `Packager.SteamworksSdk`, `SteamLibrary`, `SteamLibraryProblem`, `SteamInputActionsFile`; `Shell.ChooseSteamworksSdk`, `SetSteamworksSdk` (added while building) | Members | Build's Steam step; the SDK set |
| `steam_appid.txt` | File | In Development packages |
| `StoreTests`, `Steam.Tests`, `CRUCIBLE_STEAMWORKS_SDK`; `StoreChecks`, `check-store`, `launcher.jit.store` (all but `StoreTests` added while building) | Tests | Stores without Steam |

## Packages for both platforms (2026-12-01, ADR 0146)

Names proposed before building and approved to build as drafted
(2026-12-01); settled by the owner (2026-12-02). Those added while building
are marked as such.

| Name | What it names | What it is |
|---|---|---|
| ADR 0146 "Packages for both platforms"; `docs/learning/remote-builds.md` | Decision record, learning note | Remote builds |
| `PackagePlatform` (`Linux`, `Windows`) | Enum | A package's platform |
| `BuildSettings.Platforms`; Build Settings' "Platforms" row | Field, row | Which packages Build makes |
| `Project.PackageFolderFor`, `ThisPlatform`, `PackagePlatforms` (added while building) | Members | Each platform's package folder |
| `EditorSettings.RemoteMachine`; `RemoteMachine` (`Host`, `Editor`, `Folder`, `DefaultFolder`); hosts `wsl` and `local` | Setting, class | The other machine (`DefaultFolder` and `local` added while building) |
| Build Settings' "Other Machine" section, under the Platforms row: Host, Crucible There, Check Connection | Section | Where it's set, and checked (a card of its own as drafted; moved under Platforms after trying it) |
| `RemoteBuild` (`Identify`, `Package`, `Files`, `Apply`, `SyncFile`, `SyncFolder`) | Class | Sending, building there, fetching (its members added while building) |
| `Sync.json`, `.crucible-sync/` | Files | What was sent; a send's list and deletions (the folder added while building) |
| `CrucibleVersion.Build`; `cmake/CrucibleBuildId.cmake`, `crucible_build_id` | Constant, script, target | This build's identity: a hash of the engine's sources, as built (the draft was the git commit) |
| `--no-gpu`; `LaunchOptions.noGpu`; `INoGpuEntry`, `NoGpuEntryAttribute`; `NoGpuBuild`; `identify=` (all but `--no-gpu` added while building) | Option, field, types, game argument | A GPU-less build |
| `Shell.BuildRemote`, `SetRemoteMachine`, `CheckRemoteMachine` (added while building) | Methods | Building there; the machine set and checked |
| `RemoteBuildTests`; `RemoteChecks`, `check-remote`, `other-host=`, `other-editor=`, `launcher.jit.remote` | Tests | Remote builds |

With macOS (ADR 0181), `EditorSettings.RemoteMachine` and the "Other
Machine" section became a machine for each platform (see "macOS" below).

## Adaptive sound timing (2026-12-02, ADR 0147)

Names proposed before building and approved to build as drafted
(2026-12-02); settled by the owner (2026-12-02). Those added while building
are marked as such.

| Name | What it names | What it is |
|---|---|---|
| ADR 0147 "Adaptive sound timing"; `docs/learning/sound-timing.md` | Decision record, learning note | Sound timing |
| `audio::now`; `AudioMixer.Now` | Constants | A one-shot's time for "the next block, no delay" |
| `setScheduleDelay`; `AudioMixer.ScheduleDelay` (its setter fixes it) | Function, property | A fixed delay, as an override |
| `useAdaptiveScheduleDelay`, `isScheduleDelayAdaptive`; `AudioMixer.AdaptiveScheduleDelay` | Functions, property | The adaptive delay on, or asked |
| `minScheduleDelay`, `maxScheduleDelay`, `scheduleDelayMargin`, `scheduleDelayFall` | Constants | Its limits |
| `MixerStats::scheduleDelay`, `scheduleDelayPeak` | Fields | The delay now; the largest it was raised to |
| "audio: sounds N ms after their events at the end (adaptive, at most M ms), K late" | Log line | What a run ended with |
| `adaptiveWindows`, `adaptiveWindowSeconds` (internal, added while building) | Constants | The measuring windows |
| `AudioMixer.DefaultScheduleDelay` (added while building) | Constant | As crucible/Audio.h's, for the samples' checks |

## Autosave and recovery (2026-12-02, ADR 0148)

Names proposed before building and approved to build as drafted
(2026-12-02); settled by the owner (2026-12-02). Those added while building
are marked as such.

| Name | What it names | What it is |
|---|---|---|
| ADR 0148 "Autosave and recovery"; `docs/learning/autosave.md` | Decision record, learning note | Autosave |
| `Cache/Recovery/<scene ID>.crscene`, `<scene ID>.crrecovery` | Files | A recovery copy (named by the scene's ID, as built; the draft had `<name>`) |
| `SceneRecovery` (`Folder`, `Write`, `Find`, `Discard`, `All`, `InfoExtension`); `RecoveryCopy` (`IsStale`) (`All`, `InfoExtension`, `RecoveryCopy` added while building) | Class, record | Writing, finding, removing copies |
| `SceneRecovery.SettleSeconds`, `MinimumInterval` | Constants | When it autosaves |
| "Restore unsaved changes to Level from 14:32?" (Restore, Discard, Not Now) | Dialog | Offering a copy |
| "Kept unsaved changes to Level for recovery" | Log line | An autosave |
| `UndoHistory.MarkUnsaved`; `Shell.WriteRecovery`, `OfferRecovery`, `RecoveryDialog`, `ConfirmDialog`, `RecoveryMinimumInterval` (added while building) | Members | Restored as unsaved; the checks' handles |
| `SceneRecoveryTests`; `RecoveryChecks`, `check-recovery`, `launcher.jit.recovery` | Tests | Autosave and recovery |


## Multi-select (2026-12-02, ADR 0149)

Names proposed before building and approved to build as drafted
(2026-12-02); settled by the owner (2026-12-02). Those added while building
are marked as such.

| Name | What it names | What it is |
|---|---|---|
| ADR 0149 "Multi-select"; `docs/learning/multi-select.md` | Decision record, learning note | Multi-select |
| `Selection.All`, `Count`, `Contains`, `Add`, `Remove`, `Toggle`, `Set`, `Clear` | Members | The whole selection, in the order picked; `Selected` stays the active one |
| Edit > Select All (`Edit.SelectAll`, Ctrl+A); Escape clears | Command | Selecting the top-level entities, or nothing |
| Box select (no public name) | Viewport | A drag from off the handles with Move, Rotate, or Scale |
| `PivotMode` (`Center`, `Active`), `Shell.Pivot`, `EditorSettings.Pivot`; the toolbar's "Pivot: Center / Active" | Enum, members, toggle | Where the handles act from |
| "—" | Inspector | A field whose values differ across the selection |
| `TreeView.MultiSelect`, `SelectedNodes`, `SetSelection` (added while building) | Members | A tree selecting several rows (the Hierarchy's) |
| `FieldEditor.IsMixed`; `NumberField.IsMixed`, `ComboBox.IsMixed` (internal) (added while building) | Members | A field, number, or drop-down showing "—" |
| `Shell.TopmostOf`, `BeginHandleDrag`, `EndHandleDrag`; `UndoStep.IsIndependentOf`; `UIRoot.Modifiers`, `IsPressing` (internal) (added while building) | Members | Commands on several; a drag of several; undo merging; the tree's clicks |
| `MultiSelectChecks`, `check-multi-select`, `launcher.jit.multi-select`; `SelectionTests` | Tests | Multi-select |

## Prefab editing (2026-12-02, ADR 0150)

Names proposed before building and approved to build as drafted
(2026-12-02). The scene's side settled by the owner as drafted, including
those added while building and after the first trial (2026-12-02); the
Prefab tab's settled as drafted, including those added while building
(2026-12-03).

| Name | What it names | What it is |
|---|---|---|
| ADR 0150 "Prefab editing"; `docs/learning/prefab-editing.md` | Decision record, learning note | Prefab editing |
| Create Prefab… (`Hierarchy.CreatePrefab`); the save dialog's "Crucible prefabs" | Command | An entity written as a `.crprefab` where the save dialog (the folder dialog for several) says, then an instance of it; also rows dragged into Assets |
| "Add to Assets/Models"; style class `drop-label` (added after the first trial) | Label | Over the Assets panel's tiles while a drop is there: where it goes |
| `Shell.PrefabFolder`, `CreatePrefabsAt` (internal) (added after the first trial) | Members | The folder the last prefab was made in this session; the dialog's answer |
| Unpack Prefab (`Hierarchy.UnpackPrefab`) | Command | An outermost instance made plain, one level |
| Apply to Prefab; Apply All; Apply All Overrides (`Hierarchy.ApplyOverrides`); "Apply to House" submenu items | Menu items, command | A field's, a component's, or a whole instance's changes written to its prefab; each level when nested |
| `PrefabInstance.Outer` | Field | The root of the instance holding a nested instance; null for the outermost |
| `"Removed": [ids]` | Scene file | The prefab's entities an instance removed |
| Restore Removed (n) (`Hierarchy.RestoreRemoved`) | Command | Bringing back what an instance removed |
| "Overridden in Village", "From House" | Tooltips | Where a field's value comes from |
| `TreeView.DragOut` (added while building) | Member | A row dragged out of a tree, on to other elements |
| `EntityDrag` (internal) (added while building) | Drag payload | Hierarchy rows being dragged |
| `PrefabEditingChecks`, `check-prefab-editing`, `launcher.jit.prefab-editing`; `PrefabRemovalTests` | Tests | Prefab editing |
| Open Prefab (`Hierarchy.OpenPrefab`), on an instance of a prefab file | Command | A prefab opened in its own tab |
| `PrefabWorkspace` (workspace ID `Prefab`), "Prefab: House.crprefab"; "Prefab Editor" ("Open in Prefab Editor"); `PrefabDocument` (internal) | Workspace, tab title, editor title, class | A prefab edited on its own |
| "Save changes to House.crprefab before closing?" (Save, Don't Save, Cancel); "Stop playing to change House.crprefab" | Dialog, status line | Closing with unsaved changes; the tab while playing |
| "House.crprefab needs one entity at the top: put the others under it"; "Open House to change what's in it"; "House is a model: what's in it can't be changed here" (added while building) | Status lines | Saving refused; a nested instance's entities in the tab |
| `Shell.OpenPrefabOf`, `SavePrefabDocument`, `IsPrefabFileInstance` (internal) (added while building) | Members | Opening an instance's prefab; writing the tab; whether an instance is a prefab file's |
| `PrefabTabChecks`, `check-prefab-tab`, `launcher.jit.prefab-tab` | Tests | The Prefab tab and editor documents |

## Renaming and deleting assets (2026-12-02, ADR 0071 amendment)

Names proposed before building and approved to build as drafted
(2026-12-02); settled by the owner as drafted, including those added
after the first try (2026-12-02).

| Name | What it names | What it is |
|---|---|---|
| ADR 0071 amendment "Renaming and deleting"; `docs/learning/asset-files.md` | Decision record, learning note | Renaming and deleting assets |
| Rename (F2), Delete (Delete) | Tile menu items, keys | A file or folder renamed in place, or deleted as an undo step |
| "Delete Old.png", "Rename Old.png to New.png" | Undo titles | The steps |
| "Deleted Textures/Old.png: Ctrl+Z brings it back"; "Deleted Textures/Old (12 files): Ctrl+Z brings it back" | Status lines | What a delete removed |
| "New.png exists already: pick another name"; "Keep the .png extension"; "A name can't be empty, start with '.', or contain / \ : * ? " < > \|" | Status lines | Refused renames |
| `AssetsPanel.BeginRename`, `AssetTile.IsRenaming` | Members | Starting a rename; whether a tile's name is being edited |
| `Shell.DeleteAssetFile`, `Shell.RenameAssetFile` (internal) | Members | Deleting and renaming under Assets |
| `AssetDelete`, `AssetMove` (private) | Undo steps | A delete and a rename |
| Create > Folder; "New Folder", "New Folder 2"; undo title "Create Folder" (added after the first try) | Menu item, default names | A folder made in place, its name open for typing |
| `Shell.CreateAssetFolder`, `AssetsPanel.NewFolder`, `AssetsPanel.ShowFolderMenu` (internal); `AssetFolderCreate` (private) (added after the first try) | Members, undo step | Making a folder; a folder row's or the empty space's menu |
| `AssetFileChecks`, `check-asset-files`, `launcher.jit.asset-files` | Tests | Renaming and deleting assets |

## Editor documents (2026-12-02, ADR 0151)

Names proposed before building and approved to build as drafted
(2026-12-02); settled by the owner as drafted, including those added
while building, marked as such (2026-12-03).

| Name | What it names | What it is |
|---|---|---|
| ADR 0151 "Editor documents"; `docs/learning/editor-documents.md` | Decision record, learning note | Editor documents |
| `EditorDocument` (`World`, `Selection`, `History`, `Title`, `IsDirty`, `IsReadOnly`, `Save()`) | Public class | Something the editor edits: a world, its selection, its undo history |
| `Workspace.Document` | Property | A workspace's own document |
| `editor.Document`, `editor.DocumentChanged` | Extension API | The document in front; another coming to the front |
| `Shell.Document`, `Shell.SceneDocument`, `ActivateDocument`, `SceneWorld`, `IsSceneDocument`, `SelectionChanged`, `DocumentOf`, `ShowsDocument` (internal; the last six added while building) | Members | The document in front and the scene's; bringing one forward; the scene's world whichever is in front |

## Reopening the last scene (2026-12-03, ADR 0152)

Names proposed before building and approved to build as drafted
(2026-12-03); settled by the owner as drafted, including the one added
while building (2026-12-03).

| Name | What it names | What it is |
|---|---|---|
| ADR 0152 "Reopening the last scene"; `docs/learning/reopening-the-last-scene.md` | Decision record, learning note | Reopening the last scene |
| `EditorSettings.LastScenes` (editor.json `"LastScenes"`: project file → scene path under Assets) | Setting | Each project's scene open last |
| `EditorSettings.LastSceneOf(project)`, `SetLastScene(project, scene)` | Members | Reading and recording it |
| `Shell.ReopenLastScene` (internal) (added while building) | Member | Opening it when the user opens the project |
| "Reopened Scenes/Village.crscene"; "Scenes/Old.crscene, open last time, is gone" | Log lines | Reopened, or gone since |
| `LastSceneChecks`, `check-last-scene`, `launcher.jit.last-scene`; `SettingsKeepEachProjectsLastScene` | Tests | Reopening the last scene |

## New Project and the Plugins window (2026-12-03, ADR 0153)

Names proposed before building and approved to build as drafted
(2026-12-03); settled by the owner as drafted, including those added
while building and the New Tileset import's (2026-12-03).

| Name | What it names | What it is |
|---|---|---|
| ADR 0153 "New Project and the Plugins window"; `docs/learning/choosing-plugins.md` | Decision record, learning note | New Project and the Plugins window |
| New Project… (`File.NewProject`); Plugins… (`File.Plugins`) | Commands | Making a project; changing its official plugins |
| `NewProjectDialog` (internal): "New Project", "Name", "Folder", "Browse…", "Official plugins", "Create", "Cancel"; the default name "MyGame"; "Made in <folder>", "Choose a folder for it" (added while building) | Dialog | New Project |
| `PluginsDialog` (internal): "Plugins", "Official plugins", "This project's plugins", "None", "OK", "Cancel" | Dialog | The Plugins window |
| `"Description"` in `.crplugin`; `PluginManifest.Description`, `Plugin.Description`; the official plugins' descriptions (added while building) | Manifest field, members, text | A plugin's one line |
| `Project.Create(folder, name, official)`; `Project.SetOfficial(names)` | Members | Making a project with a list; writing a new list |
| `Shell.NewProject`, `ChangeOfficialPlugins`; `ShowNewProject`, `ShowPlugins`, `NewProjectProblem`, `AvailableOfficialPlugins`, `ComponentsOf`, `FilesUsing`, `StripComponents`, `StripQuestion` (internal; the last eight added while building) | Members | Making and changing; what a plugin's components are and where they're used |
| "Turn off Tilemaps? Its components are removed from 2 files: … This can't be undone in the editor: keep a copy in version control." ("Turn Off and Remove", "Cancel") | Question | Before stripping |
| "Made the project MyGame in /path"; "Can't make the project: …"; "/path/MyGame is there already"; "Turned off Tilemaps: removed its components from 2 files" | Log lines | What happened |
| "Import…" (New Tileset, beside Image); "Images" (the file dialog's filter) | UI text | Importing a tileset's image (ADR 0112 amendment) |
| `editor.ChooseFile(kind, extensions, chosen)`; `editor.Assets.Import(files, folder, done)` | Editor API | Choosing an outside file; importing files into a folder |
| `TilesetDialog.ImportImage`; `OpenTilesetDialog`'s `folder` (added while building) | Members | The button's work; where Create > Tileset… was used |
| `Shell.ChooseFile`, `AnswerChooseFile`; `ImportFiles`'s and `DropImport`'s `done` (internal, added while building) | Members | The file dialog for the API; told what was imported |
| `NewProjectChecks`, `check-new-project`, `launcher.jit.new-project`; `AProjectIsMadeWithTheOfficialPluginsNamedAndChangesThem`, `AManifestsDescriptionIsRead`, `StrippingAPluginsComponentsLeavesTheRest` | Tests | New Project and the Plugins window |

## Keeping components nothing registers (2026-12-03, ADR 0154)

Names proposed before building and approved to build as drafted
(2026-12-03); settled by the owner as built, including those changed or
added while building (2026-12-08).

| Name | What it names | What it is |
|---|---|---|
| ADR 0154 "Keeping components nothing registers"; `docs/learning/unregistered-components.md` | Decision record, learning note | This step |
| `UnregisteredComponents` (internal, `Crucible.Scenes`): `Components` (saved name → JSON); `Of`, `Set` (changed while building: one dictionary, not `Components`, `Overrides`, `Removed`) | Component | What's kept on an entity |
| `Scene.KeepUnregistered` (internal; changed while building from a `keepUnregistered` parameter on `Scene.Load`) | Switch | The editor turns it on; games leave it off |
| `SceneLoad.SkippedComponents` (unchanged) | Member | Still lists them, kept or left out |
| A card titled with the component's saved name; "Not registered: kept as it is"; "Remove"; "Turn On Tilemaps" (Turn On *plugin*); `UnregisteredSection` (internal, added while building) | Inspector | The read-only card |
| `Shell.OfficialPluginDefining(component)`, `TurnOnOfficialPlugin(plugin)`; `InspectorPanel.Unregistered` (internal, added while building) | Members | Which plugin defines one; turning it on; the cards shown |
| "Opened Kept.crscene: 1 entities at the top; kept unregistered Game.Gone" | Log line | Replaces "; skipped …" in the editor |
| `UnregisteredChecks`, `check-unregistered`, `launcher.jit.unregistered`; `AComponentNothingRegistersIsKeptAndWrittenBack`, `AnInstancesUnregisteredOverridesAreKept`, `AGameLeavesThemOut` | Tests | Editor checks and unit tests |

## A physics benchmark (2026-12-08, ADR 0155)

Names proposed before building and approved to build as drafted
(2026-12-08); settled by the owner as drafted, including those added
while building (2026-12-09).

| Name | What it names | What it is |
|---|---|---|
| ADR 0155 "A physics benchmark"; `docs/learning/benchmarking-frames.md` | Decision record, learning note | This step |
| `samples/PhysicsBench`, `PhysicsBench.crproject`; `make_bench.py` | Sample, project, generator | The benchmark's project and what makes its assets |
| `Arena.gltf`, `Rock.gltf`; `Arena.crscene`; "Boulder" (its static rock, added while building) | Models, scene | The level, the rocks' hull, the scene |
| `Box`, `Ball`, `Pill`, `Rock`, `Chain`, `Runner` (`.crprefab`) | Prefabs | What's spawned |
| `BenchPrefabs` (added while building): `Box`, `Ball`, `Pill`, `Rock`, `Chain`, `Runner` | Component | The scene naming the prefabs |
| `BenchSpawner`, `BenchRunners`, `BenchQueries`, `BenchReport`; `BenchSettings`, `BenchRandom` (internal, added while building) | Systems, helpers | Spawning, characters, queries, timing; the sizes; the seeded sequence |
| `bodies`, `characters`, `queries`, `steps`, `warmup`, `seed`, `report` | Game arguments | The sizes and where the report goes |
| `physics-bench.json`: `Runtime`, `Bodies`, `Lost`, `Characters`, `Queries`, `Warmup`, `Steps`, `Workers`, `Checksum`, `Unit`, `Systems` (`Name`, `Median`, `P95`, `Max`) (`Lost` and `Unit` added while building) | Report | The times and the checksum |
| `tests/packaging/bench_game.cmake` (`ARGS`, `REPORTS`) | CMake script | Packages, runs, prints, compares |
| `samples.physics-bench-jit`, `-aot`, `-match`; `samples.physics-bench-warm` (added while building) | Tests | The benchmark in every suite |

## 3D physics as a plugin (2026-12-09, ADR 0156)

Names proposed before building and approved to build as drafted
(2026-12-09); settled by the owner as built, including those added or
changed while building (2026-12-10, after ADR 0157).

| Name | What it names | What it is |
|---|---|---|
| ADR 0156 "3D physics as a plugin"; `docs/learning/moving-into-a-plugin.md` | Decision record, learning note | This step |
| `plugins/Physics`, "Physics" ("3D physics on Box3D: bodies, colliders, joints, queries, hitboxes.") | Official plugin | Box3D, the components, queries, 3D hitboxes, the overlay, Generate Collision |
| `plugins/CharacterController`, "CharacterController" (Uses Physics; "A capsule character that walks, steps, and slides, on the Physics plugin's bodies.") | Official plugin | The controller, its root motion and upgrade |
| `Physics`, `Physics.Editor`, `CharacterController`, `CharacterController.Editor` (drafted as `Crucible.Physics` and the like; named as Tilemaps' are); `Physics.Native`, `CharacterController.Native` | Assemblies, modules | Where the kept type names now live |
| `animation::installRootMotion(RootMotionMove)`, `RootMotionMove` | Native hook | Who moves an entity by root motion |
| `ecs::addWorldReleased`, `removeWorldReleased`, `WorldReleased` | Native hook | Told before a world goes |
| `editor.Scene.AddOverlay(Action<World>)`, `ShowsColliders`, `ShowsQueries`; `ColliderColor`, `QueryMissedColor`, `QueryHitColor` | Editor API | A plugin's drawing over the views, in the editor's colors |
| `ImportExtension` (`Name`, `Extends`, `Version`, `SettingsFields`), `ImportExtension<TSettings>`, `MeshImportExtension<TSettings>` (`Import`), `MeshImportInput` (`Meshes`), `MeshTriangles`; `Importer.ImportExtensions`, `MovedToExtensions`; `AssetDatabase.ImportExtensionsOf` (built in C#, not as a native `addMeshImportExtension`) | Asset API | A plugin's settings and sections in another importer's assets |
| `"Extensions": { "<Plugin>": { … } }` in a sidecar; native `meshTriangleSetCount`, `meshPositionCount`, `copyMeshPositions`, `meshIndexCount`, `copyMeshIndices`, `meshSectionCount`, `meshSection`, `MeshSectionInfo` | Formats, importer calls | Where the settings go; a model's triangles for cooking |
| `"Collision"`, `"MaxHullVertices"` under `Extensions.Physics`; `CollisionExtension` (`ExtensionName` "Physics", `Version` 1), `CollisionImportSettings`, `CollisionImport` (moved) | Import settings | Generate Collision, the Physics plugin's |
| `PhysicsExtension`; `editor.Assets.AddMenuItem(path, shows, run, isChecked)` | Editor part, API | The plugin's overlay, drawer, notice, and Generate Collision in the Assets menu |
| `physics::castMover(world, capsule, from, displacement, filter)` → `MoverHit` (`hit`, `fraction`); `moverPlanes(world, capsule, at, filter, into)` → `MoverPlane` (`normal`, `offset`, `point`, `entity`); `MoverCapsule` (`bottom`, `top`, `radius`); `solveMover(displacement, planes)`; `stoppingImpulse(world, entity, at, normal, velocity)`; `simulates(world)` | Public API | What any controller needs, from the Physics plugin |
| `physics::applyImpulse(world, entity, impulse, at)`; C# `Physics.ApplyImpulse` | Public API | Pushing a dynamic body |
| `CRUCIBLE_PHYSICS_API`; `<Name>_Native_BUILDING`, `<Name>_Native_STATIC`; `crucible_add_official_module(<Name> LIBRARIES … USES …)`; `Crucible.Interop.<Name>` (official modules' interop, was `Crucible.<Name>.Interop`) | Build | One official module calling another's |
| `physics::cookCollision`, `copyCooked`; `registerPhysics`, `unregisterPhysics`, `releasePhysics`, `forgetHitboxHits`; `Physics3D.h`, `Hitboxes3D.cpp` | Plugin internals | Cooking for the import extension; the module's start and stop |
| `crucible/HitboxSweeps.h` (`hitboxes::` `HitboxSet`, `Kept`, `FrameSpan`, `Stretch`, `beginRun`, `keptFor`, `endRun`, `ownerOf`, `ownedBy`, `struck`, `stretchesOf`, `frameEvents`, `piecesFor`, `hitboxActive`, `entitiesWith`); `crucible/TransformParts.h` (made public) | Core headers | What 2D's and 3D's hitboxes share |
| `Physics.Sync`, `Step`, `WriteBack`, `Interpolate`, `Hitboxes` | Systems | Kept, so the benchmark's rows don't change |
| `CharacterController`: `stepHeight`, `slopeLimit`, `gravityScale`, `stepSmoothing` | Component | Size and layers come from the Collider and RigidBody beside it |
| `CharacterController.Move`, `Launch` (were `Physics.MoveCharacter`, `LaunchCharacter`); `CharacterMove` kept; `CharacterController.Capsule(radius, height)`, `Body(layers, mask)` | C# API | Moving a character; its body for game code making one |
| `physics::controller::moveCharacter`, `launchCharacter`, `registerCharacterController`, `unregisterCharacterController` (C# `Crucible.Physics.Controller.Api`, internal) | Native API | The controller's, in a namespace of its own so its Api doesn't meet Physics' |
| `editor.Inspector.AddCompanions<T>(Action<Entity> add)` | Editor API | Adding a controller adds a Kinematic RigidBody and a capsule Collider, one undo step; `CharacterControllerExtension` |
| `Scene.AddComponentUpgrade(component, upgrade)`, `ComponentUpgrade` (drafted as native `scenes::addComponentUpgrade`: scenes are read in C#) | Scene API | A plugin rewriting its old component as a scene or prefab is read, overrides too |
| "CharacterController: its RigidBody is Dynamic; a character's body must be Kinematic"; "CharacterController: entity *n* has no capsule Collider and RigidBody; it moves without colliding" | Warnings | Once per character |
| `"Official"` gains `"Physics"` and `"CharacterController"` once; `"Plugins": 2`; `ProjectFile.Plugins`, `Project.PluginsVersion`, `Project.MovedIntoPlugins` | Project format | Old projects keep working |
| `PhysicsChecks` (`check-physics`, `launcher.jit.physics`, was `launcher.jit.import-settings`), `CharacterControllerChecks` (`check-character-controller`, `launcher.jit.character-controller`) | Plugin checks | Each plugin checking itself |
| `RootMotionMovesTheTransformWithoutAHook` (built as "Root motion moves the transform without a hook and calls one installed instead"), `AWorldReleasedIsToldToEachListener` ("A world released is told to each listener"), `AModelsExtensionSectionIsCookedAndRead` (built as `AnExtensionAddsItsSectionFromTheModelsTriangles`, with `AnExtensionsDefaultsAreLeftOutAndAnotherPluginsSettingsAreKept`, `TurningAnExtensionOnImportsAgain`, `GenerateCollisionCooksEachMesh`, `AModelWithoutCollisionHasNoSection`), `OldCollisionSettingsMoveUnderTheExtension` (`OldCollisionSettingsMoveUnderThePlugin`), `AnOldCharacterControllerIsUpgraded` (removed by ADR 0164), `AProjectFromBeforeGetsThePhysicsPlugins` (`AnOldProjectListingItsPluginsGetsThoseTheEngineMovedIntoOnce`); `Physics.Tests`, `PluginSetup`, `CollisionExtensionTests`, `CollisionTestSupport.h`; `CRUCIBLE_OFFICIAL_PLUGINS` | Tests | The hooks, the upgrades, the plugins from C# |

## Required components and colliders per shape (2026-12-10, ADR 0157)

Names proposed before building and approved to build as drafted
(2026-12-10); settled by the owner as built, including those added or
changed while building (2026-12-10).

| Name | What it names | What it is |
|---|---|---|
| ADR 0157 "Required components and colliders per shape"; `docs/learning/required-components-and-colliders.md` | Decision record, learning note | This step |
| `CRUCIBLE_HINT_REQUIRES(...)`; C# `[RequiresComponents(typeof(...), ...)]`, `RequiresComponentsAttribute` (`Components`) | Hint, attribute | What a component requires on its entity, added with it |
| `CRUCIBLE_HINT_HOLDS(component, field, value)`; C# `[HoldsField(typeof(...), "Field", value)]`, `HoldsFieldAttribute` (`Component`, `Field`, `Value`) | Hint, attribute | A field of a required component held at a value |
| `CRUCIBLE_HINT_SHOWN_WHEN(field, values...)`; C# `[ShownWhen("Field", values...)]`, `ShownWhenAttribute`; `SerializedField.ShownWhen`, `ShownWhenValues`, `ShownFor` | Hint, attribute, field info | A field shown only while another holds one of the values |
| "Required by CharacterController" (card text, Remove Component's tooltip); "Kinematic: held by CharacterController"; "Should be Kinematic: held by CharacterController"; "Needs a CapsuleCollider, which it requires" | Inspector text | What the cards say |
| `editor.Inspector.SetUpRequired<T>(Action<Entity>)` (replaces ADR 0156's `AddCompanions`); `editor.Inspector.AddWarning<T>(Func<World, Entity, string?>)` | Editor API | An extension's set-up of what's required; a warning on a card |
| `Shell.Requirements.cs` (`RequirersOf`, `HeldOf`, `WarningsOf`) | Editor internals | Reading the attributes |
| `BoxCollider` (`size`, `offset`), `SphereCollider` (`radius`, `offset`), `CapsuleCollider` (`radius`, `height`, `offset`), `ConvexCollider` (`mesh`, `meshIndex`, `generateIfMissing`, `offset`), `MeshCollider` (`mesh`, `meshIndex`, `generateIfMissing`); each `friction`, `restitution`, `isTrigger` | Components | A collider per shape; `Collider` removed |
| Icons box, circle, pill, gem, mountain | Component icons | Box, Sphere, Capsule, Convex, Mesh colliders |
| `ColliderUpgrade` (removed by ADR 0164); an upgrade emptying a component no longer registered replaces it | Scene upgrade | Old Colliders read as their shape's |
| `Physics.CollidersOf(world, entity)`, `Physics.DestroyShape`, `Physics.DrawColliders`; `MeshCollider.CreateMesh`, `ConvexCollider.CreateHull` | C# API | Which colliders an entity has; run-time shapes |
| `ColliderDrawer<T>`, `ColliderShape` (native, internal), `BindingModel.ExternStructs` | Internals | The model notice's drawer for both mesh kinds; physics' one description; BindGen naming another plugin's structs |
| "This entity has more than one collider; physics uses the BoxCollider"; "A RigidBody needs a collider on its entity" | Warnings | On the cards |
| Joint's `other` filtered by `RigidBody` (was `Collider`; drafted as no filter) | Hint | What the picker lists |
| `RequiredComponentsTests` (`RequiredComponentsAreAddedAndCantBeRemoved`, `AHeldFieldStaysAtItsValue`), `AnOldColliderBecomesItsShapesComponent` (removed by ADR 0164), `ACapsulesHeightNowIncludesItsEnds`; checks in `launcher.jit.character-controller` (drafted as `launcher.jit.required-components`, `RequiredComponentsChecks`) | Tests | The rule, the upgrade, the inspector |

## A 2D physics benchmark (2026-12-10, ADR 0158)

Names proposed before building and approved to build as drafted
(2026-12-10); settled by the owner as built, including those added or
changed while building (2026-12-10).

| Name | What it names | What it is |
|---|---|---|
| ADR 0158 "A 2D physics benchmark"; a "2D in the same project" section in `docs/learning/benchmarking-frames.md` | Decision record, learning note | This step |
| `Arena2D.crscene`; its entities "Ground", "Ground Layer", "Hills", "Bench" | Scene | The 2D arena |
| `Ground.crtileset`, `Ground.png`, `Ground.crtilemap` (layer "Ground"); folders `Art/`, `Maps/`, `Chains/` | Tileset, texture, map | The arena's floor, walls, and four platforms, colliding through Tilemaps |
| `Hills.crchn` (from `Hills.crchain`) | Chain | Low hills along the floor |
| `Box2D`, `Ball2D`, `Pill2D`, `Gem2D`, `Chain2D`, `Runner2D` (child "Swing" with its `Hitbox2D`) | Prefabs | What's spawned |
| `BenchPrefabs2D` (`Box`, `Ball`, `Pill`, `Gem`, `Chain`, `Runner`) | Component | The 2D scene naming its prefabs |
| `BenchSpawner2D` (`Runners`, `Swings`, `Spawned`), `BenchRunners2D` (`Hits`), `BenchQueries2D` (`Found`) | Systems | The 2D work |
| `scene=<Arena2D's ID>` (the packaged game's existing start-scene argument; drafted as a new `scene` of `3d` or `2d`, which would have met it) | Game argument | Which benchmark runs |
| `physics-bench-2d.json`; bench_game.cmake's `REPORT_NAME`; `crucible_add_bench_test`'s `SCENE` and `REPORT_NAME` | Report, CMake | The 2D times, where they go |
| `samples.physics-bench-2d-jit`, `-2d-aot`, `-2d-match` | Tests | In every suite |
| PhysicsBench's `"Official"` gains `"Tilemaps"`; its `Build.Scenes` gains Arena2D | Project | Maps on, both scenes packed |

## 2D physics as a plugin (2026-12-10, ADR 0159)

Names proposed before building and approved to build as drafted
(2026-12-10); settled by the owner as built, including those added or
changed while building (2026-12-11).

| Name | What it names | What it is |
|---|---|---|
| ADR 0159 "2D physics as a plugin"; a "2D, the second time" section in `docs/learning/moving-into-a-plugin.md` | Decision record, learning note | This step |
| `plugins/Physics2D`, "Physics2D" ("2D physics on Box2D: bodies, colliders, chains, joints, queries, hitboxes.") | Official plugin | Box2D, the components, queries, 2D hitboxes, chains, the 2D overlay |
| `plugins/CharacterController2D`, "CharacterController2D" (Uses Physics2D; "A capsule character that walks, steps, and slides, on the Physics2D plugin's bodies.") | Official plugin | The 2D controller and its upgrade |
| `Physics2D`, `Physics2D.Editor`, `CharacterController2D`, `CharacterController2D.Editor`; `Physics2D.Native`, `CharacterController2D.Native`; `CRUCIBLE_PHYSICS2D_API` | Assemblies, modules, macro | Where the kept type names now live |
| `Physics2DExtension`, `ChainImporter` (moved in), `ChainColliderDrawer` | Editor part | The overlay, Edit Points, the chain's drawer |
| `BoxCollider2D` (`size`, `offset`), `CircleCollider2D` (`radius`, `offset`), `CapsuleCollider2D` (`radius`, `height` end to end, `offset`), `PolygonCollider2D` (`points`, `pointCount`); each `friction`, `restitution`, `isTrigger`; `ChainCollider2D` (`chain`, `offset`, `friction`, `restitution`) | Components | A 2D collider per shape; `Collider2D` removed |
| `ShapeKind2D` without `Outlines` | Enum | A hitbox's or a query's shape |
| `Crucible.Tilemaps.TilemapCollider2D` (`friction`, `restitution`; requires `Tilemap`) | Component | A tilemap layer's collision, Tilemaps' |
| `physics2d::LoopCollider` (`component`, `resolve`, `read`), `addLoopCollider`, `removeLoopCollider` | Native API | A plugin's collider made of loops |
| `Collider2DUpgrade`, `CharacterController2DUpgrade` (removed by ADR 0164) | Scene upgrades | Old components read in the new shapes |
| "This entity has more than one 2D collider; physics uses the BoxCollider2D"; "A RigidBody2D needs a 2D collider on its entity" | Warnings | On the cards |
| RigidBody2D's `mass`, `gravityScale` shown when Dynamic; Joint2D's `other` filtered by `RigidBody2D` | Hints | As 3D's |
| `CharacterController2D`: `stepHeight`, `slopeLimit`, `gravityScale`, `stepSmoothing`; requires `RigidBody2D`, `CapsuleCollider2D`, holds Kind at Kinematic; a new one's capsule 0.3 m by 1.4 m | Component | Size and layers come from the body beside it |
| `CharacterController2D.Move`, `Launch`, `CharacterMove2D` (kept); `physics2d::controller::moveCharacter`, `launchCharacter`; `CharacterController2DExtension` | API | Moving a character |
| `physics2d::castMover(world, capsule, from, displacement, filter)` → `MoverHit2D` (`hit`, `fraction`); `moverPlanes` → `MoverPlane2D` (`normal`, `offset`, `point`, `entity`); `MoverCapsule2D` (`bottom`, `top`, `radius`); `solveMover2D`, `stoppingImpulse2D`, `simulates2D` | Public API | What any 2D controller needs |
| `physics2d::applyImpulse`; C# `Physics2D.ApplyImpulse` | Public API | Pushing a dynamic body |
| `"Official"` gains `"Physics2D"` and `"CharacterController2D"` once; a listed `"Chains"` becomes `"Physics2D"`; `"Plugins": 3`; `Project.FoldedPlugins` | Project format | Old projects keep working |
| `Physics2DChecks` (`check-physics2d`, `launcher.jit.physics2d`), `CharacterController2DChecks` (`check-character-controller-2d`, `launcher.jit.character-controller-2d`); the chain-handles check moved in | Plugin checks | Each plugin checking itself |
| `Physics2D.Tests`; `AnOldCollider2DBecomesItsShapesComponent`, `ATilemapColliderBecomesATilemapCollider2D`, `AnOldCharacterController2DIsUpgraded` (the three removed by ADR 0164), `AProjectListingChainsGetsPhysics2D`, `AProjectFromBeforeGetsThe2DPhysicsPlugins` (the last two in `Crucible.Assets.Tests`, not `Physics2D.Tests`) | Tests | The upgrades and the project files |
| `Hitboxes2D.cpp`, `Physics2D.cpp`; `registerPhysics2D`, `unregisterPhysics2D`, `registerHitboxes2D`, `releasePhysics2D`, `forgetHitboxHits2D` | Plugin internals | The 2D sweep; the module's start and stop |
| C# `Physics2D.CollidersOf`, `Physics2D.AddCollider<T>()`, `Physics2D.DrawColliders` (was `Collider2D.DrawColliders`); a new `PolygonCollider2D` a 1 m square | C# API | Which colliders an entity has; a plugin's collider counted with them |
| Icons square, circle, pill, hexagon, spline (the five colliders), grid-2x2-check (`TilemapCollider2D`) | Component icons | |
| `CharacterController2D.Capsule(radius, height)`, `Body(layers, mask)` | C# API | A character's body for game code, as 3D's |
| "CharacterController2D: its RigidBody2D is Dynamic; a character's body must be Kinematic"; "CharacterController2D: entity *n* has no CapsuleCollider2D and RigidBody2D; it moves without colliding" | Warnings | Once per character |
| `Collider2DUpgradeTests` (removed by ADR 0164); "2D characters block each other unless their layers say otherwise"; `character2D`'s `layers`, `mask`; make_bench.py's `RUNNERS` (layer 2, the runners') | Tests, sample | Characters meeting characters |

## Keys reach the game in play (2026-12-11, ADR 0160)

The option chosen by the owner (2026-12-11); names settled by the owner
as built, after trying it (2026-12-11).

| Name | What it names | What it is |
|---|---|---|
| ADR 0160 "Keys reach the game in play"; an "In the editor's play mode" section in `docs/learning/input-actions.md` | Decision record, learning note | This fix |
| `UIRoot.TakesKeyboard` | UI property | Off: keys and typed text are left to the game, unhandled |
| `Shell.LeaveInputToGame` (internal) | Editor | Both properties on every window |
| `GateGameInput(events, mark)` (internal) | Editor | The gate over given events, for the checks |
| "and the keyboard"; "Ctrl+A reaches the game's input actions, not the editor's Select All"; "and the gamepad and keyboard back to the editor" | Checks | In `PlayChecks` |

## Animation in the editor's scene (2026-12-11, ADR 0161)

Approved before building by the owner (2026-12-11); names settled by
the owner as built, after trying it (2026-12-11).

| Name | What it names | What it is |
|---|---|---|
| ADR 0161 "Animation in the editor's scene"; `docs/learning/previewing-animation.md` "Previewing animation in a scene" | Decision record, learning note | |
| `animation::previewClip`, `advancePreview`, `setPreviewTime`, `previewTime`, `previewLength`, `endPreview` | Internal native calls | One entity's preview, either animator |
| `render2d::previewSpriteClip`, `advanceSpritePreview`, `setSpritePreviewTime`, `spritePreviewTime`, `spritePreviewLength`, `endSpritePreview` (added while building) | Native, behind the above | The sprite animator's side |
| `PreviewClock` (`IsRunning`, `Speed`, `Time`, `Tick`) | Editor | The shared clock |
| `AnimationPreviewStrip` (`ClipNames`, `PlayOrPause`, `Choose`, `Scrub`, `TimeText`); `ComponentSection.Preview` (added while building) | Editor | The Inspector's strip |
| UI: "Preview", "Its own" (now "Inherit from", ADR 0163), "Speed", "Play the preview", "Pause, to scrub"; after the owner's try: "Clip", the state's name before the time ("Not played: the state machine chooses" removed by ADR 0162) | Labels | |
| `Shell.PreviewedEntity`; `StartScenePreview`, `EndScenePreview`, `PreviewClip`, `SetPreviewTime`, `PreviewTime`, `PreviewLength`, `ScenePreviewClock`, `PreviewedClip`, `IsPreviewing` (added while building, internal; `PreviewFieldClip` removed by ADR 0162) | Editor | The shell's preview |
| `AnimationPreviewChecks`, launcher.jit.animation-preview | Checks | |

## An animator's pose and its source (2026-12-11, ADR 0162)

Approved before building by the owner (2026-12-11); names settled by
the owner as built, after trying it (2026-12-11).

| Name | What it names | What it is |
|---|---|---|
| ADR 0162 "An animator's pose and its source"; a "One job per component" section in `docs/learning/choosing-components.md` | Decision record, learning note | |
| `Animator` (kept): Skeleton, Speed, Root Motion | 3D component | The pose |
| `ClipAnimationSource`: Clip, Loop | 3D component, requires Animator | Plays one clip on the base |
| `StateMachineAnimationSource`: State Machine | 3D component, requires Animator | A state machine plays the base |
| `SpriteAnimator` (kept): Speed | 2D component | The sprite's "pose" |
| `ClipAnimationSource2D`: Clip | 2D component, requires SpriteAnimator | |
| `StateMachineAnimationSource2D`: State Machine | 2D component, requires SpriteAnimator | |
| "Has a ClipAnimationSource and a StateMachineAnimationSource; the state machine plays" (and the 2D one) | Inspector warning | Both sources on one entity |
| `Animator.Play` (kept) | C# | Sets the ClipAnimationSource's Clip; fails without one |
| `AnimatorSplitTests` (`ASourceAddsItsAnimator`, `AnAnimatorWithBothSourcesIsWarned`); native "Without a ClipAnimationSource play() is refused and the Animator holds its pose" (added while building) | Tests | |
| `Shell.BothSources`, `Both` (added while building, internal) | Editor | The warning |

## Animation state machines and sources (2026-12-11, ADR 0163)

Approved before building by the owner (2026-12-11); names settled by
the owner as built, after trying it (2026-12-11). The ADR 0162 rows above carry the sources' new names.

| Name | What it names | What it is |
|---|---|---|
| ADR 0163 "Animation state machines and animation sources"; a "Names that can't be read two ways" section in `docs/learning/choosing-components.md` | Decision record, learning note | |
| `ClipAnimationSource`, `StateMachineAnimationSource`, `ClipAnimationSource2D`, `StateMachineAnimationSource2D` (were `ClipPlayer`, `StateMachinePlayer`, and the 2D ones) | Components | What plays an animator |
| Asset kind `AnimationStateMachine` (was `StateMachine`) | Editor | Its tile, `workflow` icon |
| `.cranimstates`, `.cranimmachine` (were `.crstates`, `.crstatemachine`); the samples' `Walker.cranimstates`, `Level.cranimstates` | Files | Authored and imported |
| Importer "AnimationStateMachine", `AnimationStateMachineImporter`, `AnimationStateMachineImportSettings` (version 3) | C# | |
| `AnimationStateMachineFile.h`, `animationStateMachineFileKind`, `animationStateMachineFileVersion`, `AnimationStateMachineInfo` | Native, the file | Tag `STAT`, other structs kept |
| "Inherit from State Machine Animation Source", "Inherit from Clip Animation Source" (and 2D), "Inherit (no source)" | Preview strip | The first clip choice |
| `AnimationStateMachineImporterTests` (`AnAnimationStateMachineImportsLaidOutForTheRuntime`), `AnimationStateMachineTests.cpp`; `AnimationPreviewStrip.Inherited`, `Scrubber` (internal) | Tests, editor | Added while building |
| "Current State:"; style class `animation-preview` | Preview strip | After the owner's try: the state's line, and the box around the strip |

## Retiring the engine's scene upgraders (2026-12-11, ADR 0164)

Approved before building by the owner (2026-12-11); names settled by
the owner as built (2026-12-11).

| Name | What it names | What it is |
|---|---|---|
| ADR 0164 "Retiring the engine's scene upgraders"; a "When a saved component changes" section in `docs/learning/scenes.md` | Decision record, learning note | |
| `ComponentUpgradeTests` (`AnUpgradeRewritesAnOldComponentAsASceneIsRead`, `ARenamedComponentIsReadByItsFormerName`); test-only components `UpgradeHealth`, `UpgradeMover`, `UpgradeBody` | Tests | The kept tools, on their own |
| `Empty.crscene` | Checks | The scene the CharacterController, CharacterController2D, and Physics2D self-checks open |
| Removed: `ColliderUpgrade`, `Collider2DUpgrade`, `CharacterController2DUpgrade`, `CharacterController`'s upgrade, Tilemap's `[FormerlyNamed]`, `CRUCIBLE_HINT_FORMERLY`, and their tests | | Kept: `Scene.AddComponentUpgrade`, `ComponentUpgrade`, `[FormerlyNamed]` |

## The animation state machine editor (2026-12-11, ADR 0165)

Approved before building by the owner (2026-12-11); names settled by
the owner as built, after trying it (2026-12-11).

| Name | What it names | What it is |
|---|---|---|
| ADR 0165 "The animation state machine editor"; `docs/learning/state-machine-graphs.md` "Editing state machines as graphs" | Decision record, learning note | |
| `AnimationStateMachineDefinition` (`Parameter`, `State`, `BlendClip`, `Condition`, `Transition`), `AnimationStateMachineDefinitionTests` | C# (Crucible.Assets), tests | The file, for editing |
| `AnimationStateMachineWorkspace`, ID "AnimationStateMachine", `AnimationStateMachineDocument`, `GraphView` (added while building) | Editor | The tab, what it edits, its graph |
| "Parameters", "Details"; "Any State", "Start"; "Add State", "Set as Start", "Add Transition", "Rename", "Delete", "Frame All" (added while building); "Clip", "Blend" | UI | Its parts, nodes, menu, a state's kinds |
| "Add Parameter", "Add Clip", "Add Condition", "Plays", "Blends by", "At", "Exit time", "Exit at", "Blend (s)", "Conditions (all must hold)", "is true", "is false", "is set", "Won't import: …" (added while building) | UI | Details and toolbar labels |
| Sidecar section "Editor", its "Layout" (state name or "AnyState" to [x, y]); `Sidecar.EditorJson`, `AssetDatabase.EditorData`, `SetEditorData` | Files, C# | Editor-only data, not imported |
| `Workspace.Unsaved`, `UnsavedWork` (added while building, internal) | Editor | What a tab holds unsaved |
| "Edit Animation State Machine"; Create > "Animation State Machine", "New Animation State Machine.cranimstates" | Editor | Opener and Create item |
| `Shell.CreateAnimationStateMachine`, `SaveAnimationStateMachine` (added while building, internal) | Editor | |
| `AnimationStateMachineWorkspaceChecks`, `launcher.jit.animation-state-machine`; `animation-state-machine.png`, `animation-state-machine-transition.png` | Checks | |
| Importer version 4; `Walker.cranimstates.crmeta`, `Level.cranimstates.crmeta` | Files | The GUID out of the file |
| Step 2, the live view (approved before building, 2026-12-11; settled by the owner as built, after trying it, 2026-12-11): | | |
| `StateMachinePlayback` (`state`, `phase`, `transition`, `transitionProgress`), `stateMachinePlayback`, `parameterValue`; `MachinePlay::transition` (internal) | Native | What a machine is doing; a parameter's value |
| `Animator.Playback`, `Animator.Parameter` | C# | The same, for games |
| Toolbar "Preview"/"Pause" (tooltips "Select a character playing this state machine", "Playing: the game drives it"), "Watching: …"; section "Live", Trigger button "Set"; hints "Select a character playing this state machine, then Preview or Play.", "Preview or Play to see its parameters as they are, and set them.", "It has no parameters." | UI | |
| `AnimationStateMachineWorkspace.Watched`, `IsLive`, `Live`, `LiveParameters`, `PreviewOrPause`; `AnimationStateMachineDocument.SavedMachine` (internal; `IsLive`, `PreviewOrPause`, `SavedMachine` added while building) | Editor | |
| Native tests "A state machine's playback names its state and phase and the transition blending", "A parameter's value is read by name", "A sprite's state machine playback has no transition"; `animation-state-machine-live.png`; "Watching it play" in the learning note | Tests, checks, docs | |

## The user guide (2026-12-12)

The outline approved by the owner (2026-12-12); names settled by the
owner as written (2026-12-12).
Removed the same day (2026-12-12): the owner found it not useful enough
and the week's budget too short to redo it. The names are kept for a
guide written later. The README's "Installing the editor" section took
the "Guide" section's place.

| Name | What it names | What it is |
|---|---|---|
| `docs/guide/`; README section "Guide" | Folder, README | How to make games with Crucible |
| `getting-started.md`, `the-editor.md`, `assets.md`, `game-code.md`, `rendering.md`, `animation.md`, `physics.md`, `audio.md`, `input-and-saves.md`, `2d.md`, `ui.md`, `plugins.md`, `shipping.md` | Guide pages | One page each, in that order |

## Installing the editor (2026-12-12)

Approved by the owner before building (2026-12-12); settled by the owner
as built, after trying it (2026-12-12).

| Name | What it names | What it is |
|---|---|---|
| ADR 0166 "Installing the editor"; `docs/learning/installing-the-editor.md` | Decision record, learning note | |
| `~/.local/share/Crucible/Editor`, `%LOCALAPPDATA%\Crucible\Editor` | Install | The default prefixes |
| `include/`, `lib/`, `lib/BindGen/`, `Shipping/` | Install | Headers, static libraries and AOT objects, BindGen, the shipping build |
| `CrucibleEditor.desktop` (was the build's `crucible.desktop`; named as the windows' app, so taskbars match them), Start menu `Crucible.lnk` | Shortcuts | |
| `StartScreen`; "Recent Projects", "Missing", "Remove" | Editor, UI | The start screen and its labels |
| `StartScreenChecks`, `launcher.jit.start-screen`, `install.editor` | Checks | |
| `cmake/CrucibleInstall.cmake`, `crucible_install_editor()`, `cmake/InstallEditor.cmake`, `install-dependencies/`, `CRUCIBLE_INSTALL_NO_SHORTCUT`, `tests/packaging/install_editor.cmake` (added while building) | Build | The install's rules and script; where the dependencies' installs go; leaving shortcuts alone |
| `windowSize`, `setWindowSize`, `centerWindow` (added while building) | Core (`Platform.h`) | A window's size; centering it on its display |
| `EditorWindow.Instead`, `InsteadSize`; `Shell.ShowStartScreen`, `Shell.StartScreen`, `OpenProjectAndScene`, `RemoveRecentProject`; `StartScreen.Page`, `Rows`, `Refresh` (added while building, internal but `Instead` and `ShowStartScreen`) | Editor | |
| Style classes `start-screen`, `start-title`, `start-project`, `start-missing`; `start-screen.png` (added while building) | Style, checks | |
| "⋯", "Show in Folder", "Remove from List", "Delete Project…"; "Delete {Name}? Its folder {path} goes to the Trash.", "Move to Trash", "Recycle Bin" (approved after trying it) | UI | A project's menu on the start screen; the question before deleting |
| `ProjectTrash` (`MoveToTrash`, `ShowInFolder`, `TrashName`), `IconFiles.ProjectTexture`; `StartScreen.LastMenu`, `DeleteQuestion`, `Dispose`; style classes `start-row`, `start-icon` (added while building) | Editor, style | Moving a folder to the Trash; a project's icon |

## The manual (2026-12-12)

The outline approved by the owner (2026-12-12), with the rule that links
never replace explanation (the manual becomes a PDF). Names marked `*`
aren't settled.

| Name | What it names | What it is |
|---|---|---|
| `docs/manual/`*, `README.md`* (its contents), `overview.md`*, `entities-and-components.md`*, `systems-and-the-frame.md`*, `scenes-prefabs-and-saves.md`*, `assets.md`*, `game-code.md`*, `plugins.md`*, `editor-extensions.md`* | Manual pages | Chapters, in that order |
| `reference/`*: `scenes.md`*, `rendering.md`*, `animation.md`*, `audio.md`*, `physics.md`*, `physics-2d.md`*, `rendering-2d.md`*, `tilemaps.md`* | Manual pages | The component reference, by area |
| `ManualReference`* (`write-manual-reference`*, `check-manual-reference`*, `manual-project`*, `manual-dump`*), `manual.reference`* | Editor, checks | Writes and checks the reference's property tables |
| `<!-- reference: Name -->`*, `<!-- /reference -->`* | Markers | Where a component's generated table goes |
| `input.md`*, `ui.md`*, `materials-and-rendering.md`*, `packaging-and-shipping.md`*, `mods.md`*, `debugging-and-profiling.md`* | Manual pages | Chapters 9 to 14, in that order |
| `scripts/make_manual_pdf.py` (settled 2026-12-14); `build/manual/`*, `CrucibleManual.html`*, `docs/manual/CrucibleManual.pdf`* (checked in, 2026-12-14), `--browser`* | Script, output | Makes the manual into one PDF |

## The installed editor's findings (2026-12-14)

Fixes for what the owner found trying the installed editor (ADRs 0066,
0069 amendments). Settled by the owner as drafted (2026-12-14), but those
marked as added while building.

| Name | What it names | What it is |
|---|---|---|
| "Scene" | Menu item, Assets panel > Create | Makes an empty scene in that folder |
| `New Scene.crscene` (numbered if taken) | File | The new scene's file |
| "Create Scene" | Undo step | What Edit > Undo shows |
| `CRUCIBLE_HINT_YAW_PITCH_ROLL`, `[YawPitchRoll]` | Hint | A rotation's angles labelled P, Y, R |
| "Pitch: positive tips the nose down. Yaw: positive turns right. Roll: positive raises the right side." | Tooltip | Which way each angle turns |
| "P", "Y", "R" (the owner's change from "Pitch", "Yaw", "Roll"); "X", "Y", "Z", "W" | Labels | A rotation's and a vector's numbers |
| `CRUCIBLE_HINT_LIMITS(min, max)`, `[Limits(min, max)]` | Hint | Bounds without a slider |
| Added while building: `AssetsPanel.RootFolders`, `NewScene`; `Shell.CreateScene`, `AbsentPanels`, `SetAside`, `BringBackAbsent`, `StateEntry`, `SaveAbsent`, `LoadAbsent`, `IsProvided` (`ResolvePending` now internal); `SerializedField.ShowsSlider`, `IsYawPitchRoll` (constructor `isLimits`, `isYawPitchRoll`); `FieldHints.Limits`, `YawPitchRoll`; `HintModel.IsLimits`, `IsYawPitchRoll`; `EditorSettings.Layouts`, `LayoutOf`, `SetLayout`, `RemoveRecentProject`; style class `axis-label`; JSON keys `Layouts` (editor.json), `Absent` (a layout) | Editor, engine, generators | |
| Added while building: theme tokens `axis-x`, `axis-y`, `axis-z`, `on-axis`; style classes `axis-x`, `axis-y`, `axis-z`, `axis-w` | Editor theme | The axes' colours, shared by the transform handles and the Inspector's axis labels |

## The game's UI root, data binding, and layout assets (2026-12-14)

ADR 0167. Settled by the owner as drafted (2026-12-14), but those marked
as added while building.

| Name | What it names | What it is |
|---|---|---|
| `GameUI`, `GameUI.Root` | Engine API | The engine's UI root for the game |
| `UITheme` (project file), "UI Theme" (Build Settings) | Setting | The game's theme asset |
| `Bind(...)`, `UIBinding` | Engine API | A control's polled binding |
| `ListBox.BindItems(count, bind)` | Engine API | A list bound to a count |
| `.crui`, "UI Layout", `UILayout`, `UILayout.Load`, `Find<T>(name)` | File, asset kind, engine API | Layout assets |
| `UIElement.Name` | Engine API | The name a layout gives an element |
| "UI Layout Editor", Create > "UI Layout", "Edit UI Layout" | Workspace, menu items | The layout editor |
| Added while building: `GameUISystem` (internal); `UIRoot.DrawsOn`, `TakesInput`, `PointerOrigin` (internal); `RenderStepContext.SurfaceValue` (internal), `StepFrameInfo.surface`; `Project.SetUITheme`; `GameUIChecks`, `launcher.jit.game-ui` | Engine, editor, checks | The game root's plumbing and its check |
| `UIElement.Watch(value, apply)` (settled by the owner, 2026-12-14) | Engine API | Any element's property, on change; not `Bind`, which on inputs is two-way with the same shape |
| Added while building, settled by the owner as they are (2026-12-14): `UIElement.Unbind`, `UIBinding.Remove`, `UIBindings` (the controls' `Bind` methods), `UIRoot.UpdateBindings` | Engine API | Polled binding's other parts |
| Added while building: `UILayout.Parse`, `RegisterType<T>(name)`, `Id`, `Kind`, `KindVersion`, `JsonSection`; `IUIElementRegistration`, `UIElementRegistrationAttribute` (generated, file-local `UIElementRegistration`); `UILayoutImporter` (importer "UILayout"), `.crlay`, `ULAY`; internal `UILayoutNode`, `LayoutProperty`, `LayoutProperties`, `LayoutValueKind`; file keys `Type`, `Name`, `Classes`, `Children`; layout properties `Anchors` (presets `Fill`, `TopLeft`, … or `Min`/`Max`/`OffsetMin`/`OffsetMax`), `Row`, `Column`, `RowSpan`, `ColumnSpan`, `Dock`, `Columns`, `Rows` (`"Auto"`, pixels, `"2*"`) | Engine API, file format | Layout assets' other parts |
| Added while building: `UILayoutWorkspace` (workspace ID `UILayout`), `UILayoutDocument`, `UILayoutPreview`, `UILayoutWorkspaceChecks`, `launcher.jit.ui-layout`; `Shell.CreateUILayout`, `SaveUILayout`, `GameViewSize`; `GameUI.ReadTheme` (internal); `UILayout.Build(node, made)`, `LayoutProperties.Describe`, `Available` (internal); toolbar "Add Element" (More for the rest), "Duplicate", "Delete"; properties "Add Property…"; the new file "New UI Layout.crui"; asset icon `layout-template` | Editor | The layout editor's parts |

## A new project's UI font (2026-12-14)

ADR 0168. Settled by the owner (2026-12-14), but those marked as added
while building.

| Name | What it names | What it is |
|---|---|---|
| `Assets/UI/Theme.crstyle` | File | A new project's UI theme, giving every element its font |
| Added while building: `Assets/Fonts/NotoSans-Regular.ttf`, `Assets/Fonts/OFL.txt` (the font's own file names); `Shell.AddStarterUI`, `Shell.StarterFont`; `Theme.References()`, `UIRoot.TextLacksFont`, `UILayoutPreview.LacksFont` (internal); the toolbar's "No font: …" and the Log's "…has text but no font…" | Files, editor, engine | The starter font and the missing-font messages |
| `Image.TextureAsset` (settled by the owner, 2026-12-14): the texture asset an image acquires while in a UI tree; added while building: internal `LayoutProperty.Reset` | Engine API | What a layout reload releases and resets (ADR 0168 addendum) |

## Joint springs, motors, and breaking (2026-12-14)

ADR 0169. Settled by the owner as drafted (2026-12-14), but those marked
as added while building.

| Name | What it names | What it is |
|---|---|---|
| `springHertz`, `springDamping` (C#: `SpringHertz`, `SpringDamping`; Inspector header "Spring") | `Joint`, `Joint2D` fields | A joint's spring |
| `motorSpeed`, `motorMaxForce` (header "Motor") | `Joint`, `Joint2D` fields | A joint's motor |
| `breakForce`, `breakTorque`, `broken` (header "Breaking") | `Joint`, `Joint2D` fields | Breaking |
| `brokenJoints(world, into)`; C# `Physics.BrokenJoints`, `Physics2D.BrokenJoints` | Plugin API | The joints that broke this frame |
| Added while building: `breakThreshold`, `PhysicsWorld::broken`, `brokenJointsBox2D` (internal); `JointDriveTests.cpp` | Plugins, tests | Plumbing and tests |

## Editing materials (2026-12-14)

ADR 0170. Settled by the owner as drafted (2026-12-14), but those marked
as added while building.

| Name | What it names | What it is |
|---|---|---|
| `[Color]`, `[Range(min, max)]`, `[Limits(min, max)]`, `[Tooltip("...")]`, `[Header("...")]`, `[Label("...")]`, `[ShownWhen("field", "values")]` | Slang attributes in `crucible.material` | A material parameter's Inspector hints |
| **Create > Material** | Assets panel menu | A material of one of the project's types |
| **Create Material** | A material shader's context menu | A material of its type |
| `New Material.crmaterial` | File | The new material's name |
| Added while building: `MaterialSection`, `InspectorPanel.Material`, `Shell.CreateMaterial`, `MaterialTypeChoices`, `MaterialCreateMenu`, `AddCreateMaterialItem`, `AssetsPanel.NewMaterial`, `AssetDatabase.MaterialTypesOf`, `materialParameters`, `MaterialParameter::hintsOffset`/`hintsLength`, `describeHints`; `MaterialChecks`, `launcher.jit.materials` | Editor, assets, renderer, tests | Plumbing and checks |

## Sprite materials (2026-12-14)

ADR 0171. Settled by the owner as drafted (2026-12-14), including those
added while building.

| Name | What it names | What it is |
|---|---|---|
| `ISpriteMaterial`, with `color`, `offset`, `shade` | `crucible.sprite` | A sprite material type and its functions |
| `SpriteInput`: `uv`, `atlasUv`, `texelSize`, `tint`, `worldPosition`, `screenPosition`, `time`, `entity`, `data`, `sampleSprite` | `crucible.sprite` | What a sprite material is given |
| `crucible.sprite`, `crucible.parameters` | Slang modules | Sprite materials; what both kinds share |
| `material`, `materialData` (C#: `Material`, `MaterialData`) | `Sprite`, `Tilemap` fields | A sprite's or layer's material and its data |
| `BlendMode` (`Alpha`, `Additive`, `Multiply`); `SpriteBlendMode`, `MaterialInfo.blendMode` | `.crmaterial` key; C++/C# | A sprite material's blending |
| `MaterialKind` (`Mesh`, `Sprite`), `MaterialTypeInfo.kind` | `.crshader` | What a material type draws |
| `DefaultSprite` | `crucible.sprite` | The engine's own sprite look |
| `<Type>_spriteVertex`, `_spritePixel`, `_spritePick` | Compiled entry points | A sprite type's entries |
| `SpriteEffects`; `SpriteFlash` (`flashColor`), `SpriteOutline` (`outlineColor`, `width`), `SpriteDissolve` (`edgeColor`, `edgeWidth`); `Flash`, `Outline`, `Dissolve.crmaterial` | Official plugin | Ready sprite materials |
| `Editor:Sprite.png`, `Thumbnails.TestSprite` | Editor asset | The sprite thumbnails draw |
| `crucible_add_official_assets` | CMake | An official plugin of assets alone |
| Added while building: `spriteConstants`, `SpriteConstants.materials`/`time`, `spriteMaterialDraw`, `spriteBlend`, `Shell.IsSpriteMaterial` | Renderer, editor | Plumbing |

## Choosing the GPU and backend (2026-12-14)

ADR 0172. Settled by the owner as drafted (2026-12-14), but those marked
as added while building.

| Name | What it names | What it is |
|---|---|---|
| `--gpu <name or vendor:device>` | Launcher option | The GPU tried first |
| `Graphics.Device`, `Graphics.Devices`, `Graphics.Fallback`, `Graphics.IsSoftware` | C# (`Crucible.Render`) | What's running, what's listed, why |
| `GraphicsFallback` (`None`, `GpuMissing`, `GpuFailed`, `OtherBackend`, `Software`) | C++/C# enum | Why it isn't what was asked for |
| `Graphics.Restart`, `GraphicsChoice` (`Backend`, `Gpu`), `GraphicsBackend` | C# | Starting again on a chosen GPU |
| Added while building: `GpuInfo` (`Name`, `Id`, `VendorId`, `DeviceId`, `Type`, `Backend`, `DedicatedMemory`, `Index`), `GpuType` (`Discrete`, `Integrated`, `Software`); `Restart`'s `FrameContext` parameter | C++/C# | The listed GPU, and how a restart quits |
| Added while building: `GpuRequest`, `runningGpu`, `listedGpus`, `gpuName`, `parseGpuId`, `requestRestart`, `restartRequested`, `platform::showError`, `StatusBar.GpuWarning`, `Shell.GpuWarning`; `CRUCIBLE_TEST_FAIL_GPUS`; `GraphicsChecks`, `launcher.jit.graphics` | Renderer, launcher, editor, tests | Plumbing and checks |

## The UI Theme Editor, and opening assets outside the editor (2026-12-15)

ADR 0173. Settled by the owner as drafted (2026-12-15), but those marked
as added while building.

| Name | What it names | What it is |
|---|---|---|
| "UI Theme Editor", "Edit UI Theme", Create > "UI Theme", `New UI Theme.crstyle` | Workspace, menu items, new file | The theme editor |
| "Controls" | Preview page | The built-in page of every control |
| "Tokens", "Styles", "Applied Styles" | Sections | The theme's parts; what applies to a clicked element |
| "Add Font and Theme", "Open Theme" | Buttons | The layout editor's "No font" message |
| "Open in Default App", "Show in Folder" | Menu items | Assets' right-click, for every asset |
| Added while building: `UIThemeWorkspace` (workspace ID `UITheme`, tab kind "UI Theme"), `UIThemePreview`, `UIThemeWorkspaceChecks`, `launcher.jit.ui-theme`; `Shell.CreateUITheme`, `SaveUITheme`, `AddFontAndTheme`; `UILayoutWorkspace.FontFix`, `FixFont`; `SystemApps.OpenInDefaultApp`, `ShowInFolder`; `PropertyFields` (the shared typed fields); `LayoutProperties.DescribeStyled`; `GameUI.OverDefault` (internal); "(default theme)", "(overridden)". The form's names (`UIThemeDocument`, `UIThemeFile`, `UIThemeStyle`, "Add Style", "Add Token", "Add Transition…") went with it (ADR 0174) | Editor | The theme editor's parts |

## Themes edited as text, and zooming previews (2026-12-16)

ADR 0174. Settled by the owner (2026-12-16), but those marked as added
while building.

| Name | What it names | What it is |
|---|---|---|
| `CodeEditor` | Editor control | Text assets edited as text: monospaced, line numbers, no wrapping |
| "Fit", "100%" | Toolbar buttons | A UI preview fitted to the tab, or one screen pixel to one of the editor's |
| `NotoSansMono-Regular.ttf` | File | The editor's monospaced font (the Noto project's own name) |
| Added while building: `CodeEditor.MonoFont`, `CodeSwatch`, `CodeHint`; `ThemeText`, `ThemeValue`, `ThemeTextTests`; `PreviewZoom` (`Place`, `ZoomAbout`, `Fit`, `ActualSize`, `Percent`, `Bar`); `TextField.LoadedFont`, `TextField.Replace` (internal); `UIThemeWorkspace.GoToStyle`, `PickColor`, `SetFont`; style classes `code-editor`, `code-text`, `code-gutter`; "Choose a font…", "Not a font in the project: choose one…", "Applied Styles" buttons as "Button:hover (line 10)"; the toolbar's "The $guid isn't this theme's ID…" | Editor | The text editor's and previews' parts |

## Panning UI previews, and Fill (2026-12-16)

ADR 0175. Settled by the owner (2026-12-16), but those marked as added
while building.

| Name | What it names | What it is |
|---|---|---|
| "Fill" | Screen size choice | The UI laid out at the preview's own size |
| Added while building: `PreviewZoom.Sizes`, `FillIndex`, `ScreenSize`, `PanBy`, `SpaceHeld` | Editor | The previews' shared sizes and panning |

## Code editor languages (2026-12-16)

ADR 0176. Settled by the owner (2026-12-16), but those marked as added
while building.

| Name | What it names | What it is |
|---|---|---|
| `ICodeLanguage` | Editor interface | A text asset's language: tokens, inline editors, completions |
| `CodeInlay` | Editor record | An inline editor in the text: a color's square a click acts on |
| `TextSpanColor` | Engine struct (Crucible.UI) | Part of a text layout drawn in its own color, for `Canvas.DrawText` |
| `CodeTokenKind`, `code-<kind>` | Editor enum, Editor.crstyle tokens | A token's kind (Comment, String, Number, Keyword, Property, Punctuation, Reference, Selector, Type, Function, Preprocessor) and its color |
| Added while building: `ThemeLanguage`, `ThemeLanguageTests`; `CodeReading`, `CodeToken`, `CodeCompletion`, `CodeChoice` (`CodeHint` moved beside them; `CodeSwatch` and `CodeEditor.Swatches`/`SwatchBounds` removed); `CodeEditor.Language`, `Refresh`, `Reading`, `PickColor`, `Picker`, `CloseHelpers`, `Complete`, `AcceptCompletion`, `Completions`, `CompletionIndex`, `InlayBounds`, `ColorOf`; the style class `code-completions`; `Canvas.DrawText(…, ReadOnlySpan<TextSpanColor>)`; internal `TextGap`, `TextLayout.Shape(…, gaps)`, `TextField.Gaps`, `TextField.SpanColors`, `ShapedText.Gaps`; native `text::shapeTextWithGaps` and `writeTextQuads`' span parameters | Engine, editor | The languages' parts |

## Shader editing (2026-12-16)

ADR 0177. Settled by the owner (2026-12-16), but those marked as added
while building.

| Name | What it names | What it is |
|---|---|---|
| `SlangLanguage` | Editor class | A `.slang` file's language: highlighting, completion, colour squares |
| `ShaderWorkspace` | Editor workspace (tab kind `Shader`) | A shader edited as text, compiled as typed |
| "Edit Shader" | Asset opener title | Opens a shader in its tab |
| Added while building: `ShaderWorkspaceChecks` and the `launcher.jit.shader` test; `SlangLanguageTests`, `ShaderDiagnosticTests`; `ShaderDiagnostic`; `ShaderImporter.Check`; `Shell.SaveShader`; `ShaderWorkspace.Diagnostics`, `CompiledText`, `CompileDelay`; `CodeEditor.PickColor`'s `hasAlpha` | Editor, assets | The shader tab's parts |
| Create > Shader, `New Shader.slang` (type `NewShader`) | Assets panel item, default file and material names | A new material shader (owner-asked; names follow Create > UI Theme) |
| Added while building: `Shell.CreateShader`; the CMake target `crucible_editor_importers` | Editor, build | Create > Shader; the importers' copy beside the editor |

## 3D contacts from C# (2026-12-16)

3D's contacts had no C# call; games used the generated `Api.Contacts`.
Approved by the owner (2026-12-16) as 2D's name.

| Name | What it names | What it is |
|---|---|---|
| C# `Physics.Contacts(world, into)` | Physics plugin API | The contacts that began or ended during the frame's ticks, as `Physics2D.Contacts` |
| Added while building: `ContactTests` (Physics.Tests) | Tests | A landing and a trigger, read from C# |

## Crash reports (2026-12-17)

ADR 0178. Settled by the owner (2026-12-17), but those marked as added
while building.

| Name | What it names | What it is |
|---|---|---|
| `CrashReports`, `CrashReports.LastRunCrash`, `CrashReports.Folder` | Engine C# API (namespace `Crucible`) | The last run's crash note; where notes go |
| `crucible/Crash.h`, `crucible::crash`, `install`, `reportManaged`, `lastRunCrash`, `folder` | Native API | The handlers and what they found |
| `Crashes/`, `crash-<UTC time>.txt` and `.dmp` | Folder and file names | Where a package's and the editor's reports go |
| `--crash-reports <folder>` | Launcher option | Reports written there, for any run |
| `--game-arg check-crash=native\|abort\|managed`, `crashForTest` (internal) | Check argument, native test hook | A deliberate crash |
| Added while building: `check-crash=after-<kind>`, `CrashChecks`; `crash::keptReports`, `crash::reportNativeFault` (internal), `CrashReports.ReportIfNativeFault` (internal); the marker file `last-crash`; `LogInternal.h` (`log::recent`, `log::recentCount`, `log::writeToFileRaw`); `cmake/RunExpectingCrash.cmake`; the tests `launcher.<jit\|aot>.crash-<kind>`, `-report`, `-clean`, `CrashReportTests` | Engine, tests | The pieces around them |

## The schedule setup (2026-12-17)

ADR 0179. Settled by the owner (2026-12-17), but those marked as added
while building.

| Name | What it names | What it is |
|---|---|---|
| `ScheduleSetupAttribute` (`[ScheduleSetup]`), `IScheduleSetup`, `Configure(ScheduleBuilder builder)` | Engine C# API (namespace `Crucible.Loop`) | A game's or plugin's change to the frame |
| `BeginFrame`, `Input`, `FixedTick` (`PrePhysics`, `Physics`, `PostPhysics`), `Update`, `Animation`, `LateUpdate`, `RenderPrepare`, `RenderSubmit`, `EndFrame` (`Phases`) | The default phases | The frame's phases (ADR 0013, 0036) |
| Added while building: `ISystemRegistration.ConfigureSchedule`; `ScheduleBuilder.IgnoresMissingSystems` (internal); `CRU0008`; `EditorScheduleSetup`, `PlayParts.Of` (internal); the tests `PlayPartsTests`, `CppSystemsAreReplacedAndRemovedByName`, `TheScheduleSetupChangesTheFrameAfterEverySystemIsAdded`; the Walker check's `Frame`, `TakeTurns`, `Walker.Turns` | Engine, editor, tests | The pieces around them |

## The profiler (2026-12-17)

ADR 0180. Settled by the owner (2026-12-17), but those marked as added
while building.

| Name | What it names | What it is |
|---|---|---|
| `Profiler.Scope(name)` (namespace `Crucible.Diagnostics`) | Engine C# API | Times a scope until disposed |
| `ProfilerScope` (owner-settled 2026-12-18) | Engine C# type | The open scope `Profiler.Scope` returns, a `ref struct`; disposing it closes it |
| `CRUCIBLE_PROFILE_SCOPE(name)` (`crucible/Profiler.h`) | C++ macro | Times the rest of the block |
| "Profiler" | Editor panel (ID `Profiler`) | The timeline, frame strip, and memory |
| Slag `RenderGraphDesc::timePasses`, `RenderGraph::passTimings()`, `PassTiming` | Slag API (Slag ADR 0075) | GPU pass times |
| Added while building: `Profiler.IsRecording`; `crucible::profiler` (`nameId`, `nameText`, `begin`, `end`, `setRecording`, `recording`, `now`, `currentName`, `markFrame`, `addGpuPass`, `takeEvents`, `takeFrames`, `threadCount`, `threadName`, `droppedEvents`, `Scope`); the thread names "Main", "Worker N", "Thread N", "GPU graphics", "GPU compute"; the scope names "Job", "Render", "Record and submit passes", "*Phase* sync"; `ProfilerPanel`, `ProfilerHistory`, `ProfilerSample`; the tests `ProfilerTests`, `ProfilerHistoryTests`, `ProfilerChecks`, `launcher.jit.profiler` | Engine, editor, tests | The pieces around them |

## macOS (2026-12-18)

ADR 0181. Settled by the owner (2026-12-18), but those marked as added
while building.

| Name | What it names | What it is |
|---|---|---|
| `metallib` (owner-settled 2026-12-18) | Shader format name in `CRUCIBLE_SHADER_FORMATS`, shaderfax's `--formats`, the importer's formats | Metal code, Slag's `.slagmetal` |
| Added while building: `ShaderBinaryFormat::Metallib`; `MetalLibrary.h` (`makeSlagMetal`, `appendSlagMetalHeader`); `ShaderCompileOptions::metalSourceOnly`; `compiledEntryCode`; the `compileMaterialShader` overload taking options; `CRUCIBLE_SLAG_SHADER_DIR`, `CRUCIBLE_TEST_SHADER_DIR`; the tests "Engine shaders and materials compile to Metal source", "Metal shader code carries Slag's header", "Material parameters can't be arrays while Metal can't load them" | Engine, build, tests | The Metal shader path's pieces |
| `~/Library/Application Support/<Game>` (owner-settled 2026-12-18) | A packaged game's player data folder on macOS (`PlayerData.Folder`, the launcher's crash folder) | macOS's convention, as SDL's preferences folder |
| `~/Library/Application Support/Crucible/Editor` (owner-settled 2026-12-18, replaced 2026-12-19) | Where `cmake --install` put the editor on macOS | Until packaging made the editor an app bundle (ADR 0181 step 5); now `~/Applications/Crucible.app` |
| Added while building: `CRUCIBLE_INSTALL_APPLE` | Build | The install script's macOS switch |
| `<Project Name>.app` (owner-settled 2026-12-19) | A macOS package's app bundle, in `Build/MacOS/<JIT, AOT…>/` (`Project.AppBundleName`) | The project's name as typed, `/` and `:` replaced; the executable inside keeps the sanitized name |
| The executable in `Contents/MacOS`, everything else flat in `Contents/Resources` (owner's choice 2026-12-22, replacing everything in `Contents/MacOS`, 2026-12-19) | A package's and the installed editor's layout inside their bundles | What sits beside the executable on Windows and Linux; `codesign` takes every file in `Contents/MacOS` for code |
| Added while building: `ApplicationFolder` (`Current`, `Of`, `InBundle`), the launcher's `filesDirectory`, `Project.PackageExecutable`; `ApplicationFolderTests` | Engine and editor internals, tests | Where a bundle's files and executable are |
| "Bundle Identifier", `BuildSettings.BundleIdentifier` (owner-settled 2026-12-19); its default `com.example.<Executable>` | Build Settings field (the project file's `BundleIdentifier`), shown while MacOS is a platform | The game's `CFBundleIdentifier` |
| `~/Applications/Crucible.app` (owner-settled 2026-12-19) | Where `cmake --install` puts the editor on macOS; `--prefix` names the bundle | Replaces `~/Library/Application Support/Crucible/Editor`; settings stay in Application Support |
| `com.crucible.Editor` (owner-settled 2026-12-19) | The installed editor's bundle identifier | |
| Added while building: `AppIcon.icns` (`Packager.AppIconFile`), `Crucible.icns`; `Project.PackageRoot`; `Packager.DefaultBundleIdentifier`, `BundleIdentifierProblem`, `InfoPlist`, `SignAdHoc`, `IsMachOCode`; `IconFiles.Icns`, `MakeIcns`, `IcnsTypes`; `CRUCIBLE_INSTALL_VERSION`; `BuildSettingsPanel.BundleIdentifierField`, `BundleIdentifierHint`, `BundleIdentifierRow`; `AppBundleTests` | Files, editor, build, tests | The pieces around them |
| "macOS", `.github/workflows/macos.yml` (owner-settled 2026-12-22) | GitHub Actions workflow, started by hand | Builds, tests without a GPU, installs, and packages on a hosted Mac |
| Added while building: the jobs "macOS (Apple Clang, debug)" and "(…, release)", the artifacts `logs-debug` and `logs-release`; `NativeBuilder.MacDeploymentTarget`; BindGen's `Parser.MacSdk` | CI, editor, build | The pieces around them |
| Added while building (placeholders): `crucible.multisample` (`multisample.slang`), `loadSample` | The engine's own shaders | A stand-in for `Texture2DMS.Load` until Slang moves past 2026.24 |
| `GraphicsBackend.Metal`, `--backend metal` (owner-settled 2026-12-18) | The Metal backend in C#, the core, and the launchers' option | Slag's `Backend::Metal` |
| Added while building: `crucible.metal_view`; `otherBackend`, `toGraphicsBackend` (Render.cpp); `threadId` (Crash.cpp) | Core internals | A window's SDL Metal view property; backend helpers; the crash handler's thread ID |
| `PackagePlatform.MacOS`, shown as "MacOS" (owner-settled 2026-12-18) | Package platform: project files' `Platforms`, `Build/MacOS/…`, the Platforms row's toggle | macOS packages |
| One machine per other platform (owner's choice 2026-12-18); `EditorSettings.RemoteMachines` (the settings file's `RemoteMachines`, by platform), and the cards "Linux Machine", "Windows Machine", "MacOS Machine" (owner-settled 2026-12-18) | Setting, Build Settings cards | Replaces `RemoteMachine` and "Other Machine" (ADR 0146); an old setting is read as the other of Linux and Windows's |
| Added while building: `BuildSettingsPanel.RemoteCard` (`Section`, `Host`, `Editor`, `CheckConnectionButton`, `Status`), `RemoteFor`, `RemoteCardTitle`, `ToggleFor`, `PlatformToggles`, `MacOSToggle`; `SetRemoteMachine` and `CheckRemoteMachine` taking a platform; `ProjectTrash.MoveToMacTrash`; the test "Each platform keeps its own machine and the old one is the other platform's" | Editor, tests | The pieces around them |

## Asset info (2026-12-22)

ADR 0182. Settled by the owner (2026-12-22), but those marked as added
while building.

| Name | What it names | What it is |
|---|---|---|
| `AssetDatabase.LengthOf(asset)` | Editor C# API (namespace `Crucible.Assets`) | A clip's or sound's length in seconds |
| `AssetDatabase.BoundsOf(asset)` | Editor C# API | A model's smallest and largest corners |
| `AssetDatabase.PixelSizeOf(asset)` | Editor C# API | A texture's width and height in pixels |
| Added while building: `ImportedFacts` (internal), `TextureImporter.FileExtension` | Asset pipeline | What an imported file says; ".crtexture" |

## Foliage (2026-12-23)

ADR 0183. Settled by the owner (2026-12-23), before building.

| Name | What it names | What it is |
|---|---|---|
| `Foliage` | Official plugin | Grass and small ground cover |
| `GroundCover` | Component (plugin) | Marks a mesh as ground, and names what grows on it and where |
| `Trampler`: `Radius`, `Recovery` | Component (plugin) | Pushes plants aside within its radius, to stand again after that many seconds (fields settled 2026-12-23) |
| `.crfoliage` | Asset file | The layers of plants a ground grows |
| `.crdensity` | Asset file | How dense each layer is, seen from above |
| `.crfoliage` keys: `Layers`; `Name`, `Model`, `Material`, `Density`, `MinScale`, `MaxScale`, `MaxSlope`, `FollowSlope`, `ColorA`, `ColorB`, `ViewDistance`, `CastShadows`; `Clumps` with `Size`, `Height`, `Color`, `Turn`, `Lean` | File format (plugin) | One kind of plant, and how it clumps (settled 2026-12-23) |
| `LodMethod`: `Simplify`, `Thin` | Mesh import setting (core) | How levels of detail are made (settled 2026-12-23) |
| `Wind`: `Direction`, `Speed`, `Gusts`, `GustLength` | Component (core) | The scene's wind: where it blows toward, meters per second, how far gusts rise and fall (0 to 1), and meters between them (fields settled 2026-12-23) |
| `IVertexMaterial`, its `offset` | Shader interface (core) | A mesh material that moves its vertices |
| `VertexInput`: `position`, `origin`, `height`, `normal`, `uv0`, `uv1`, `color`, `random`, `data`, `time`, `wind` | Shader struct (core) | What `offset` is given (settled 2026-12-23) |
| `windAt(position)` | Shader function (core) | The wind at a place, gusts included (settled 2026-12-23) |
| `MaxOffset` | `.crmaterial` key | The furthest a material moves a vertex, in meters (settled 2026-12-23) |
| `MeshBatch`, `MeshBatchSource` | Core C++ API | Many copies of a mesh drawn together, and the callback a plugin adds them from |
| `InstanceBlock` | Core C++ API | Uploaded placings that batches draw from |
| `ForestBench` | Sample | The forest benchmark |
| Settled 2026-12-25: `crucible/MeshBatches.h`; `MeshPlacing`, `MeshPlacingDesc`, `placing()`; `MeshBatchGather`, `addMeshBatch`, `addMeshBatchSource`, `removeMeshBatchSource`; `createInstanceBlock`, `destroyInstanceBlock`; `MeshBatch`'s `block`, `first`, `count`, `boundsMin`, `boundsMax`, `largestScale`, `castsShadows`, `entity` | Core C++ API | What a plugin calls to draw mesh batches |
| Settled 2026-12-25, but for placeholders (`MaterialTypes.Type.MovesVertices`, `MaterialImporter.DefaultMaxOffset`): `MeshBatch`'s `data`; `MaterialTypes.Type.MovesVertices`; `MaterialImporter.DefaultMaxOffset` | Core C++ and engine C# API | A batch's four numbers for its material; whether a type implements `IVertexMaterial`; the 0.5 m a file leaves out |
| Added while building (placeholders): `.crfol`, `.crden`; `reloadFoliage`, `foliageStats`, `FoliageStats`; `FoliageImporter`, `DensityImporter`, `FoliageLayerData`, `DensityData` | Plugin files and API | What the two assets import to; reading them again, and what's placed; the importers and their data |
| Paint Foliage (**B**) | Viewport tool (plugin) | The brush (settled 2026-12-23) |
| Foliage | Panel (plugin) | The brush's settings, the map, and the layers (settled 2026-12-23) |
| Paint, Erase, Smooth, Fill; Size, Strength, Hardness; Shift erases, Ctrl smooths, **[** and **]** resize | Foliage panel and tool | What the brush does (settled 2026-12-23) |
| Start Full, Start Empty | Foliage panel buttons | Make a ground's density map (settled 2026-12-23) |
| `FoliageToon`, `FoliagePbr` | Material types, and a `.crmaterial` each (plugin) | Ready materials for plants (settled 2026-12-23) |
| `color`, `baseColor`, `roughness`, `bend`, `flutter`, `widen`, `rounding`, `translucency`, `farColor`, `farDistance` | Their parameters | As in `docs/manual/reference/foliage.md` (settled 2026-12-23) |
| `trample`; `foliageTrample` | Material parameter; shader function (plugin) | How far a plant gives way to a Trampler (settled 2026-12-23) |
| Settled 2026-12-25, but for placeholders (`FoliageStats.trampled`; ForestBench's `Wanderer`, `Wanderers`, and `wanderers`): `addBatchData` and the shader's `batchData()`; `FoliageStats.trampled`; ForestBench's `Wanderer`, `Wanderers`, and `wanderers` argument | Core C++ and shader API; plugin; sample | Numbers a mesh batch source adds to the frame for its materials; patches of pressed plants near the camera; the figures that walk through the grass |
| `Foliage` (`import Foliage;`); `foliageSway`, `foliageWiden`, `foliageRounding`, `foliageSettle` | Shader module and functions (plugin) | What they're made of (settled 2026-12-23) |
| `VertexInput`'s `tangent` and `ground`; `IVertexMaterial`'s `normal` | Shader API (core) | The vertex's tangent, the way its ground faces, and an optional normal (settled 2026-12-23) |
| Settled 2026-12-25, but for placeholders (`MeshPlacing`'s `turnGround`; ForestBench's `ShortGrass`, `TallGrass`, `DryGrass`, `Stem`, `Petals`): `FoliageToonShading`, `FoliagePbrShading`, their `translucency`; `hasTangents()`; `MeshPlacingDesc`'s `ground`, `MeshPlacing`'s `turnGround`; ForestBench's `ShortGrass`, `TallGrass`, `DryGrass`, `Stem`, `Petals` | Shader and C++ API; sample | The shading models; whether a mesh has tangents; a placing's ground |
| Settled 2026-12-25: New Foliage, Add Layer…, Delete Layer; Create > Foliage; the undo steps' names ("Paint Foliage", "Clear Foliage", "New Density Map", "Rename Layer") | Foliage panel and Assets panel | Make a `.crfoliage`; its layers |
| Added while building (placeholders): `groundSurface`, `groundUnder`, `groundAt`, `paintDensity`; `GroundSurface`, `GroundHit`, `DensityRect`; the ids `Foliage` (panel) and `Foliage.Paint` (tool); the test `launcher.jit.foliage` and its game argument `check-foliage` | Plugin internals | What the brush asks of the runtime; its check |
| Settled 2026-12-25: `MeshBatch`'s `drawn`, `shrinkOver` | Core C++ API | How many copies to draw, and over how many the last shrink away |
| Added while building (placeholders): `Meadow1` to `Meadow8`; the game argument `grass` (`foliage` or `entities`) | ForestBench | What its ground grows at each density; which way it's planted |
| Added while building (placeholders): `make_forest.py`; `ForestModels`; the game arguments `densities`, `frames`, `warmup`, `seed`, `capture`, `report`; `forest-bench.json`, `forest-bench.txt`; `tests/packaging/frame_bench.cmake`; the material type `Sway` and its `color`, `baseColor`, `bend`, `flutter`; the tests `samples.forest-bench-warm`, `samples.forest-bench` | Sample, its runner and tests | What makes, runs, and checks ForestBench, as PhysicsBench's |

## Hierarchy search (2026-12-23)

ADR 0184. The texts were settled by the owner (2026-12-25); the rest are
placeholders.

| Name | What it names | What it is |
|---|---|---|
| "Search" (the field's hint), "Clear the search", "No matches", "Nothing in this scene is named ... or has a component that is." | UI text | The Hierarchy's search |
| `HierarchyPanel.Search` | Editor C# API | Its text field |
| `search`, `search-hint`, `search-clear`, `holds-match` | Style classes | The field, its hint and clear button, and a parent shown only for what it holds |

## Particles (2026-12-23)

ADR 0185. Settled by the owner (2026-12-23), before building.

| Name | What it names | What it is |
|---|---|---|
| `Particles` | Official plugin | Fire, smoke, sparks, weather, and trails |
| `.crparticles` | Asset file | An effect: one or more emitters that play together |
| `ParticleEffect`: `Effect`, `PlayOnStart` | Component (plugin) | Plays an effect where its entity is |
| `Effects.Play(effect, position, rotation)` | C# API (plugin) | Plays an effect once, without an entity |
| `Ribbon` | Component (plugin) | A trail through where its entity has been |
| `ParticleUnlit`, `ParticleToon` | Material types (plugin) | Fire and magic; smoke and dust |
| `softEdge` | Shader function (core) | Fades a blended surface where it meets something solid |
| `IParticleMaterial` | Shader interface (core) | A blended material particles can be drawn with |
| `Curve`, `ColorRamp` | Value types | A number, and a color, that change over a life |
| `ParticleBatch`, `ParticleBatchSource` | Core C++ API | Quads drawn together, and the callback a plugin adds them from |
| `EffectsBench` | Sample | The particle benchmark |
| Added while building (placeholders): `make_effects.py`; `EffectModels`; the game arguments `particles`, `frames`, `warmup`, `capture`, `report`; the material types `GlowingParticle`, `LitParticle`; `effects-bench.json`, `effects-bench.txt`; `tests/packaging/frame_bench.cmake` (was `forest_bench.cmake`) | EffectsBench | Its files, arguments, and looks |
| Settled 2026-12-25, but for placeholders (`DrawList`'s `particles` and `particleQuads`, `ParticleDraw`; `MaterialTypes.Type.TakesParticles`): `crucible/ParticleBatches.h`; `ParticleQuad`, `ParticleQuadDesc`, `particleQuad()`; `ParticleFacing` (`Camera`, `Along`, `Flat`); `ParticleBatchGather`, `viewDepth()`, `addParticleBatch`, `addParticleBatchSource`, `removeParticleBatchSource`; `DrawList`'s `particles` and `particleQuads`, `ParticleDraw`; `MaterialTypes.Type.TakesParticles` | Core C++ and engine C# API | A quad and how it's packed, which way quads face, and a source's callbacks |
| Settled 2026-12-25, but for placeholders (`ViewConstants`' `sceneDepth`, `sceneDepthSamples`): `SurfaceData`'s `additive`; `SurfaceInput`'s `particle`, `ParticleInput` (`age`, `random`, `frameBlend`); `ViewConstants`' `sceneDepth`, `sceneDepthSamples` | Shader API (core) | How much of a surface adds light, and what a material learns about its particle |

The settings of an emitter, and what `Play` returns, settled by the owner
(2026-12-24), in step 3:

| Name | What it names | What it is |
|---|---|---|
| `Emitters`: `Name`, `Space` (`World`, `Local`), `MaxParticles` | `.crparticles` | The emitters; whether the living are left behind; the most alive |
| `Emission`: `Delay`, `Duration`, `Looping`, `Rate`, `Bursts` (`Time`, `Count`) | Group | When particles are made |
| `Shape`: `Kind` (`Point`, `Sphere`, `Cone`, `Box`, `Ring`), `Radius`, `Angle`, `Size`, `SurfaceOnly` | Group | Where, and which way they go |
| `Start`: `Lifetime`, `Speed`, `Size`, `Turn`, `Spin`, `Color` | Group | What each begins with: a value, or two for a range |
| `OverLife`: `Size`, `Speed`, `Spin`, `Opacity`, `Color` | Group | Times that, as smooth curves of `[time, value]` and a color ramp |
| `Forces`: `Gravity`, `Drag`, `Wind`, `Turbulence`, `TurbulenceSize` | Group | What else moves them |
| `Look`: `Material`, `Facing` (`Camera`, `Along`, `Flat`), `Stretch`, `Sorted`, `Columns`, `Rows`, `FrameRate`, `RandomFrame` | Group | How they're drawn |
| `PlayingEffect`: `Move`, `Stop`, `IsPlaying` | C# type (plugin) | What `Effects.Play` returns |
| `Effects.Play(world, entity)`, `Effects.Stop(world, entity)` | C# API (plugin) | An entity's own effect |
| Added while building (placeholders): `.crpar`; `ParticlesImporter`, `ParticlesImportSettings`, `EmitterData`, `EmitterBurstData`, `EmitterFacing`, `ValueRange`; the systems `Particles.Step` and `Particles.Time`; `launcher.jit.particle-effects` and `ParticlesChecks` | Plugin and engine C# API | An entity's own effect asked about; a curve's and a ramp's parts; the importer and its data |
| Settled 2026-12-25: `SystemDesc::stop` | Core C++ API | What a C++ system runs as its schedule stops |
| Added while building (placeholders): `EffectAssets`; the effects Campfire, Rain, Sparks; the materials FireGlow, SoftSmoke, SparkGlow, RainStreak; the game arguments `settle` and `as=entities` | EffectsBench | Its effects and arguments |
| `CrowdBench` | Sample | The crowd benchmark (ADR 0192) |
| Settled by the owner (2026-12-26): `make_crowd.py`; `CrowdPrefabs` (`Toon`, `Realistic`); the models, prefabs, and state machines `FigureToon` and `FigureRealistic`, their parameter `Speed` and states `Idle` and `Walk`; `Square`; `Crowd.crscene`; the game argument `crowds`, and `settle` as EffectsBench's; `crowd-bench.json`, `crowd-bench.txt` | CrowdBench | Its files and arguments |
| `SponzaBench` | Sample | The light benchmark (ADR 0193) |
| Settled by the owner (2026-12-26): `fetch_sponza.py`, `make_sponza.py`, `sponza.sha256`; `Sponza.crscene`; the game argument `lights`; `sponza-bench.json`, `sponza-bench.txt` | SponzaBench | Its files and arguments |
| `GlassBench`; `make_glass.py`, `Greenhouse.crscene`; the models `Greenhouse` and `Pane`; the materials `Glass`, `Paint`, `Wood`, `Terracotta`, `Stone`, `Grass`; the game arguments `panes`, `frames`, `warmup`, `capture`; `glass-bench.json`, `glass-bench.txt`; `samples.glass-bench`. Settled by the owner (2026-12-26) | Sample | The glass benchmark (ADR 0195) |

The particle materials' settings, settled by the owner (2026-12-24), in step 4:

| Name | What it names | What it is |
|---|---|---|
| `color`, `baseColor`, `softDistance`, `smoothFrames`, `nearDistance`, `dissolve` | `ParticleUnlit`, `ParticleToon` | Tint; texture; the soft edge's depth; a blended flipbook; fading near the camera; eaten away as opacity falls |
| `brightness`, `additive` | `ParticleUnlit` | Times the color; how much it adds light |
| `rounding`, `translucency` | `ParticleToon` | How round it's shaded; light through from behind. As FoliageToon's |
| Settled 2026-12-25, but for placeholders (the ready materials' names): `Particles.slang`'s `particleTexture`, `particleDissolve`, `particleNearFade`, `particleRounding`, `ParticleUnlitShading`, `ParticleToonShading`; the ready materials `ParticleUnlit` and `ParticleToon`; `ParticleInput`'s `across` | Shader API (plugin and core) | The parts for a game's own shaders; where a pixel is on its particle |

The editor for effects, settled by the owner (2026-12-24), in step 5:

| Name | What it names | What it is |
|---|---|---|
| `Create > Particle Effect` | Assets and Hierarchy menus | Makes an effect, `New Particle Effect.crparticles`; an entity with one |
| `Edit Particle Effect` | Asset's and component's menus | Opens an effect's tab |
| `Play Effects` | View menu | Whether every effect in the scene plays, not only the selected |
| `sparkles`, `aperture` | Icons | A `ParticleEffect` and a `.crparticles`; a `PostProcess`, which had `sparkles` |
| `Workspace.InspectorContent`, `InspectorTitle`, `InspectorTitleDetail` | Editor C# API | What the Inspector shows while a tab is worked in, and its heading ("Properties > Fire") |
| `SplitPanel`: `Add(part, share)`; `Workspace.Arrange(split)` | Editor C# API | A box of parts with dividers to drag, named, to lay out a tab in any shape |
| `CurveGraph`, `ColorRampEditor` | Editor C# API | Controls for `Curve`s and a `ColorRamp` |
| Settled 2026-12-25: `CurveLine`; `EditorScene.AddIcon`, `AddViewportControls`; `EditorContext.IsPlaying`; `Workspace.Unsaved`, `UnsavedWork`; `PreviewView.ShowsGrid`, `ShowsOverdraw` | Editor C# API | One curve on the graph; what a plugin puts in the Viewport; a tab's own unsaved work |
| `exports.components` | Test | Whether C++ modules get the ID of every engine component; `cmake/CheckLinkedComponents.cmake` |
| `Wind`, `Wind speed` | The effect's tab | The preview's wind, and its slider |
| `Edit UI Theme`, `Edit UI Layout`, `Edit Animation State Machine` | Asset menus | Open those editors; they said "Open in Edit …" |
| Settled 2026-12-25: the tab's labels: Restart, Pause, Frame, Overdraw, "+ Add", "+ Burst", Duplicate, Delete, Emitters, "142 alive, covers 3.2×", "particles over a pixel"; its settings' names, the file's with spaces (`Shape` for `Kind`, `Box Size` for `Size`, `Eddy Size` for `TurbulenceSize`) | The effect's tab | What it says |
| Added while building (placeholders): the render step `Overdraw`; `setSurfaceOverdraw`; `stepEditedEffects`, `restartEditedEffects`, `changeParticles`, `effectCost`, `EffectCost`; `launcher.jit.particle-editor`, `ParticleEditorChecks` | Core and plugin C++, tests | The heat view; effects outside a running game; the checks |

Ribbons, settled by the owner (2026-12-24), in step 6:

| Name | What it names | What it is |
|---|---|---|
| `Ribbon`: `Material`, `Duration`, `Width`, `Color`, `Tint`, `Facing`, `TextureLength`, `Emitting`, `Window`, `WidthOverLife`, `OpacityOverLife`, `ColorOverLife` | Component (plugin) | A trail through where its entity has been; how it looks from the entity to its tail, and when it's left |
| `SmallCurve` (`MostPoints`, `Points`, `Evaluate`), `SmallColorRamp` (`MostStops`, `Stops`, `Evaluate`) | Value types | A `Curve` and a `ColorRamp` a component can hold: up to 8 points |
| `RibbonFacing`: `Camera`, `AxisX`, `AxisY`, `AxisZ` | Enum (plugin) | How its width lies |
| `Ribbons.Clear(world, entity)` | C# API (plugin) | Removes a trail at once |
| `line-squiggle` | Icon | A `Ribbon` |
| `ParticleBatch::strip`, `ParticleStripDesc`, `particleStripPoint()` | Core C++ API | A batch that's a strip through points, and one of them |
| `DrawerContext.Curves((field, name), …)` | Editor C# API | One graph for a component's curve fields, over its ramps |
| Settled 2026-12-25: `crucible/SmallCurve.h` with C++'s `CurvePoint` and `ColorStop` | Core C++ API | The same types' layout for native code |
| Added while building (placeholders): `Trail`, `clearRibbon`, `showRibbonSamples` | Plugin C++, internal | A ribbon's places and strips; what `Ribbons.Clear` and the editor's sample call |

2D effects, settled by the owner (2026-12-25), before building:

| Name | What it names | What it is |
|---|---|---|
| `ParticleEffect2D`: `Effect`, `PlayOnStart`, `SortingLayer`, `OrderInLayer` | Component (plugin) | Plays a 2D effect where its entity is, and where it sorts among the sprites |
| `.crparticles2d` | Asset file | A 2D effect |
| `Effects.Play2D(effect, position, sortingLayer, orderInLayer, rotation, seed)` | C# API (plugin) | Plays a 2D effect once, without an entity |
| `PlayingEffect.Move(Vector2)`, `Move(Vector2, float)` | C# API (plugin) | Moves a 2D effect played from code |
| `Particle Effect 2D`, `Edit Particle Effect 2D`, `Create Particle Effect 2D`, `New Particle Effect 2D` | Editor wording | Its tab, its menu entry and button, an undo step, and a new file |
| `Circle`, `Fan`, `Rectangle`, `Rectangle Size`, `Edge Only`, `Texture`, `In Front` (`Newest`, `Oldest`), `Unlit`, `Material Data` | Emitter settings | What 2D's emitters have that 3D's don't; keys `Size`, `EdgeOnly`, `Texture`, `InFront`, `Unlit`, `MaterialData` |
| `.crpar2d` | Imported file | A 2D effect in a build |
| `Move Emitter` | Undo step | An emitter dragged elsewhere in the list |
| `SpriteTexture::pixelsPerUnit` | Core C++ API | A texture's pixels per unit, its import setting |
| `SpriteRun::ownPlacing` | Core C++ API | Each quad of a run has its own place, tint, and data |
| `Particles2DImporter`, `EmitterShape2D`, `EmitterFacing2D`, `EmitterInFront`, `Emitter2DInfo`, `spriteOverdraw.slang` | Internal | The importer; the settings' types; the heat view's shader for sprites |
| `addSpriteOverdraw`, `snapToGrid`, `SpriteDraw::picked`, `swirl2D`, `startOf2D`, `scaleOf2D`, `Standing`, `standingOf`, `Look`, `spriteOf`, `toLinear`, `showing`, `sprites`, `artPixelOf`, `pictureOf`, `gatherSprites`, `Seen`, `seenAs`, `playEffect2D`, `whiteDescriptor` | Internal C++ | 2D effects, moved and drawn |
| `EmitterList`, `EmitterGrip`, `MoveEmitter`, `EmitterData.Plain`, `Rising`, `Is2D`, `Identity`; `Draw2D`, `DrawShapes2D`, `CreateEntity2D`; `Particles2DTests.cpp` | Internal C#; a test file | The tab's list, dragged by its grips; 2D's part of the editor |

After the owner's review (2026-12-25), settled before building:

| Name | What it names | What it is |
|---|---|---|
| `glare`, `lightBySide` | `FoliagePbr`; both foliage materials | How strongly a low sun is mirrored; lit by the side seen (ADR 0183) |
| `Effects.IsPlaying(world, entity)`; the `Crucible.Animation` namespace; `CurvePoint`, `ColorStop`, `Evaluate` | C# API | As built (ADR 0185) |
| `wheat-off` | Icon | A `Trampler` |

## Teleports, and a world's time (2026-12-25)

ADRs 0187 and 0183. Settled by the owner.

| Name | What it names | What it is |
|---|---|---|
| `Transforms.Teleport(world, entity, position)`, with a rotation or angle | C# API | Moves an entity somewhere in the world at once |
| `scenes::teleport`, `teleportCount(world)`, `teleportedSince(world, entity, count)` | Core C++ API | The same, and how what follows entities finds out |
| `crucible/WorldTime.h`: `worldTime`, `advanceWorldTime`, `releaseWorldTime`; the system `Render.WorldTime` | Core C++ API | A world's own time: the game's, or the clock's |
| `BlowingWind`, `blowingWind(world)`, `windStrength(wind, position)`, `windPeriod` | Core C++ API, `crucible/Wind.h` | Every `Wind` blended, and how hard it blows at a place |
| Added while building (placeholders): `MaterialParameterKind.Bool`, `teleportLocal`, `teleport2D`, `hitboxes::forgetTeleported`, `fixBoolLoads` | Internal | A material's `bool`; what C#'s and the hitbox systems call; Metal's workaround |

## Project Settings (2026-12-25)

ADR 0186. Settled by the owner, before building.

| Name | What it names | What it is |
|---|---|---|
| Project Settings; File > Project Settings… | Window and menu item | The project's settings, by section |
| `[ProjectSettings("…")]`, `ProjectSettings.Get<T>()` | C# API | Declares a plugin's or game's section, and reads it |
| `Settings` | `.crproject` key | Each section's values, by its name |
| `FoliageSettings`: `TrampleDistance`, `TramplePatches` | Foliage's section | How far from the camera, and how many patches, plants are pressed |
| `ProjectSettingsAttribute.Name`, `RuntimeSettings.Settings`, `ProjectFile.Settings`, `SettingsValues` | C# API | The section's name; every section's values, as the game and the file have them |
| `EditorContext.SettingsChanged` | C# editor API | Something in the window changed |
| `ProjectSettingsPanel`, `Project.Change`, `ProjectSettingsStep`, `SortingLayerRewrite`, `ProjectSettingsChecks`, `launcher.jit.project-settings`, `FoliageSettingsSystem`, `setTrampling` | Internal | The window, saving, undo, scenes following a moved layer, and the checks |
| `DeclaredSettings`, `SettingsValues.Sections`, `LayerList`, `LayerRow`, `LayerGrip`, `LayerNameField`, `Trampling::limit` | Internal | A section code declares; the sections in the file; the Sorting Layers page's parts; the trample settings in C++ |

## Naming new assets, and materials that work (2026-12-26)

ADRs 0188 and 0089. Settled by the owner: the first four before building, the rest before committing.

| Name | What it names | What it is |
|---|---|---|
| `EditorAssets.AddCreate(path, fileName, create)` | C# editor API | A Create item whose file is named first |
| `[MaterialFor(…)]`, `CRUCIBLE_HINT_MATERIAL_FOR(…)` | C# and C++ API | What an asset field's material is used for |
| `MaterialUse`: `Mesh`, `Sprite`, `Particle` | C# API | The uses |
| `EditorAssets.IsMaterialFor(material, use)` | C# editor API | Whether a material works for one |
| `MaterialForAttribute.Use`, `SerializedField.MaterialFor` | C# API | What the attribute was given, and the field's |
| `NameNew`, `NewAsset`, `AssetTile.New`, `FreeAssetPath`, `NewNameProblem`, `ShaderNameProblem`, `ImporterNameFor`, `CreateFoliageAt` | Internal | A new tile, what it will make, and the names it can have |

## 2D ribbons, animation windows, and sections (2026-12-26)

ADR 0189. Settled by the owner. The older names in the tables above are
history where this one replaces them.

| Name | What it names | What it is |
|---|---|---|
| Animation Window (was Window) | The term, everywhere | A named span of a clip |
| `AnimationWindow` (was `Window`) | Field of `Hitbox`, `Hitbox2D`, `Ribbon`, `Ribbon2D` | The one it's on in |
| `Animator.ActiveAnimationWindows`, `ActiveAnimationWindow`; C++ `activeAnimationWindows` (were `OpenWindows`, `OpenWindow`, `openWindows`) | C# and C++ API | Those open now |
| `AnimationWindowOpen`, `AnimationWindowClose` (were `WindowOpen`, `WindowClose`) | `AnimationEventKind` | One opening, one closing |
| `[AnimationWindowName]`, `CRUCIBLE_HINT_ANIMATION_WINDOW` (were `[WindowName]`, `CRUCIBLE_HINT_WINDOW`) | C# and C++ API | A field holding one's name |
| `AnimationWindows` (was `Windows`), `ClipAnimationWindowSettings`, `SpriteClipAnimationWindowSettings`, C++ `ClipAnimationWindow` | Import settings and clip files | A clip's |
| Animation Windows, Add Animation Window; "Animation Window", "Animation Window 2" | Sprite Sheet Editor | The list, its button, and what new ones are called |
| `CRUCIBLE_FORMERLY_NAMED("…")` | C++ API | C#'s `[FormerlyNamed]` |
| `animatorOf2D` | C++ API | Whose animation windows a 2D entity listens to |
| `Ribbon2D`; `RibbonFacing2D`: `Path`, `AxisX`, `AxisY` | Component and its enum | A 2D trail, and how its width lies |
| `MaterialDataOverLife`, `Unlit` | Fields of `Ribbon2D` | The material's value along it; whether 2D lights leave it alone |
| `UseSpriteLayer` | Field of `Ribbon2D`, `ParticleEffect2D` | Sorted as the nearest sprite is |
| `[Section("…")]`, `CRUCIBLE_HINT_SECTION("…")`, `DrawerContext.Section` | C# and C++ API | A section that folds |
| Over life, Look, Sorting | Inspector | The ribbons' sections |
| `SpriteRun::strip`, `SpriteRun::behindSprite`, `spriteStripPoint`, `SpriteStripDesc` | C++ API | Strips among the sprites |
| `AssetDatabase.AnimationWindowNames`, `SerializedField.Section`, `SerializedField.IsAnimationWindowName` | C# API | Every name in the project; what a field's marks said |
| `InspectorSection`, `SectionRow`, `WrappedRow`, `Ribbon2DDrawer`, `ParticleEffect2DDrawer`, `RibbonSettings`, `SortPlace`, `sortPlaceOf`, `spriteFor`, `gatherRibbons2D`, `layRibbonSample`, `ribbonPoint`, `spriteActiveAnimationWindows`, `stripVertex`, `stripTexture` | Internal | |

## Plugins in the Assets panel (2026-12-26)

ADR 0190. Settled by the owner.

| Name | What it names | What it is |
|---|---|---|
| Show in Assets | File > Plugins | The tick that shows all of a plugin in the Assets panel |
| `SharedAssets`; `PluginManifest.SharedAssets` | `.crplugin` | Folders of its assets that show for everyone |
| `ShownPlugins`; `EditorSettings.ShownPlugins`, `SetShownPlugins` | Editor settings | The plugins ticked, by project |
| `Plugin.Shares` | C# API | Whether it shares a folder |
| `AssetsPanel.CanMakeIn`, `Shell.ShowsAll` | Internal | Whether something can be made in a folder; whether a plugin is ticked |

## Sharing plugins with C++, and the C++ tools (2026-12-26)

ADR 0191. Settled by the owner.

| Name | What it names | What it is |
|---|---|---|
| Build Plugins…, `File.BuildPlugins` | Command, window | Builds the plugins ticked into a folder |
| "Built Glow into …, with its C++ as source" | Log message | What Build Plugins did |
| "Built 3 plugins", "Built 2 plugins, Glow didn't build" | Status bar | Several built at once |
| Editor Settings…, `File.EditorSettings` | Command, tab | The person's own settings |
| C++ Tools: Compiler, CMake, Ninja, Clang | Editor Settings | The tools C++ is built with |
| "There's no file here", "This isn't Visual Studio's cl.exe", "There's no libclang beside it" | Editor Settings | What's wrong with a path |
| "CppTools": "Compiler", "CMake", "Ninja", "Clang" | Editor settings file | The paths set |
| `EditorSettings.CppTools`, `CppTools` | C# | The paths set, and finding the tools |
| `EditorSettingsPanel` | Internal | The tab |
| "CMake wasn't found, so this project's C++ can't be built. …" | Window | What's missing, as a project opens |
| "Can't build Glow.Native: CMake wasn't found", "Build Plugins: …, and Glow has C++ code", "Can't build: …, and the game has C++ code", "…, and NativeAOT packages need it" (or "them") | Log messages | The same, as something can't be built |
| `BuildPluginsDialog`, `FoundCppTools`, `FoundTool`, `ToolProblem` | Internal | The Build Plugins window; what the search found, and what's wrong with one |
| `samples.native-compiled-package`, `samples.native-compiled-package-aot` | Tests | A game packaged with built plugins that have C++ |

Importing off the frame's thread (ADR 0194), settled by the owner (2026-12-26):

| Name | Where | What it is |
|---|---|---|
| `ProgressBar` (`Value`, `Fill`), `ProgressFill` | Engine C# API, styles | A bar filled by how far something has got, and its filled part |
| "Importing assets", "41 of 70" | Window | How an import is going |
| Settled by the owner (2026-12-26): `launcher.jit.importing`, `check-importing`, the style class `import-file` | Tests, editor style | The import's check; the file's line in the window |

Moving many characters at once (ADR 0196), settled by the owner (2026-12-27):

| Name | Where | What it is |
|---|---|---|
| `CharacterController.MoveAll` (`characters`, `displacements`, `seconds`, `results`); `physics::controller::moveAll` | C# API; native, internal | Moves many characters at once |
| "5 characters but 4 displacements: each character needs its own", "5 characters but room for 3 results", "entity *n* is listed twice: a character moves once in a call" | Exceptions | What it refuses |
| `MoveAllMatchesMovingEachInTurn`, `MoveAllRefusesListsThatDontMatch` | Tests | |

Levels of detail that count shading (ADR 0043), settled by the owner (2026-12-27):

| Name | Where | What it is |
|---|---|---|
| `lodNormalWeight` (3) | Importer, internal | How much normals count against shape when simplifying |
