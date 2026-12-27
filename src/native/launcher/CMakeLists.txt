# The launcher (ADR 0011): a thin C++ executable around the core library.
#   crucible_launcher      JIT (CrucibleLauncher): hosts .NET and loads the
#                          engine's C# assembly
#   crucible_launcher_aot  AOT (CrucibleLauncherAot): the core and the NativeAOT-compiled engine
#                          statically linked into one executable

add_executable(crucible_launcher
    CpuCheck.cpp
    Main.cpp
    JitHost.cpp)

crucible_set_compile_options(crucible_launcher)
# A package's copy, renamed after its game, finds the core beside it (ADR 0100).
# macOS's name for that folder is @loader_path, and in an app bundle the core
# is in Contents/Resources (ADR 0181).
if(APPLE)
    set(crucibleOwnFolder "@loader_path;@loader_path/../Resources")
else()
    set(crucibleOwnFolder "\$ORIGIN")
endif()
set_target_properties(crucible_launcher PROPERTIES OUTPUT_NAME CrucibleLauncher BUILD_RPATH "${crucibleOwnFolder}")

# The CPU check (ADR 0024's amendment) is compiled for the base x64 level, so
# it can run on the processors it turns away; the flag after the global one
# wins.
if(CRUCIBLE_X64)
    if(MSVC)
        set_source_files_properties(CpuCheck.cpp PROPERTIES COMPILE_OPTIONS "/arch:SSE2")
    else()
        set_source_files_properties(CpuCheck.cpp PROPERTIES COMPILE_OPTIONS "-march=x86-64")
    endif()
    string(REPLACE "v" "" crucibleX86Level "${CRUCIBLE_X86_LEVEL}")
    set_source_files_properties(CpuCheck.cpp PROPERTIES COMPILE_DEFINITIONS "CRUCIBLE_X86_LEVEL=${crucibleX86Level}")
endif()
target_link_libraries(crucible_launcher PRIVATE crucible::core crucible::nethost)
crucible_d3d12_agility_exports(crucible_launcher)

# The Crucible icon (ADR 0140), made by scripts/make_icons.py: in the
# Windows executables as a resource, and beside every launcher here as
# Crucible.png, the windows' default (a package's Data/Icon.png comes
# first) and Crucible.ico, which the packager writes into an executable a
# game without its own icon gets; on macOS also Crucible.icns, the editor's
# app bundle's and a game's without its own (ADR 0181).
set(crucibleIcons "${CMAKE_CURRENT_SOURCE_DIR}/icons")
set(crucibleIconFiles "${crucibleIcons}/Crucible.png" "${crucibleIcons}/Crucible.ico")
if(APPLE)
    list(APPEND crucibleIconFiles "${crucibleIcons}/Crucible.icns")
endif()
add_custom_target(crucible_icon_files
    COMMAND "${CMAKE_COMMAND}" -E copy_if_different ${crucibleIconFiles} "${CMAKE_CURRENT_BINARY_DIR}"
    VERBATIM)
add_dependencies(crucible_launcher crucible_icon_files)
if(WIN32)
    target_sources(crucible_launcher PRIVATE "${crucibleIcons}/CrucibleIcons.rc")
endif()

# The editor launcher (ADR 0016, 0066): the JIT launcher loading the editor's
# assembly as its game. The editor is JIT only, like games in development.
add_executable(crucible_editor
    CpuCheck.cpp
    Main.cpp
    JitHost.cpp)
crucible_set_compile_options(crucible_editor)
set_target_properties(crucible_editor PROPERTIES OUTPUT_NAME CrucibleEditor)
target_compile_definitions(crucible_editor PRIVATE CRUCIBLE_EDITOR_LAUNCHER=1)
target_link_libraries(crucible_editor PRIVATE crucible::core crucible::nethost)
crucible_d3d12_agility_exports(crucible_editor)
add_dependencies(crucible_editor crucible_icon_files)
if(WIN32)
    target_sources(crucible_editor PRIVATE "${crucibleIcons}/CrucibleIcons.rc")
endif()
# On Windows, what the launchers in this folder load from beside them, copied
# once for all of them: the core (where CoreLibraryResolver looks), .NET's
# nethost, and the Agility SDK's D3D12 runtime. Each executable copying them
# after linking raced when two linked at once (Permission denied).
if(WIN32)
    set(crucibleLauncherFiles
        COMMAND "${CMAKE_COMMAND}" -E copy_if_different "$<TARGET_FILE:crucible_core>" "${CMAKE_CURRENT_BINARY_DIR}"
        COMMAND "${CMAKE_COMMAND}" -E copy_if_different "${CRUCIBLE_NETHOST_DIR}/nethost.dll" "${CMAKE_CURRENT_BINARY_DIR}")
    if(CRUCIBLE_AGILITY_SDK_VERSION)
        list(APPEND crucibleLauncherFiles
            COMMAND "${CMAKE_COMMAND}" -E make_directory "${CMAKE_CURRENT_BINARY_DIR}/D3D12"
            COMMAND "${CMAKE_COMMAND}" -E copy_if_different "${SLAG_AGILITY_SDK_BIN_DIR}/D3D12Core.dll"
                "${SLAG_AGILITY_SDK_BIN_DIR}/d3d12SDKLayers.dll" "${CMAKE_CURRENT_BINARY_DIR}/D3D12/")
    endif()
    add_custom_target(crucible_launcher_files ${crucibleLauncherFiles} VERBATIM)
    add_dependencies(crucible_launcher_files crucible_core)
    add_dependencies(crucible_launcher crucible_launcher_files)
    add_dependencies(crucible_editor crucible_launcher_files)
endif()
# The asset pipeline's native library beside the editor, where the editor
# looks for it (Crucible.Editor's Dependencies.cs), as a shipped editor keeps it.
# Copied on every build rather than after the editor links: a change to the
# importers alone doesn't relink the editor, and the old copy would stay.
add_custom_target(crucible_editor_importers ALL
    COMMAND "${CMAKE_COMMAND}" -E copy_if_different
        "$<TARGET_FILE:crucible_importers>" "$<TARGET_FILE_DIR:crucible_editor>"
    VERBATIM)
add_dependencies(crucible_editor_importers crucible_importers crucible_editor)

# What the editor needs to build a project's native module (ADR 0074),
# beside the launchers: the tools this build used, and the shared core's
# headers, definitions, and import library. The module is compiled like the
# core (C++20, no exceptions or RTTI) with the same compiler.
if(MSVC)
    set(crucibleModuleOptions "\"/permissive-\", \"/EHs-c-\", \"/GR-\", \"/Zc:__cplusplus\"")
    set(crucibleModuleDefinitions "\"_HAS_EXCEPTIONS=0\"")
    # cl.exe at .../VC/Tools/MSVC/<version>/bin/Hostx64/x64: the environment
    # it needs comes from .../VC/Auxiliary/Build/vcvars64.bat.
    string(REGEX REPLACE "/VC/Tools/.*$" "/VC/Auxiliary/Build/vcvars64.bat" crucibleModuleEnvironment
        "${CMAKE_CXX_COMPILER}")
else()
    set(crucibleModuleOptions "\"-fno-exceptions\", \"-fno-rtti\"")
    set(crucibleModuleDefinitions "")
    set(crucibleModuleEnvironment "")
endif()
if(CRUCIBLE_SHIPPING)
    # A Shipping build's modules compile information messages out too (ADR 0103).
    if(crucibleModuleDefinitions)
        string(APPEND crucibleModuleDefinitions ", ")
    endif()
    string(APPEND crucibleModuleDefinitions "\"CRUCIBLE_SHIPPING\"")
endif()
# Whether there are any, as one word: the list has commas, which a
# generator expression would read as arguments.
if(crucibleModuleDefinitions)
    set(crucibleHasModuleDefinitions 1)
else()
    set(crucibleHasModuleDefinitions 0)
endif()
# Where the shipping preset's build is (ADR 0103): build/shipping beside this
# build's folder unless set; packages made Shipping come from it.
set(CRUCIBLE_SHIPPING_DIR "${CMAKE_BINARY_DIR}/../shipping" CACHE PATH "The shipping preset's build folder, for Shipping packages")
cmake_path(ABSOLUTE_PATH CRUCIBLE_SHIPPING_DIR NORMALIZE OUTPUT_VARIABLE crucibleShippingDir)
set(crucibleModuleIncludes "$<TARGET_PROPERTY:crucible_core,INTERFACE_INCLUDE_DIRECTORIES>")
# And what it needs to link a game's NativeAOT executable (ADR 0101): the
# AOT launcher's objects, the core's static libraries and the system's, in
# link order, and the instruction set the NativeAOT compiler targets.
set(crucibleAotInstructionSet "")
if(CRUCIBLE_X64)
    set(crucibleAotInstructionSet "x86-64-${CRUCIBLE_X86_LEVEL}")
endif()
set(crucibleModuleCoreDefinitions "$<TARGET_PROPERTY:crucible_core,INTERFACE_COMPILE_DEFINITIONS>")
# The official plugins' modules (ADR 0138): shared and static.
set(crucibleOfficialModules "")
foreach(module IN LISTS CRUCIBLE_OFFICIAL_MODULES)
    string(REGEX REPLACE "_Native$" "" plugin "${module}")
    if(crucibleOfficialModules)
        string(APPEND crucibleOfficialModules ", ")
    endif()
    string(APPEND crucibleOfficialModules
        "{ \"Plugin\": \"${plugin}\", \"Shared\": \"$<TARGET_FILE:${module}>\", \"Static\": \"$<TARGET_FILE:${module}_static>\" }")
endforeach()
file(GENERATE OUTPUT "$<TARGET_FILE_DIR:crucible_launcher>/CrucibleModule.json" CONTENT "{
  \"Cmake\": \"${CMAKE_COMMAND}\",
  \"Ninja\": \"${CMAKE_MAKE_PROGRAM}\",
  \"CxxCompiler\": \"${CMAKE_CXX_COMPILER}\",
  \"Environment\": \"${crucibleModuleEnvironment}\",
  \"BuildType\": \"$<CONFIG>\",
  \"IncludeDirectories\": [\"$<JOIN:$<REMOVE_DUPLICATES:${crucibleModuleIncludes}>,\"$<COMMA> \">\"],
  \"CompileDefinitions\": [${crucibleModuleDefinitions}$<$<AND:$<BOOL:${crucibleHasModuleDefinitions}>,$<BOOL:${crucibleModuleCoreDefinitions}>>:$<COMMA> >$<$<BOOL:${crucibleModuleCoreDefinitions}>:\"$<JOIN:${crucibleModuleCoreDefinitions},\"$<COMMA> \">\">],
  \"CompileOptions\": [${crucibleModuleOptions}],
  \"CoreLibrary\": \"$<TARGET_LINKER_FILE:crucible_core>\",
  \"CoreHeaders\": \"${PROJECT_SOURCE_DIR}/src/native/core/include/crucible\",
  \"Dotnet\": \"${DOTNET_EXECUTABLE}\",
  \"Bindgen\": \"${CRUCIBLE_BINDGEN_DLL}\",
  \"Libclang\": \"${CRUCIBLE_LIBCLANG}\",
  \"Clang\": \"${CRUCIBLE_CLANG}\",
  \"AotObjects\": [\"$<JOIN:$<TARGET_OBJECTS:crucible_launcher_aot_objects>,\"$<COMMA> \">\"],
  \"AotLibraries\": [\"$<JOIN:${CRUCIBLE_AOT_NATIVE_LIBRARIES},\"$<COMMA> \">\"],
  \"AotSystemLibraries\": [\"$<JOIN:${CRUCIBLE_AOT_SYSTEM_LIBRARIES},\"$<COMMA> \">\"],
  \"AotInstructionSet\": \"${crucibleAotInstructionSet}\",
  \"Launcher\": \"$<TARGET_FILE:crucible_launcher>\",
  \"CoreRuntime\": \"$<TARGET_FILE:crucible_core>\",
  \"EngineDirectory\": \"${CRUCIBLE_DOTNET_ARTIFACTS_DIR}/bin/Crucible.Engine/${CRUCIBLE_DOTNET_CONFIGURATION_DIR}\",
  \"Shipping\": $<IF:$<BOOL:${CRUCIBLE_SHIPPING}>,true,false>,
  \"ShippingToolkit\": \"${crucibleShippingDir}/src/native/launcher/CrucibleModule.json\",
  \"OfficialModules\": [${crucibleOfficialModules}]
}
")

