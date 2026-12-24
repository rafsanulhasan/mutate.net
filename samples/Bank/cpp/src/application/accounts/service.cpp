#include "bank/application/accounts/service.hpp"

#include <algorithm>
#include <format>

#include "bank/domain/currencies.hpp"

namespace bank::application::accounts {

using domain::Account;
using domain::AccountStatus;
using domain::Amount;
using domain::EntryKind;
using domain::Error;
using domain::Result;
using domain::Uuid;

Service::Service(const CustomerRepository& customers, AccountRepository& accounts, Ledger& ledger, const Clock& clock)
    : customers_(customers), accounts_(accounts), ledger_(ledger), clock_(clock) {}

Result<std::shared_ptr<Account>> Service::open(const Uuid& customer_id, const std::string& product, const std::string& currency,
                                               Amount overdraft) {
    const auto customer = customers_.get(customer_id);
    if (!customer) {
        return Error::not_found("customer");
    }

    if (!domain::is_supported_currency(currency)) {
        return Error{"currency.unsupported", currency + " is not supported."};
    }

    const domain::Date today = clock_.today();
    if (overdraft > Amount{0} && (customer->risk >= domain::RiskRating::high || !customer->is_adult_on(today))) {
        return Error{"overdraft.notAllowed", "No overdraft for this customer."};
    }

    int open = 0;
    for (const auto& account : accounts_.by_customer(customer_id)) {
        if (account->status() != AccountStatus::closed) {
            open++;
        }
    }

    if (open >= max_open_accounts) {
        return Error{"account.tooMany", std::format("A customer may hold at most {} open accounts.", max_open_accounts)};
    }

    auto account = std::make_shared<Account>(Uuid::random(), customer_id, product, currency, today, overdraft);
    accounts_.add(account);
    return account;
}

Result<Amount> Service::deposit(const Uuid& account_id, Amount amount, const std::string& description) {
    if (amount <= Amount{0}) {
        return Error{"amount.positive", "The amount must be positive."};
    }

    const auto account = accounts_.get(account_id);
    if (!account) {
        return Error::not_found("account");
    }

    if (account->status() != AccountStatus::open) {
        return Error{"account.notOpen", std::format("The account is {}.", to_string(account->status()))};
    }

    account->credit(amount);
    post(*account, amount, EntryKind::deposit, description);
    return account->balance();
}

Result<Amount> Service::withdraw(const Uuid& account_id, Amount amount, const std::string& description) {
    if (amount <= Amount{0}) {
        return Error{"amount.positive", "The amount must be positive."};
    }

    const auto account = accounts_.get(account_id);
    if (!account) {
        return Error::not_found("account");
    }

    if (account->status() != AccountStatus::open) {
        return Error{"account.notOpen", std::format("The account is {}.", to_string(account->status()))};
    }

    const domain::Date today = clock_.today();
    Amount withdrawn;
    for (const auto& entry : ledger_.for_account(account_id)) {
        if (entry.kind == EntryKind::withdrawal && domain::date_of(entry.booked_at) == today) {
            withdrawn += entry.amount;
        }
    }

    if (withdrawn + amount > daily_withdrawal_limit) {
        return Error{"limit.daily", std::format("The daily limit of {} would be exceeded.", to_string(daily_withdrawal_limit))};
    }

    if (amount > account->available()) {
        return Error{"funds.insufficient", std::format("Only {} is available.", to_string(account->available()))};
    }

    account->debit(amount);
    post(*account, amount, EntryKind::withdrawal, description);
    return account->balance();
}

std::vector<Summary> Service::summaries(const Uuid& customer_id) const {
    std::vector<Summary> summaries;
    for (const auto& account : accounts_.by_customer(customer_id)) {
        if (account->status() != AccountStatus::closed) {
            summaries.push_back({account->id(), account->product(), account->currency(), account->balance(), account->available(),
                                 account->status()});
        }
    }

    std::ranges::stable_sort(summaries, [](const Summary& a, const Summary& b) {
        return a.product != b.product ? a.product < b.product : a.balance > b.balance;
    });
    return summaries;
}

Result<AccountStatus> Service::close(const Uuid& account_id) {
    const auto account = accounts_.get(account_id);
    if (!account) {
        return Error::not_found("account");
    }

    if (account->balance() != Amount{0}) {
        return Error{"account.notEmpty", "Empty the account before closing it."};
    }

    account->close();
    return account->status();
}

void Service::post(const Account& account, Amount amount, EntryKind kind, const std::string& description) {
    ledger_.post({
        .id = Uuid::random(),
        .account_id = account.id(),
        .amount = amount,
        .currency = account.currency(),
        .kind = kind,
        .booked_at = clock_.now(),
        .description = description,
    });
}

}  // namespace bank::application::accounts
