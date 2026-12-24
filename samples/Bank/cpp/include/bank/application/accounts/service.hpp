#pragma once

#include <memory>
#include <string>
#include <vector>

#include "bank/application/ports.hpp"
#include "bank/domain/result.hpp"

namespace bank::application::accounts {

/// The most a customer takes off an account in a day.
inline constexpr domain::Amount daily_withdrawal_limit{5'000'00};

inline constexpr int max_open_accounts = 10;

/// An account as its holder sees it.
struct Summary {
    domain::Uuid id;
    std::string product;
    std::string currency;
    domain::Amount balance;
    domain::Amount available;
    domain::AccountStatus status;
};

/// Opens accounts and books deposits and withdrawals.
class Service {
public:
    Service(const CustomerRepository& customers, AccountRepository& accounts, Ledger& ledger, const Clock& clock);

    /// Opens an account for a customer.
    domain::Result<std::shared_ptr<domain::Account>> open(const domain::Uuid& customer_id, const std::string& product,
                                                          const std::string& currency, domain::Amount overdraft = {});

    /// Adds to an account and returns the new balance.
    domain::Result<domain::Amount> deposit(const domain::Uuid& account_id, domain::Amount amount, const std::string& description);

    /// Takes off an account, within the daily limit, and returns the new balance.
    domain::Result<domain::Amount> withdraw(const domain::Uuid& account_id, domain::Amount amount, const std::string& description);

    /// The accounts of a customer that are not closed, by product and then the highest balance first.
    std::vector<Summary> summaries(const domain::Uuid& customer_id) const;

    /// Closes an empty account and returns its last status.
    domain::Result<domain::AccountStatus> close(const domain::Uuid& account_id);

private:
    void post(const domain::Account& account, domain::Amount amount, domain::EntryKind kind, const std::string& description);

    const CustomerRepository& customers_;
    AccountRepository& accounts_;
    Ledger& ledger_;
    const Clock& clock_;
};

}  // namespace bank::application::accounts
