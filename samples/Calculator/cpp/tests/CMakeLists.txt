include(FetchContent)
FetchContent_Declare(googletest
  URL https://github.com/google/googletest/archive/refs/tags/v1.17.0.tar.gz
  URL_HASH SHA256=65fab701d9829d38cb77c14acdc431d2108bfdbf8979e40eb8ae567edf10b27c
  DOWNLOAD_EXTRACT_TIMESTAMP ON)
set(INSTALL_GTEST OFF)
set(gtest_force_shared_crt ON CACHE BOOL "" FORCE)
FetchContent_MakeAvailable(googletest)
include(GoogleTest)

add_executable(unit_tests
  unit/arithmetic_test.cpp
  unit/expression_test.cpp
  unit/number_bases_test.cpp
  unit/statistics_test.cpp
  unit/tokenizer_test.cpp)
target_link_libraries(unit_tests PRIVATE calculator GTest::gmock_main)
gtest_discover_tests(unit_tests NO_PRETTY_VALUES)

add_executable(integration_tests
  integration/session_test.cpp
  integration/worksheet_test.cpp)
target_link_libraries(integration_tests PRIVATE calculator GTest::gmock_main)
gtest_discover_tests(integration_tests NO_PRETTY_VALUES PROPERTIES LABELS integration)
