# Builds the project's own targets with the compiler's coverage counters. CMake includes this after each project() command
# (CMAKE_PROJECT_INCLUDE); the project's own files stay as they are.

if(NOT PROJECT_SOURCE_DIR STREQUAL CMAKE_SOURCE_DIR)
  # Libraries that the project fetches are not measured.
  file(RELATIVE_PATH mutate_net_place "${CMAKE_SOURCE_DIR}" "${PROJECT_SOURCE_DIR}")
  if(mutate_net_place MATCHES "^\\.\\." OR IS_ABSOLUTE "${mutate_net_place}")
    get_directory_property(mutate_net_options COMPILE_OPTIONS)
    list(FILTER mutate_net_options EXCLUDE REGEX "--coverage|-fprofile-instr-generate|-fcoverage-mapping")
    set_directory_properties(PROPERTIES COMPILE_OPTIONS "${mutate_net_options}")
  endif()
  return()
endif()

get_property(mutate_net_languages GLOBAL PROPERTY ENABLED_LANGUAGES)
foreach(mutate_net_language C CXX)
  if(mutate_net_language IN_LIST mutate_net_languages)
    file(WRITE "${CMAKE_BINARY_DIR}/mutate-net-compiler.txt" "${CMAKE_${mutate_net_language}_COMPILER_ID}\n${CMAKE_${mutate_net_language}_COMPILER}\n")
    if(CMAKE_${mutate_net_language}_COMPILER_ID STREQUAL "GNU")
      add_compile_options("$<$<COMPILE_LANGUAGE:${mutate_net_language}>:--coverage>")
      set(mutate_net_link "--coverage")
    elseif(CMAKE_${mutate_net_language}_COMPILER_ID MATCHES "Clang" AND NOT MSVC)
      add_compile_options("$<$<COMPILE_LANGUAGE:${mutate_net_language}>:-fprofile-instr-generate>" "$<$<COMPILE_LANGUAGE:${mutate_net_language}>:-fcoverage-mapping>")
      set(mutate_net_link "-fprofile-instr-generate")
    endif()
  endif()
endforeach()

if(mutate_net_link)
  link_libraries("${mutate_net_link}")
endif()
