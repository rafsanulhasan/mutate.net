#include "bank/bank.hpp"

#include <string_view>
#include <vector>

namespace bank {
namespace {

using Contracts = std::map<std::string, infrastructure::ContractRepository>;

/// One contract store for each product.
Contracts make_contracts(const infrastructure::Options& options) {
    Contracts contracts;
    for (const std::string_view code : {
             application::savings::product_code,
             application::checking::product_code,
             application::term_deposit::product_code,
             application::rewards::product_code,
             application::mortgage::product_code,
             application::personal_loan::product_code,
             application::car_loan::product_code,
             application::credit_card::product_code,
             application::payments::product_code,
             application::fraud::product_code,
             application::foreign_exchange::product_code,
             application::compliance::product_code,
         }) {
        const std::string product(code);
        contracts.try_emplace(product, product, options);
    }

    return contracts;
}

std::vector<const application::ContractRepository*> stores_of(const Contracts& contracts) {
    std::vector<const application::ContractRepository*> stores;
    for (const auto& [code, store] : contracts) {
        stores.push_back(&store);
    }

    return stores;
}

/// The arguments that the service of every product takes.
template <class Service>
Service make_service(Bank& bank, std::string_view code, const application::Clock& clock) {
    return Service(bank.customer_repository, bank.account_repository, bank.ledger, bank.contracts.at(std::string(code)),
                   bank.notifications, clock);
}

}  // namespace

Bank::Bank(const infrastructure::Options& options)
    : clock_(options),
      customer_repository(options),
      account_repository(options),
      ledger(options),
      contracts(make_contracts(options)),
      accounts(customer_repository, account_repository, ledger, clock_),
      transfers(account_repository, customer_repository, ledger, rates_, clock_),
      statements(account_repository, ledger),
      customers(customer_repository, account_repository, clock_),
      savings(make_service<application::savings::Service>(*this, application::savings::product_code, clock_)),
      checking(make_service<application::checking::Service>(*this, application::checking::product_code, clock_)),
      term_deposit(make_service<application::term_deposit::Service>(*this, application::term_deposit::product_code, clock_)),
      rewards(make_service<application::rewards::Service>(*this, application::rewards::product_code, clock_)),
      mortgage(make_service<application::mortgage::Service>(*this, application::mortgage::product_code, clock_)),
      personal_loan(make_service<application::personal_loan::Service>(*this, application::personal_loan::product_code, clock_)),
      car_loan(make_service<application::car_loan::Service>(*this, application::car_loan::product_code, clock_)),
      credit_card(make_service<application::credit_card::Service>(*this, application::credit_card::product_code, clock_)),
      payments(make_service<application::payments::Service>(*this, application::payments::product_code, clock_)),
      fraud(make_service<application::fraud::Service>(*this, application::fraud::product_code, clock_)),
      foreign_exchange(make_service<application::foreign_exchange::Service>(*this, application::foreign_exchange::product_code, clock_)),
      compliance(make_service<application::compliance::Service>(*this, application::compliance::product_code, clock_)),
      month_end(
          {
              &savings,
              &checking,
              &term_deposit,
              &rewards,
              &mortgage,
              &personal_loan,
              &car_loan,
              &credit_card,
              &payments,
              &fraud,
              &foreign_exchange,
              &compliance,
          },
          clock_),
      reporting(stores_of(contracts), customer_repository, clock_) {}

}  // namespace bank
