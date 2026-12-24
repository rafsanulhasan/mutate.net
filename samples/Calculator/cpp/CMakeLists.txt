cmake_minimum_required(VERSION 3.20)
project(calculator LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)

add_library(calculator
  src/arithmetic.cpp
  src/functions.cpp
  src/number_bases.cpp
  src/parser.cpp
  src/session.cpp
  src/statistics.cpp
  src/text.cpp
  src/tokenizer.cpp)
target_include_directories(calculator PUBLIC include)
if(MSVC)
  target_compile_options(calculator PRIVATE /W4 /utf-8)
else()
  target_compile_options(calculator PRIVATE -Wall -Wextra -Wpedantic)
endif()

include(CTest)
if(BUILD_TESTING)
  add_subdirectory(tests)
endif()
