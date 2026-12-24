# Official plugins' native modules (ADR 0137, 0138), built with the engine:
# each plugin's Native folder as
#   <Name>.Native         shared, in the editor's Plugins/<Name>, loaded by
#                         the editor and JIT games of projects using it
#   <Name>.Native.Static  static, its entry points renamed
#                         (crucibleModuleStart_<Name>_Native), linked into
#                         NativeAOT games of projects using it
# and its CRUCIBLE_EXPOSE bindings' C# for the plugin's runtime assembly,
# their interop in Crucible.Interop.<Name> (not Crucible.<Name>.Interop: a
# namespace Crucible.CharacterController would hide the type
# Crucible.Physics.CharacterController from code in Crucible's namespaces).
# LIBRARIES: third-party libraries it links (Physics: Box3D, ADR 0156;
# Physics2D: Box2D, ADR 0159),
# which NativeAOT games link through CRUCIBLE_AOT_NATIVE_LIBRARIES.
# USES: official plugins whose native API it calls (CharacterController:
# Physics, ADR 0156; Tilemaps and CharacterController2D: Physics2D, ADR
# 0159), each declared before
# it: its shared module links the other's shared one (already loaded by then: a plugin's uses load first),
# its static module the other's static one. A module's own headers say
# what they export: <Name>_Native_BUILDING is defined while its shared
# module builds, <Name>_Native_STATIC for its static one and whoever links
# that.

set(CRUCIBLE_OFFICIAL_PLUGINS_DIR
    "${CRUCIBLE_DOTNET_ARTIFACTS_DIR}/bin/Crucible.Editor/${CRUCIBLE_DOTNET_CONFIGURATION_DIR}/Plugins")
set(CRUCIBLE_OFFICIAL_MODULES "" CACHE INTERNAL "")

function(crucible_add_official_module name)
    cmake_parse_arguments(PARSE_ARGV 1 arg "" "" "LIBRARIES;USES")
    set(native "${CMAKE_CURRENT_SOURCE_DIR}/${name}/Native")
    set(library "${name}.Native")
    string(REPLACE "." "_" symbol "${library}")
    file(GLOB_RECURSE sources CONFIGURE_DEPENDS "${native}/*.cpp")
    file(GLOB_RECURSE headers CONFIGURE_DEPENDS "${native}/*.h")
    file(GLOB engineHeaders CONFIGURE_DEPENDS "${PROJECT_SOURCE_DIR}/src/native/core/include/crucible/*.h")
    set(usedIncludes "")
    set(usedShared "")
    set(usedStatic "")
    foreach(used IN LISTS arg_USES)
        file(GLOB usedHeaders CONFIGURE_DEPENDS "${CMAKE_CURRENT_SOURCE_DIR}/${used}/Native/*.h")
        list(APPEND engineHeaders ${usedHeaders})
        list(APPEND usedIncludes "${CMAKE_CURRENT_SOURCE_DIR}/${used}/Native")
        list(APPEND usedShared ${used}_Native)
        list(APPEND usedStatic ${used}_Native_static)
    endforeach()
    set(generated "${CRUCIBLE_GENERATED_DIR}/plugins/${name}")
    crucible_generate_bindings(
        TARGET ${symbol}_bindings
        OUTPUT_CPP "${generated}/Bindings.g.cpp"
        OUTPUT_CS "${generated}/Bindings.g.cs"
        LIBRARY ${library}
        INTEROP_NAMESPACE "Crucible.Interop.${name}"
        EXPORT_MACRO CRUCIBLE_MODULE_EXPORT
        EXPORT_HEADER crucible/Module.h
        INCLUDE_DIRECTORIES "${native}" ${usedIncludes} "${PROJECT_SOURCE_DIR}/src/native/core/include"
            "${slag_SOURCE_DIR}/include"
        HEADERS ${headers}
        EXTERN_HEADERS ${engineHeaders})

    add_library(${symbol} SHARED ${sources} "${generated}/Bindings.g.cpp")
    crucible_set_compile_options(${symbol})
    target_include_directories(${symbol} PRIVATE "${native}" ${usedIncludes})
    target_link_libraries(${symbol} PRIVATE crucible_core ${arg_LIBRARIES} ${usedShared})
    target_compile_definitions(${symbol} PRIVATE ${symbol}_BUILDING)
    set_target_properties(${symbol} PROPERTIES
        PREFIX "" OUTPUT_NAME ${library}
        CXX_VISIBILITY_PRESET hidden VISIBILITY_INLINES_HIDDEN ON
        LIBRARY_OUTPUT_DIRECTORY "${CRUCIBLE_OFFICIAL_PLUGINS_DIR}/${name}"
        RUNTIME_OUTPUT_DIRECTORY "${CRUCIBLE_OFFICIAL_PLUGINS_DIR}/${name}")
    # One folder for every configuration, as the editor's own build has.
    foreach(config IN LISTS CMAKE_CONFIGURATION_TYPES CMAKE_BUILD_TYPE)
        string(TOUPPER "${config}" config)
        set_target_properties(${symbol} PROPERTIES
            LIBRARY_OUTPUT_DIRECTORY_${config} "${CRUCIBLE_OFFICIAL_PLUGINS_DIR}/${name}"
            RUNTIME_OUTPUT_DIRECTORY_${config} "${CRUCIBLE_OFFICIAL_PLUGINS_DIR}/${name}")
    endforeach()

    add_library(${symbol}_static STATIC ${sources} "${generated}/Bindings.g.cpp")
    crucible_set_compile_options(${symbol}_static)
    target_include_directories(${symbol}_static PRIVATE "${native}" ${usedIncludes})
    target_link_libraries(${symbol}_static PRIVATE crucible_core_static ${arg_LIBRARIES} ${usedStatic})
    target_compile_definitions(${symbol}_static PUBLIC ${symbol}_STATIC)
    target_compile_definitions(${symbol}_static PRIVATE
        crucibleModuleStart=crucibleModuleStart_${symbol} crucibleModuleStop=crucibleModuleStop_${symbol})
    set_target_properties(${symbol}_static PROPERTIES
        OUTPUT_NAME ${library}.Static
        ARCHIVE_OUTPUT_DIRECTORY "${CMAKE_CURRENT_BINARY_DIR}/${name}")

    add_dependencies(${symbol} ${symbol}_bindings)
    add_dependencies(${symbol}_static ${symbol}_bindings)
    set(CRUCIBLE_OFFICIAL_MODULES ${CRUCIBLE_OFFICIAL_MODULES} ${symbol} CACHE INTERNAL "")
