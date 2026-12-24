#pragma once

#include <map>
#include <string>

#include "bank/application/accounts/service.hpp"
#include "bank/application/car_loan/service.hpp"
#include "bank/application/checking/service.hpp"
#include "bank/application/compliance/service.hpp"
#include "bank/application/credit_card/service.hpp"
#include "bank/application/customers/service.hpp"
#include "bank/application/foreign_exchange/service.hpp"
#include "bank/application/fraud/service.hpp"
#include "bank/application/month_end/processor.hpp"
#include "bank/application/mortgage/service.hpp"
#include "bank/application/payments/service.hpp"
#include "bank/application/personal_loan/service.hpp"
#include "bank/application/reporting/service.hpp"
#include "bank/application/rewards/service.hpp"
#include "bank/application/savings/service.hpp"
#include "bank/application/statements/service.hpp"
#include "bank/application/term_deposit/service.hpp"
#include "bank/application/transfers/service.hpp"
#include "bank/infrastructure/repositories.hpp"
#include "bank/infrastructure/services.hpp"

namespace bank {

/// Every service of the bank, over one set of stores in memory.
class Bank {
public:
    /// Makes a bank with empty stores.
    explicit Bank(const infrastructure::Options& options);

    // The services refer to the stores beside them.
    Bank(const Bank&) = delete;
    Bank& operator=(const Bank&) = delete;

private:
    infrastructure::Clock clock_;
    infrastructure::ExchangeRates rates_;

public:
    infrastructure::CustomerRepository customer_repository;
    infrastructure::AccountRepository account_repository;
    infrastructure::Ledger ledger;
    infrastructure::NotificationSender notifications;

    /// The contracts of each product, by its code.
    std::map<std::string, infrastructure::ContractRepository> contracts;

    application::accounts::Service accounts;
    application::transfers::Service transfers;
    application::statements::Service statements;
    application::customers::Service customers;

    application::savings::Service savings;
    application::checking::Service checking;
    application::term_deposit::Service term_deposit;
    application::rewards::Service rewards;
    application::mortgage::Service mortgage;
    application::personal_loan::Service personal_loan;
    application::car_loan::Service car_loan;
    application::credit_card::Service credit_card;
    application::payments::Service payments;
    application::fraud::Service fraud;
    application::foreign_exchange::Service foreign_exchange;
    application::compliance::Service compliance;

    application::month_end::Processor month_end;
    application::reporting::Service reporting;
};

}  // namespace bank
