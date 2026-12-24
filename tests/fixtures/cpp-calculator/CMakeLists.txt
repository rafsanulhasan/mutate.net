cmake_minimum_required(VERSION 3.15)
project(calculator CXX)
set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
enable_testing()

add_library(calculator src/calculator.cpp)
target_include_directories(calculator PUBLIC src)
add_executable(calculator_test tests/calculator_test.cpp)
target_link_libraries(calculator_test calculator)

foreach(name add sum account text)
  add_test(NAME ${name} COMMAND calculator_test ${name})
endforeach()
