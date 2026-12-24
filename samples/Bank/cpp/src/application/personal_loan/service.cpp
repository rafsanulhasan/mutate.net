#include "bank/application/personal_loan/service.hpp"

#include <algorithm>
#include <format>
#include <memory>

#include "bank/application/personal_loan/calculator.hpp"
#include "bank/domain/products/personal_loan_policy.hpp"

namespace bank::application::personal_loan {

using domain::Account;
using domain::Amount;
using domain::EntryKind;
using domain::Error;
using domain::LedgerEntry;
using domain::ProductTier;
using domain::Rate;
using domain::Result;
using domain::Uuid;
using Policy = domain::products::PersonalLoanPolicy;

Service::Service(const CustomerRepository& customers, AccountRepository& accounts, Ledger& ledger, ContractRepository& contracts,
                 NotificationSender& notifications, const Clock& clock)
    : customers_(customers),
      accounts_(accounts),
      ledger_(ledger),
      contracts_(contracts),
      notifications_(notifications),
      clock_(clock) {}

Result<Quote> Service::quote(const ProductRequest& request) const {
    if (domain::Errors errors = validator_.validate(request); !errors.empty()) {
        return errors;
    }

    const auto customer = customers_.get(request.customer_id);
    if (!customer) {
        return Error::not_found("customer");
    }

    const domain::Date today = clock_.today();
    if (!Policy::is_eligible(*customer, today)) {
        return Error{"customer.notEligible", "The customer may not hold this product."};
    }

    const ProductTier tier = Policy::tier_for(*customer, request.amount);
    const bool review = Policy::needs_manual_review(*customer, request.amount);
    const Rate apr = Calculator::apr(customer->risk, request.term_months) - Policy::tier_discount(tier);
    const Amount payment = Calculator::monthly_payment(request.amount, request.term_months, apr);
    if (!Calculator::is_affordable(payment, customer->monthly_income)) {
        return Error{"loan.unaffordable", std::format("A payment of {} is too high for the income.", to_string(payment))};
    }

    return Quote{customer->id, request.amount, request.term_months, apr, payment, tier, review};
}

Result<ProductContract> Service::open(const ProductRequest& request) {
    const Result<Quote> quote = this->quote(request);
    if (!quote) {
        return quote.errors();
    }

    if (quote->manual_review) {
        return Error{"review.required", "The request needs a manual review."};
    }

    const domain::Date today = clock_.today();
    const auto account = std::make_shared<Account>(Uuid::random(), request.customer_id, product(), request.currency, today);
    accounts_.add(account);
    account->change_overdraft(request.amount);
    post(*account, request.amount, EntryKind::payment, "Loan disbursement");

    const ProductContract contract{
        .id = Uuid::random(),
        .customer_id = request.customer_id,
        .account_id = account->id(),
        .product = product(),
        .amount = request.amount,
        .term_months = request.term_months,
        .rate = quote->rate,
        .tier = quote->tier,
        .starts_on = today,
    };
    contracts_.add(contract);
    notifications_.send(request.customer_id, product() + ".opened",
                        {
                            {"amount", to_string(request.amount)},
                            {"rate", to_percent(quote->rate)},
                            {"tier", std::string(to_string(quote->tier))},
                        });
    return contract;
}

Amount Service::portfolio() const {
    const domain::Date today = clock_.today();
    Amount total;
    for (const ProductContract& contract : contracts_.all()) {
        if (contract.is_active_on(today)) {
            total += contract.amount;
        }
    }

    return total;
}

std::map<ProductTier, int> Service::tier_mix() const {
    std::map<ProductTier, int> mix;
    for (const ProductContract& contract : contracts_.all()) {
        mix[contract.tier]++;
    }

    return mix;
}

MonthEndResult Service::apply_month_end(domain::Date month_end) {
    auto contracts = contracts_.all();
    std::ranges::stable_sort(contracts, {}, &ProductContract::starts_on);

    MonthEndResult result{.product = product()};
    for (const ProductContract& contract : contracts) {
        if (!contract.is_active_on(month_end)) {
            continue;
        }

        const auto account = accounts_.get(contract.account_id);
        if (!account || account->status() != domain::AccountStatus::open) {
            continue;
        }

        result.contracts++;
        const Amount payment = Calculator::monthly_payment(contract.amount, contract.term_months, contract.rate);
        const Amount debt = std::max(Amount{0}, -account->balance());
        const Amount interest{domain::div_round(debt.units * contract.rate.units, 12 * domain::rate_scale)};
        result.credited += post(*account, payment, EntryKind::deposit, "Instalment received");
        result.charged += post(*account, interest, EntryKind::fee, "Loan interest");
    }

    return result;
}

Amount Service::post(Account& account, Amount amount, EntryKind kind, const std::string& description) {
    const bool is_credit = kind == EntryKind::deposit || kind == EntryKind::interest || kind == EntryKind::transfer_in;
    const Amount booked = is_credit ? amount : std::min(amount, account.available());
    if (booked <= Amount{0}) {
        return Amount{0};
    }

    if (is_credit) {
        account.credit(booked);
    } else {
        account.debit(booked);
    }

    ledger_.post({
        .id = Uuid::random(),
        .account_id = account.id(),
        .amount = booked,
        .currency = account.currency(),
        .kind = kind,
        .booked_at = clock_.now(),
        .description = description,
    });
    return booked;
}

}  // namespace bank::application::personal_loan
