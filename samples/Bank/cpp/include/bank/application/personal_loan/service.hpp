#pragma once

#include <map>
#include <string>

#include "bank/application/personal_loan/product.hpp"
#include "bank/application/personal_loan/validator.hpp"
#include "bank/application/ports.hpp"
#include "bank/domain/result.hpp"

namespace bank::application::personal_loan {

/// An offer to a customer.
struct Quote {
    domain::Uuid customer_id;
    domain::Amount amount;
    int term_months = 0;
    domain::Rate rate;
    domain::Amount monthly_amount;
    domain::ProductTier tier = domain::ProductTier::bronze;
    bool manual_review = false;
};

/// Quotes, opens and services Personal Loan contracts, loans that are paid off monthly.
class Service final : public MonthEndParticipant {
public:
    /// The contracts are those of this product.
    Service(const CustomerRepository& customers, AccountRepository& accounts, Ledger& ledger, ContractRepository& contracts,
            NotificationSender& notifications, const Clock& clock);

    std::string product() const override { return std::string(product_code); }

    /// Works out an offer, without booking anything.
    domain::Result<Quote> quote(const ProductRequest& request) const;

    /// Quotes, then books the contract on a new account and tells the customer.
    domain::Result<ProductContract> open(const ProductRequest& request);

    /// Adds up the active contracts.
    domain::Amount portfolio() const;

    /// Counts the contracts by tier.
    std::map<domain::ProductTier, int> tier_mix() const;

    /// Books the instalment and interest of a month on every active contract with an open account.
    MonthEndResult apply_month_end(domain::Date month_end) override;

private:
    /// Books an amount, a debit up to what is available, and returns what was booked.
    domain::Amount post(domain::Account& account, domain::Amount amount, domain::EntryKind kind, const std::string& description);

    const CustomerRepository& customers_;
    AccountRepository& accounts_;
    Ledger& ledger_;
    ContractRepository& contracts_;
    NotificationSender& notifications_;
    const Clock& clock_;
    Validator validator_;
};

}  // namespace bank::application::personal_loan
