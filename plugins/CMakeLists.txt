# Official plugins' native modules (ADR 0137, 0138), built with the engine:
# each plugin's Native folder as
#   <Name>.Native         shared, in the editor's Plugins/<Name>, loaded by
#                         the editor and JIT games of projects using it
#   <Name>.Native.Static  static, its entry points renamed
#                         (crucibleModuleStart_<Name>_Native), linked into
#                         NativeAOT games of projects using it
# and its CRUCIBLE_EXPOSE bindings' C# for the plugin's runtime assembly.
# LIBRARIES: third-party libraries it links (Physics: Box3D, ADR 0156),
# which NativeAOT games link through CRUCIBLE_AOT_NATIVE_LIBRARIES.

set(CRUCIBLE_OFFICIAL_PLUGINS_DIR
    "${CRUCIBLE_DOTNET_ARTIFACTS_DIR}/bin/Crucible.Editor/${CRUCIBLE_DOTNET_CONFIGURATION_DIR}/Plugins")
set(CRUCIBLE_OFFICIAL_MODULES "" CACHE INTERNAL "")

function(crucible_add_official_module name)
    cmake_parse_arguments(PARSE_ARGV 1 arg "" "" "LIBRARIES")
    set(native "${CMAKE_CURRENT_SOURCE_DIR}/${name}/Native")
    set(library "${name}.Native")
    string(REPLACE "." "_" symbol "${library}")
    file(GLOB_RECURSE sources CONFIGURE_DEPENDS "${native}/*.cpp")
    file(GLOB_RECURSE headers CONFIGURE_DEPENDS "${native}/*.h")
    file(GLOB engineHeaders CONFIGURE_DEPENDS "${PROJECT_SOURCE_DIR}/src/native/core/include/crucible/*.h")
    set(generated "${CRUCIBLE_GENERATED_DIR}/plugins/${name}")
    crucible_generate_bindings(
        TARGET ${symbol}_bindings
        OUTPUT_CPP "${generated}/Bindings.g.cpp"
        OUTPUT_CS "${generated}/Bindings.g.cs"
        LIBRARY ${library}
        INTEROP_NAMESPACE "Crucible.${name}.Interop"
        EXPORT_MACRO CRUCIBLE_MODULE_EXPORT
        EXPORT_HEADER crucible/Module.h
        INCLUDE_DIRECTORIES "${native}" "${PROJECT_SOURCE_DIR}/src/native/core/include" "${slag_SOURCE_DIR}/include"
        HEADERS ${headers}
        EXTERN_HEADERS ${engineHeaders})

    add_library(${symbol} SHARED ${sources} "${generated}/Bindings.g.cpp")
    crucible_set_compile_options(${symbol})
    target_include_directories(${symbol} PRIVATE "${native}")
    target_link_libraries(${symbol} PRIVATE crucible_core ${arg_LIBRARIES})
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
    target_include_directories(${symbol}_static PRIVATE "${native}")
    target_link_libraries(${symbol}_static PRIVATE crucible_core_static ${arg_LIBRARIES})
    target_compile_definitions(${symbol}_static PRIVATE
        crucibleModuleStart=crucibleModuleStart_${symbol} crucibleModuleStop=crucibleModuleStop_${symbol})
    set_target_properties(${symbol}_static PROPERTIES
        OUTPUT_NAME ${library}.Static
        ARCHIVE_OUTPUT_DIRECTORY "${CMAKE_CURRENT_BINARY_DIR}/${name}")

    add_dependencies(${symbol} ${symbol}_bindings)
    add_dependencies(${symbol}_static ${symbol}_bindings)
    set(CRUCIBLE_OFFICIAL_MODULES ${CRUCIBLE_OFFICIAL_MODULES} ${symbol} CACHE INTERNAL "")
endfunction()

crucible_add_official_module(Tilemaps)
crucible_add_official_module(Physics LIBRARIES box3d)
