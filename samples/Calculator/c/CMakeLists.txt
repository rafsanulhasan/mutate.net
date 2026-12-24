cmake_minimum_required(VERSION 3.20)
project(calculator LANGUAGES C)

set(CMAKE_C_STANDARD 17)
set(CMAKE_C_STANDARD_REQUIRED ON)
set(CMAKE_C_EXTENSIONS OFF)

add_library(calculator STATIC
  src/arithmetic.c
  src/error.c
  src/functions.c
  src/memory.c
  src/number_bases.c
  src/parser.c
  src/session.c
  src/statistics.c
  src/tokenizer.c
  src/variables.c)
target_include_directories(calculator PUBLIC include)
if(NOT MSVC)
  target_compile_options(calculator PRIVATE -Wall -Wextra)
  target_link_libraries(calculator PUBLIC m)
endif()

option(INTEGRATION_TESTS "Build the integration tests too" ON)
enable_testing()
add_subdirectory(tests)
