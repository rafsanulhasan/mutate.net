include(check_tests.cmake)

set(unit_files
  unit/arithmetic_test.c
  unit/expression_test.c
  unit/number_bases_test.c
  unit/statistics_test.c
  unit/tokenizer_test.c)
find_check_tests(unit_tests ${unit_files})
add_check_tests(unit_tests unit "${unit_tests}" ${unit_files} check.c support.c)
target_link_libraries(unit_tests PRIVATE calculator)

if(INTEGRATION_TESTS)
  set(integration_files
    integration/session_test.c
    integration/worksheet_test.c)
  find_check_tests(integration_tests ${integration_files})
  add_check_tests(integration_tests integration "${integration_tests}" ${integration_files} check.c support.c)
  target_link_libraries(integration_tests PRIVATE calculator)
endif()
