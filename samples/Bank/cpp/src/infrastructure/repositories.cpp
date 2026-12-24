#include "bank/infrastructure/repositories.hpp"

#include <algorithm>
#include <utility>

namespace bank::infrastructure {

using application::ProductContract;
using domain::Account;
using domain::Customer;
using domain::LedgerEntry;
using domain::Uuid;

std::optional<Customer> CustomerRepository::get(const Uuid& id) const {
    return customers_.find(id);
}

void CustomerRepository::add(const Customer& customer) {
    customers_.put(customer.id, customer);
}

void CustomerRepository::update(const Customer& customer) {
    customers_.put(customer.id, customer);
}

std::vector<Customer> CustomerRepository::all() const {
    return customers_.all();
}

std::shared_ptr<Account> AccountRepository::get(const Uuid& id) const {
    return accounts_.find(id).value_or(nullptr);
}

void AccountRepository::add(std::shared_ptr<Account> account) {
    accounts_.put(account->id(), account);
}

std::vector<std::shared_ptr<Account>> AccountRepository::by_customer(const Uuid& customer_id) const {
    return accounts_.where([&](const auto& account) { return account->customer_id() == customer_id; });
}

std::vector<std::shared_ptr<Account>> AccountRepository::all() const {
    return accounts_.all();
}

void Ledger::post(const LedgerEntry& entry) {
    entries_.put(entry.id, entry);
}

std::vector<LedgerEntry> Ledger::for_account(const Uuid& account_id) const {
    auto entries = entries_.where([&](const LedgerEntry& entry) { return entry.account_id == account_id; });
    std::ranges::stable_sort(entries, {}, &LedgerEntry::booked_at);
    return entries;
}

ContractRepository::ContractRepository(std::string product, const Options& options)
    : product_(std::move(product)), contracts_(options) {}

void ContractRepository::add(const ProductContract& contract) {
    contracts_.put(contract.id, contract);
}

std::vector<ProductContract> ContractRepository::all() const {
    return contracts_.all();
}

std::vector<ProductContract> ContractRepository::by_customer(const Uuid& customer_id) const {
    return contracts_.where([&](const ProductContract& contract) { return contract.customer_id == customer_id; });
}

}  // namespace bank::infrastructure
