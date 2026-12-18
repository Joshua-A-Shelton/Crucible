# Run by `cmake --install` (cmake/CrucibleInstall.cmake, ADR 0166): copies
# the editor and what building a game needs into CMAKE_INSTALL_PREFIX, and
# writes module toolkits (CrucibleModule.json, ADR 0074) whose paths are
# relative to the toolkit's own folder, so the folder can live anywhere.
#
#   <prefix>/            the editor and launchers, the native libraries, the
#                        engine's and the editor's assemblies, EditorAssets,
#                        Fonts, shaders, Plugins, CrucibleModule.json
#   <prefix>/include/    headers for a game's native module
#   <prefix>/lib/        static libraries and the AOT launcher's objects, for
#                        NativeAOT packages; BindGen
#   <prefix>/Shipping/   the shipping preset's build, for Shipping packages,
#                        laid out the same way

# macOS (ADR 0181): the editor is installed as an app bundle, which comes
# with the port's packaging step; until then this layout's relocation
# (ELF run paths) doesn't apply there.
if(CRUCIBLE_INSTALL_APPLE)
    message(FATAL_ERROR "Crucible: installing the editor on macOS isn't built yet (ADR 0181, the port's packaging step)")
endif()

set(prefix "${CRUCIBLE_INSTALL_PREFIX}")
get_filename_component(prefix "${prefix}" ABSOLUTE)
if(DEFINED ENV{DESTDIR})
    set(prefix "$ENV{DESTDIR}${prefix}")
endif()

# The shipping build must be there and built from the same engine sources:
# a Shipping package made from another version's engine would differ from
# what Development packages and Play run.
set(shippingToolkit "${CRUCIBLE_INSTALL_SHIPPING_DIR}/src/native/launcher/CrucibleModule.json")
set(shippingBuildId "${CRUCIBLE_INSTALL_SHIPPING_DIR}/generated/managed/CrucibleBuild.g.cs")
if(NOT EXISTS "${shippingToolkit}" OR NOT EXISTS "${shippingBuildId}")
    message(FATAL_ERROR "Crucible: the shipping preset's build isn't at ${CRUCIBLE_INSTALL_SHIPPING_DIR}, and Shipping "
        "packages come from it: cmake --preset shipping && cmake --build --preset shipping, then install again "
        "(or set CRUCIBLE_SHIPPING_DIR)")
endif()
file(READ "${CRUCIBLE_INSTALL_BUILD_ID}" releaseId)
file(READ "${shippingBuildId}" shippingId)
if(NOT releaseId STREQUAL shippingId)
    message(FATAL_ERROR "Crucible: the shipping build at ${CRUCIBLE_INSTALL_SHIPPING_DIR} is from other engine "
        "sources than this one: cmake --build --preset shipping, then install again")
endif()

# A fresh folder each time, so nothing from an older install lingers; the
# folder is only ever the install's own.
if(EXISTS "${prefix}/CrucibleModule.json")
    file(REMOVE_RECURSE "${prefix}")
elseif(EXISTS "${prefix}")
    file(GLOB existing "${prefix}/*")
    if(existing)
        message(FATAL_ERROR "Crucible: ${prefix} has files that aren't an installed editor; "
            "choose an empty or new folder with --prefix")
    endif()
endif()
file(MAKE_DIRECTORY "${prefix}")

function(copy_into source destination)
    if(NOT EXISTS "${source}")
        message(FATAL_ERROR "Crucible: ${source} is missing: build the preset before installing")
    endif()
    file(COPY "${source}" DESTINATION "${destination}" FOLLOW_SYMLINK_CHAIN)
endfunction()

# Linux: a library or executable copied out of the build finds its
# neighbours by an absolute path into the build; point it at its own folder
# (and the install's top, for the plugins' libraries) instead.
function(relocate file runpath)
    if(CRUCIBLE_INSTALL_WINDOWS)
        return()
    endif()
    file(READ_ELF "${file}" RUNPATH current)
    if(NOT current)
        file(READ_ELF "${file}" RPATH current)
    endif()
    if(current)
        file(RPATH_SET FILE "${file}" NEW_RPATH "${runpath}")
    endif()
endfunction()

