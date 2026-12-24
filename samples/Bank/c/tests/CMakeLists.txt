include(check_tests.cmake)

set(unit_files
  unit/account_test.c
  unit/amount_test.c
  unit/car_loan_test.c
  unit/checking_test.c
  unit/compliance_test.c
  unit/credit_card_test.c
  unit/customer_test.c
  unit/date_test.c
  unit/foreign_exchange_test.c
  unit/fraud_test.c
  unit/money_test.c
  unit/mortgage_test.c
  unit/payments_test.c
  unit/personal_loan_test.c
  unit/policy_test.c
  unit/rewards_test.c
  unit/savings_test.c
  unit/term_deposit_test.c)
find_check_tests(unit_tests ${unit_files})
add_check_tests(unit_tests unit "${unit_tests}" ${unit_files} check.c)
target_link_libraries(unit_tests PRIVATE bank)

if(INTEGRATION_TESTS)
  set(integration_files
    integration/accounts_test.c
    integration/car_loan_service_test.c
    integration/checking_service_test.c
    integration/compliance_service_test.c
    integration/credit_card_service_test.c
    integration/customers_test.c
    integration/foreign_exchange_service_test.c
    integration/fraud_service_test.c
    integration/month_end_test.c
    integration/mortgage_service_test.c
    integration/payments_service_test.c
    integration/personal_loan_service_test.c
    integration/product_journey_test.c
    integration/reporting_test.c
    integration/rewards_service_test.c
    integration/risk_journey_test.c
    integration/savings_service_test.c
    integration/statements_test.c
    integration/term_deposit_service_test.c
    integration/transfers_test.c)
  find_check_tests(integration_tests ${integration_files})
  add_check_tests(integration_tests integration "${integration_tests}" ${integration_files}
    check.c integration/bank_fixture.c integration/product_desk.c)
  target_link_libraries(integration_tests PRIVATE bank)
endif()
