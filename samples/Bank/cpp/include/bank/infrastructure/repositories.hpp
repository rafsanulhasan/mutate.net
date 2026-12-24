#pragma once

#include "bank/application/ports.hpp"
#include "bank/infrastructure/store.hpp"

namespace bank::infrastructure {

/// Keeps the customers in memory.
class CustomerRepository final : public application::CustomerRepository {
public:
    explicit CustomerRepository(const Options& options) : customers_(options) {}

    std::optional<domain::Customer> get(const domain::Uuid& id) const override;
    void add(const domain::Customer& customer) override;
    void update(const domain::Customer& customer) override;
    std::vector<domain::Customer> all() const override;

private:
    Store<domain::Customer> customers_;
};

/// Keeps the accounts in memory.
class AccountRepository final : public application::AccountRepository {
public:
    explicit AccountRepository(const Options& options) : accounts_(options) {}

    std::shared_ptr<domain::Account> get(const domain::Uuid& id) const override;
    void add(std::shared_ptr<domain::Account> account) override;
    std::vector<std::shared_ptr<domain::Account>> by_customer(const domain::Uuid& customer_id) const override;
    std::vector<std::shared_ptr<domain::Account>> all() const override;

private:
    Store<std::shared_ptr<domain::Account>> accounts_;
};

/// Keeps the bookings in memory.
class Ledger final : public application::Ledger {
public:
    explicit Ledger(const Options& options) : entries_(options) {}

    void post(const domain::LedgerEntry& entry) override;
    std::vector<domain::LedgerEntry> for_account(const domain::Uuid& account_id) const override;

private:
    Store<domain::LedgerEntry> entries_;
};

/// Keeps the contracts of one product in memory.
class ContractRepository final : public application::ContractRepository {
public:
    ContractRepository(std::string product, const Options& options);

    std::string product() const override { return product_; }
    void add(const application::ProductContract& contract) override;
    std::vector<application::ProductContract> all() const override;
    std::vector<application::ProductContract> by_customer(const domain::Uuid& customer_id) const override;

private:
    std::string product_;
    Store<application::ProductContract> contracts_;
};

}  // namespace bank::infrastructure