# Writes one toolkit, copying what it names into `root`: everything a path
# in it points at ends up under root, and the path is rewritten relative to
# root. Tools found on the system (CMake, the compiler, dotnet, clang) stay
# where they are.
function(install_toolkit source root shippingRelative)
    file(READ "${source}" json)

    # Headers: every include directory merged into one.
    string(JSON count LENGTH "${json}" IncludeDirectories)
    math(EXPR last "${count} - 1")
    foreach(index RANGE ${last})
        string(JSON directory GET "${json}" IncludeDirectories ${index})
        file(COPY "${directory}/" DESTINATION "${root}/include")
    endforeach()
    string(JSON json SET "${json}" IncludeDirectories "[\"include\"]")
    string(JSON json SET "${json}" CoreHeaders "\"include/crucible\"")

    # The runtime pieces beside the toolkit.
    foreach(key Launcher CoreRuntime)
        string(JSON file GET "${json}" ${key})
        copy_into("${file}" "${root}")
        get_filename_component(name "${file}" NAME)
        string(JSON json SET "${json}" ${key} "\"${name}\"")
    endforeach()
    relocate("${root}/${name}" "\$ORIGIN")
    string(JSON launcher GET "${json}" Launcher)
    relocate("${root}/${launcher}" "\$ORIGIN")
    string(JSON core GET "${json}" CoreRuntime)
    string(JSON link GET "${json}" CoreLibrary)
    get_filename_component(linkName "${link}" NAME)
    if(linkName STREQUAL core)
        string(JSON json SET "${json}" CoreLibrary "\"${core}\"")
    else()
        copy_into("${link}" "${root}/lib")
        string(JSON json SET "${json}" CoreLibrary "\"lib/${linkName}\"")
    endif()

    # The engine's assemblies, at the top (where the launcher looks first).
    string(JSON engine GET "${json}" EngineDirectory)
    file(GLOB engineFiles "${engine}/*")
    foreach(file IN LISTS engineFiles)
        if(NOT IS_DIRECTORY "${file}")
            copy_into("${file}" "${root}")
        endif()
    endforeach()
    string(JSON json SET "${json}" EngineDirectory "\".\"")

    # The binding generator, with its dependencies.
    string(JSON bindgen GET "${json}" Bindgen)
    get_filename_component(bindgenDir "${bindgen}" DIRECTORY)
    get_filename_component(bindgenName "${bindgen}" NAME)
    file(COPY "${bindgenDir}/" DESTINATION "${root}/lib/BindGen")
    string(JSON json SET "${json}" Bindgen "\"lib/BindGen/${bindgenName}\"")

    # What NativeAOT packages link.
    foreach(key AotObjects AotLibraries)
        string(JSON count ERROR_VARIABLE missing LENGTH "${json}" ${key})
        if(missing OR count EQUAL 0)
            continue()
        endif()
        set(names "")
        math(EXPR last "${count} - 1")
        foreach(index RANGE ${last})
            string(JSON file GET "${json}" ${key} ${index})
            copy_into("${file}" "${root}/lib")
            get_filename_component(name "${file}" NAME)
            list(APPEND names "\"lib/${name}\"")
        endforeach()
        list(JOIN names ", " names)
        string(JSON json SET "${json}" ${key} "[${names}]")
    endforeach()

    # The official plugins' modules: shared ones in Plugins/<name>/ (where the
    # editor loads them), static ones in lib/.
    string(JSON count ERROR_VARIABLE missing LENGTH "${json}" OfficialModules)
    if(NOT missing AND count GREATER 0)
        math(EXPR last "${count} - 1")
        foreach(index RANGE ${last})
            string(JSON plugin GET "${json}" OfficialModules ${index} Plugin)
            string(JSON shared GET "${json}" OfficialModules ${index} Shared)
            string(JSON static GET "${json}" OfficialModules ${index} Static)
            get_filename_component(sharedName "${shared}" NAME)
            get_filename_component(staticName "${static}" NAME)
            copy_into("${shared}" "${root}/Plugins/${plugin}")
            relocate("${root}/Plugins/${plugin}/${sharedName}" "\$ORIGIN:\$ORIGIN/../..")
            copy_into("${static}" "${root}/lib")
            string(JSON json SET "${json}" OfficialModules ${index} Shared "\"Plugins/${plugin}/${sharedName}\"")
            string(JSON json SET "${json}" OfficialModules ${index} Static "\"lib/${staticName}\"")
        endforeach()
    endif()

    string(JSON json SET "${json}" ShippingToolkit "\"${shippingRelative}\"")
    file(WRITE "${root}/CrucibleModule.json" "${json}\n")
endfunction()

# The editor: its executable and the asset pipeline beside it, the editor's
# assemblies and data (EditorAssets, Fonts, shaders, the official plugins),
# and the engine's source generators beside the engine.
copy_into("${CRUCIBLE_INSTALL_EDITOR}" "${prefix}")
get_filename_component(editorName "${CRUCIBLE_INSTALL_EDITOR}" NAME)
relocate("${prefix}/${editorName}" "\$ORIGIN")
copy_into("${CRUCIBLE_INSTALL_IMPORTERS}" "${prefix}")
get_filename_component(importersName "${CRUCIBLE_INSTALL_IMPORTERS}" NAME)
relocate("${prefix}/${importersName}" "\$ORIGIN")
file(COPY "${CRUCIBLE_INSTALL_EDITOR_DIR}/" DESTINATION "${prefix}")
copy_into("${CRUCIBLE_INSTALL_GENERATORS}" "${prefix}")
foreach(icon Crucible.png Crucible.ico)
    if(EXISTS "${CRUCIBLE_INSTALL_LAUNCHER_DIR}/${icon}")
        copy_into("${CRUCIBLE_INSTALL_LAUNCHER_DIR}/${icon}" "${prefix}")
    endif()
