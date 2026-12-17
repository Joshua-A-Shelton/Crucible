# Runs a command that should crash (ADR 0178's crash tests) and passes if it
# printed a crash report, however the process ended: CTest itself fails a
# test killed by a signal. cmake -DCOMMAND=<arguments, |-separated> -P this file.
string(REPLACE "|" ";" command "${COMMAND}")
execute_process(COMMAND ${command} OUTPUT_VARIABLE output ERROR_VARIABLE output RESULT_VARIABLE result)
message("${output}")
if(NOT output MATCHES "crucible: crashed:")
    message(FATAL_ERROR "No crash report printed (the run ended with: ${result})")
endif()
if(result EQUAL 0)
    message(FATAL_ERROR "The run ended normally after its report")
endif()
message(STATUS "Crashed as expected (${result})")