endfunction()

crucible_add_official_module(Physics2D LIBRARIES box2d)
crucible_add_official_module(Tilemaps USES Physics2D)
crucible_add_official_module(CharacterController2D USES Physics2D)
crucible_add_official_module(Physics LIBRARIES box3d)
crucible_add_official_module(CharacterController USES Physics)
crucible_add_official_module(Foliage)
crucible_add_official_module(Particles)

# Official plugins of assets alone (ADR 0171): their manifest and Assets/
# copied into the editor's Plugins/<Name>, where every project finds them.
# WITH_CODE: one with an editor assembly too, whose project copies the manifest.
function(crucible_add_official_assets name)
    cmake_parse_arguments(ARG "WITH_CODE" "" "" ${ARGN})
    set(source "${CMAKE_CURRENT_SOURCE_DIR}/${name}")
    set(target "${CRUCIBLE_OFFICIAL_PLUGINS_DIR}/${name}")
    file(GLOB_RECURSE assets CONFIGURE_DEPENDS RELATIVE "${source}" "${source}/Assets/*")
    set(outputs "")
    set(commands "")
    if(NOT ARG_WITH_CODE)
        set(outputs "${target}/${name}.crplugin")
        set(commands COMMAND "${CMAKE_COMMAND}" -E copy_if_different "${source}/${name}.crplugin" "${target}/${name}.crplugin")
    endif()
    foreach(asset IN LISTS assets)
        list(APPEND outputs "${target}/${asset}")
        list(APPEND commands COMMAND "${CMAKE_COMMAND}" -E copy_if_different "${source}/${asset}" "${target}/${asset}")
    endforeach()
    list(TRANSFORM assets PREPEND "${source}/" OUTPUT_VARIABLE inputs)
    add_custom_command(OUTPUT ${outputs}
        COMMAND "${CMAKE_COMMAND}" -E make_directory "${target}/Assets"
        ${commands}
        DEPENDS "${source}/${name}.crplugin" ${inputs}
        COMMENT "Copying the official plugin ${name}")
    add_custom_target(${name}_official_assets ALL DEPENDS ${outputs})
endfunction()

# Ready sprite materials (ADR 0171): a flash, an outline, a dissolve.
crucible_add_official_assets(SpriteEffects)
# Ready materials for plants (ADR 0183).
crucible_add_official_assets(Foliage WITH_CODE)
# Ready materials for particles (ADR 0185).
crucible_add_official_assets(Particles WITH_CODE)
