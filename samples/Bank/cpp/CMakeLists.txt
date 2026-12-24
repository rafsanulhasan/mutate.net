cmake_minimum_required(VERSION 3.20)
project(bank LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)

find_package(Threads REQUIRED)

add_library(bank
  src/application/accounts/service.cpp
  src/application/car_loan/calculator.cpp
  src/application/car_loan/mapper.cpp
  src/application/car_loan/service.cpp
  src/application/car_loan/validator.cpp
  src/application/checking/calculator.cpp
  src/application/checking/mapper.cpp
  src/application/checking/service.cpp
  src/application/checking/validator.cpp
  src/application/compliance/calculator.cpp
  src/application/compliance/mapper.cpp
  src/application/compliance/service.cpp
  src/application/compliance/validator.cpp
  src/application/contract.cpp
  src/application/credit_card/calculator.cpp
  src/application/credit_card/mapper.cpp
  src/application/credit_card/service.cpp
  src/application/credit_card/validator.cpp
  src/application/customers/service.cpp
  src/application/customers/validator.cpp
  src/application/foreign_exchange/calculator.cpp
  src/application/foreign_exchange/mapper.cpp
  src/application/foreign_exchange/service.cpp
  src/application/foreign_exchange/validator.cpp
  src/application/fraud/calculator.cpp
  src/application/fraud/mapper.cpp
  src/application/fraud/service.cpp
  src/application/fraud/validator.cpp
  src/application/month_end/processor.cpp
  src/application/mortgage/calculator.cpp
  src/application/mortgage/mapper.cpp
  src/application/mortgage/service.cpp
  src/application/mortgage/validator.cpp
  src/application/payments/calculator.cpp
  src/application/payments/mapper.cpp
  src/application/payments/service.cpp
  src/application/payments/validator.cpp
  src/application/personal_loan/calculator.cpp
  src/application/personal_loan/mapper.cpp
  src/application/personal_loan/service.cpp
  src/application/personal_loan/validator.cpp
  src/application/reporting/service.cpp
  src/application/rewards/calculator.cpp
  src/application/rewards/mapper.cpp
  src/application/rewards/service.cpp
  src/application/rewards/validator.cpp
  src/application/savings/calculator.cpp
  src/application/savings/mapper.cpp
  src/application/savings/service.cpp
  src/application/savings/validator.cpp
  src/application/statements/service.cpp
  src/application/term_deposit/calculator.cpp
  src/application/term_deposit/mapper.cpp
  src/application/term_deposit/service.cpp
  src/application/term_deposit/validator.cpp
  src/application/transfers/service.cpp
  src/bank.cpp
  src/domain/account.cpp
  src/domain/amount.cpp
  src/domain/currencies.cpp
  src/domain/customer.cpp
  src/domain/date.cpp
  src/domain/iban.cpp
  src/domain/money.cpp
  src/domain/products/car_loan_policy.cpp
  src/domain/products/checking_policy.cpp
  src/domain/products/compliance_policy.cpp
  src/domain/products/credit_card_policy.cpp
  src/domain/products/foreign_exchange_policy.cpp
  src/domain/products/fraud_policy.cpp
  src/domain/products/mortgage_policy.cpp
  src/domain/products/payments_policy.cpp
  src/domain/products/personal_loan_policy.cpp
  src/domain/products/rewards_policy.cpp
  src/domain/products/savings_policy.cpp
  src/domain/products/term_deposit_policy.cpp
  src/domain/text.cpp
  src/domain/uuid.cpp
  src/infrastructure/repositories.cpp
  src/infrastructure/services.cpp)
target_include_directories(bank PUBLIC include)
target_link_libraries(bank PUBLIC Threads::Threads)
if(MSVC)
  target_compile_options(bank PRIVATE /W4 /utf-8)
else()
  target_compile_options(bank PRIVATE -Wall -Wextra -Wpedantic)
endif()

include(CTest)
if(BUILD_TESTING)
  add_subdirectory(tests)
endif()
