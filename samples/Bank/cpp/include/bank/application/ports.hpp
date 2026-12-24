#pragma once

#include <map>
#include <memory>
#include <optional>
#include <string>
#include <string_view>
#include <vector>

#include "bank/application/contract.hpp"
#include "bank/domain/account.hpp"
#include "bank/domain/amount.hpp"
#include "bank/domain/customer.hpp"
#include "bank/domain/date.hpp"
#include "bank/domain/uuid.hpp"

// What the services need from the infrastructure.

namespace bank::application {

class Clock {
public:
    virtual ~Clock() = default;
    virtual domain::Moment now() const = 0;

    /// The day on the clock, in UTC.
    domain::Date today() const { return domain::date_of(now()); }
};

class CustomerRepository {
public:
    virtual ~CustomerRepository() = default;
    virtual std::optional<domain::Customer> get(const domain::Uuid& id) const = 0;
    virtual void add(const domain::Customer& customer) = 0;
    virtual void update(const domain::Customer& customer) = 0;
    virtual std::vector<domain::Customer> all() const = 0;
};

class AccountRepository {
public:
    virtual ~AccountRepository() = default;

    /// Finds an account; null without one.
    virtual std::shared_ptr<domain::Account> get(const domain::Uuid& id) const = 0;
    virtual void add(std::shared_ptr<domain::Account> account) = 0;
    virtual std::vector<std::shared_ptr<domain::Account>> by_customer(const domain::Uuid& customer_id) const = 0;
    virtual std::vector<std::shared_ptr<domain::Account>> all() const = 0;
};

class Ledger {
public:
    virtual ~Ledger() = default;
    virtual void post(const domain::LedgerEntry& entry) = 0;

    /// The bookings of an account, the oldest first.
    virtual std::vector<domain::LedgerEntry> for_account(const domain::Uuid& account_id) const = 0;
};

class NotificationSender {
public:
    virtual ~NotificationSender() = default;
    virtual void send(const domain::Uuid& customer_id, const std::string& name, const std::map<std::string, std::string>& values) = 0;
};

class ExchangeRates {
public:
    virtual ~ExchangeRates() = default;

    /// What one unit of a currency is worth in another; nothing without a rate.
    virtual std::optional<domain::Rate> rate(std::string_view from, std::string_view to) const = 0;
};

/// Keeps the contracts of one product.
class ContractRepository {
public:
    virtual ~ContractRepository() = default;
    virtual std::string product() const = 0;
    virtual void add(const ProductContract& contract) = 0;
    virtual std::vector<ProductContract> all() const = 0;
    virtual std::vector<ProductContract> by_customer(const domain::Uuid& customer_id) const = 0;
};

/// A product that takes part in month-end processing.
class MonthEndParticipant {
public:
    virtual ~MonthEndParticipant() = default;
    virtual std::string product() const = 0;
    virtual MonthEndResult apply_month_end(domain::Date month_end) = 0;
};

}  // namespace bank::application
