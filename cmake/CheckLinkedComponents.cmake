# The exports.components test (ADR 0074): every component the engine registers
# is in linkEngineComponents() (crucible/Module.h), or a native module's ID for
# it stays empty and its code finds no entities, without a word. The
# demonstration's (Demo.cpp) aren't the engine's: a game asks for them.
#   cmake -DCORE_DIR=src/native/core -P cmake/CheckLinkedComponents.cmake

cmake_minimum_required(VERSION 3.25)

# The names a file registers, "Crucible.Render.Wind".
function(registered_in file result)
    file(READ "${file}" text)
    string(REGEX MATCHALL "registerComponent<[A-Za-z0-9_:]+>\\([ \n]*\"[A-Za-z0-9_.]+\"" calls "${text}")
    set(names)
    foreach(call IN LISTS calls)
        string(REGEX REPLACE ".*\"([A-Za-z0-9_.]+)\"" "\\1" name "${call}")
        list(APPEND names "${name}")
    endforeach()
    set(${result} "${names}" PARENT_SCOPE)
endfunction()

registered_in("${CORE_DIR}/include/crucible/Module.h" linked)
file(GLOB sources "${CORE_DIR}/*.cpp")
set(count 0)
set(missing)
foreach(source IN LISTS sources)
    get_filename_component(name "${source}" NAME)
    if(name STREQUAL "Demo.cpp")
        continue()
    endif()
    registered_in("${source}" components)
    foreach(component IN LISTS components)
        math(EXPR count "${count} + 1")
        if(NOT component IN_LIST linked)
            string(APPEND missing "\n  ${component} (${name})")
        endif()
    endforeach()
endforeach()

if(count EQUAL 0)
    message(FATAL_ERROR "no components found in ${CORE_DIR}: has registerComponent changed?")
endif()
if(missing)
    message(FATAL_ERROR "not in linkEngineComponents() (crucible/Module.h):${missing}")
endif()
message(STATUS "all ${count} engine components are in linkEngineComponents()")
