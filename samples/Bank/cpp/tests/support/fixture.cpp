#include "fixture.hpp"

#include <algorithm>
#include <array>
#include <stdexcept>
#include <cstddef>

namespace bank::testing {

using application::ProductRequest;
using domain::Amount;
using domain::Customer;
using domain::Segment;
using domain::Uuid;

namespace {

/// The value of a result that the setup of a test cannot do without.
template <class T>
T need(const domain::Result<T>& result) {
    if (!result) {
        throw std::runtime_error("the setup failed: " + result.errors().front().message);
    }

    return result.value();
}

}  // namespace

Fixture::Fixture(std::chrono::milliseconds latency, bool with_book) : bank({.latency = latency, .fixed_now = now}) {
    if (!with_book) {
        return;
    }

    constexpr std::array segments{Segment::premier, Segment::retail, Segment::retail};
    for (int i = 0; i < 6; i++) {
        const Customer customer = new_customer({
            .segment = segments[static_cast<std::size_t>(i) % segments.size()],
            .monthly_income = Amount{3'000'00} + Amount{500'00} * i,
        });
        need(bank.savings.open({customer.id, Amount{1'500'00} + Amount{1'000'00} * i, 0, "EUR", ""}));
        need(bank.payments.open({customer.id, Amount{250'00}, 0, "EUR", ""}));
    }
}

Customer Fixture::new_customer(const CustomerOptions& options) {
    return need(bank.customers.register_customer({
        .name = "Customer " + Uuid::random().to_string().substr(0, 8),
        .date_of_birth = domain::make_date(1985, 3, 1),
        .country = options.country,
        .segment = options.segment,
        .monthly_income = options.monthly_income,
    }));
}

std::shared_ptr<domain::Account> Fixture::new_account(const Uuid& customer_id, const std::string& currency, Amount deposit,
                                                      Amount overdraft) {
    auto account = need(bank.accounts.open(customer_id, "CUR", currency, overdraft));
    if (deposit > Amount{0}) {
        need(bank.accounts.deposit(account->id(), deposit, "salary"));
    }

    return account;
}

Customer Fixture::customer_with_every_product() {
    const Customer customer = new_customer({.monthly_income = Amount{6'000'00}});
    const auto request = [&](Amount amount, int term) { return ProductRequest{customer.id, amount, term, "EUR", ""}; };
    need(bank.savings.open(request(Amount{2'000'00}, 0)));
    need(bank.checking.open(request(Amount{2'000'00}, 0)));
    need(bank.term_deposit.open(request(Amount{2'000'00}, 12)));
    need(bank.rewards.open(request(Amount{2'000'00}, 0)));
    need(bank.mortgage.open(request(Amount{2'000'00}, 60)));
    need(bank.personal_loan.open(request(Amount{2'000'00}, 36)));
    need(bank.car_loan.open(request(Amount{2'000'00}, 36)));
    need(bank.credit_card.open(request(Amount{2'000'00}, 36)));
    need(bank.payments.open(request(Amount{500'00}, 0)));
    need(bank.fraud.open(request(Amount{500'00}, 0)));
    need(bank.foreign_exchange.open(request(Amount{500'00}, 0)));
    need(bank.compliance.open(request(Amount{500'00}, 0)));
    return customer;
}

Amount Fixture::booked_on(const Uuid& account_id) const {
    Amount total;
    for (const domain::LedgerEntry& entry : bank.ledger.for_account(account_id)) {
        total += entry.signed_amount();
    }

    return total;
}

bool Fixture::was_notified(const Uuid& customer_id, const std::string& name) const {
    return std::ranges::any_of(bank.notifications.sent(), [&](const infrastructure::Notification& notification) {
        return notification.customer_id == customer_id && notification.name == name;
    });
}

}  // namespace bank::testing
