#include "bank/application/transfers/service.hpp"

#include <algorithm>
#include <format>

#include "bank/domain/currencies.hpp"
#include "bank/domain/text.hpp"

namespace bank::application::transfers {

using domain::Account;
using domain::AccountStatus;
using domain::Amount;
using domain::EntryKind;
using domain::Error;
using domain::Rate;
using domain::Result;
using domain::Uuid;

Service::Service(const AccountRepository& accounts, const CustomerRepository& customers, Ledger& ledger, const ExchangeRates& rates,
                 const Clock& clock)
    : accounts_(accounts), customers_(customers), ledger_(ledger), rates_(rates), clock_(clock) {}

Result<Receipt> Service::transfer(const Request& request) {
    if (request.amount <= Amount{0}) {
        return Error{"amount.positive", "The amount must be positive."};
    }

    if (request.from == request.to) {
        return Error{"transfer.sameAccount", "Pick two different accounts."};
    }

    if (domain::trim(request.reference).empty() || domain::length(request.reference) > max_reference_length) {
        return Error{"reference.invalid", "A reference of 1 to 140 characters is required."};
    }

    const auto from = accounts_.get(request.from);
    const auto to = accounts_.get(request.to);
    if (!from || !to) {
        return Error::not_found("account");
    }

    if (from->status() != AccountStatus::open || to->status() != AccountStatus::open) {
        return Error{"account.notOpen", "Both accounts must be open."};
    }

    const auto owner = customers_.get(from->customer_id());
    if (!owner) {
        return Error::not_found("customer");
    }

    if (request.amount >= large_transfer && owner->risk >= domain::RiskRating::high) {
        return Error{"transfer.review", "Large transfers of high-risk customers need a review."};
    }

    Rate rate{domain::rate_scale};
    Amount fee;
    if (request.instant) {
        fee = instant_fee;
    }

    if (from->currency() != to->currency()) {
        const auto quoted = rates_.rate(from->currency(), to->currency());
        if (!quoted) {
            return Error{"fx.unavailable", std::format("No rate for {}/{}.", from->currency(), to->currency())};
        }

        rate = *quoted;
        const Amount foreign_fee{domain::div_round(request.amount.units * foreign_fee_rate.units, domain::rate_scale)};
        fee += std::max(minimum_foreign_fee, foreign_fee);
    }

    const Amount debit = request.amount + fee;
    if (debit > from->available()) {
        return Error{"funds.insufficient", std::format("Only {} is available.", to_string(from->available()))};
    }

    const Amount credit = domain::round_to_currency(request.amount.units * rate.units, domain::rate_scale, to->currency());
    if (credit <= Amount{0}) {
        return Error{"amount.tooSmall", std::format("The amount is nothing in {}.", to->currency())};
    }

    from->debit(debit);
    to->credit(credit);
    post(*from, request.amount, EntryKind::transfer_out, request.reference);
    if (fee > Amount{0}) {
        post(*from, fee, EntryKind::fee, "Transfer fee");
    }

    post(*to, credit, EntryKind::transfer_in, request.reference);
    return Receipt{Uuid::random(), debit, credit, fee, rate};
}

std::vector<Result<Receipt>> Service::batch(std::vector<Request> requests) {
    std::ranges::stable_sort(requests, [](const Request& a, const Request& b) {
        return a.instant != b.instant ? a.instant : a.amount < b.amount;
    });

    std::vector<Result<Receipt>> outcomes;
    for (const Request& request : requests) {
        outcomes.push_back(transfer(request));
    }

    return outcomes;
}

void Service::post(const Account& account, Amount amount, EntryKind kind, const std::string& description) {
    ledger_.post({
        .id = Uuid::random(),
        .account_id = account.id(),
        .amount = amount,
        .currency = account.currency(),
        .kind = kind,
        .booked_at = clock_.now(),
        .description = description,
    });
}

}  // namespace bank::application::transfers
