#pragma once

#include <cstddef>
#include <string>
#include <vector>

#include "bank/application/ports.hpp"
#include "bank/domain/result.hpp"

namespace bank::application::transfers {

inline constexpr domain::Amount instant_fee{50};
inline constexpr domain::Rate foreign_fee_rate{2'500};  // 0.25 %
inline constexpr domain::Amount minimum_foreign_fee{2'00};
inline constexpr domain::Amount large_transfer{15'000'00};
inline constexpr std::size_t max_reference_length = 140;

/// Asks to move an amount, in the currency of the account it leaves.
struct Request {
    domain::Uuid from;
    domain::Uuid to;
    domain::Amount amount;
    std::string reference;
    bool instant = false;
};

/// What a transfer booked.
struct Receipt {
    domain::Uuid id;
    domain::Amount debited;
    domain::Amount credited;
    domain::Amount fee;
    domain::Rate rate;
};

/// Moves money between accounts, across currencies, with fees and limits.
class Service {
public:
    Service(const AccountRepository& accounts, const CustomerRepository& customers, Ledger& ledger, const ExchangeRates& rates,
            const Clock& clock);

    /// Moves an amount from one account to another.
    domain::Result<Receipt> transfer(const Request& request);

    /// Runs the instant transfers first, then the smallest first.
    std::vector<domain::Result<Receipt>> batch(std::vector<Request> requests);

private:
    void post(const domain::Account& account, domain::Amount amount, domain::EntryKind kind, const std::string& description);

    const AccountRepository& accounts_;
    const CustomerRepository& customers_;
    Ledger& ledger_;
    const ExchangeRates& rates_;
    const Clock& clock_;
};

}  // namespace bank::application::transfers
