#include "bank/domain/account.hpp"

#include <format>
#include <utility>

namespace bank::domain {

std::string_view to_string(AccountStatus status) {
    switch (status) {
        case AccountStatus::open:
            return "Open";
        case AccountStatus::frozen:
            return "Frozen";
        default:
            return "Closed";
    }
}

InsufficientFunds::InsufficientFunds(const Uuid& account_id, Amount requested, Amount available)
    : AccountError(std::format("account {} has {} available, {} requested", account_id.to_string(),
                               to_string(available), to_string(requested))),
      requested_(requested),
      available_(available) {}

AccountNotOpen::AccountNotOpen(const Uuid& account_id, AccountStatus status)
    : AccountError(std::format("account {} is {}", account_id.to_string(), to_string(status))) {}

Account::Account(Uuid id, Uuid customer_id, std::string product, std::string currency, Date opened_on, Amount overdraft_limit)
    : id_(id),
      customer_id_(customer_id),
      product_(std::move(product)),
      currency_(std::move(currency)),
      opened_on_(opened_on),
      overdraft_limit_(overdraft_limit) {}

void Account::credit(Amount amount) {
    ensure_open();
    if (amount <= Amount{0}) {
        throw AccountError("a credit must be positive");
    }

    balance_ += amount;
}

void Account::debit(Amount amount) {
    ensure_open();
    if (amount <= Amount{0}) {
        throw AccountError("a debit must be positive");
    }

    if (amount > available()) {
        throw InsufficientFunds(id_, amount, available());
    }

    balance_ -= amount;
}

void Account::freeze() {
    if (status_ == AccountStatus::closed) {
        throw AccountNotOpen(id_, status_);
    }

    status_ = AccountStatus::frozen;
}

void Account::unfreeze() {
    if (status_ == AccountStatus::frozen) {
        status_ = AccountStatus::open;
    }
}

void Account::close() {
    if (balance_ != Amount{0}) {
        throw AccountError(std::format("account {} still holds {}", id_.to_string(), to_string(balance_)));
    }

    status_ = AccountStatus::closed;
}

void Account::change_overdraft(Amount limit) {
    if (limit < Amount{0}) {
        throw AccountError("an overdraft limit cannot be negative");
    }

    if (balance_ < -limit) {
        throw AccountError("the balance is below the new limit");
    }

    overdraft_limit_ = limit;
}

void Account::ensure_open() const {
    if (status_ != AccountStatus::open) {
        throw AccountNotOpen(id_, status_);
    }
}

}  // namespace bank::domain
