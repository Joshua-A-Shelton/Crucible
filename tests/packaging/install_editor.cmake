# The editor installed and run from its folder (ADR 0166), for CTest's
# install.editor: `cmake --install` into a folder in the build tree (no
# desktop entry or Start menu shortcut), then the installed editor, with no
# --managed-dir, runs the start screen's checks (StartScreenChecks). Skipped
# (exit code 77) when the shipping preset's build, which the install needs,
# isn't built from the same sources. On macOS (ADR 0181) the install is an
# app bundle, Crucible.app, the editor in its Contents/MacOS and the rest in
# Contents/Resources, ad-hoc signed.
#
#   cmake -DBUILD=<build folder> -DOUT=<folder> -DPROJECT=<warm .crproject>
#         -DEDITOR_NAME=<CrucibleEditor or CrucibleEditor.exe> -P install_editor.cmake

foreach(variable BUILD OUT PROJECT EDITOR_NAME)
    if(NOT DEFINED ${variable})
        message(FATAL_ERROR "install_editor: -D${variable}=... is required")
    endif()
endforeach()

set(prefix "${OUT}/editor")
set(root "${prefix}")
if(APPLE)
    set(prefix "${OUT}/Crucible.app")
    set(root "${prefix}/Contents/MacOS")
endif()
set(ENV{CRUCIBLE_INSTALL_NO_SHORTCUT} 1)
execute_process(
    COMMAND "${CMAKE_COMMAND}" --install "${BUILD}" --prefix "${prefix}"
    RESULT_VARIABLE result OUTPUT_VARIABLE output ERROR_VARIABLE errors)
if(NOT result EQUAL 0)
    if(errors MATCHES "the shipping preset's build isn't at|is from other engine sources")
        message("install_editor: skipped: the shipping preset isn't built from these sources")
        cmake_language(EXIT 77)
    endif()
    message(FATAL_ERROR "install_editor: the install failed:\n${errors}")
endif()
if(APPLE)
    execute_process(COMMAND codesign --verify --deep --strict "${prefix}"
        OUTPUT_VARIABLE verified ERROR_VARIABLE verified RESULT_VARIABLE result)
    if(NOT result EQUAL 0)
        message(FATAL_ERROR "install_editor: Crucible.app's signature doesn't verify: ${verified}")
    endif()
endif()

execute_process(
    COMMAND "${root}/${EDITOR_NAME}" --headless --frames 100000
        --game-arg "warm-project=${PROJECT}"
        --game-arg "check-start-screen=${OUT}/start-screen"
        --game-arg "settings=${OUT}/settings.json"
    WORKING_DIRECTORY "${OUT}"
    RESULT_VARIABLE result OUTPUT_VARIABLE output ERROR_VARIABLE errors)
message("${output}${errors}")
if(NOT result EQUAL 0)
    message(FATAL_ERROR "install_editor: the installed editor exited with ${result}")
endif()
