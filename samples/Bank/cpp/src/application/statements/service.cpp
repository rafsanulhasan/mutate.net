#include "bank/application/statements/service.hpp"

#include <format>

namespace bank::application::statements {

using domain::Date;
using domain::Error;
using domain::LedgerEntry;
using domain::Result;

Service::Service(const AccountRepository& accounts, const Ledger& ledger) : accounts_(accounts), ledger_(ledger) {}

Result<Statement> Service::build(const domain::Uuid& account_id, int year, int month) const {
    if (month < 1 || month > 12) {
        return Error{"month.invalid", "The month must be 1 to 12."};
    }

    if (!accounts_.get(account_id)) {
        return Error::not_found("account");
    }

    const Date first = domain::make_date(year, static_cast<unsigned>(month), 1);
    const Date next = domain::add_months(first, 1);
    Statement statement{.account_id = account_id, .year = year, .month = month};
    std::vector<LedgerEntry> in_month;
    for (const LedgerEntry& entry : ledger_.for_account(account_id)) {
        const Date day = domain::date_of(entry.booked_at);
        if (day < first) {
            statement.opening += entry.signed_amount();
        }

        if (day >= first && day < next) {
            in_month.push_back(entry);
        }
    }

    statement.closing = statement.opening;
    for (const LedgerEntry& entry : in_month) {
        statement.closing += entry.signed_amount();
        statement.lines.push_back({domain::date_of(entry.booked_at), entry.description, entry.signed_amount(), statement.closing});
        if (entry.is_credit()) {
            statement.credits += entry.amount;
        } else {
            statement.debits += entry.amount;
        }

        statement.by_kind[entry.kind] += entry.amount;
    }

    return statement;
}

std::string render(const Statement& statement) {
    std::string text = std::format("Statement {}-{:02}\n", statement.year, statement.month);
    text += std::format("Opening balance {}\n", to_grouped(statement.opening));
    for (const Line& line : statement.lines) {
        text += std::format("{} {:<30} {:>12} {:>12}\n", domain::to_string(line.date), line.description, to_grouped(line.amount),
                            to_grouped(line.balance));
    }

    text += std::format("Closing balance {}\n", to_grouped(statement.closing));
    return text;
}

}  // namespace bank::application::statements