# The AOT launcher's code as object files, for the AOT launcher and for the
# editor to link into a game's NativeAOT executable (ADR 0101), with the
# Agility SDK's exports, which must be in the executable itself.
add_library(crucible_launcher_aot_objects OBJECT
    CpuCheck.cpp
    Main.cpp
    AotHost.cpp)
crucible_set_compile_options(crucible_launcher_aot_objects)
target_link_libraries(crucible_launcher_aot_objects PRIVATE crucible::core_static)
if(WIN32 AND CRUCIBLE_AGILITY_SDK_VERSION)
    target_sources(crucible_launcher_aot_objects PRIVATE D3D12Agility.cpp)
    target_compile_definitions(crucible_launcher_aot_objects PRIVATE
        CRUCIBLE_AGILITY_SDK_VERSION=${CRUCIBLE_AGILITY_SDK_VERSION})
endif()
# Built with the editor, which links them into AOT packages.
add_dependencies(crucible_editor crucible_launcher_aot_objects crucible_core_static)
# The official plugins' modules (ADR 0138): shared ones the editor loads,
# static ones it links into AOT packages.
foreach(module IN LISTS CRUCIBLE_OFFICIAL_MODULES)
    add_dependencies(crucible_editor ${module} ${module}_static)
endforeach()

if(CRUCIBLE_BUILD_AOT)
    add_executable(crucible_launcher_aot $<TARGET_OBJECTS:crucible_launcher_aot_objects>)
    set_target_properties(crucible_launcher_aot PROPERTIES OUTPUT_NAME CrucibleLauncherAot)

    # Static libraries resolve left to right: the engine refers to the core
    # (its LibraryImport calls became direct references) and to the .NET
    # runtime, so the engine comes first and the runtime's libraries last.
    target_link_libraries(crucible_launcher_aot PRIVATE
        "${CRUCIBLE_ENGINE_AOT_LIBRARY}"
        crucible::core_static
        "LINKER:@${CRUCIBLE_ENGINE_AOT_LINK_INPUTS}")
    if(WIN32)
        add_dependencies(crucible_launcher_aot crucible_launcher_files)
    endif()
    add_dependencies(crucible_launcher_aot crucible_engine_aot)
    set_property(TARGET crucible_launcher_aot APPEND PROPERTY LINK_DEPENDS
        "${CRUCIBLE_ENGINE_AOT_LIBRARY}" "${CRUCIBLE_ENGINE_AOT_LINK_INPUTS}")
endif()

