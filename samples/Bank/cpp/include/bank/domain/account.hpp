#pragma once

#include <stdexcept>
#include <string>
#include <string_view>

#include "bank/domain/amount.hpp"
#include "bank/domain/date.hpp"
#include "bank/domain/uuid.hpp"

namespace bank::domain {

enum class AccountStatus { open, frozen, closed };

std::string_view to_string(AccountStatus status);

/// The reason of a booking.
enum class EntryKind { deposit, withdrawal, transfer_in, transfer_out, interest, fee, payment };

/// One booking on an account.
struct LedgerEntry {
    Uuid id;
    Uuid account_id;
    Amount amount;
    std::string currency;
    EntryKind kind = EntryKind::deposit;
    Moment booked_at;
    std::string description;

    /// Whether the booking adds to the balance.
    bool is_credit() const {
        return kind == EntryKind::deposit || kind == EntryKind::transfer_in || kind == EntryKind::interest;
    }

    /// The change of the balance.
    Amount signed_amount() const { return is_credit() ? amount : -amount; }
};

/// Thrown when an operation breaks a rule of the account.
class AccountError : public std::logic_error {
public:
    using std::logic_error::logic_error;
};

/// Thrown when an account cannot cover a debit.
class InsufficientFunds : public AccountError {
public:
    InsufficientFunds(const Uuid& account_id, Amount requested, Amount available);

    Amount requested() const { return requested_; }
    Amount available() const { return available_; }

private:
    Amount requested_;
    Amount available_;
};

/// Thrown when an operation needs an account that is not open.
class AccountNotOpen : public AccountError {
public:
    AccountNotOpen(const Uuid& account_id, AccountStatus status);
};

/// An account, with its balance and status.
class Account {
public:
    /// Opens an empty account.
    Account(Uuid id, Uuid customer_id, std::string product, std::string currency, Date opened_on, Amount overdraft_limit = {});

    const Uuid& id() const { return id_; }
    const Uuid& customer_id() const { return customer_id_; }
    const std::string& product() const { return product_; }
    const std::string& currency() const { return currency_; }
    Date opened_on() const { return opened_on_; }
    AccountStatus status() const { return status_; }
    Amount balance() const { return balance_; }

    /// How far the balance may go below zero.
    Amount overdraft_limit() const { return overdraft_limit_; }

    /// What can be debited.
    Amount available() const { return balance_ + overdraft_limit_; }

    /// Adds to the balance.
    void credit(Amount amount);

    /// Takes off the balance, down to the overdraft limit.
    void debit(Amount amount);

    /// Stops bookings.
    void freeze();

    /// Allows bookings again.
    void unfreeze();

    /// Closes an empty account.
    void close();

    /// Sets another overdraft limit.
    void change_overdraft(Amount limit);

private:
    void ensure_open() const;

    Uuid id_;
    Uuid customer_id_;
    std::string product_;
    std::string currency_;
    Date opened_on_;
    Amount overdraft_limit_;
    Amount balance_;
    AccountStatus status_ = AccountStatus::open;
};

}  // namespace bank::domain
