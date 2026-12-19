# Installing the editor (ADR 0166): `cmake --install build/release` lays out
# one folder that runs from anywhere, with no options: the editor, the
# engine's and the editor's assemblies, the official plugins, and what
# building a game needs (headers, static libraries, the launchers, a module
# toolkit with paths relative to itself), and the shipping preset's build
# under Shipping/ for Shipping packages. The work is done at install time by
# cmake/InstallEditor.cmake, from the files this build made.

# Outside the repository by default, so the installed editor doesn't change
# as the build does; --prefix puts it elsewhere. In Crucible/Editor, since
# the editor's settings are in Crucible on Linux (SDL's preferences folder)
# and an install replaces its folder. CMake's own default
# (/usr/local, Program Files) needs administrator rights and is replaced.
if(WIN32)
    file(TO_CMAKE_PATH "$ENV{LOCALAPPDATA}/Crucible/Editor" crucibleInstallDefault)
    set(crucibleCmakeDefault "C:/Program Files/${PROJECT_NAME}")
elseif(APPLE)
    # An app bundle in the user's Applications (ADR 0181), which Launchpad
    # and Spotlight list; the settings stay in SDL's preferences folder.
    set(crucibleInstallDefault "$ENV{HOME}/Applications/Crucible.app")
    set(crucibleCmakeDefault "/usr/local")
else()
    set(crucibleInstallDefault "$ENV{HOME}/.local/share/Crucible/Editor")
    set(crucibleCmakeDefault "/usr/local")
endif()
if(CMAKE_INSTALL_PREFIX_INITIALIZED_TO_DEFAULT OR CMAKE_INSTALL_PREFIX STREQUAL crucibleCmakeDefault)
    set(CMAKE_INSTALL_PREFIX "${crucibleInstallDefault}" CACHE PATH "Where cmake --install puts the editor (ADR 0166)" FORCE)
endif()

# The dependencies fetched below bring install rules of their own (headers,
# static libraries, CMake packages) which run before the editor's: send them
# into the build folder, so the editor's folder holds only the editor. The
# real prefix is kept for cmake/InstallEditor.cmake.
install(CODE "
set(CRUCIBLE_INSTALL_PREFIX \"\${CMAKE_INSTALL_PREFIX}\")
set(CMAKE_INSTALL_PREFIX \"${CMAKE_BINARY_DIR}/install-dependencies\")
")

# crucible_install_editor(): the editor's install, once the launcher's
# targets exist.
function(crucible_install_editor)
    set(crucibleArtifacts "${CRUCIBLE_DOTNET_ARTIFACTS_DIR}/bin")
    # The shipping preset's build (ADR 0103), as the launcher's toolkit names it.
    cmake_path(ABSOLUTE_PATH CRUCIBLE_SHIPPING_DIR NORMALIZE OUTPUT_VARIABLE crucibleInstallShipping)
    set(crucibleConfig "${CRUCIBLE_DOTNET_CONFIGURATION_DIR}")
    install(CODE "
    set(CRUCIBLE_INSTALL_WINDOWS \"${WIN32}\")
    set(CRUCIBLE_INSTALL_APPLE \"${APPLE}\")
    set(CRUCIBLE_INSTALL_VERSION \"${PROJECT_VERSION}\")
    set(CRUCIBLE_INSTALL_EDITOR \"$<TARGET_FILE:crucible_editor>\")
    set(CRUCIBLE_INSTALL_LAUNCHER_DIR \"$<TARGET_FILE_DIR:crucible_editor>\")
    set(CRUCIBLE_INSTALL_TOOLKIT \"$<TARGET_FILE_DIR:crucible_launcher>/CrucibleModule.json\")
    set(CRUCIBLE_INSTALL_IMPORTERS \"$<TARGET_FILE:crucible_importers>\")
    set(CRUCIBLE_INSTALL_EDITOR_DIR \"${crucibleArtifacts}/Crucible.Editor/${crucibleConfig}\")
    set(CRUCIBLE_INSTALL_GENERATORS \"${crucibleArtifacts}/Crucible.Generators/${crucibleConfig}/Crucible.Generators.dll\")
    set(CRUCIBLE_INSTALL_SLANG_DIR \"${slang_SOURCE_DIR}/lib\")
    set(CRUCIBLE_INSTALL_BUILD_ID \"${CRUCIBLE_GENERATED_DIR}/managed/CrucibleBuild.g.cs\")
    set(CRUCIBLE_INSTALL_SHIPPING_DIR \"${crucibleInstallShipping}\")
    include(\"${PROJECT_SOURCE_DIR}/cmake/InstallEditor.cmake\")
    ")
endfunction()