if(CRUCIBLE_BUILD_TESTS)
    # The launchers create a device, so these need a GPU. The offscreen video
    # driver can't present, so the loop runs headless for a fixed number of
    # frames; a real window is checked by hand.
    set(engineDirectory "${CRUCIBLE_DOTNET_ARTIFACTS_DIR}/bin/Crucible.Engine/${CRUCIBLE_DOTNET_CONFIGURATION_DIR}")
    add_test(NAME launcher.jit.start
        COMMAND crucible_launcher --managed-dir "${engineDirectory}" --headless --frames 60)
    set_tests_properties(launcher.jit.start PROPERTIES LABELS "integration;gpu" ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "ran 60 frames")

    # Windowed under the offscreen driver: creating the surface fails, which
    # throws in C# (ADR 0030) and must come back as a failed run, not a crash.
    add_test(NAME launcher.jit.windowed-without-display
        COMMAND crucible_launcher --managed-dir "${engineDirectory}" --frames 1)
    set_tests_properties(launcher.jit.windowed-without-display PROPERTIES LABELS "integration;gpu" WILL_FAIL TRUE
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen")

    # The latency harness, headless: writes its CSVs and prints a summary.
    add_test(NAME launcher.jit.latency
        COMMAND crucible_launcher --managed-dir "${engineDirectory}" --headless --frames 1000
            --latency "${CMAKE_CURRENT_BINARY_DIR}/latency-test.csv")
    set_tests_properties(launcher.jit.latency PROPERTIES LABELS "integration;gpu" ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "Crucible.Latency: 1000 frames")

    # Choosing the GPU (ADR 0172): one not listed falls back to Slag's first;
    # with every hardware GPU failing, Windows runs on WARP and Linux, with no
    # software GPU meeting Slag's baseline, refuses.
    add_test(NAME launcher.jit.gpu-not-listed
        COMMAND crucible_launcher --managed-dir "${engineDirectory}" --headless --frames 1 --gpu ffff:ffff)
    set_tests_properties(launcher.jit.gpu-not-listed PROPERTIES LABELS "integration;gpu"
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen" PASS_REGULAR_EXPRESSION "no GPU named ffff:ffff.*rendering with")
    add_test(NAME launcher.jit.no-hardware-gpu
        COMMAND crucible_launcher --managed-dir "${engineDirectory}" --headless --frames 1)
    if(WIN32)
        set(noHardware "rendering with D3D12 on Microsoft Basic Render Driver")
    else()
        set(noHardware "the renderer could not start")
    endif()
    set_tests_properties(launcher.jit.no-hardware-gpu PROPERTIES LABELS integration
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen;CRUCIBLE_TEST_FAIL_GPUS=1" PASS_REGULAR_EXPRESSION "${noHardware}")
    add_test(NAME launcher.gpu-needs-a-value COMMAND crucible_launcher --gpu)
    set_tests_properties(launcher.gpu-needs-a-value PROPERTIES LABELS integration WILL_FAIL TRUE)

    if(CRUCIBLE_X64)
        # The refusal a CPU without the x64 level gets (ADR 0024's amendment).
        add_test(NAME launcher.unsupported-cpu COMMAND crucible_launcher --headless --frames 1)
        set_tests_properties(launcher.unsupported-cpu PROPERTIES LABELS integration
            ENVIRONMENT "CRUCIBLE_TEST_UNSUPPORTED_CPU=1"
            PASS_REGULAR_EXPRESSION "needs a processor with")
    endif()

    # The M3 demonstration (ADR 0037): the sample game loaded with --game, its
    # C# and C++ systems run for 60 fixed steps, and its report printed.
    set(particlesGame
        "${CRUCIBLE_DOTNET_ARTIFACTS_DIR}/bin/Crucible.Samples.Particles/${CRUCIBLE_DOTNET_CONFIGURATION_DIR}/Crucible.Samples.Particles.dll")
    add_test(NAME launcher.jit.particles
        COMMAND crucible_launcher --managed-dir "${engineDirectory}" --headless --game "${particlesGame}"
            --game-arg particles=5000 --game-arg steps=60)
    set_tests_properties(launcher.jit.particles PROPERTIES LABELS "integration;gpu" ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "Crucible.Particles: 5000 particles, 60 fixed steps")

    # Crucible's mixer (ADR 0082): the Metronome sample headless, mixing
    # offline, its clicks scheduled from frames and checked to the frame.
    set(metronomeGame
        "${CRUCIBLE_DOTNET_ARTIFACTS_DIR}/bin/Crucible.Samples.Metronome/${CRUCIBLE_DOTNET_CONFIGURATION_DIR}/Crucible.Samples.Metronome.dll")
    add_test(NAME samples.metronome
        COMMAND crucible_launcher --managed-dir "${engineDirectory}" --headless --game "${metronomeGame}"
            --game-arg check=1 --game-arg seconds=3)
    set_tests_properties(samples.metronome PROPERTIES LABELS "integration;gpu" ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "Crucible.Metronome: [56] clicks, at most 0 frames from their times, 0 late")

    # The M5 demonstration (ADR 0056): the Diorama imported and rendered on
    # Vulkan, and on Windows on D3D12 too, the two images compared. The asset
    # pipeline's native library sits beside the core.
    set(dioramaGame
        "${CRUCIBLE_DOTNET_ARTIFACTS_DIR}/bin/Crucible.Samples.Diorama/${CRUCIBLE_DOTNET_CONFIGURATION_DIR}/Crucible.Samples.Diorama.dll")
    if(WIN32)
        set(_libraryPath PATH)
    elseif(APPLE)
        set(_libraryPath DYLD_LIBRARY_PATH)
    else()
        set(_libraryPath LD_LIBRARY_PATH)
    endif()
    add_test(NAME samples.diorama
        COMMAND "${CMAKE_COMMAND}" "-DLAUNCHER=$<TARGET_FILE:crucible_launcher>" "-DENGINE=${engineDirectory}"
            "-DGAME=${dioramaGame}" "-DPROJECT=${PROJECT_SOURCE_DIR}/samples/Diorama/Project/Diorama.crproject"
            "-DOUT=${CMAKE_CURRENT_BINARY_DIR}/diorama" -P "${PROJECT_SOURCE_DIR}/samples/Diorama/run_diorama.cmake")
    set_tests_properties(samples.diorama PROPERTIES LABELS "integration;gpu"
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        ENVIRONMENT_MODIFICATION "${_libraryPath}=path_list_prepend:$<TARGET_FILE_DIR:crucible_core>")

    # The batched command API from C# (ADR 0058): a game whose C# render step
    # draws through command records, checked by reading the frame back. It
    # draws with the native tests' probe shader.
    set(renderStepGame
        "${CRUCIBLE_DOTNET_ARTIFACTS_DIR}/bin/Crucible.RenderStepGame/${CRUCIBLE_DOTNET_CONFIGURATION_DIR}/Crucible.RenderStepGame.dll")
    add_test(NAME launcher.jit.render-steps
        COMMAND crucible_launcher --managed-dir "${engineDirectory}" --headless --frames 100 --game "${renderStepGame}"
            --game-arg "shader=${PROJECT_BINARY_DIR}/tests/native/shaders/StepProbe.crshader")
    set_tests_properties(launcher.jit.render-steps PROPERTIES LABELS "integration;gpu"
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "RenderStepGame: all [0-9]+ checks passed")

    # The UI's Canvas (ADR 0059): every primitive drawn by the same game as
    # the UI step, checked at chosen pixels; the frame is saved as canvas.png.
    add_test(NAME launcher.jit.canvas
        COMMAND crucible_launcher --managed-dir "${engineDirectory}" --headless --frames 100 --game "${renderStepGame}"
            --game-arg test=canvas
            --game-arg "font=${PROJECT_SOURCE_DIR}/tests/native/fonts/NotoSans-Regular.ttf"
            --game-arg "capture=${CMAKE_CURRENT_BINARY_DIR}/canvas.png")
    set_tests_properties(launcher.jit.canvas PROPERTIES LABELS "integration;gpu"
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "CanvasChecks: all [0-9]+ checks passed")

    # The UI's element tree (ADR 0060): every panel kind at a DPI scale of
    # 1.25, checked at chosen pixels; the frame is saved as layout.png.
    add_test(NAME launcher.jit.layout
        COMMAND crucible_launcher --managed-dir "${engineDirectory}" --headless --frames 100 --game "${renderStepGame}"
            --game-arg test=layout --game-arg "capture=${CMAKE_CURRENT_BINARY_DIR}/layout.png")
    set_tests_properties(launcher.jit.layout PROPERTIES LABELS "integration;gpu"
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "LayoutChecks: all [0-9]+ checks passed")

    # Styles and animation (ADR 0061): a themed tree, and a hover transition
    # waited out in real time; the frame is saved as styles.png. Frames
    # aren't capped here: the transition needs wall-clock time.
    add_test(NAME launcher.jit.styles
        COMMAND crucible_launcher --managed-dir "${engineDirectory}" --headless --frames 100000 --game "${renderStepGame}"
            --game-arg test=styles --game-arg "capture=${CMAKE_CURRENT_BINARY_DIR}/styles.png")
    set_tests_properties(launcher.jit.styles PROPERTIES LABELS "integration;gpu" TIMEOUT 60
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "StyleChecks: all [0-9]+ checks passed")

    # The controls (ADR 0063) with the default theme, driven by synthetic
    # input, checked at pixels once their transitions have run (real time);
    # the frame is saved as controls.png.
    add_test(NAME launcher.jit.controls
        COMMAND crucible_launcher --managed-dir "${engineDirectory}" --headless --frames 100000 --game "${renderStepGame}"
            --game-arg test=controls
            --game-arg "font=${PROJECT_SOURCE_DIR}/tests/native/fonts/NotoSans-Regular.ttf"
            --game-arg "capture=${CMAKE_CURRENT_BINARY_DIR}/controls.png")
    set_tests_properties(launcher.jit.controls PROPERTIES LABELS "integration;gpu" TIMEOUT 60
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "ControlsChecks: all [0-9]+ checks passed")
    add_test(NAME launcher.jit.textfields
        COMMAND crucible_launcher --managed-dir "${engineDirectory}" --headless --frames 100000 --game "${renderStepGame}"
            --game-arg test=textfields
            --game-arg "font=${PROJECT_SOURCE_DIR}/tests/native/fonts/NotoSans-Regular.ttf"
            --game-arg "capture=${CMAKE_CURRENT_BINARY_DIR}/textfields.png")
    set_tests_properties(launcher.jit.textfields PROPERTIES LABELS "integration;gpu" TIMEOUT 60
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "TextFieldChecks: all [0-9]+ checks passed")

    # The editor checking itself (ADR 0066): menus, tab drags with the drop
    # preview, a panel torn off into a floating window and docked back,
    # checked at pixels; its settings kept in the build tree.
    add_test(NAME launcher.jit.editor
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 5000
            --game-arg "check=${CMAKE_CURRENT_BINARY_DIR}/editor.png"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/editor-settings.json")
    set_tests_properties(launcher.jit.editor PROPERTIES LABELS "integration;gpu" TIMEOUT 60
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "EditorChecks: all [0-9]+ checks passed")

    # The manual's component reference (docs/manual/): every component's
    # property table, made from the components themselves with every
    # official plugin loaded, must match the pages. Rewrite them with
    # --game-arg write-manual-reference=<docs/manual> in place of check-.
    add_test(NAME manual.reference
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 5000
            --game-arg "check-manual-reference=${PROJECT_SOURCE_DIR}/docs/manual"
            --game-arg "manual-project=${CMAKE_CURRENT_BINARY_DIR}/manual/project"
            --game-arg "manual-dump=${CMAKE_CURRENT_BINARY_DIR}/manual/reference.md"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/manual/settings.json")
    set_tests_properties(manual.reference PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "ManualReference: all [0-9]+ components current"
        FAIL_REGULAR_EXPRESSION "ManualReference: FAILED")

    # The samples warmed up (ADR 0110): each copied without its Cache, opened
    # cold (everything imported, its code built) and again (nothing imported,
    # the build skipped as up to date). The checks that aren't about the cold
    # open copy the warm copy, Cache and all, and skip both.
    set(warmProject "${PROJECT_SOURCE_DIR}/tests/warm/warm_project.cmake")
    set(walkerWarm "${CMAKE_CURRENT_BINARY_DIR}/warm/Walker")
    set(dioramaWarm "${CMAKE_CURRENT_BINARY_DIR}/warm/Diorama")
    function(crucible_add_warm_test name project game out fixture)
        add_test(NAME ${name}
            COMMAND "${CMAKE_COMMAND}" "-DEDITOR=$<TARGET_FILE:crucible_editor>" "-DENGINE=${engineDirectory}"
                "-DPROJECT=${project}" -DGAME=${game} "-DOUT=${out}" -P "${warmProject}")
        # Started first (CTest runs the costliest first): the tests copying it wait on it.
        set_tests_properties(${name} PROPERTIES LABELS "integration;gpu" TIMEOUT 600 FIXTURES_SETUP ${fixture} COST 10000
            ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
            PASS_REGULAR_EXPRESSION "warm_project: ${game} warm in")
    endfunction()
    crucible_add_warm_test(samples.walker-warm "${PROJECT_SOURCE_DIR}/samples/Walker/Project/Walker.crproject"
        Walker "${walkerWarm}" walker-warm)
    crucible_add_warm_test(samples.diorama-warm "${PROJECT_SOURCE_DIR}/samples/Diorama/Project/Diorama.crproject"
        Diorama "${dioramaWarm}" diorama-warm)

    # The viewport checking itself (ADR 0067): the Diorama's village opened in
    # the editor, picked, outlined, and moved by its handles, checked at
    # pixels; the window saved as viewport.png. The project's cache stays in
    # the source tree's ignored Cache/, as when the editor opens it by hand.
    add_test(NAME launcher.jit.viewport
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${dioramaWarm}/Diorama.crproject"
            --game-arg "check-viewport=${CMAKE_CURRENT_BINARY_DIR}/viewport.png"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/viewport-settings.json")
    set_tests_properties(launcher.jit.viewport PROPERTIES LABELS "integration;gpu" TIMEOUT 120
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "ViewportChecks: all [0-9]+ checks passed")

    # The hierarchy, undo, and saving checking themselves (ADR 0068): the
    # village listed, renamed, edited, undone, and saved beside the capture
    # (never over the village); the window saved as hierarchy.png mid-drag.
    add_test(NAME launcher.jit.hierarchy
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${dioramaWarm}/Diorama.crproject"
            --game-arg "check-hierarchy=${CMAKE_CURRENT_BINARY_DIR}/hierarchy.png"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/hierarchy-settings.json")
    set_tests_properties(launcher.jit.hierarchy PROPERTIES LABELS "integration;gpu" TIMEOUT 120
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "HierarchyChecks: all [0-9]+ checks passed")

    # The inspector checking itself (ADR 0069): the village's house edited
    # by typing and scrubbing, a part overridden and reverted, components
    # added and removed; the window saved as inspector.png.
    add_test(NAME launcher.jit.inspector
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${dioramaWarm}/Diorama.crproject"
            --game-arg "check-inspector=${CMAKE_CURRENT_BINARY_DIR}/inspector.png"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/inspector-settings.json")
    set_tests_properties(launcher.jit.inspector PROPERTIES LABELS "integration;gpu" TIMEOUT 120
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "InspectorChecks: all [0-9]+ checks passed")

    # The game's UI root checking itself in Play (ADR 0167): a copy of the
    # Diorama's project given a UI theme; the root drawn only on the Game
    # panel, its pointer and input following the panel, the theme reloaded;
    # the window saved as game-ui.png.
    add_test(NAME launcher.jit.game-ui
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${dioramaWarm}/Diorama.crproject"
            --game-arg "check-game-ui=${CMAKE_CURRENT_BINARY_DIR}/game-ui.png"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/game-ui-settings.json")
    set_tests_properties(launcher.jit.game-ui PROPERTIES LABELS "integration;gpu" TIMEOUT 180
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "GameUIChecks: all [0-9]+ checks passed")

    # The UI layout tab checking itself (ADR 0167): a copy of the Diorama's
    # project given a UI theme; a layout made, edited in the tree, preview,
    # and properties, undone, saved, built at runtime, opened again; the
    # window saved as ui-layout.png.
    add_test(NAME launcher.jit.ui-layout
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${dioramaWarm}/Diorama.crproject"
            --game-arg "check-ui-layout=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/ui-layout-settings.json")
    set_tests_properties(launcher.jit.ui-layout PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "UILayoutWorkspaceChecks: all [0-9]+ checks passed")

    # The UI theme tab checking itself (ADRs 0173, 0174): a copy of the
    # Diorama's project; a theme made and typed as text, previewed on
    # Controls and a layout, hovered and clicked for Applied Styles; a
    # mistake's line marked; highlighting, completion, a color's inline
    # square and its picker (ADR 0176); indenting, zoom, undo; saved
    # as typed and read again from disk; Open Theme from the layout editor;
    # Assets' menu items. The window is saved as ui-theme.png.
    add_test(NAME launcher.jit.ui-theme
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${dioramaWarm}/Diorama.crproject"
            --game-arg "check-ui-theme=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/ui-theme-settings.json")
    set_tests_properties(launcher.jit.ui-theme PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "UIThemeWorkspaceChecks: all [0-9]+ checks passed")

    # The shader tab checking itself (ADR 0177): a material shader opened
    # from its asset, highlighted; compiled as typed, a mistake's line
    # marked and cleared by undo; members and intrinsics completed; a
    # color's square and its picker; saved as typed. The window, its
    # completion list open, is saved as shader.png.
    add_test(NAME launcher.jit.shader
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${dioramaWarm}/Diorama.crproject"
            --game-arg "check-shader=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/shader-settings.json")
    set_tests_properties(launcher.jit.shader PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "ShaderWorkspaceChecks: all [0-9]+ checks passed")

    # The asset browser checking itself (ADR 0071): a copy of the Diorama's
    # project (beside the capture, never the sources) browsed, a file added
    # and imported, models dragged into the viewport and the hierarchy; the
    # window saved as assets.png mid-drag.
    add_test(NAME launcher.jit.assets
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "source-project=${PROJECT_SOURCE_DIR}/samples/Diorama/Project/Diorama.crproject"
            --game-arg "check-assets=${CMAKE_CURRENT_BINARY_DIR}/assets.png"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/assets-settings.json")
    set_tests_properties(launcher.jit.assets PROPERTIES LABELS "integration;gpu" TIMEOUT 120
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "AssetChecks: all [0-9]+ checks passed")

    # Play mode and the project's code checking themselves (ADR 0072): a copy
    # of the Diorama's project (beside the capture) built, played, stopped,
    # and hot-reloaded; the window saved as play.png while playing.
    add_test(NAME launcher.jit.play
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${dioramaWarm}/Diorama.crproject"
            --game-arg "check-play=${CMAKE_CURRENT_BINARY_DIR}/play.png"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/play-settings.json")
    set_tests_properties(launcher.jit.play PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "PlayChecks: all [0-9]+ checks passed")

    # Run Standalone checking itself (ADR 0073): a copy of the Diorama's
    # project (in the test's folder) run in the game launcher, headless.
    add_test(NAME launcher.jit.standalone
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${dioramaWarm}/Diorama.crproject"
            --game-arg "check-standalone=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/standalone-settings.json")
    set_tests_properties(launcher.jit.standalone PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "StandaloneChecks: all [0-9]+ checks passed")

    # The M8 demonstration (ADR 0084): a copy of the Walker's project run
    # standalone, headless, at 30 and 144 fps, its footsteps checked against
    # their times in the offline mix, and the two runs compared.
    add_test(NAME samples.walker
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-walker=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/walker-settings.json")
    set_tests_properties(samples.walker PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "WalkerChecks: all [0-9]+ checks passed")

    # The three Walker checks below cap the editor's own frames at 60 a
    # second: it only waits while the game runs, and uncapped it shared the
    # GPU with that run, slowing its frames (ADR 0111).
    # The M9 demonstration (ADR 0097): a copy of the Walker's project, its
    # Level scene run standalone, headless, at 30 and 240 fps: the swing's
    # hit inside its window, the route walked, and the two runs' hits
    # compared.
    add_test(NAME samples.walker-level
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 1000000 --frame-rate 60
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-level=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/level-settings.json")
    set_tests_properties(samples.walker-level PROPERTIES LABELS "integration;gpu" TIMEOUT 400
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "LevelChecks: all [0-9]+ checks passed")

    # Running from an archive (ADR 0099): a copy of the Walker's project, its
    # Level scene run standalone from the Cache, then cooked and run from
    # Game.crpak with the Cache's imported files moved aside; the two runs
    # must play out the same.
    add_test(NAME samples.walker-archive
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 1000000 --frame-rate 60
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-archive=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/archive-settings.json")
    set_tests_properties(samples.walker-archive PROPERTIES LABELS "integration;gpu" TIMEOUT 400
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "LevelChecks: all [0-9]+ checks passed")

    # Packages from the command line (ADR 0100, 0101, 0103): the editor's
    # --build makes a copy of a project's package, which runs from a copy
    # elsewhere, as a player's would, with no options and no .NET but its own
    # (JIT) or none (NativeAOT). Development packages: the Walker in both
    # runtimes and the Diorama, which has a C++ module, as NativeAOT, its
    # module linked in; each logs to its file. Shipping packages of the
    # Walker in both runtimes, from the shipping preset's build (skipped
    # without it), print no information.
    set(packageGame "${PROJECT_SOURCE_DIR}/tests/packaging/package_game.cmake")
    set(walkerLevel 28fe2d80-33ef-4ee4-a409-cc43b935bcc6)
    # Optionally INCLUDE <asset path> packed besides the scene, and EXPECT
    # <text> the Development run must print and log.
    function(crucible_add_package_test name project game scene assets entities runtime configuration)
        cmake_parse_arguments(PARSE_ARGV 8 package "" "INCLUDE;EXPECT" "")
        add_test(NAME ${name}
            COMMAND "${CMAKE_COMMAND}" "-DEDITOR=$<TARGET_FILE:crucible_editor>" "-DENGINE=${engineDirectory}"
                "-DPROJECT=${project}" -DGAME=${game} -DSCENE=${scene} -DASSETS=${assets} -DENTITIES=${entities}
                -DRUNTIME=${runtime} -DCONFIGURATION=${configuration}
                "-DINCLUDE=${package_INCLUDE}" "-DEXPECT=${package_EXPECT}"
                "-DSHIPPING_TOOLKIT=${crucibleShippingDir}/src/native/launcher/CrucibleModule.json"
                "-DOUT=${CMAKE_CURRENT_BINARY_DIR}/${name}" -P "${packageGame}")
        set(labels "integration;gpu")
        if(runtime STREQUAL "NativeAot")
            set(labels "integration;gpu;aot")
        endif()
        set_tests_properties(${name} PROPERTIES LABELS "${labels}" TIMEOUT 900 SKIP_RETURN_CODE 77
            ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
            PASS_REGULAR_EXPRESSION "package_game: the ${game} package \\(${runtime}, ${configuration}\\) ran from elsewhere")
    endfunction()
    set(walkerProject "${walkerWarm}/Walker.crproject")
    crucible_add_package_test(samples.walker-package "${walkerProject}" Walker ${walkerLevel} 8 12 Jit Development)
    set_property(TEST samples.walker-package APPEND PROPERTY FIXTURES_SETUP walker-jit-package)
    crucible_add_package_test(samples.walker-package-shipping "${walkerProject}" Walker ${walkerLevel} 8 12 Jit Shipping)
    if(CRUCIBLE_BUILD_AOT)
        crucible_add_package_test(samples.walker-package-aot "${walkerProject}" Walker ${walkerLevel} 8 12
            NativeAot Development)
        set_property(TEST samples.walker-package-aot APPEND PROPERTY FIXTURES_SETUP walker-aot-package)
        crucible_add_package_test(samples.walker-package-aot-shipping "${walkerProject}" Walker ${walkerLevel} 8 12
            NativeAot Shipping)
        crucible_add_package_test(samples.diorama-package-aot
            "${dioramaWarm}/Diorama.crproject" Diorama
            6ea19c76-2e22-4a7a-be4d-df460ee6ee56 8 25 NativeAot Development)

        # The M10 demonstration (ADR 0102): on a copy of the Walker's project,
        # the Level run from the Cache, then from its JIT and NativeAOT packages,
        # each as a player runs it; the three runs must play out the same. The
        # packages are the ones samples.walker-package and -package-aot leave
        # (fixtures), so the same two aren't built twice.
        add_test(NAME samples.walker-packaged
            COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 10000000 --frame-rate 60
                --game-arg "warm-project=${walkerWarm}/Walker.crproject"
                --game-arg "check-packaged=${CMAKE_CURRENT_BINARY_DIR}"
                --game-arg "jit-package=${CMAKE_CURRENT_BINARY_DIR}/samples.walker-package/package"
                --game-arg "aot-package=${CMAKE_CURRENT_BINARY_DIR}/samples.walker-package-aot/package"
                --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/packaged-settings.json")
        set_tests_properties(samples.walker-packaged PROPERTIES LABELS "integration;gpu;aot" TIMEOUT 900
            ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
            PASS_REGULAR_EXPRESSION "LevelChecks: all [0-9]+ checks passed"
            FIXTURES_REQUIRED "walker-jit-package;walker-aot-package")
    endif()
    # A game using a compiled plugin (ADR 0118), the copy launcher.jit.plugins
    # leaves: the plugin's assembly published with it or compiled in, its
    # asset cooked, and its system run.
    set(pluginsProject "${CMAKE_CURRENT_BINARY_DIR}/plugins-compiled-project/Walker.crproject")
    crucible_add_package_test(samples.plugins-package "${pluginsProject}" Walker ${walkerLevel} 9 12 Jit Development
        INCLUDE "Waypoints:Paths" EXPECT "the plugin's system started")
    set_property(TEST samples.plugins-package APPEND PROPERTY FIXTURES_REQUIRED plugins-project)
    if(CRUCIBLE_BUILD_AOT)
        crucible_add_package_test(samples.plugins-package-aot "${pluginsProject}" Walker ${walkerLevel} 9 12
            NativeAot Development INCLUDE "Waypoints:Paths" EXPECT "the plugin's system started")
        set_property(TEST samples.plugins-package-aot APPEND PROPERTY FIXTURES_REQUIRED plugins-project)
    endif()

    # The physics benchmark (ADR 0155): samples/PhysicsBench warmed, packaged
    # Shipping in each runtime, and run small on a fixed clock (skipped
    # without the shipping preset's build); the two must do the same work.
    # The ADR's numbers come from the default sizes (no ARGS).
    set(benchWarm "${CMAKE_CURRENT_BINARY_DIR}/warm/PhysicsBench")
    crucible_add_warm_test(samples.physics-bench-warm "${PROJECT_SOURCE_DIR}/samples/PhysicsBench/Project/PhysicsBench.crproject"
        PhysicsBench "${benchWarm}" physics-bench-warm)
    set(benchGame "${PROJECT_SOURCE_DIR}/tests/packaging/bench_game.cmake")
    # The 2D benchmark (ADR 0158) is the same project's Arena2D, named as the
    # scene to start in, its report physics-bench-2d.json.
    set(bench2DScene "b3e4c000-0158-4000-8000-000000000010")
    function(crucible_add_bench_test name runtime fixture)
        cmake_parse_arguments(PARSE_ARGV 3 bench "" "SCENE;REPORT_NAME" "")
        set(arguments "bodies=300,characters=10,queries=200,steps=120,warmup=10")
        if(bench_SCENE)
            string(APPEND arguments ",scene=${bench_SCENE}")
        endif()
        if(NOT bench_REPORT_NAME)
            set(bench_REPORT_NAME physics-bench.json)
        endif()
        add_test(NAME ${name}
            COMMAND "${CMAKE_COMMAND}" "-DEDITOR=$<TARGET_FILE:crucible_editor>" "-DENGINE=${engineDirectory}"
                "-DPROJECT=${benchWarm}/PhysicsBench.crproject" -DRUNTIME=${runtime} -DCONFIGURATION=Shipping
                "-DSHIPPING_TOOLKIT=${crucibleShippingDir}/src/native/launcher/CrucibleModule.json"
                "-DARGS=${arguments}" "-DREPORT_NAME=${bench_REPORT_NAME}"
                "-DOUT=${CMAKE_CURRENT_BINARY_DIR}/${name}" -P "${benchGame}")
        set(labels "integration;gpu")
        if(runtime STREQUAL "NativeAot")
            set(labels "integration;gpu;aot")
        endif()
        set_tests_properties(${name} PROPERTIES LABELS "${labels}" TIMEOUT 900 SKIP_RETURN_CODE 77
            ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen" FIXTURES_REQUIRED physics-bench-warm FIXTURES_SETUP ${fixture}
            PASS_REGULAR_EXPRESSION "bench_game: PhysicsBench \\(${runtime}, Shipping\\) ran 120 steps")
    endfunction()
    crucible_add_bench_test(samples.physics-bench-jit Jit physics-bench-jit)
    crucible_add_bench_test(samples.physics-bench-2d-jit Jit physics-bench-2d-jit
        SCENE ${bench2DScene} REPORT_NAME physics-bench-2d.json)
    if(CRUCIBLE_BUILD_AOT)
        crucible_add_bench_test(samples.physics-bench-aot NativeAot physics-bench-aot)
        crucible_add_bench_test(samples.physics-bench-2d-aot NativeAot physics-bench-2d-aot
            SCENE ${bench2DScene} REPORT_NAME physics-bench-2d.json)
        foreach(kind "" "-2d")
            set(report "physics-bench${kind}.json")
            add_test(NAME samples.physics-bench${kind}-match
                COMMAND "${CMAKE_COMMAND}"
                    "-DREPORTS=${CMAKE_CURRENT_BINARY_DIR}/samples.physics-bench${kind}-jit/${report},${CMAKE_CURRENT_BINARY_DIR}/samples.physics-bench${kind}-aot/${report}"
                    -P "${benchGame}")
            set_tests_properties(samples.physics-bench${kind}-match PROPERTIES LABELS "integration;gpu;aot"
                SKIP_RETURN_CODE 77 FIXTURES_REQUIRED "physics-bench${kind}-jit;physics-bench${kind}-aot"
                PASS_REGULAR_EXPRESSION "bench_game: the checksums match")
        endforeach()
    endif()

    # The forest benchmark (ADR 0183): samples/ForestBench packaged and run
    # small, to know it still works; never judged on time. Its real sizes
    # are run by hand (samples/ForestBench/README.md).
    set(forestWarm "${CMAKE_CURRENT_BINARY_DIR}/warm/ForestBench")
    crucible_add_warm_test(samples.forest-bench-warm "${PROJECT_SOURCE_DIR}/samples/ForestBench/Project/ForestBench.crproject"
        ForestBench "${forestWarm}" forest-bench-warm)
    add_test(NAME samples.forest-bench
        COMMAND "${CMAKE_COMMAND}" "-DEDITOR=$<TARGET_FILE:crucible_editor>" "-DENGINE=${engineDirectory}"
            "-DPROJECT=${forestWarm}/ForestBench.crproject" -DRUNTIME=Jit -DCONFIGURATION=Development
            "-DARGS=densities=0/1,frames=18,warmup=5" "-DOUT=${CMAKE_CURRENT_BINARY_DIR}/samples.forest-bench"
            -P "${PROJECT_SOURCE_DIR}/tests/packaging/frame_bench.cmake")
    set_tests_properties(samples.forest-bench PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen" FIXTURES_REQUIRED forest-bench-warm
        PASS_REGULAR_EXPRESSION "frame_bench: ForestBench \\(Jit, Development\\) ran 2 sizes, up to 40000")

    # The particle benchmark (ADR 0185), the same way.
    set(effectsWarm "${CMAKE_CURRENT_BINARY_DIR}/warm/EffectsBench")
    crucible_add_warm_test(samples.effects-bench-warm "${PROJECT_SOURCE_DIR}/samples/EffectsBench/Project/EffectsBench.crproject"
        EffectsBench "${effectsWarm}" effects-bench-warm)
    add_test(NAME samples.effects-bench
        COMMAND "${CMAKE_COMMAND}" "-DEDITOR=$<TARGET_FILE:crucible_editor>" "-DENGINE=${engineDirectory}"
            "-DPROJECT=${effectsWarm}/EffectsBench.crproject" -DRUNTIME=Jit -DCONFIGURATION=Development
            "-DARGS=particles=0/200,frames=16,warmup=5,settle=1" "-DOUT=${CMAKE_CURRENT_BINARY_DIR}/samples.effects-bench"
            -P "${PROJECT_SOURCE_DIR}/tests/packaging/frame_bench.cmake")
    set_tests_properties(samples.effects-bench PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen" FIXTURES_REQUIRED effects-bench-warm
        PASS_REGULAR_EXPRESSION "frame_bench: EffectsBench \\(Jit, Development\\) ran 2 sizes, up to 200")

    # The crowd benchmark (ADR 0192), the same way.
    set(crowdWarm "${CMAKE_CURRENT_BINARY_DIR}/warm/CrowdBench")
    crucible_add_warm_test(samples.crowd-bench-warm "${PROJECT_SOURCE_DIR}/samples/CrowdBench/Project/CrowdBench.crproject"
        CrowdBench "${crowdWarm}" crowd-bench-warm)
    add_test(NAME samples.crowd-bench
        COMMAND "${CMAKE_COMMAND}" "-DEDITOR=$<TARGET_FILE:crucible_editor>" "-DENGINE=${engineDirectory}"
            "-DPROJECT=${crowdWarm}/CrowdBench.crproject" -DRUNTIME=Jit -DCONFIGURATION=Development
            "-DARGS=crowds=0/20,frames=16,warmup=5,settle=1" "-DOUT=${CMAKE_CURRENT_BINARY_DIR}/samples.crowd-bench"
            -P "${PROJECT_SOURCE_DIR}/tests/packaging/frame_bench.cmake")
    set_tests_properties(samples.crowd-bench PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen" FIXTURES_REQUIRED crowd-bench-warm
        PASS_REGULAR_EXPRESSION "frame_bench: CrowdBench \\(Jit, Development\\) ran 2 sizes, up to 20\n")

    # The glass benchmark (ADR 0195), the same way.
    set(glassWarm "${CMAKE_CURRENT_BINARY_DIR}/warm/GlassBench")
    crucible_add_warm_test(samples.glass-bench-warm "${PROJECT_SOURCE_DIR}/samples/GlassBench/Project/GlassBench.crproject"
        GlassBench "${glassWarm}" glass-bench-warm)
    add_test(NAME samples.glass-bench
        COMMAND "${CMAKE_COMMAND}" "-DEDITOR=$<TARGET_FILE:crucible_editor>" "-DENGINE=${engineDirectory}"
            "-DPROJECT=${glassWarm}/GlassBench.crproject" -DRUNTIME=Jit -DCONFIGURATION=Development
            "-DARGS=panes=0/250,frames=16,warmup=5" "-DOUT=${CMAKE_CURRENT_BINARY_DIR}/samples.glass-bench"
            -P "${PROJECT_SOURCE_DIR}/tests/packaging/frame_bench.cmake")
    set_tests_properties(samples.glass-bench PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen" FIXTURES_REQUIRED glass-bench-warm
        PASS_REGULAR_EXPRESSION "frame_bench: GlassBench \\(Jit, Development\\) ran 2 sizes, up to 250\n")

    # The Build Settings window checking itself (ADR 0098, 0100): on a copy
    # of the Walker's project (in the test's folder), scenes added from the
    # drop-down, reordered, and removed; a folder dragged in from the Assets
    # panel and an asset picked into Always Include; ReadyToRun turned off
    # and on; a build; the window saved as build-settings.png.
    add_test(NAME launcher.jit.build-settings
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-build-settings=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/build-settings-settings.json")
    set_tests_properties(launcher.jit.build-settings PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "BuildSettingsChecks: all [0-9]+ checks passed")

    # The Project Settings window checking itself (ADR 0186): on a new
    # project using Foliage, its sections, values changed and undone, and
    # sorting layers added, renamed, dragged, and deleted, with the scenes
    # and prefabs on them following; saved as project-settings-*.png.
    add_test(NAME launcher.jit.project-settings
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "check-project-settings=${CMAKE_CURRENT_BINARY_DIR}/project-settings"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/project-settings-settings.json")
    set_tests_properties(launcher.jit.project-settings PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "ProjectSettingsChecks: all [0-9]+ checks passed")

    # Releases, patches, and DLC checking themselves (ADR 0143): on a copy
    # of the Walker's project, a JIT Development package built, run, and
    # marked as a release; a version typed and Patch From set in the Build
    # Settings window; an entity added, the update built as a patch and run
    # (patched, the entity there); the patch made to name another release
    # and refused; a DLC added and cooked.
    add_test(NAME launcher.jit.releases
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-releases=${CMAKE_CURRENT_BINARY_DIR}/releases"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/releases-settings.json")
    set_tests_properties(launcher.jit.releases PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "ReleaseChecks: all [0-9]+ checks passed")

    # Packages for both platforms checking themselves (ADR 0146): on a copy of
    # the Walker's project, the other platform turned on, refused with no
    # other machine; the other machine set to this one ("local"), checked,
    # another build refused, and this platform's package built there without
    # a GPU, brought back, and run; built again sending nothing; a deletion sent.
    add_test(NAME launcher.jit.remote
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-remote=${CMAKE_CURRENT_BINARY_DIR}/remote"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/remote-settings.json")
    set_tests_properties(launcher.jit.remote PROPERTIES LABELS "integration;gpu" TIMEOUT 900
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "RemoteChecks: all [0-9]+ checks passed")

    # Autosave and recovery checking themselves (ADR 0148): on a copy of the
    # Walker's project, the scene kept for recovery before Play, offered
    # after an imitated crash and restored; kept once edits settle; offered
    # and discarded; a stale copy removed; Don't Save removing it.
    add_test(NAME launcher.jit.recovery
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-recovery=${CMAKE_CURRENT_BINARY_DIR}/recovery"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/recovery-settings.json")
    set_tests_properties(launcher.jit.recovery PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "RecoveryChecks: all [0-9]+ checks passed")

    # Multi-select checking itself (ADR 0149): on a copy of the Diorama's
    # village, Ctrl and Shift in the Hierarchy, Select All, Delete,
    # Duplicate, Copy and Paste on several, the handles about their middle,
    # the Inspector's shared components and mixed values, a box in the
    # viewport, and several rows dragged at once.
    add_test(NAME launcher.jit.multi-select
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${dioramaWarm}/Diorama.crproject"
            --game-arg "check-multi-select=${CMAKE_CURRENT_BINARY_DIR}/multi-select"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/multi-select-settings.json")
    set_tests_properties(launcher.jit.multi-select PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "MultiSelectChecks: all [0-9]+ checks passed")

    # Prefab editing checking itself (ADR 0150): on a copy of the village,
    # Create Prefab, Apply to each level of nested prefabs, Delete inside an
    # instance and Restore Removed, Apply All Overrides, Unpack Prefab, and
    # a row dragged into Assets.
    add_test(NAME launcher.jit.prefab-editing
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${dioramaWarm}/Diorama.crproject"
            --game-arg "check-prefab-editing=${CMAKE_CURRENT_BINARY_DIR}/prefab-editing"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/prefab-editing-settings.json")
    set_tests_properties(launcher.jit.prefab-editing PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "PrefabEditingChecks: all [0-9]+ checks passed")

    # The Prefab tab and editor documents checking themselves (ADR 0150,
    # 0151): on a copy of the village, a prefab opened in its tab, edited
    # with its own undo, saved with its instances following, documents
    # brought to the front by a press, closing asking, and play mode.
    add_test(NAME launcher.jit.prefab-tab
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${dioramaWarm}/Diorama.crproject"
            --game-arg "check-prefab-tab=${CMAKE_CURRENT_BINARY_DIR}/prefab-tab"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/prefab-tab-settings.json")
    set_tests_properties(launcher.jit.prefab-tab PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "PrefabTabChecks: all [0-9]+ checks passed")

    # Reopening the last scene checking itself (ADR 0152): on a copy of the
    # Diorama, a scene opened remembered in the settings file, reopened with
    # the project, Save As followed, and one gone since said so.
    add_test(NAME launcher.jit.last-scene
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${dioramaWarm}/Diorama.crproject"
            --game-arg "check-last-scene=${CMAKE_CURRENT_BINARY_DIR}/last-scene"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/last-scene-settings.json")
    set_tests_properties(launcher.jit.last-scene PROPERTIES LABELS "integration;gpu" TIMEOUT 120
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "LastSceneChecks: all [0-9]+ checks passed")

    # The start screen checking itself (ADR 0166): the editor started without
    # a project shows it, lists the recent projects with a missing one
    # removable, and opens one clicked.
    add_test(NAME launcher.jit.start-screen
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${dioramaWarm}/Diorama.crproject"
            --game-arg "check-start-screen=${CMAKE_CURRENT_BINARY_DIR}/start-screen"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/start-screen-settings.json")
    set_tests_properties(launcher.jit.start-screen PROPERTIES LABELS "integration;gpu" TIMEOUT 120
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "StartScreenChecks: all [0-9]+ checks passed")

    # The editor installed (ADR 0166): `cmake --install` into the build tree,
    # then the installed editor, run from its folder with no --managed-dir,
    # checks its start screen. Needs the shipping preset's build (skipped
    # without it).
    add_test(NAME install.editor
        COMMAND "${CMAKE_COMMAND}" "-DBUILD=${CMAKE_BINARY_DIR}" "-DOUT=${CMAKE_CURRENT_BINARY_DIR}/install-editor"
            "-DPROJECT=${dioramaWarm}/Diorama.crproject" "-DEDITOR_NAME=$<TARGET_FILE_NAME:crucible_editor>"
            -P "${PROJECT_SOURCE_DIR}/tests/packaging/install_editor.cmake")
    set_tests_properties(install.editor PROPERTIES LABELS "integration;gpu" TIMEOUT 600 SKIP_RETURN_CODE 77
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen" FIXTURES_REQUIRED diorama-warm
        PASS_REGULAR_EXPRESSION "StartScreenChecks: all [0-9]+ checks passed")

    # New Project and the Plugins window checking themselves (ADR 0153): a
    # project made with some official plugins, one ticked in the Plugins
    # window, one unticked that a scene and a prefab use, asked about first.
    add_test(NAME launcher.jit.new-project
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${dioramaWarm}/Diorama.crproject"
            --game-arg "check-new-project=${CMAKE_CURRENT_BINARY_DIR}/new-project"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/new-project-settings.json")
    set_tests_properties(launcher.jit.new-project PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "NewProjectChecks: all [0-9]+ checks passed")

    # Keeping the components nothing registers checking itself (ADR 0154): on
    # a copy using no official plugins, a scene's unregistered component kept,
    # shown as a card, written back, removed and undone, duplicated, and the
    # official plugin defining one turned on.
    add_test(NAME launcher.jit.unregistered
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${dioramaWarm}/Diorama.crproject"
            --game-arg "check-unregistered=${CMAKE_CURRENT_BINARY_DIR}/unregistered")
    set_tests_properties(launcher.jit.unregistered PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "UnregisteredChecks: all [0-9]+ checks passed")

    # Renaming and deleting in the Assets panel checking itself (ADR 0071):
    # on a copy of the Diorama, F2 and Delete on tiles, the sidecar and asset
    # ID moving with a file, refused names, the open scene's folder renamed,
    # and undo writing files and folders back.
    add_test(NAME launcher.jit.asset-files
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${dioramaWarm}/Diorama.crproject"
            --game-arg "check-asset-files=${CMAKE_CURRENT_BINARY_DIR}/asset-files"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/asset-files-settings.json")
    set_tests_properties(launcher.jit.asset-files PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "AssetFileChecks: all [0-9]+ checks passed")

    # Store integration checking itself (ADR 0145): on a copy of the Walker's
    # project, which uses the official Steam plugin, Build Settings' Steam
    # card, its app ID refused and set, a build refused without the
    # Steamworks SDK, then built with a stand-in SDK (steam_api beside the
    # game, steam_appid.txt), and run: Steam not starting, the game running on.
    add_test(NAME launcher.jit.store
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-store=${CMAKE_CURRENT_BINARY_DIR}/store"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/store-settings.json")
    set_tests_properties(launcher.jit.store PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "StoreChecks: all [0-9]+ checks passed")

    # Making and playing a mod checking itself (ADR 0144): on a copy of the
    # Walker's project, taking mods, a JIT Development package and its mod
    # kit built; a mod project made with the kit, the Level replaced and
    # given an entity, a cooked asset replaced from a file, a system added,
    # and the mod built; the package run with the mod in its player data
    # folder (loaded, its system run, its Level played), then with it off.
    add_test(NAME launcher.jit.mods
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-mods=${CMAKE_CURRENT_BINARY_DIR}/mods"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/mods-settings.json")
    set_tests_properties(launcher.jit.mods PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "ModChecks: all [0-9]+ checks passed")

    # The Physics plugin's editor part and import settings checking
    # themselves (ADR 0087, 0156): a copy of the Walker's project (in the
    # test's folder), a collider's notice cooked, the plugin's warning in the
    # Log, and the model's settings edited, reverted, and applied in the
    # inspector (PhysicsChecks, beside the plugin).
    add_test(NAME launcher.jit.physics
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-physics=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/physics-settings.json")
    set_tests_properties(launcher.jit.physics PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "PhysicsChecks: all [0-9]+ checks passed")

    # The CharacterController plugin checking itself (ADR 0156): on a copy of
    # the Walker's project, a controller added with its body in one undo step, and a Dynamic body
    # warned about in play (CharacterControllerChecks, beside the plugin).
    add_test(NAME launcher.jit.character-controller
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-character-controller=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/character-controller-settings.json")
    set_tests_properties(launcher.jit.character-controller PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "CharacterControllerChecks: all [0-9]+ checks passed")

    # The CharacterController2D plugin checking itself (ADR 0159), as 3D's:
    # a controller added with
    # its body in one undo step, and a Dynamic body warned about in play
    # (CharacterController2DChecks, beside the plugin).
    add_test(NAME launcher.jit.character-controller-2d
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-character-controller-2d=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/character-controller-2d-settings.json")
    set_tests_properties(launcher.jit.character-controller-2d PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "CharacterController2DChecks: all [0-9]+ checks passed")

    # The Sprite Sheet Editor checking itself (ADR 0107): a copy of the
    # Walker's project with a sheet added, opened from the inspector and by
    # becoming a sprite, sliced into a grid, a clip applied as a sub-asset.
    add_test(NAME launcher.jit.sprite-sheet
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-sprite-sheet=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/sprite-sheet-settings.json")
    set_tests_properties(launcher.jit.sprite-sheet PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "SpriteSheetChecks: all [0-9]+ checks passed")

    # Tilesets and tilemaps checking themselves (ADR 0108): a copy of the
    # Walker's project with a sheet added, a tilemap entity made from the
    # hierarchy, a tileset made by dropping the sheet on the Tiles panel,
    # tile shapes set, the map painted, erased, filled, and picked from with
    # undo, and its file renamed, copied, and deleted with the entity.
    add_test(NAME launcher.jit.tilemaps
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-tilemaps=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/tilemaps-settings.json")
    set_tests_properties(launcher.jit.tilemaps PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "TilemapChecks: all [0-9]+ checks passed")

    # The M11 demonstration (ADR 0114): a copy of the Crossing sample, its
    # scene run standalone with the hero walked by a script under the bridge
    # and over it, then drawn in the editor at four window sizes: exactly its
    # 320x180 image scaled up, the sea round the island, a lamp's light, and
    # the hero under the deck or over it by its floor.
    add_test(NAME samples.crossing
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "source-project=${PROJECT_SOURCE_DIR}/samples/Crossing/Project/Crossing.crproject"
            --game-arg "check-crossing=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/crossing-settings.json")
    set_tests_properties(samples.crossing PROPERTIES LABELS "integration;gpu" TIMEOUT 400
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "CrossingChecks: all [0-9]+ checks passed")

    # 2D lights checking themselves (ADR 0113): on a copy of the Walker's
    # project, Create > 2D's lights made with their defaults and undone, a
    # scene of them saved and opened again, a spot's cone drawn (the window
    # saved as lights-2d.png), and an Unlit sorting layer reaching the renderer.
    add_test(NAME launcher.jit.lights-2d
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-lights-2d=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/lights-2d-settings.json")
    set_tests_properties(launcher.jit.lights-2d PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "Light2DChecks: all [0-9]+ checks passed")

    # The official Lights2D plugin's gizmos checking themselves (ADR 0139):
    # on a copy of the Walker's project using only that plugin, a selected
    # spot's cone and a point's range drawn whatever tool is on, nothing
    # with nothing selected (the window saved as lights-2d.png).
    add_test(NAME launcher.jit.lights-2d-gizmos
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-lights-2d-gizmos=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/lights-2d-gizmos-settings.json")
    set_tests_properties(launcher.jit.lights-2d-gizmos PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "Lights2DChecks: all [0-9]+ checks passed")

    # The official Foliage plugin's brush and panel checking themselves (ADR
    # 0183): on a copy of the Walker's project using only that plugin, layers
    # added and edited, a density map started, and strokes painted, erased,
    # smoothed, and filled through the viewport, all undone and redone (the
    # window saved as foliage.png).
    add_test(NAME launcher.jit.foliage
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-foliage=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/foliage-settings.json")
    set_tests_properties(launcher.jit.foliage PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "FoliageChecks: all [0-9]+ checks passed")

    # The official Particles plugin in the editor (ADR 0185): on a copy of
    # EffectsBench, Play makes and draws particles, Pause holds them, an
    # effect changed on disk starts over, and Stop leaves none (the window
    # saved as particle-effects.png).
    add_test(NAME launcher.jit.particle-effects
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${effectsWarm}/EffectsBench.crproject"
            --game-arg "check-particle-effects=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/particle-effects-settings.json")
    set_tests_properties(launcher.jit.particle-effects PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen" FIXTURES_REQUIRED effects-bench-warm
        PASS_REGULAR_EXPRESSION "ParticlesChecks: all [0-9]+ checks passed")

    # Editing effects (ADR 0185): on a copy of EffectsBench, an effect's tab
    # edits, undoes, and saves its emitters, shows them as they play, and asks
    # before closing unsaved; and the selected effect plays in the scene, with
    # its icon and controls (saved as particle-editor-*.png).
    add_test(NAME launcher.jit.particle-editor
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${effectsWarm}/EffectsBench.crproject"
            --game-arg "check-particle-editor=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/particle-editor-settings.json")
    set_tests_properties(launcher.jit.particle-editor PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen" FIXTURES_REQUIRED effects-bench-warm
        PASS_REGULAR_EXPRESSION "ParticleEditorChecks: all [0-9]+ checks passed")

    # Editor assemblies checking themselves (ADR 0116): on a copy of the
    # Walker's project, Code/Editor built into Walker.Editor.dll and loaded
    # in the game's context, reloaded with it, game code needing
    # CRUCIBLE_EDITOR warned about, and a package without the editor code.
    add_test(NAME launcher.jit.editor-code
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-editor-code=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/editor-code-settings.json")
    set_tests_properties(launcher.jit.editor-code PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "EditorCodeChecks: all [0-9]+ checks passed")

    # The public editor API checking itself (ADR 0117): on a copy of the
    # Walker's project, a plugin in Code/Editor changed version by version:
    # its panel, commands, and menus, its undoable edits, its panel's state
    # across reloads and in the layout, and nothing of an old version left.
    add_test(NAME launcher.jit.editor-api
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-editor-api=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/editor-api-settings.json")
    set_tests_properties(launcher.jit.editor-api PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "EditorApiChecks: all [0-9]+ checks passed")

    # Workspaces checking themselves (ADR 0119): on a copy of the Walker's
    # project, an extension's workspaces opened as tabs for entities, shown
    # again, moved, their views rendered, their keys first while focused,
    # closed when their entity goes, and back after a restore or a reload.
    add_test(NAME launcher.jit.workspaces
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-workspaces=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/workspaces-settings.json")
    set_tests_properties(launcher.jit.workspaces PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "WorkspaceChecks: all [0-9]+ checks passed")

    # Opening editors checking itself (ADR 0120): on a copy of the Walker's
    # project, an extension's workspace opening textures and transforms:
    # asked which, Always Open With remembered and forgotten, and the
    # Inspector's Open button.
    add_test(NAME launcher.jit.open-with
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-open-with=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/open-with-settings.json")
    set_tests_properties(launcher.jit.open-with PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "OpenWithChecks: all [0-9]+ checks passed")

    # Viewport tools checking themselves (ADR 0121): on a copy of the
    # Walker's project, an extension's tool chosen by its key and button,
    # taking the left button while the camera keeps the right, its picks,
    # overlay, and keys, Escape back to Move, and its code reloaded.
    add_test(NAME launcher.jit.viewport-tools
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-viewport-tools=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/viewport-tools-settings.json")
    set_tests_properties(launcher.jit.viewport-tools PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "ViewportToolChecks: all [0-9]+ checks passed")

    # Scene edits for extensions checking themselves (ADR 0122): on a copy
    # of the Walker's project, an extension's Create item, and its say in
    # the editor's renames, duplicates, and deletes, before and after.
    add_test(NAME launcher.jit.scene-api
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-scene-api=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/scene-api-settings.json")
    set_tests_properties(launcher.jit.scene-api PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "SceneApiChecks: all [0-9]+ checks passed")

    # The editor extensions demonstration checking itself (ADR 0128): the
    # Walker's Characters plugin, its workspace, preview, and stats drawer,
    # and a package without its editor code.
    add_test(NAME launcher.jit.character-editor
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-character-editor=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/character-editor-settings.json")
    set_tests_properties(launcher.jit.character-editor PROPERTIES LABELS "integration;gpu" TIMEOUT 900
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "CharacterEditorChecks: all [0-9]+ checks passed")

    # Animation in the editor's scene checking itself (ADR 0161): the
    # Inspector's preview strip on a copy of the Walker's (a state machine, a
    # clip in its place, paused, scrubbed, ended) and Crossing's hero (a
    # sprite), the scene never changed.
    add_test(NAME launcher.jit.animation-preview
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "crossing-project=${PROJECT_SOURCE_DIR}/samples/Crossing/Project/Crossing.crproject"
            --game-arg "check-animation-preview=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/animation-preview-settings.json")
    set_tests_properties(launcher.jit.animation-preview PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "AnimationPreviewChecks: all [0-9]+ checks passed")

    # The animation state machine tab checking itself (ADR 0165): on a copy
    # of the Walker's project, its state machine edited as a graph (a state
    # added, renamed, given a clip, linked by a drag, undone and redone),
    # saved without a GUID with the layout in its sidecar, opened again as
    # it was left; Create making a new one.
    add_test(NAME launcher.jit.animation-state-machine
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-animation-state-machine=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/animation-state-machine-settings.json")
    set_tests_properties(launcher.jit.animation-state-machine PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "AnimationStateMachineWorkspaceChecks: all [0-9]+ checks passed")

    # Custom inspectors checking themselves (ADR 0126): on a copy of the
    # Walker's project, a component's, a field type's, and a marked field's
    # drawers, their values set as undo steps, and a reload.
    add_test(NAME launcher.jit.drawers
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-drawers=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/drawers-settings.json")
    set_tests_properties(launcher.jit.drawers PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "DrawerChecks: all [0-9]+ checks passed")

    # Preview viewports checking themselves (ADR 0125): the Walker in a
    # panel's preview world of its own, animating on its clock, held and
    # scrubbed; a sprite in 2D; the world freed with the panel.
    add_test(NAME launcher.jit.previews
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-previews=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/previews-settings.json")
    set_tests_properties(launcher.jit.previews PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "PreviewChecks: all [0-9]+ checks passed")

    # Asset thumbnails checking themselves (ADR 0132): on a copy of the
    # Diorama's project with a material, a prefab, a tileset, and a tilemap
    # added: thumbnails rendered on a clear background, cached, read back,
    # rendered again after a change; the tile size slider.
    add_test(NAME launcher.jit.thumbnails
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${dioramaWarm}/Diorama.crproject"
            --game-arg "check-thumbnails=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/thumbnails-settings.json")
    set_tests_properties(launcher.jit.thumbnails PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "ThumbnailChecks: all [0-9]+ checks passed")

    # Material editing checking itself (ADR 0170): on a copy of the
    # Diorama's project with a material shader added: Create > Material,
    # the Inspector's rows and hints, edits as undo steps, a drag changing
    # the loaded material live, Revert, and a type changed.
    add_test(NAME launcher.jit.materials
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${dioramaWarm}/Diorama.crproject"
            --game-arg "check-materials=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/materials-settings.json")
    set_tests_properties(launcher.jit.materials PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "MaterialChecks: all [0-9]+ checks passed")

    # Choosing the GPU checking itself (ADR 0172): the editor restarts once
    # on the GPU running, through Graphics.Restart, and checks it came back
    # on it.
    add_test(NAME launcher.jit.graphics
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "check-graphics=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/graphics-settings.json")
    set_tests_properties(launcher.jit.graphics PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "restarting on.*GraphicsChecks: all [0-9]+ checks passed")

    # Plugins checking themselves (ADR 0118): on a copy of the Walker's
    # project, a source plugin built, loaded, run, and reloaded with the
    # game, packaged without its editor code, and built to share; a second
    # copy using the compiled build, which the package tests below run.
    add_test(NAME launcher.jit.plugins
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-plugins=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/plugins-settings.json")
    set_tests_properties(launcher.jit.plugins PROPERTIES LABELS "integration;gpu" TIMEOUT 900
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen" FIXTURES_SETUP plugins-project
        PASS_REGULAR_EXPRESSION "PluginChecks: all [0-9]+ checks passed")

    # Importing dropped files checking itself (ADR 0115): on a copy of the
    # Walker's project, the platform's file drag events handed to the editor
    # as a drop would give them: the note and highlight, the image and name
    # questions, folders, .gltf buffers, and placing on the viewport and the
    # hierarchy.
    add_test(NAME launcher.jit.drops
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-drops=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/drops-settings.json")
    set_tests_properties(launcher.jit.drops PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "DropChecks: all [0-9]+ checks passed")

    # The play toolbar checking itself (ADR 0088): a copy of the Walker's
    # project (in the test's folder), a ball timed through Pause before
    # Play, Step, Pause off, and Stop, each a click on the toolbar.
    add_test(NAME launcher.jit.play-toolbar
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-play-toolbar=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/play-toolbar-settings.json")
    set_tests_properties(launcher.jit.play-toolbar PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "PlayToolbarChecks: all [0-9]+ checks passed")

    # The Profiler checking itself (ADR 0180): open during Play of a copy of
    # the Walker's project, its timeline has the main thread's phases and the
    # game's systems, the workers' jobs, and the GPU's passes.
    add_test(NAME launcher.jit.profiler
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-profiler=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/profiler-settings.json")
    set_tests_properties(launcher.jit.profiler PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "ProfilerChecks: all [0-9]+ checks passed")

    # Loading a scene while frames go on (ADR 0099): the Walker's Level
    # loaded into the editor's world with Scene.LoadAsync, its entities
    # coming in all in one frame, once nothing they need still loads.
    add_test(NAME launcher.jit.scene-loading
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-scene-loading=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/scene-loading-settings.json")
    set_tests_properties(launcher.jit.scene-loading PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "SceneLoadingChecks: all [0-9]+ checks passed")

    # Importing while frames go on (ADR 0194): a project of big textures
    # opened, its assets imported first on a thread of their own with a
    # window telling how it goes; then one changed, and a refresh that can't wait.
    add_test(NAME launcher.jit.importing
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 1000000
            --game-arg "check-importing=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/importing-settings.json")
    set_tests_properties(launcher.jit.importing PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "ImportingChecks: all [0-9]+ checks passed")

    # The Physics2D plugin checking itself (ADR 0159): a copy of the Walker's
    # project (in the test's folder), the collider warnings on the cards, a
    # Static body's Mass hidden, and the Physics2D scene's bodies falling in
    # play (Physics2DChecks, beside the plugin).
    add_test(NAME launcher.jit.physics2d
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-physics2d=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/physics2d-settings.json")
    set_tests_properties(launcher.jit.physics2d PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "Physics2DChecks: all [0-9]+ checks passed")

    # A chain's point handles checking themselves (ADR 0095; the Physics2D
    # plugin's, ADR 0159): a copy of the Walker's project (in the test's
    # folder), a chain made, its points inserted, moved, and deleted by drags
    # and keys, undone and redone.
    add_test(NAME launcher.jit.chain-handles
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "check-chain-handles=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/chain-handles-settings.json")
    set_tests_properties(launcher.jit.chain-handles PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "ChainHandleChecks: all [0-9]+ checks passed")

    # Pickers offering only valid choices (ADR 0089): a copy of the Walker's
    # project (in the test's folder), with the Diorama's house as a model
    # without a skeleton, each drop-down opened and its choices read.
    add_test(NAME launcher.jit.pickers
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${walkerWarm}/Walker.crproject"
            --game-arg "source-project=${PROJECT_SOURCE_DIR}/samples/Walker/Project/Walker.crproject"
            --game-arg "check-pickers=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/pickers-settings.json")
    set_tests_properties(launcher.jit.pickers PROPERTIES LABELS "integration;gpu" TIMEOUT 300
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        PASS_REGULAR_EXPRESSION "PickerChecks: all [0-9]+ checks passed")

    # Native modules checking themselves (ADR 0074): a copy of the Diorama's
    # project (in the test's folder) with its module built, loaded, played,
    # run standalone, and broken.
    add_test(NAME launcher.jit.native
        COMMAND crucible_editor --managed-dir "${engineDirectory}" --headless --frames 100000
            --game-arg "warm-project=${dioramaWarm}/Diorama.crproject"
            --game-arg "check-native=${CMAKE_CURRENT_BINARY_DIR}"
            --game-arg "settings=${CMAKE_CURRENT_BINARY_DIR}/native-settings.json")
    set_tests_properties(launcher.jit.native PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen" FIXTURES_SETUP native-project
        PASS_REGULAR_EXPRESSION "NativeChecks: all [0-9]+ checks passed")

    # A game with a plugin's C++ module (ADR 0137), the copy launcher.jit.native
    # leaves: the module beside the game and listed in Data/Modules.txt, or
    # linked into the NativeAOT executable with the game's; started either way.
    set(nativeProject "${CMAKE_CURRENT_BINARY_DIR}/native-project/Diorama.crproject")
    crucible_add_package_test(samples.native-plugin-package "${nativeProject}" Diorama
        6ea19c76-2e22-4a7a-be4d-df460ee6ee56 8 25 Jit Development EXPECT "Glow: the plugin's module started")
    set_property(TEST samples.native-plugin-package APPEND PROPERTY FIXTURES_REQUIRED native-project)
    if(CRUCIBLE_BUILD_AOT)
        crucible_add_package_test(samples.native-plugin-package-aot "${nativeProject}" Diorama
            6ea19c76-2e22-4a7a-be4d-df460ee6ee56 8 25 NativeAot Development EXPECT "Glow: the plugin's module started")
        set_property(TEST samples.native-plugin-package-aot APPEND PROPERTY FIXTURES_REQUIRED native-project)
    endif()

    # The same game with those plugins built to share (ADR 0191): their C#
    # compiled, their C++ source, built by the project; the C# calls it.
    set(nativeCompiledProject "${CMAKE_CURRENT_BINARY_DIR}/native-compiled-project/Diorama.crproject")
    crucible_add_package_test(samples.native-compiled-package "${nativeCompiledProject}" Diorama
        6ea19c76-2e22-4a7a-be4d-df460ee6ee56 8 25 Jit Development EXPECT "Chimes: 12 strikes")
    set_property(TEST samples.native-compiled-package APPEND PROPERTY FIXTURES_REQUIRED native-project)
    if(CRUCIBLE_BUILD_AOT)
        crucible_add_package_test(samples.native-compiled-package-aot "${nativeCompiledProject}" Diorama
            6ea19c76-2e22-4a7a-be4d-df460ee6ee56 8 25 NativeAot Development EXPECT "Chimes: 12 strikes")
        set_property(TEST samples.native-compiled-package-aot APPEND PROPERTY FIXTURES_REQUIRED native-project)
    endif()

    # The M7 demonstration (ADR 0077): the "done when" as one session from a
    # brand-new project, on Vulkan; on Windows on D3D12 too, the captures
    # compared.
    add_test(NAME launcher.jit.demonstration
        COMMAND "${CMAKE_COMMAND}" "-DEDITOR=$<TARGET_FILE:crucible_editor>" "-DENGINE=${engineDirectory}"
            "-DREPOSITORY=${PROJECT_SOURCE_DIR}" "-DOUT=${CMAKE_CURRENT_BINARY_DIR}/demonstration"
            -P "${PROJECT_SOURCE_DIR}/tests/demonstration/compare_demonstration.cmake")
    set_tests_properties(launcher.jit.demonstration PROPERTIES LABELS "integration;gpu" TIMEOUT 600
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen")

    # The editor's checks start with no project open and copy a sample into
    # their own folder, so nothing imports or builds into the samples
    # themselves: the checks, and the package tests copying the samples, run
    # at once (ADR 0109). Those not about the cold open copy a warm copy,
    # Cache and all, and wait for its warm-up (ADR 0110).
    set_property(TEST
        samples.walker
        samples.walker-level
        samples.walker-archive
        samples.walker-packaged
        launcher.jit.build-settings
        launcher.jit.physics
        launcher.jit.character-controller
        launcher.jit.character-controller-2d
        launcher.jit.sprite-sheet
        launcher.jit.tilemaps
        launcher.jit.play-toolbar
        launcher.jit.profiler
        launcher.jit.scene-loading
        launcher.jit.chain-handles
        launcher.jit.physics2d
        launcher.jit.pickers
        launcher.jit.lights-2d
        launcher.jit.drops
        launcher.jit.editor-code
        launcher.jit.editor-api
        launcher.jit.plugins
        launcher.jit.workspaces
        launcher.jit.open-with
        launcher.jit.viewport-tools
        launcher.jit.scene-api
        launcher.jit.previews
        launcher.jit.drawers
        launcher.jit.character-editor
        launcher.jit.animation-preview
        launcher.jit.animation-state-machine
        launcher.jit.lights-2d-gizmos
        launcher.jit.foliage
        launcher.jit.releases
        launcher.jit.mods
        launcher.jit.store
        launcher.jit.recovery
        launcher.jit.remote
        samples.walker-package
        samples.walker-package-shipping
        APPEND PROPERTY FIXTURES_REQUIRED walker-warm)
    set_property(TEST
        launcher.jit.viewport
        launcher.jit.hierarchy
        launcher.jit.inspector
        launcher.jit.play
        launcher.jit.standalone
        launcher.jit.native
        launcher.jit.thumbnails
        launcher.jit.multi-select
        launcher.jit.prefab-editing
        launcher.jit.asset-files
        launcher.jit.prefab-tab
        launcher.jit.last-scene
        launcher.jit.start-screen
        launcher.jit.new-project
        launcher.jit.unregistered
        launcher.jit.game-ui
        launcher.jit.ui-layout
        launcher.jit.ui-theme
        launcher.jit.shader
        launcher.jit.materials
        APPEND PROPERTY FIXTURES_REQUIRED diorama-warm)
    if(CRUCIBLE_BUILD_AOT)
        set_property(TEST samples.walker-package-aot samples.walker-package-aot-shipping
            APPEND PROPERTY FIXTURES_REQUIRED walker-warm)
        set_property(TEST samples.diorama-package-aot APPEND PROPERTY FIXTURES_REQUIRED diorama-warm)
    endif()

    # The M6 demonstration (ADR 0064): the UI showcase's menu driven by mouse,
    # keyboard, and gamepad scripts, and captured at four DPI scales; on
    # Windows, on D3D12 too, the captures compared.
    set(uiShowcaseGame
        "${CRUCIBLE_DOTNET_ARTIFACTS_DIR}/bin/Crucible.Samples.UiShowcase/${CRUCIBLE_DOTNET_CONFIGURATION_DIR}/Crucible.Samples.UiShowcase.dll")
    add_test(NAME samples.ui
        COMMAND "${CMAKE_COMMAND}" "-DLAUNCHER=$<TARGET_FILE:crucible_launcher>" "-DENGINE=${engineDirectory}"
            "-DGAME=${uiShowcaseGame}" "-DPROJECT=${PROJECT_SOURCE_DIR}/samples/UiShowcase/Project/UiShowcase.crproject"
            "-DOUT=${CMAKE_CURRENT_BINARY_DIR}/ui" -P "${PROJECT_SOURCE_DIR}/samples/UiShowcase/run_ui.cmake")
    set_tests_properties(samples.ui PROPERTIES LABELS "integration;gpu" TIMEOUT 180
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
        ENVIRONMENT_MODIFICATION "${_libraryPath}=path_list_prepend:$<TARGET_FILE_DIR:crucible_core>")

    # A game option needs a key and a value.
    add_test(NAME launcher.bad-game-arg COMMAND crucible_launcher --game-arg particles)
    set_tests_properties(launcher.bad-game-arg PROPERTIES LABELS integration WILL_FAIL TRUE)

    add_test(NAME launcher.bad-option COMMAND crucible_launcher --frames many)
    set_tests_properties(launcher.bad-option PROPERTIES LABELS integration WILL_FAIL TRUE)
    # A fixed clock steps by a frame (ADR 0105), so it needs --frame-rate.
    add_test(NAME launcher.fixed-clock-needs-frame-rate COMMAND crucible_launcher --fixed-clock)
    set_tests_properties(launcher.fixed-clock-needs-frame-rate PROPERTIES LABELS integration
        PASS_REGULAR_EXPRESSION "--fixed-clock needs --frame-rate")

    # Proves a hosting failure is reported: no engine assembly, so it must fail.
    add_test(NAME launcher.jit.missing-engine
        COMMAND crucible_launcher --managed-dir "${CMAKE_CURRENT_BINARY_DIR}/no-engine-here")
    set_tests_properties(launcher.jit.missing-engine PROPERTIES LABELS integration WILL_FAIL TRUE
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen")

    # A managed folder whose name isn't ASCII: on Windows only wmain receives
    # such a path intact. The setup test copies the engine there first.
    set(unicodeDirectory "${CMAKE_CURRENT_BINARY_DIR}/managed-Zoë-日本")
    add_test(NAME launcher.jit.unicode-path.setup
        COMMAND "${CMAKE_COMMAND}" -E copy_directory
            "${CRUCIBLE_DOTNET_ARTIFACTS_DIR}/bin/Crucible.Engine/${CRUCIBLE_DOTNET_CONFIGURATION_DIR}"
            "${unicodeDirectory}")
    set_tests_properties(launcher.jit.unicode-path.setup PROPERTIES FIXTURES_SETUP unicode-managed-dir)
    add_test(NAME launcher.jit.unicode-path
        COMMAND crucible_launcher --managed-dir "${unicodeDirectory}" --headless --frames 1)
    set_tests_properties(launcher.jit.unicode-path PROPERTIES
        LABELS "integration;gpu"
        FIXTURES_REQUIRED unicode-managed-dir
        ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen")

    # Crash reports (ADR 0178): for each way to crash, a run that crashes with
    # --crash-reports, then one that finds its report (CrashChecks). The
    # folder is emptied first.
    function(crucible_add_crash_tests runtime launcher)
        foreach(kind native abort managed)
            set(folder "${CMAKE_CURRENT_BINARY_DIR}/crashes-${runtime}-${kind}")
            set(fixture "crash-${runtime}-${kind}")
            add_test(NAME launcher.${runtime}.crash-${kind}-clean COMMAND "${CMAKE_COMMAND}" -E rm -rf "${folder}")
            set_tests_properties(launcher.${runtime}.crash-${kind}-clean PROPERTIES FIXTURES_SETUP "${fixture}-clean")
            # Through a script: CTest fails a run a signal ends, report or not.
            string(REPLACE ";" "|" command
                "${launcher};--headless;--frames;60;--crash-reports;${folder};--game-arg;check-crash=${kind}")
            add_test(NAME launcher.${runtime}.crash-${kind}
                COMMAND "${CMAKE_COMMAND}" "-DCOMMAND=${command}" -P "${PROJECT_SOURCE_DIR}/cmake/RunExpectingCrash.cmake")
            set_tests_properties(launcher.${runtime}.crash-${kind} PROPERTIES LABELS "integration;gpu;${runtime}"
                ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
                FIXTURES_REQUIRED "${fixture}-clean" FIXTURES_SETUP "${fixture}")
            add_test(NAME launcher.${runtime}.crash-${kind}-report
                COMMAND ${launcher} --headless --frames 60 --crash-reports "${folder}" --game-arg check-crash=after-${kind})
            set_tests_properties(launcher.${runtime}.crash-${kind}-report PROPERTIES LABELS "integration;gpu;${runtime}"
                ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen" FIXTURES_REQUIRED "${fixture}"
                PASS_REGULAR_EXPRESSION "CrashChecks: all [0-9]+ checks passed")
        endforeach()
    endfunction()
    crucible_add_crash_tests(jit "$<TARGET_FILE:crucible_launcher>;--managed-dir;${engineDirectory}")

    if(CRUCIBLE_BUILD_AOT)
        add_test(NAME launcher.aot.start COMMAND crucible_launcher_aot --headless --frames 60)
        set_tests_properties(launcher.aot.start PROPERTIES LABELS "integration;gpu;aot" ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen"
            PASS_REGULAR_EXPRESSION "ran 60 frames")

        # A NativeAOT engine compiles its game in, so it refuses --game.
        add_test(NAME launcher.aot.game-refused
            COMMAND crucible_launcher_aot --headless --frames 1 --game "${particlesGame}")
        set_tests_properties(launcher.aot.game-refused PROPERTIES LABELS "integration;gpu;aot"
            ENVIRONMENT "SDL_VIDEO_DRIVER=offscreen" PASS_REGULAR_EXPRESSION "--game needs the JIT engine")
        crucible_add_crash_tests(aot "$<TARGET_FILE:crucible_launcher_aot>")
    endif()
endif()
