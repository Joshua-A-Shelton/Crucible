add_executable(crucible_native_tests
    Main.cpp
    ArchiveLayerTests.cpp
    AudioContractTests.cpp
    AudioEffectTests.cpp
    AudioPauseTests.cpp
    AudioSchedulingTests.cpp
    BinaryFileTests.cpp
    CoreTests.cpp
    DebugLineTests.cpp
    SkinningTests.cpp
    SkinnedCullingTests.cpp
    DrawListTests.cpp
    MeshBatchTests.cpp
    MovingMaterialTests.cpp
    ParticleBatchTests.cpp
    Particles2DTests.cpp
    ParticlesPluginTests.cpp
    ParticleMaterialTests.cpp
    EditorStepsTests.cpp
    EcsTests.cpp
    InputSourceTests.cpp
    InputTimingTests.cpp
    ContactEventTests.cpp
    CrashReportTests.cpp
    ConvexColliderTests.cpp
    MeshColliderTests.cpp
    Chain2DTests.cpp
    FoliageMaterialTests.cpp
    FoliageTests.cpp
    TramplingTests.cpp
    Tilemap2DTests.cpp
    InputActionTests.cpp
    CharacterController2DTests.cpp
    Joint2DTests.cpp
    Hitbox2DTests.cpp
    Physics2DBodyTests.cpp
    Physics2DContactTests.cpp
    Physics2DQueryTests.cpp
    PhysicsBodyTests.cpp
    CharacterMoveTests.cpp
    DistanceJointTests.cpp
    FixedJointTests.cpp
    HingeJointTests.cpp
    JointDriveTests.cpp
    JointLifetimeTests.cpp
    SphericalJointTests.cpp
    CharacterStepTests.cpp
    CharacterGravityTests.cpp
    RaycastTests.cpp
    ShapeCastTests.cpp
    OverlapTests.cpp
    QueryFilterTests.cpp
    PhysicsInterpolationTests.cpp
    PhysicsSyncTests.cpp
    MixerTests.cpp
    MusicTests.cpp
    SpatialAudioTests.cpp
    JobTests.cpp
    LightTests.cpp
    LogTests.cpp
    MaterialTests.cpp
    MathTests.cpp
    MemoryTests.cpp
    Transform2DTests.cpp
    PhysicsContractTests.cpp
    PlatformTests.cpp
    ProfilerTests.cpp
    RenderAssetReloadTests.cpp
    RenderAssetsTests.cpp
    RenderCommandsTests.cpp
    RenderScheduleTests.cpp
    RenderTests.cpp
    SpriteTests.cpp
    ResultTests.cpp
    ShaderTests.cpp
    ShadowTests.cpp
    SimdTests.cpp
    SystemsTests.cpp
    TextTests.cpp
    OutlineTests.cpp
    PostProcessTests.cpp
    TransformTests.cpp
    TransparencyTests.cpp)

crucible_set_compile_options(crucible_native_tests)
crucible_use_d3d12_agility(crucible_native_tests)
# Tests build without exceptions too (ADR 0030); doctest's REQUIRE then ends
# the run on failure instead of throwing.
target_compile_definitions(crucible_native_tests PRIVATE DOCTEST_CONFIG_NO_EXCEPTIONS_BUT_WITH_ALL_ASSERTS)
# The renderer's internal headers, for the GPU tests' hooks, and the mirrors they
# include (shared.g.h).
target_include_directories(crucible_native_tests PRIVATE "${PROJECT_SOURCE_DIR}/src/native/core"
    "${PROJECT_BINARY_DIR}/src/native/core/shaders")
# SDL directly too: the platform tests push synthetic SDL events.
target_link_libraries(crucible_native_tests PRIVATE crucible::core_static SDL3::SDL3-static doctest::doctest)
# The official Tilemaps plugin's module (ADR 0138), for its drawing and
# collision tests: started by them, as its module's start would.
target_link_libraries(crucible_native_tests PRIVATE Tilemaps_Native_static)
target_include_directories(crucible_native_tests PRIVATE "${PROJECT_SOURCE_DIR}/plugins/Tilemaps/Native")
# The official Foliage plugin's (ADR 0183), likewise.
target_link_libraries(crucible_native_tests PRIVATE Foliage_Native_static)
target_include_directories(crucible_native_tests PRIVATE "${PROJECT_SOURCE_DIR}/plugins/Foliage/Native")
# The official Particles plugin's (ADR 0185), likewise.
target_link_libraries(crucible_native_tests PRIVATE Particles_Native_static)
target_include_directories(crucible_native_tests PRIVATE "${PROJECT_SOURCE_DIR}/plugins/Particles/Native")
# The official Physics2D and CharacterController2D plugins' (ADR 0159), for
# the Box2D tests: registered by them (registerPhysics2D,
# registerCharacterController2D), as their modules' starts would.
target_link_libraries(crucible_native_tests PRIVATE Physics2D_Native_static CharacterController2D_Native_static)
target_include_directories(crucible_native_tests PRIVATE "${PROJECT_SOURCE_DIR}/plugins/Physics2D/Native"
    "${PROJECT_SOURCE_DIR}/plugins/CharacterController2D/Native")
