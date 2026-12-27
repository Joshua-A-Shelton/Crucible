# A benchmark of whole frames: a copy of samples/ForestBench (ADR 0183),
# samples/EffectsBench (ADR 0185), samples/CrowdBench (ADR 0192),
# samples/SponzaBench (ADR 0193, its building fetched first) or
# samples/GlassBench (ADR 0195) packaged as a player gets it (the runtime and
# configuration given), then run headless at 1920 x 1080, unpaced by any
# display. Its table is printed, and kept with the JSON in OUT as
# forest-bench.txt and forest-bench.json, or named after the other. Without the
# shipping preset's build, a Shipping run is skipped (exit code 77).
#
#   cmake -DEDITOR=<CrucibleEditor> -DENGINE=<engine assemblies>
#         -DPROJECT=<ForestBench.crproject> -DRUNTIME=Jit|NativeAot
#         -DCONFIGURATION=Development|Shipping [-DSHIPPING_TOOLKIT=<CrucibleModule.json>]
#         [-DARGS=<key=value,...>] [-DBACKENDS=<vulkan,d3d12>] -DOUT=<folder> -P frame_bench.cmake
#
# ARGS are the benchmark's own (its Project/Code/BenchSettings.cs):
# densities=0/1/2, particles=0/1000, crowds=0/400, lights=0/64 or
# panes=0/250, frames, warmup, capture; EffectsBench's also settle and
# as=entities, CrowdBench's settle. With two BACKENDS, each runs in turn, its
# files named after it: forest-bench-d3d12.txt.

# Lists are comma-separated: a semicolon doesn't survive a test's command line.
string(REPLACE "," ";" ARGS "${ARGS}")
string(REPLACE "," ";" BACKENDS "${BACKENDS}")
foreach(variable EDITOR ENGINE PROJECT RUNTIME CONFIGURATION OUT)
    if(NOT ${variable})
        message(FATAL_ERROR "frame_bench: ${variable} is required")
    endif()
endforeach()
if(CONFIGURATION STREQUAL "Shipping" AND NOT EXISTS "${SHIPPING_TOOLKIT}")
    message("frame_bench: skipped: the shipping preset isn't built (no ${SHIPPING_TOOLKIT})")
    cmake_language(EXIT 77)
endif()

file(REMOVE_RECURSE "${OUT}")
file(MAKE_DIRECTORY "${OUT}")
get_filename_component(projectFolder "${PROJECT}" DIRECTORY)
get_filename_component(projectFile "${PROJECT}" NAME)
get_filename_component(game "${PROJECT}" NAME_WE)
string(REGEX REPLACE "(.)([A-Z])" "\\1-\\2" report "${game}") # ForestBench: forest-bench
string(TOLOWER "${report}" report)
file(COPY "${projectFolder}/" DESTINATION "${OUT}/project")
file(GLOB packageBuilds "${OUT}/project/Cache/Build/Package*" "${OUT}/project/Cache/Build/Aot*")
file(REMOVE_RECURSE "${OUT}/project/Build" ${packageBuilds})
file(READ "${OUT}/project/${projectFile}" settings)
string(JSON settings SET "${settings}" Build Runtime "\"${RUNTIME}\"")
string(JSON settings SET "${settings}" Build Configuration "\"${CONFIGURATION}\"")
file(WRITE "${OUT}/project/${projectFile}" "${settings}")

set(package "${OUT}/package")
execute_process(
    COMMAND "${EDITOR}" --managed-dir "${ENGINE}" --headless --frames 100000 --project "${OUT}/project/${projectFile}"
        --build "${package}" --game-arg "settings=${OUT}/settings.json"
    OUTPUT_VARIABLE built ERROR_VARIABLE built RESULT_VARIABLE result)
if(NOT result EQUAL 0 OR NOT built MATCHES "Built ${game}: ")
    message(FATAL_ERROR "frame_bench: the build failed (${result})\n${built}")
endif()

set(executable "${game}")
set(dataVariable "XDG_DATA_HOME=${OUT}/player data")
if(WIN32)
    set(executable "${game}.exe")
    set(dataVariable "LOCALAPPDATA=${OUT}/player data")
endif()
set(gameArgs "")
foreach(argument ${ARGS})
    list(APPEND gameArgs --game-arg "${argument}")
endforeach()
if(NOT BACKENDS)
    set(BACKENDS default)
endif()
foreach(backend ${BACKENDS})
    set(name "${report}")
    set(backendArgs "")
    if(NOT backend STREQUAL "default")
        set(name "${report}-${backend}")
        set(backendArgs --backend ${backend})
    endif()
    execute_process(
        COMMAND "${CMAKE_COMMAND}" -E env --unset=DOTNET_ROOT --unset=LD_LIBRARY_PATH "${dataVariable}"
            "${package}/${executable}" --headless ${backendArgs} --frames 1000000
            ${gameArgs} --game-arg "report=${OUT}/${name}.json"
        WORKING_DIRECTORY "${OUT}"
        OUTPUT_VARIABLE ran ERROR_VARIABLE ran RESULT_VARIABLE result)
    if(NOT result EQUAL 0 OR ran MATCHES "unhandled exception|nothing registered|threw"
        OR NOT EXISTS "${OUT}/${name}.json")
        message(FATAL_ERROR "frame_bench: the benchmark failed on ${backend} (${result})\n${ran}")
    endif()
    file(READ "${OUT}/${name}.txt" table)
    message("${backend}:\n${table}")
    file(READ "${OUT}/${name}.json" json)
    string(JSON runs LENGTH "${json}" Runs)
    math(EXPR last "${runs} - 1")
    string(JSON count GET "${json}" Runs ${last} Count)
    string(JSON timed GET "${json}" Runs ${last} GpuTimed)
    if(NOT timed)
        message(FATAL_ERROR "frame_bench: the GPU's frames weren't timed")
    endif()
endforeach()
message("frame_bench: ${game} (${RUNTIME}, ${CONFIGURATION}) ran ${runs} sizes, up to ${count}")
