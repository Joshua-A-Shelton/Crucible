# Compiles Slang shaders at build time (ADR 0047) with shaderfax.
#
#   crucible_add_shader(<target> SOURCE <file.slang>
#                       [CPP_NAMESPACE <ns>] [CS_NAMESPACE <ns>] [CS_OUTPUT_DIR <dir>] [MATERIALS])
#
# Writes <name>.crshader (a SHDR binary file with code in each of
# CRUCIBLE_SHADER_FORMATS) and <name>.g.h / <name>.g.cs (the mirrors of its
# [GpuShared] structs) into ${CMAKE_CURRENT_BINARY_DIR}/shaders, which
# <target> gets as an include directory and as CRUCIBLE_SHADER_DIR.
# CS_OUTPUT_DIR puts the C# mirror elsewhere, for a C# project to compile.
# MATERIALS compiles it as a material shader (ADR 0052), as the Shader
# importer does.
# Shaders import Crucible's library from shaders/ in the source tree, and
# Slag's slot accessors (`import slag;`, ADR 0181) from the copy of the
# pinned Slag's slag.slang in CRUCIBLE_SLAG_SHADER_DIR. The editor carries
# that copy beside its library (shaders/slag.slang), so game shaders import
# it the same way.

set(CRUCIBLE_SHADER_LIBRARY_DIR "${PROJECT_SOURCE_DIR}/shaders")
set(CRUCIBLE_SLAG_SHADER_DIR "${CRUCIBLE_GENERATED_DIR}/shaders")
configure_file("${slag_SOURCE_DIR}/shaders/slag.slang" "${CRUCIBLE_SLAG_SHADER_DIR}/slag.slang" COPYONLY)

# The formats this platform's builds ship, in order of preference (ADR 0047):
# Windows runs D3D12 and Vulkan, Linux Vulkan only, macOS Metal only (ADR
# 0181). A game shipping one backend on Windows can drop the other's format.
if(WIN32)
    set(_crucible_default_shader_formats "dxil,spirv")
elseif(APPLE)
    set(_crucible_default_shader_formats "metallib")
else()
    set(_crucible_default_shader_formats "spirv")
endif()
set(CRUCIBLE_SHADER_FORMATS "${_crucible_default_shader_formats}" CACHE STRING
    "Shader formats compiled shaders hold, comma-separated, in order of preference (dxil, spirv, metallib)")

function(crucible_add_shader target)
    cmake_parse_arguments(ARG "MATERIALS" "SOURCE;CPP_NAMESPACE;CS_NAMESPACE;CS_OUTPUT_DIR" "" ${ARGN})
    if(NOT ARG_SOURCE)
        message(FATAL_ERROR "crucible_add_shader: SOURCE is required")
    endif()
    if(NOT ARG_CPP_NAMESPACE)
        set(ARG_CPP_NAMESPACE "crucible::shaders")
    endif()
    if(NOT ARG_CS_NAMESPACE)
        set(ARG_CS_NAMESPACE "Crucible.Shaders")
    endif()
    set(_materials "")
    if(ARG_MATERIALS)
        set(_materials --materials)
    endif()
    get_filename_component(_source "${ARG_SOURCE}" ABSOLUTE)
    get_filename_component(_name "${ARG_SOURCE}" NAME_WE)
    set(_dir "${CMAKE_CURRENT_BINARY_DIR}/shaders")
    set(_cs_dir "${_dir}")
    if(ARG_CS_OUTPUT_DIR)
        set(_cs_dir "${ARG_CS_OUTPUT_DIR}")
    endif()
    set(_outputs "${_dir}/${_name}.crshader" "${_dir}/${_name}.g.h" "${_cs_dir}/${_name}.g.cs")
    file(GLOB_RECURSE _library CONFIGURE_DEPENDS "${CRUCIBLE_SHADER_LIBRARY_DIR}/*.slang")
    add_custom_command(OUTPUT ${_outputs}
        COMMAND "${CMAKE_COMMAND}" -E make_directory "${_dir}" "${_cs_dir}"
        COMMAND shaderfax "${_source}" --output "${_dir}/${_name}.crshader"
            --formats "${CRUCIBLE_SHADER_FORMATS}"
            --include "${CRUCIBLE_SHADER_LIBRARY_DIR}" --include "${CRUCIBLE_SLAG_SHADER_DIR}"
            --include "${CMAKE_CURRENT_SOURCE_DIR}"
            --cpp "${_dir}/${_name}.g.h" --cpp-namespace "${ARG_CPP_NAMESPACE}"
            --cs "${_cs_dir}/${_name}.g.cs" --cs-namespace "${ARG_CS_NAMESPACE}"
            ${_materials}
        DEPENDS "${_source}" ${_library} "${CRUCIBLE_SLAG_SHADER_DIR}/slag.slang" shaderfax
        COMMENT "Slang ${_name}"
        VERBATIM)
    set(_shader_target "${target}_shader_${_name}")
    add_custom_target(${_shader_target} DEPENDS ${_outputs})
    add_dependencies(${target} ${_shader_target})
    target_include_directories(${target} PRIVATE "${_dir}")
    target_compile_definitions(${target} PRIVATE "CRUCIBLE_SHADER_DIR=\"${_dir}\"")
endfunction()

# The engine's own shaders, embedded in the core library (ADR 0048):
#
#   crucible_embed_shaders(<object-library> OUTPUT <file.cpp> SOURCES <file.slang>...
#                          [CS_OUTPUT_DIR <dir>])
#
# Compiles each source as crucible_add_shader does, then writes <file.cpp>
# with every .crshader as a byte array, found by name (the source's file
# name without extension) through crucible::render::engineShader.
function(crucible_embed_shaders target)
    cmake_parse_arguments(ARG "" "OUTPUT;CS_OUTPUT_DIR" "SOURCES" ${ARGN})
    set(_dir "${CMAKE_CURRENT_BINARY_DIR}/shaders")
    set(_pairs "")
    set(_files "")
    set(_cs_output "")
    if(ARG_CS_OUTPUT_DIR)
        set(_cs_output CS_OUTPUT_DIR "${ARG_CS_OUTPUT_DIR}")
    endif()
    foreach(_source IN LISTS ARG_SOURCES)
        crucible_add_shader(${target} SOURCE "${_source}" ${_cs_output})
        get_filename_component(_name "${_source}" NAME_WE)
        list(APPEND _pairs "${_name}=${_dir}/${_name}.crshader")
        list(APPEND _files "${_dir}/${_name}.crshader")
    endforeach()
    add_custom_command(OUTPUT "${ARG_OUTPUT}"
        COMMAND "${CMAKE_COMMAND}" "-DOUTPUT=${ARG_OUTPUT}" "-DSHADERS=${_pairs}"
            -P "${PROJECT_SOURCE_DIR}/cmake/EmbedShaders.cmake"
        DEPENDS ${_files} "${PROJECT_SOURCE_DIR}/cmake/EmbedShaders.cmake"
        COMMENT "Embedding the engine's shaders"
        VERBATIM)
    target_sources(${target} PRIVATE "${ARG_OUTPUT}")
endfunction()
