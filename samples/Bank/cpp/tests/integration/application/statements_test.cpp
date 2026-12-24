#include <gmock/gmock.h>

#include <chrono>
#include <string>

#include "fixture.hpp"

namespace bank::testing {
namespace {

using domain::Amount;
using domain::EntryKind;
using domain::Uuid;
using ::testing::HasSubstr;

TEST(StatementTest, TotalsTheMonth) {
    Fixture fixture = Fixture::seeded();
    const Uuid account_id = fixture.new_account(fixture.new_customer().id, "EUR", Amount{500'00})->id();
    ASSERT_TRUE(fixture.bank.accounts.withdraw(account_id, Amount{120'00}, "groceries"));
    ASSERT_TRUE(fixture.bank.accounts.deposit(account_id, Amount{20'00}, "refund"));
    const domain::Moment a_month_ago = now - std::chrono::days{31};
    fixture.bank.ledger.post({Uuid::random(), account_id, Amount{100'00}, "EUR", EntryKind::deposit, a_month_ago, "earlier"});

    const auto statement = fixture.bank.statements.build(account_id, 2026, 6);
    ASSERT_TRUE(statement);
    EXPECT_EQ(statement->opening, Amount{100'00});
    EXPECT_EQ(statement->closing, Amount{500'00});
    EXPECT_EQ(statement->credits, Amount{520'00});
    EXPECT_EQ(statement->debits, Amount{120'00});
    EXPECT_EQ(statement->lines.size(), 3);
    EXPECT_EQ(statement->by_kind.at(EntryKind::deposit), Amount{520'00});

    const std::string text = application::statements::render(*statement);
    EXPECT_THAT(text, HasSubstr("Statement 2026-06"));
    EXPECT_THAT(text, HasSubstr("Closing balance 500.00"));
}

class NoMonthTest : public ::testing::TestWithParam<int> {};

TEST_P(NoMonthTest, IsRefused) {
    const Fixture fixture = Fixture::seeded();
    EXPECT_TRUE(fixture.bank.statements.build(Uuid::random(), 2026, GetParam()).has_error("month.invalid"));
}

INSTANTIATE_TEST_SUITE_P(Statements, NoMonthTest, ::testing::Values(0, 13));

TEST(StatementTest, UnknownAccountsHaveNone) {
    const Fixture fixture = Fixture::seeded();
    EXPECT_TRUE(fixture.bank.statements.build(Uuid::random(), 2026, 6).has_error("account.notFound"));
}

}  // namespace
}  // namespace bank::testing
