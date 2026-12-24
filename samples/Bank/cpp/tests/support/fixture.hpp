#pragma once

#include <chrono>
#include <memory>
#include <string>

#include "bank/bank.hpp"

namespace bank::testing {

/// The time on the clock of the bank.
inline constexpr domain::Moment now = domain::make_date(2026, 6, 15) + std::chrono::hours{10};

/// What to register a customer with: by default from NL, retail and with an income of 4,000.00.
struct CustomerOptions {
    std::string country = "NL";
    domain::Segment segment = domain::Segment::retail;
    domain::Amount monthly_income{4'000'00};
};

/// A bank with helpers for tests, over the in-memory infrastructure.
class Fixture {
public:
    /// A bank with a small book of customers and products.
    static Fixture seeded() { return Fixture(std::chrono::milliseconds{0}, true); }

    /// A bank with nothing in it.
    static Fixture empty() { return Fixture(std::chrono::milliseconds{0}, false); }

    /// An empty bank with a database-like delay on every repository call, for integration tests of 50 to 200 ms.
    static Fixture slow() { return Fixture(std::chrono::milliseconds{12}, false); }

    /// A bank for tests that open every product: a book, and a short delay, as against a local database.
    static Fixture end_to_end() { return Fixture(std::chrono::milliseconds{2}, true); }

    /// Registers a customer born in 1985.
    domain::Customer new_customer(const CustomerOptions& options = {});

    /// Opens a current account for the customer and deposits an amount, if any.
    std::shared_ptr<domain::Account> new_account(const domain::Uuid& customer_id, const std::string& currency = "EUR",
                                                 domain::Amount deposit = {}, domain::Amount overdraft = {});

    /// Registers a customer and opens every product.
    domain::Customer customer_with_every_product();

    /// The sum of the bookings on an account.
    domain::Amount booked_on(const domain::Uuid& account_id) const;

    bool was_notified(const domain::Uuid& customer_id, const std::string& name) const;

    Bank bank;

private:
    Fixture(std::chrono::milliseconds latency, bool with_book);
};

}  // namespace bank::testing
