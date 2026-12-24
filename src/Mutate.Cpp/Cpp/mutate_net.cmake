# Links mutate.net's switch into every target of the mutated copy. CMake includes this after each project() command
# (CMAKE_PROJECT_INCLUDE); the project's own files stay as they are.

if(TARGET mutate_net_switch)
  return()
endif()

get_property(mutate_net_languages GLOBAL PROPERTY ENABLED_LANGUAGES)
if(NOT "C" IN_LIST mutate_net_languages AND NOT "CXX" IN_LIST mutate_net_languages AND mutate_net_languages MATCHES "ASM")
  enable_language(C)
  list(APPEND mutate_net_languages C)
endif()

if("C" IN_LIST mutate_net_languages)
  set(mutate_net_source "${CMAKE_BINARY_DIR}/mutate_net_switch.c")
elseif("CXX" IN_LIST mutate_net_languages)
  set(mutate_net_source "${CMAKE_BINARY_DIR}/mutate_net_switch.cpp")
else()
  return()
endif()

configure_file("${CMAKE_CURRENT_LIST_DIR}/mutate_net_switch.inc" "${mutate_net_source}" COPYONLY)

# Mutants give warnings the project's code does not have, which must not stop the build.
add_compile_options("$<$<OR:$<COMPILE_LANGUAGE:C>,$<COMPILE_LANGUAGE:CXX>>:-w>")
foreach(mutate_net_language C CXX)
  if(CMAKE_${mutate_net_language}_COMPILER_ID STREQUAL "GNU" AND CMAKE_${mutate_net_language}_COMPILER_VERSION VERSION_GREATER_EQUAL 11)
    add_compile_options("$<$<COMPILE_LANGUAGE:${mutate_net_language}>:-fdiagnostics-column-unit=byte>" "$<$<COMPILE_LANGUAGE:${mutate_net_language}>:-fmax-errors=0>")
  elseif(CMAKE_${mutate_net_language}_COMPILER_ID MATCHES "Clang" AND NOT MSVC)
    add_compile_options("$<$<COMPILE_LANGUAGE:${mutate_net_language}>:-ferror-limit=0>")
  elseif(MSVC)
    add_compile_options("$<$<COMPILE_LANGUAGE:${mutate_net_language}>:/diagnostics:column>")
  endif()
endforeach()

add_library(mutate_net_switch STATIC "${mutate_net_source}")
set_target_properties(mutate_net_switch PROPERTIES POSITION_INDEPENDENT_CODE ON EXCLUDE_FROM_ALL ON)
link_libraries("$<BUILD_INTERFACE:mutate_net_switch>")
