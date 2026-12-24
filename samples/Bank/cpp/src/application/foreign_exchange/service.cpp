#include "bank/application/foreign_exchange/service.hpp"

#include <algorithm>
#include <format>
#include <memory>

#include "bank/application/foreign_exchange/calculator.hpp"
#include "bank/domain/products/foreign_exchange_policy.hpp"

namespace bank::application::foreign_exchange {

using domain::Account;
using domain::Amount;
using domain::EntryKind;
using domain::Error;
using domain::LedgerEntry;
using domain::ProductTier;
using domain::Rate;
using domain::Result;
using domain::Uuid;
using Policy = domain::products::ForeignExchangePolicy;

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
    const auto held = accounts_.by_customer(customer->id);
    int age_days = 0;
    for (const auto& account : held) {
        age_days = std::max(age_days, static_cast<int>((today - account->opened_on()).count()));
    }

    const int score = Calculator::score({
        .amount = request.amount,
        .country_mismatch = customer->country != "NL",
        .new_device = held.empty(),
        .recent_attempts = 0,
        .account_age_days = age_days,
    });
    const Decision decision = Calculator::decide(score);
    if (decision == Decision::block) {
        return Error{"risk.blocked", std::format("Blocked with a score of {}.", score)};
    }

    const Rate rate{score * (domain::rate_scale / 100)};
    const Amount fee = Calculator::fee(request.amount, customer->country != "NL");
    return Quote{customer->id, request.amount, request.term_months, rate, fee, tier, review || decision == Decision::review};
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
    post(*account, request.amount, EntryKind::deposit, "Funding");
    post(*account, quote->monthly_amount, EntryKind::fee, "Set-up charge");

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
        Amount volume;
        for (const LedgerEntry& entry : ledger_.for_account(account->id())) {
            if (!entry.is_credit() && entry.kind != EntryKind::fee) {
                volume += entry.amount;
            }
        }

        const Amount fee = Calculator::fee(volume, false);
        if (volume > Amount{0}) {
            result.charged += post(*account, fee, EntryKind::fee, "Monthly service charge");
        }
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

}  // namespace bank::application::foreign_exchange
