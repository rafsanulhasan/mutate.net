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
  unit/application/car_loan/calculator_test.cpp
  unit/application/car_loan/mapper_test.cpp
  unit/application/car_loan/validator_test.cpp
  unit/application/checking/calculator_test.cpp
  unit/application/checking/mapper_test.cpp
  unit/application/checking/validator_test.cpp
  unit/application/compliance/calculator_test.cpp
  unit/application/compliance/mapper_test.cpp
  unit/application/compliance/validator_test.cpp
  unit/application/credit_card/calculator_test.cpp
  unit/application/credit_card/mapper_test.cpp
  unit/application/credit_card/validator_test.cpp
  unit/application/foreign_exchange/calculator_test.cpp
  unit/application/foreign_exchange/mapper_test.cpp
  unit/application/foreign_exchange/validator_test.cpp
  unit/application/fraud/calculator_test.cpp
  unit/application/fraud/mapper_test.cpp
  unit/application/fraud/validator_test.cpp
  unit/application/mortgage/calculator_test.cpp
  unit/application/mortgage/mapper_test.cpp
  unit/application/mortgage/validator_test.cpp
  unit/application/payments/calculator_test.cpp
  unit/application/payments/mapper_test.cpp
  unit/application/payments/validator_test.cpp
  unit/application/personal_loan/calculator_test.cpp
  unit/application/personal_loan/mapper_test.cpp
  unit/application/personal_loan/validator_test.cpp
  unit/application/rewards/calculator_test.cpp
  unit/application/rewards/mapper_test.cpp
  unit/application/rewards/validator_test.cpp
  unit/application/savings/calculator_test.cpp
  unit/application/savings/mapper_test.cpp
  unit/application/savings/validator_test.cpp
  unit/application/term_deposit/calculator_test.cpp
  unit/application/term_deposit/mapper_test.cpp
  unit/application/term_deposit/validator_test.cpp
  unit/domain/account_test.cpp
  unit/domain/amount_test.cpp
  unit/domain/customer_test.cpp
  unit/domain/date_test.cpp
  unit/domain/money_test.cpp
  unit/domain/policy_test.cpp)
target_link_libraries(unit_tests PRIVATE bank GTest::gmock_main)
gtest_discover_tests(unit_tests NO_PRETTY_VALUES)

add_executable(integration_tests
  integration/application/accounts_test.cpp
  integration/application/car_loan_test.cpp
  integration/application/checking_test.cpp
  integration/application/compliance_test.cpp
  integration/application/credit_card_test.cpp
  integration/application/customers_test.cpp
  integration/application/foreign_exchange_test.cpp
  integration/application/fraud_test.cpp
  integration/application/month_end_test.cpp
  integration/application/mortgage_test.cpp
  integration/application/payments_test.cpp
  integration/application/personal_loan_test.cpp
  integration/application/reporting_test.cpp
  integration/application/rewards_test.cpp
  integration/application/savings_test.cpp
  integration/application/statements_test.cpp
  integration/application/term_deposit_test.cpp
  integration/application/transfers_test.cpp
  integration/product_journey_test.cpp
  integration/risk_journey_test.cpp
  support/fixture.cpp
  support/product.cpp)
target_include_directories(integration_tests PRIVATE support)
target_link_libraries(integration_tests PRIVATE bank GTest::gmock_main)
gtest_discover_tests(integration_tests NO_PRETTY_VALUES PROPERTIES LABELS integration)
