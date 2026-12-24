cmake_minimum_required(VERSION 3.20)
project(bank LANGUAGES C)

set(CMAKE_C_STANDARD 17)
set(CMAKE_C_STANDARD_REQUIRED ON)
set(CMAKE_C_EXTENSIONS OFF)

add_library(bank STATIC
  src/application/accounts.c
  src/application/car_loan/calculator.c
  src/application/car_loan/service.c
  src/application/checking/calculator.c
  src/application/checking/service.c
  src/application/compliance/calculator.c
  src/application/compliance/service.c
  src/application/credit_card/calculator.c
  src/application/credit_card/service.c
  src/application/customers.c
  src/application/foreign_exchange/calculator.c
  src/application/foreign_exchange/service.c
  src/application/fraud/calculator.c
  src/application/fraud/service.c
  src/application/month_end.c
  src/application/mortgage/calculator.c
  src/application/mortgage/service.c
  src/application/payments/calculator.c
  src/application/payments/service.c
  src/application/personal_loan/calculator.c
  src/application/personal_loan/service.c
  src/application/product.c
  src/application/reporting.c
  src/application/rewards/calculator.c
  src/application/rewards/service.c
  src/application/savings/calculator.c
  src/application/savings/service.c
  src/application/statements.c
  src/application/term_deposit/calculator.c
  src/application/term_deposit/service.c
  src/application/transfers.c
  src/bank.c
  src/domain/account.c
  src/domain/amount.c
  src/domain/currencies.c
  src/domain/customer.c
  src/domain/date.c
  src/domain/iban.c
  src/domain/money.c
  src/domain/products/car_loan_policy.c
  src/domain/products/checking_policy.c
  src/domain/products/compliance_policy.c
  src/domain/products/credit_card_policy.c
  src/domain/products/foreign_exchange_policy.c
  src/domain/products/fraud_policy.c
  src/domain/products/mortgage_policy.c
  src/domain/products/payments_policy.c
  src/domain/products/personal_loan_policy.c
  src/domain/products/rewards_policy.c
  src/domain/products/savings_policy.c
  src/domain/products/term_deposit_policy.c
  src/domain/status.c
  src/infrastructure/clock.c
  src/infrastructure/exchange_rates.c
  src/infrastructure/stores.c
  src/support/id.c
  src/support/memory.c
  src/support/sort.c
  src/support/text.c)
target_include_directories(bank PUBLIC src)
target_compile_options(bank PRIVATE "$<$<COMPILE_LANGUAGE:C>:-Wall;-Wextra>")
target_link_libraries(bank PUBLIC m)

# The bank's arithmetic in assembly, in place of the same functions in C. The tests stay the same.
option(ASSEMBLY "Use src/assembly (NASM, for Linux on x64)" OFF)
if(ASSEMBLY)
  enable_language(ASM_NASM)
  get_target_property(sources bank SOURCES)
  list(FILTER sources EXCLUDE REGEX "/calculator\\.c$|domain/(account|amount)\\.c$")
  set_target_properties(bank PROPERTIES SOURCES "${sources}" LINKER_LANGUAGE C)
  target_sources(bank PRIVATE
    src/assembly/account.asm
    src/assembly/amount.asm
    src/assembly/deposits.asm
    src/assembly/lending.asm
    src/assembly/scoring.asm)
endif()

option(INTEGRATION_TESTS "Build the integration tests too" ON)
enable_testing()
add_subdirectory(tests)