# The official Physics and CharacterController plugins' (ADR 0156), for
# their Box3D and character tests: registered by them (registerPhysics,
# registerCharacterController), as their modules' starts would.
target_link_libraries(crucible_native_tests PRIVATE Physics_Native_static CharacterController_Native_static)
target_include_directories(crucible_native_tests PRIVATE "${PROJECT_SOURCE_DIR}/plugins/Physics/Native"
    "${PROJECT_SOURCE_DIR}/plugins/CharacterController/Native")
# The shader toolchain's test shader (ADR 0047), with its C++ mirror here and
# its C# mirror for Crucible.Engine.Tests.
crucible_add_shader(crucible_native_tests SOURCE shaders/LayoutProbe.slang
    CS_OUTPUT_DIR "${CRUCIBLE_GENERATED_DIR}/managed/shaders")
add_dependencies(crucible_managed crucible_native_tests_shader_LayoutProbe)
# The camera's test shader (ADR 0050).
crucible_add_shader(crucible_native_tests SOURCE shaders/ViewProbe.slang)
# The batched command API's test shader (ADR 0058).
crucible_add_shader(crucible_native_tests SOURCE shaders/StepProbe.slang)
# Noto Sans (SIL Open Font License, fonts/OFL.txt), for the text tests.
target_compile_definitions(crucible_native_tests PRIVATE CRUCIBLE_TEST_FONT_DIR="${CMAKE_CURRENT_SOURCE_DIR}/fonts")
# A game's material shader (ADR 0052), compiled as the Shader importer does.
crucible_add_shader(crucible_native_tests SOURCE shaders/TestMaterials.slang MATERIALS)
crucible_add_shader(crucible_native_tests SOURCE shaders/TestMovingMaterials.slang MATERIALS)
# Particles' (ADR 0185).
crucible_add_shader(crucible_native_tests SOURCE shaders/TestParticles.slang MATERIALS)
# A game's sprite material shader (ADR 0171).
crucible_add_shader(crucible_native_tests SOURCE shaders/TestSpriteMaterials.slang MATERIALS)
# The Foliage plugin's shader, the same way (ADR 0183).
crucible_add_shader(crucible_native_tests SOURCE "${PROJECT_SOURCE_DIR}/plugins/Foliage/Assets/Foliage.slang" MATERIALS)
# The Particles plugin's, likewise (ADR 0185).
crucible_add_shader(crucible_native_tests SOURCE "${PROJECT_SOURCE_DIR}/plugins/Particles/Assets/Particles.slang" MATERIALS)
# The SpriteEffects plugin's shader, as projects import it (ADR 0171).
crucible_add_shader(crucible_native_tests SOURCE "${PROJECT_SOURCE_DIR}/plugins/SpriteEffects/Assets/SpriteEffects.slang"
    MATERIALS)

