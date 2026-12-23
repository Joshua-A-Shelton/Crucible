# A game packaged (ADR 0100, 0101, 0103): a copy of its project set to build
# the scene with the runtime and configuration given, made by the editor's
# --build, then copied somewhere else and run as a player would, with no
# options and with no .NET to find but its own (JIT) or none at all
# (NativeAOT). On macOS (ADR 0181) the package is an app bundle, ad-hoc
# signed, holding the same files in Contents/Resources and the executable in
# Contents/MacOS. A Development package logs everything, to its log file too;
# a Shipping one, made from the shipping preset's build, nothing but
# warnings and errors. Without that build, a Shipping test is skipped
# (exit code 77).
#
#   cmake -DEDITOR=<CrucibleEditor> -DENGINE=<engine assemblies>
#         -DPROJECT=<game.crproject> -DGAME=<name> -DSCENE=<scene ID>
#         -DASSETS=<assets cooked> -DENTITIES=<entities at the top>
#         -DRUNTIME=Jit|NativeAot -DCONFIGURATION=Development|Shipping
#         [-DSHIPPING_TOOLKIT=<the shipping build's CrucibleModule.json>]
#         [-DINCLUDE=<asset path also packed>] [-DEXPECT=<text a Development run prints>]
#         -DOUT=<folder> -P package_game.cmake

foreach(variable EDITOR ENGINE PROJECT GAME SCENE ASSETS ENTITIES RUNTIME CONFIGURATION OUT)
    if(NOT ${variable})
        message(FATAL_ERROR "package_game: ${variable} is required")
    endif()
endforeach()
if(CONFIGURATION STREQUAL "Shipping" AND NOT EXISTS "${SHIPPING_TOOLKIT}")
    message("package_game: skipped: the shipping preset isn't built (no ${SHIPPING_TOOLKIT})")
    cmake_language(EXIT 77)
endif()

file(REMOVE_RECURSE "${OUT}")
file(MAKE_DIRECTORY "${OUT}")

# The project copied (a warm copy, ADR 0110: imported, its code built)
# without its packages or the builds that make them, its build settings set.
get_filename_component(projectFolder "${PROJECT}" DIRECTORY)
get_filename_component(projectFile "${PROJECT}" NAME)
file(COPY "${projectFolder}/" DESTINATION "${OUT}/project")
file(GLOB packageBuilds "${OUT}/project/Cache/Build/Package*" "${OUT}/project/Cache/Build/Aot*")
file(REMOVE_RECURSE "${OUT}/project/Build" ${packageBuilds})
file(READ "${OUT}/project/${projectFile}" settings)
if(INCLUDE)
    set(include "\"${INCLUDE}\"")
else()
    set(include "")
endif()
string(JSON settings SET "${settings}" Build "{\"Scenes\": [\"${SCENE}\"], \"Include\": [${include}], \"Runtime\": \"${RUNTIME}\", \"Configuration\": \"${CONFIGURATION}\"}")
file(WRITE "${OUT}/project/${projectFile}" "${settings}")

set(package "${OUT}/package")
execute_process(
    COMMAND "${EDITOR}" --managed-dir "${ENGINE}" --headless --frames 100000 --project "${OUT}/project/${projectFile}"
        --build "${package}" --game-arg "settings=${OUT}/settings.json"
    OUTPUT_VARIABLE built ERROR_VARIABLE built RESULT_VARIABLE result)
message("${built}")
if(NOT result EQUAL 0 OR NOT built MATCHES "Built ${GAME}: ${ASSETS} assets")
    message(FATAL_ERROR "package_game: the build failed (${result})")
endif()

# The files are checked relative to the package's root: its folder, or on
# macOS its app bundle's Contents/Resources.
if(WIN32)
    set(executable "${GAME}.exe")
    set(library ".dll")
    set(bundle "")
elseif(APPLE)
    set(executable "../MacOS/${GAME}")
    set(library ".dylib")
    set(bundle "${GAME}.app/Contents/Resources/")
else()
    set(executable "${GAME}")
    set(library ".so")
    set(bundle "")
endif()
set(present "${executable}" "Data/Game.crpak")
# Its icon (ADR 0140): the windows' in Data, and on Linux a PNG and a desktop
# entry beside the executable (on Windows it's in the executable, on macOS
# in the bundle's Resources).
list(APPEND present "Data/Icon.png")
if(APPLE)
    list(APPEND present "../Info.plist" "AppIcon.icns" "../_CodeSignature/CodeResources")
elseif(NOT WIN32)
    list(APPEND present "${GAME}.png" "${GAME}.desktop")
endif()
set(absent "")
if(RUNTIME STREQUAL "Jit")
    if(WIN32)
        list(APPEND present "Crucible.Core.dll" "nethost.dll" "D3D12/D3D12Core.dll" "Data/hostfxr.dll" "Data/coreclr.dll")
    else()
        list(APPEND present "Crucible.Core${library}" "Data/libhostfxr${library}" "Data/libcoreclr${library}")
    endif()
    list(APPEND present "Data/${GAME}.dll" "Data/${GAME}.runtimeconfig.json" "Data/Crucible.Engine.dll")
else()
    # One executable: no core beside it, no assemblies, no runtime, and its
    # debug information left in the project's Cache.
    if(WIN32)
        list(APPEND present "D3D12/D3D12Core.dll")
        list(APPEND absent "Crucible.Core.dll" "nethost.dll" "${GAME}.pdb")
    else()
        list(APPEND absent "Crucible.Core${library}" "${GAME}.debug" "${GAME}.dSYM")
    endif()
    list(APPEND absent "Data/${GAME}.dll" "Data/Crucible.Engine.dll")
