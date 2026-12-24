#include "bank/application/term_deposit/service.hpp"

#include <algorithm>
#include <memory>

#include "bank/application/term_deposit/calculator.hpp"
#include "bank/domain/products/term_deposit_policy.hpp"

namespace bank::application::term_deposit {

using domain::Account;
using domain::Amount;
using domain::EntryKind;
using domain::Error;
using domain::LedgerEntry;
using domain::ProductTier;
using domain::Rate;
using domain::Result;
using domain::Uuid;
using Policy = domain::products::TermDepositPolicy;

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
    const Rate discount{Policy::tier_discount(tier).units / 4};
    const Rate rate = Calculator::annual_rate(request.amount, request.term_months) + discount;
    const Amount monthly = Calculator::monthly_interest(request.amount, request.term_months);
    return Quote{customer->id, request.amount, request.term_months, rate, monthly, tier, review};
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
    post(*account, request.amount, EntryKind::deposit, "Opening deposit");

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
        const int tenure = domain::months_between(contract.starts_on, month_end);
        const Amount interest = Calculator::monthly_interest(account->balance(), tenure);
        int transactions = 0;
        for (const LedgerEntry& entry : ledger_.for_account(account->id())) {
            if (entry.kind == EntryKind::withdrawal || entry.kind == EntryKind::transfer_out || entry.kind == EntryKind::payment) {
                transactions++;
            }
        }

        const Amount fee = Calculator::fee(account->balance(), transactions);
        result.credited += post(*account, interest, EntryKind::interest, "Monthly interest");
        result.charged += post(*account, fee, EntryKind::fee, "Monthly fee");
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

}  // namespace bank::application::term_deposit