# SDL's offscreen driver makes real windows that are never shown, so the tests
# need no display (Windows over SSH has none).
# ADD_LABELS turns test suites into labels: "gpu" tests need a Slag device.
# Test names must not contain commas: doctest's label lookup passes the name
# to --test-case unescaped, where a comma separates filters, so the test
# silently loses its labels.
doctest_discover_tests(crucible_native_tests ADD_LABELS 1
    PROPERTIES LABELS native ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen")

# The importers (ADR 0042), editor-only: their own executable, so the core's
# tests never link them.
add_executable(crucible_importers_tests Main.cpp FbxImportTests.cpp MeshImportTests.cpp ShaderCompilerTests.cpp
    SkinImportTests.cpp ClipImportTests.cpp PoseTests.cpp LayerTests.cpp AnimationStateMachineTests.cpp BlendSpaceTests.cpp
    SpriteAnimationTests.cpp AnimationEventTests.cpp RootMotionTests.cpp IkTests.cpp TextureImportTests.cpp SoundImportTests.cpp AdpcmTests.cpp
    VorbisStreamingTests.cpp CollisionCookingTests.cpp BoneAttachmentTests.cpp HitboxTests.cpp RibbonTests.cpp AsyncLoadTests.cpp)
crucible_set_compile_options(crucible_importers_tests)
# ufbx's sample files (ADR 0044) are the FBX tests' models.
target_compile_definitions(crucible_importers_tests PRIVATE DOCTEST_CONFIG_NO_EXCEPTIONS_BUT_WITH_ALL_ASSERTS
    CRUCIBLE_UFBX_DATA_DIR="${ufbx_SOURCE_DIR}/data"
    CRUCIBLE_WALKER_DIR="${PROJECT_SOURCE_DIR}/samples/Walker/Project/Assets/Models"
    CRUCIBLE_SHADER_LIBRARY_DIR="${CRUCIBLE_SHADER_LIBRARY_DIR}"
    CRUCIBLE_SLAG_SHADER_DIR="${CRUCIBLE_SLAG_SHADER_DIR}"
    CRUCIBLE_TEST_SHADER_DIR="${CMAKE_CURRENT_SOURCE_DIR}/shaders"
    CRUCIBLE_SOUNDS_DIR="${CMAKE_CURRENT_SOURCE_DIR}/data/sounds")
target_include_directories(crucible_importers_tests SYSTEM PRIVATE "${stb_SOURCE_DIR}") # stb_image_write, to make test images
target_link_libraries(crucible_importers_tests PRIVATE crucible_importers_static doctest::doctest)
# The importers' internal headers (MetalLibrary.h), for what they don't export.
target_include_directories(crucible_importers_tests PRIVATE "${PROJECT_SOURCE_DIR}/src/native/importers")
# The Physics and CharacterController plugins (ADR 0156): the import
# extension's cooking, and the colliders, hitboxes, and characters the
# importers' tests drive.
target_link_libraries(crucible_importers_tests PRIVATE Physics_Native_static CharacterController_Native_static)
target_include_directories(crucible_importers_tests PRIVATE "${PROJECT_SOURCE_DIR}/plugins/Physics/Native"
    "${PROJECT_SOURCE_DIR}/plugins/CharacterController/Native")
# The Particles plugin's ribbons (ADR 0185), which animation windows drive.
target_link_libraries(crucible_importers_tests PRIVATE Particles_Native_static)
target_include_directories(crucible_importers_tests PRIVATE "${PROJECT_SOURCE_DIR}/plugins/Particles/Native")
doctest_discover_tests(crucible_importers_tests ADD_LABELS 1 PROPERTIES LABELS "native;importers")

# ADR 0032: the core includes only standard headers that don't allocate.
add_test(NAME core.includes
    COMMAND "${CMAKE_COMMAND}" -DCORE_DIR=${PROJECT_SOURCE_DIR}/src/native/core
        -P "${PROJECT_SOURCE_DIR}/cmake/CheckCoreIncludes.cmake")
set_tests_properties(core.includes PROPERTIES LABELS native)

# A ';' in a test name makes CTest run nothing and report a pass; a ',' drops
# the test's suite label. Both are refused here.
add_test(NAME tests.names
    COMMAND "${CMAKE_COMMAND}" -DTEST_DIR=${CMAKE_CURRENT_SOURCE_DIR} -P "${PROJECT_SOURCE_DIR}/cmake/CheckTestNames.cmake")
set_tests_properties(tests.names PROPERTIES LABELS native)
# Native modules (ADR 0074) load into the shared core, as the launcher and
# editor use it, so their tests are an executable of their own.
add_library(crucible_test_module SHARED modules/TestModule.cpp)
crucible_set_compile_options(crucible_test_module)
set_target_properties(crucible_test_module PROPERTIES CXX_VISIBILITY_PRESET hidden)
target_link_libraries(crucible_test_module PRIVATE crucible::core)
add_library(crucible_not_a_module SHARED modules/NotAModule.cpp)
add_library(crucible_test_subsystems SHARED modules/TestSubsystems.cpp)
crucible_set_compile_options(crucible_test_subsystems)
set_target_properties(crucible_test_subsystems PROPERTIES CXX_VISIBILITY_PRESET hidden)
target_link_libraries(crucible_test_subsystems PRIVATE crucible::core)
add_executable(crucible_module_tests Main.cpp ModuleTests.cpp SubsystemReplacementTests.cpp)
crucible_set_compile_options(crucible_module_tests)
target_compile_definitions(crucible_module_tests PRIVATE DOCTEST_CONFIG_NO_EXCEPTIONS_BUT_WITH_ALL_ASSERTS
    CRUCIBLE_TEST_MODULE="$<TARGET_FILE:crucible_test_module>"
    CRUCIBLE_NOT_A_MODULE="$<TARGET_FILE:crucible_not_a_module>"
    CRUCIBLE_TEST_SUBSYSTEMS="$<TARGET_FILE:crucible_test_subsystems>")
target_link_libraries(crucible_module_tests PRIVATE crucible::core doctest::doctest)
add_dependencies(crucible_module_tests crucible_test_module crucible_not_a_module crucible_test_subsystems)
if(WIN32)
    add_custom_command(TARGET crucible_module_tests POST_BUILD
        COMMAND "${CMAKE_COMMAND}" -E copy_if_different
            "$<TARGET_FILE:crucible_core>" "$<TARGET_FILE_DIR:crucible_module_tests>"
        VERBATIM)
endif()
doctest_discover_tests(crucible_module_tests ADD_LABELS 1 PROPERTIES LABELS native)

# Every public declaration is exported for native modules (ADR 0074).
add_test(NAME exports.public
    COMMAND "${CMAKE_COMMAND}" -DHEADER_DIR=${PROJECT_SOURCE_DIR}/src/native/core/include/crucible
        -P "${PROJECT_SOURCE_DIR}/cmake/CheckExports.cmake")
set_tests_properties(exports.public PROPERTIES LABELS native)

# Every engine component has its ID in native modules (ADR 0074).
add_test(NAME exports.components
    COMMAND "${CMAKE_COMMAND}" -DCORE_DIR=${PROJECT_SOURCE_DIR}/src/native/core
        -P "${PROJECT_SOURCE_DIR}/cmake/CheckLinkedComponents.cmake")
set_tests_properties(exports.components PROPERTIES LABELS native)
