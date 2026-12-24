#pragma once

#include <map>
#include <string>
#include <vector>

#include "bank/application/ports.hpp"
#include "bank/domain/result.hpp"

namespace bank::application::statements {

/// One booking on a statement, with the balance after it.
struct Line {
    domain::Date date;
    std::string description;
    domain::Amount amount;
    domain::Amount balance;
};

/// One month of an account.
struct Statement {
    domain::Uuid account_id;
    int year = 0;
    int month = 0;
    domain::Amount opening{};
    domain::Amount closing{};
    domain::Amount credits{};
    domain::Amount debits{};
    std::vector<Line> lines{};
    std::map<domain::EntryKind, domain::Amount> by_kind{};
};

/// Writes a statement as text.
std::string render(const Statement& statement);

/// Builds monthly statements from the ledger.
class Service {
public:
    Service(const AccountRepository& accounts, const Ledger& ledger);

    /// Makes the statement of an account for a month, 1 to 12.
    domain::Result<Statement> build(const domain::Uuid& account_id, int year, int month) const;

private:
    const AccountRepository& accounts_;
    const Ledger& ledger_;
};

}  // namespace bank::application::statements
