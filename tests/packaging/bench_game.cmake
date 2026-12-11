# The physics benchmark (ADR 0155): a copy of samples/PhysicsBench's warm
# project packaged as a player gets it (the runtime and configuration given),
# then run headless on a fixed clock, one physics step a frame, with the
# benchmark's game arguments. Its report is printed and kept in OUT as
# physics-bench.json, or the REPORT_NAME given (the 2D benchmark's,
# physics-bench-2d.json, ADR 0158; its ARGS name Arena2D as the scene). Without the shipping preset's build, a Shipping run is skipped
# (exit code 77).
#
#   cmake -DEDITOR=<CrucibleEditor> -DENGINE=<engine assemblies>
#         -DPROJECT=<PhysicsBench.crproject> -DRUNTIME=Jit|NativeAot
#         -DCONFIGURATION=Development|Shipping [-DSHIPPING_TOOLKIT=<CrucibleModule.json>]
#         [-DARGS=<key=value,...>] [-DREPORT_NAME=<file>] -DOUT=<folder> -P bench_game.cmake
#
# Or, to check two runs did the same work (their checksums match):
#
#   cmake -DREPORTS=<physics-bench.json,physics-bench.json> -P bench_game.cmake

# Lists are comma-separated: a semicolon doesn't survive a test's command line.
string(REPLACE "," ";" REPORTS "${REPORTS}")
string(REPLACE "," ";" ARGS "${ARGS}")
if(REPORTS)
    set(checksums "")
    foreach(report ${REPORTS})
        # A run that failed has said so; one skipped (no shipping build) skips this.
        if(NOT EXISTS "${report}")
            message("bench_game: skipped: no report at ${report}")
            cmake_language(EXIT 77)
        endif()
        file(READ "${report}" json)
        string(JSON checksum GET "${json}" Checksum)
        string(JSON runtime GET "${json}" Runtime)
        message("bench_game: ${runtime}: ${checksum}")
        list(APPEND checksums "${checksum}")
    endforeach()
    list(REMOVE_DUPLICATES checksums)
    list(LENGTH checksums distinct)
    if(NOT distinct EQUAL 1)
        message(FATAL_ERROR "bench_game: the runs did different work (checksums ${checksums})")
    endif()
    message("bench_game: the checksums match")
    return()
endif()

foreach(variable EDITOR ENGINE PROJECT RUNTIME CONFIGURATION OUT)
    if(NOT ${variable})
        message(FATAL_ERROR "bench_game: ${variable} is required")
    endif()
endforeach()
if(CONFIGURATION STREQUAL "Shipping" AND NOT EXISTS "${SHIPPING_TOOLKIT}")
    message("bench_game: skipped: the shipping preset isn't built (no ${SHIPPING_TOOLKIT})")
    cmake_language(EXIT 77)
endif()

file(REMOVE_RECURSE "${OUT}")
file(MAKE_DIRECTORY "${OUT}")

# The warm copy copied without its packages, set to build its scene.
get_filename_component(projectFolder "${PROJECT}" DIRECTORY)
get_filename_component(projectFile "${PROJECT}" NAME)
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
message("${built}")
if(NOT result EQUAL 0 OR NOT built MATCHES "Built PhysicsBench: ")
    message(FATAL_ERROR "bench_game: the build failed (${result})")
endif()

if(WIN32)
    set(executable "PhysicsBench.exe")
else()
    set(executable "PhysicsBench")
endif()
set(gameArgs "")
foreach(argument ${ARGS})
    list(APPEND gameArgs --game-arg "${argument}")
endforeach()
if(NOT REPORT_NAME)
    set(REPORT_NAME "physics-bench.json")
endif()
set(report "${OUT}/${REPORT_NAME}")
# The player's data folder (for a log file) in the test's folder.
if(WIN32)
    set(dataVariable "LOCALAPPDATA=${OUT}/player data")
else()
    set(dataVariable "XDG_DATA_HOME=${OUT}/player data")
endif()
execute_process(
    COMMAND "${CMAKE_COMMAND}" -E env --unset=DOTNET_ROOT --unset=LD_LIBRARY_PATH "${dataVariable}"
        "${package}/${executable}" --headless --fixed-clock --frame-rate 60 --frames 100000
        ${gameArgs} --game-arg "report=${report}"
    WORKING_DIRECTORY "${OUT}"
    OUTPUT_VARIABLE ran ERROR_VARIABLE ran RESULT_VARIABLE result)
message("${ran}")
if(NOT result EQUAL 0 OR ran MATCHES "unhandled exception|nothing registered|threw" OR NOT EXISTS "${report}")
    message(FATAL_ERROR "bench_game: the benchmark failed (${result})")
endif()
# The report as a table: a Shipping game prints nothing of its own.
file(READ "${report}" json)
foreach(key Runtime Bodies Characters Queries Warmup Steps Workers Checksum)
    string(JSON ${key} GET "${json}" ${key})
endforeach()
set(table "${Runtime}, ${CONFIGURATION}: ${Bodies} bodies, ${Characters} characters, ${Queries} queries a step; ")
string(APPEND table "${Steps} steps after ${Warmup}, ${Workers} workers\n")
string(APPEND table "  per step, in ms               median       p95       max\n")
string(JSON systems LENGTH "${json}" Systems)
math(EXPR last "${systems} - 1")
foreach(i RANGE ${last})
    string(JSON name GET "${json}" Systems ${i} Name)
    set(row "  ${name}                              ")
    string(SUBSTRING "${row}" 0 30 row)
    foreach(column Median P95 Max)
        string(JSON value GET "${json}" Systems ${i} ${column})
        # Whole microseconds, shown as milliseconds.
        math(EXPR whole "${value} / 1000")
        math(EXPR part "${value} % 1000 + 1000")
        string(SUBSTRING "${part}" 1 3 part)
        set(value "          ${whole}.${part}")
        string(LENGTH "${value}" length)
        math(EXPR start "${length} - 10")
        string(SUBSTRING "${value}" ${start} 10 value)
        string(APPEND row "${value}")
    endforeach()
    string(APPEND table "${row}\n")
endforeach()
message("${table}")
string(JSON steps GET "${json}" Steps)
string(JSON lost GET "${json}" Lost)
if(NOT lost EQUAL 0)
    message(FATAL_ERROR "bench_game: ${lost} bodies fell out of the arena")
endif()
string(JSON checksum GET "${json}" Checksum)
message("bench_game: PhysicsBench (${RUNTIME}, ${CONFIGURATION}) ran ${steps} steps, checksum ${checksum}")