endif()
foreach(file ${present})
    if(NOT EXISTS "${package}/${bundle}${file}")
        message(FATAL_ERROR "package_game: the package has no ${bundle}${file}")
    endif()
endforeach()
foreach(file ${absent})
    if(EXISTS "${package}/${bundle}${file}")
        message(FATAL_ERROR "package_game: the package has ${bundle}${file}, which it shouldn't")
    endif()
endforeach()

# On macOS the bundle is signed, every library and executable in it too.
if(APPLE)
    execute_process(COMMAND codesign --verify --deep --strict "${package}/${GAME}.app"
        OUTPUT_VARIABLE verified ERROR_VARIABLE verified RESULT_VARIABLE result)
    if(NOT result EQUAL 0)
        message(FATAL_ERROR "package_game: ${GAME}.app's signature doesn't verify: ${verified}")
    endif()
endif()

# On Windows a game opens no console: its executable is a GUI program (the
# PE header's Subsystem, 2) while the editor's launcher is a console one (3).
if(WIN32)
    file(READ "${package}/${executable}" lfanew OFFSET 60 LIMIT 4 HEX)
    string(REGEX REPLACE "^(..)(..)(..)(..)$" "\\4\\3\\2\\1" lfanew "${lfanew}")
    math(EXPR subsystemAt "0x${lfanew} + 92")
    file(READ "${package}/${executable}" subsystem OFFSET ${subsystemAt} LIMIT 2 HEX)
    if(NOT subsystem STREQUAL "0200")
        message(FATAL_ERROR "package_game: ${executable} isn't a GUI program (Subsystem ${subsystem})")
    endif()
endif()

if(RUNTIME STREQUAL "Jit")
    # ReadyToRun puts machine code beside the IL, so the engine's assembly grows.
    file(SIZE "${ENGINE}/Crucible.Engine.dll" ilSize)
    file(SIZE "${package}/${bundle}Data/Crucible.Engine.dll" packagedSize)
    math(EXPR grown "${packagedSize} * 2 / 3")
    if(NOT grown GREATER ilSize)
        message(FATAL_ERROR "package_game: the engine isn't ReadyToRun (${ilSize} bytes built, ${packagedSize} packaged)")
    endif()
    set(loaded "loaded ${GAME}.dll")
else()
    set(loaded "${GAME} compiled in")
endif()

# Somewhere else, under a name with a space, with no .NET on the PATH and
# nothing pointing at one, and the player's data folder (for the log file)
# in the test's folder.
set(elsewhere "${OUT}/elsewhere/${GAME} Game")
file(COPY "${package}/" DESTINATION "${elsewhere}")
set(playerData "${OUT}/player data")
set(gameData "${playerData}/${GAME}")
if(WIN32)
    set(path "C:\\Windows\\System32;C:\\Windows")
    set(dataVariable "LOCALAPPDATA=${playerData}")
elseif(APPLE)
    # macOS's player data is under the home folder (ADR 0181).
    set(path "/usr/bin:/bin")
    set(dataVariable "HOME=${playerData}")
    set(gameData "${playerData}/Library/Application Support/${GAME}")
else()
    set(path "/usr/bin:/bin")
    set(dataVariable "XDG_DATA_HOME=${playerData}")
endif()
set(logFile "${gameData}/${GAME}.log")
foreach(run 1 2)
    execute_process(
        COMMAND "${CMAKE_COMMAND}" -E env --unset=DOTNET_ROOT --unset=LD_LIBRARY_PATH --unset=DYLD_LIBRARY_PATH "PATH=${path}" "${dataVariable}"
            "${elsewhere}/${bundle}${executable}" --headless --frames 120
        WORKING_DIRECTORY "${OUT}"
        OUTPUT_VARIABLE ran ERROR_VARIABLE ran RESULT_VARIABLE result)
    message("${ran}")
    # A component nothing registered means the game, or its C++ module, didn't start.
    if(NOT result EQUAL 0 OR ran MATCHES "unhandled exception|nothing registered")
        message(FATAL_ERROR "package_game: the packaged ${GAME} failed (${result})")
    endif()
endforeach()

if(CONFIGURATION STREQUAL "Development")
    # Everything printed, and the same in the log file, the run before kept.
    file(READ "${logFile}" logged)
    set(expectations "${loaded}" "reading ${ASSETS} assets from Game.crpak"
        "opened ${SCENE}: ${ENTITIES} entities at the top" "ran 120 frames")
    if(EXPECT)
        list(APPEND expectations "${EXPECT}")
    endif()
    foreach(expected ${expectations})
        string(FIND "${ran}" "${expected}" printed)
        string(FIND "${logged}" "${expected}" written)
        if(printed EQUAL -1 OR written EQUAL -1)
            message(FATAL_ERROR "package_game: the packaged ${GAME} didn't print and log \"${expected}\"")
        endif()
    endforeach()
    if(NOT EXISTS "${gameData}/${GAME}-previous.log")
        message(FATAL_ERROR "package_game: the run before's log wasn't kept as ${GAME}-previous.log")
    endif()
else()
    # Information compiled out: the engine's and the game's alike, so a clean
    # run leaves no log file.
    if(ran MATCHES "Crucible\\.Hosting:|${GAME}\\.")
        message(FATAL_ERROR "package_game: the Shipping ${GAME} printed information")
    endif()
    if(EXISTS "${logFile}")
        message(FATAL_ERROR "package_game: a clean Shipping run wrote ${logFile}")
    endif()
endif()
message("package_game: the ${GAME} package (${RUNTIME}, ${CONFIGURATION}) ran from elsewhere")