endforeach()
if(CRUCIBLE_INSTALL_WINDOWS)
    # The DLLs the build copies beside the launchers (the core, nethost,
    # Slang and DXC) and the Agility SDK's runtime.
    file(GLOB dlls "${CRUCIBLE_INSTALL_LAUNCHER_DIR}/*.dll")
    foreach(dll IN LISTS dlls)
        copy_into("${dll}" "${prefix}")
    endforeach()
    if(IS_DIRECTORY "${CRUCIBLE_INSTALL_LAUNCHER_DIR}/D3D12")
        file(COPY "${CRUCIBLE_INSTALL_LAUNCHER_DIR}/D3D12" DESTINATION "${prefix}")
    endif()
else()
    # Slang, which the asset pipeline loads, and the modules it loads beside
    # itself (not slang-llvm, for CPU targets only).
    file(GLOB slang "${CRUCIBLE_INSTALL_SLANG_DIR}/libslang*.so*")
    foreach(library IN LISTS slang)
        if(NOT library MATCHES "slang-llvm")
            file(COPY "${library}" DESTINATION "${prefix}")
        endif()
    endforeach()
endif()

install_toolkit("${CRUCIBLE_INSTALL_TOOLKIT}" "${prefix}" "Shipping/CrucibleModule.json")
install_toolkit("${shippingToolkit}" "${prefix}/Shipping" "CrucibleModule.json")
if(CRUCIBLE_INSTALL_WINDOWS)
    get_filename_component(shippingLauncherDir "${shippingToolkit}" DIRECTORY)
    file(GLOB dlls "${shippingLauncherDir}/*.dll")
    foreach(dll IN LISTS dlls)
        copy_into("${dll}" "${prefix}/Shipping")
    endforeach()
endif()

# How the editor is started (ADR 0166): a desktop entry on Linux, a Start
# menu shortcut on Windows. CRUCIBLE_INSTALL_NO_SHORTCUT in the environment
# leaves them alone, for installs that are only tried (the install.editor
# test).
if(DEFINED ENV{CRUCIBLE_INSTALL_NO_SHORTCUT})
    message(STATUS "Crucible: no shortcut (CRUCIBLE_INSTALL_NO_SHORTCUT)")
elseif(CRUCIBLE_INSTALL_WINDOWS)
    file(TO_NATIVE_PATH "${prefix}/${editorName}" target)
    file(TO_NATIVE_PATH "${prefix}" folder)
    file(TO_NATIVE_PATH "$ENV{APPDATA}/Microsoft/Windows/Start Menu/Programs/Crucible.lnk" shortcut)
    execute_process(COMMAND powershell -NoProfile -Command
        "$s = (New-Object -ComObject WScript.Shell).CreateShortcut('${shortcut}'); $s.TargetPath = '${target}'; $s.WorkingDirectory = '${folder}'; $s.Save()"
        RESULT_VARIABLE failed)
    if(failed)
        message(WARNING "Crucible: the Start menu shortcut couldn't be made")
    else()
        message(STATUS "Crucible: Start menu shortcut ${shortcut}")
    endif()
elseif(NOT DEFINED ENV{DESTDIR})
    # Named as the editor's windows name their app (CrucibleEditor), so
    # taskbars match the windows to it; crucible.desktop was the earlier name.
    set(entry "$ENV{HOME}/.local/share/applications/CrucibleEditor.desktop")
    file(REMOVE "$ENV{HOME}/.local/share/applications/crucible.desktop")
    file(WRITE "${entry}" "[Desktop Entry]
Type=Application
Name=Crucible
Comment=The Crucible editor
Exec=\"${prefix}/${editorName}\"
Icon=${prefix}/Crucible.png
Terminal=false
Categories=Development;
StartupWMClass=CrucibleEditor
")
    message(STATUS "Crucible: desktop entry ${entry}")
    # Desktops cache their entries: without a refresh, a menu or a pinned
    # launcher can go on running what an older entry named (KDE Plasma's
    # ksycoca did). Each tool is optional.
    foreach(tool update-desktop-database kbuildsycoca6 kbuildsycoca5)
        find_program(refresh ${tool})
        if(refresh)
            if(tool STREQUAL "update-desktop-database")
                execute_process(COMMAND "${refresh}" "$ENV{HOME}/.local/share/applications"
                    OUTPUT_QUIET ERROR_QUIET)
            else()
                execute_process(COMMAND "${refresh}" OUTPUT_QUIET ERROR_QUIET)
            endif()
        endif()
        unset(refresh CACHE)
        unset(refresh)
    endforeach()
endif()
message(STATUS "Crucible: the editor is installed in ${prefix}")
