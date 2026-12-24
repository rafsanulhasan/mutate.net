#include <gmock/gmock.h>

#include <memory>

#include "fixture.hpp"

namespace bank::testing {
namespace {

using domain::Account;
using domain::Amount;
using domain::Uuid;

class AccountServiceTest : public ::testing::Test {
protected:
    /// Opens an account for a new customer.
    std::shared_ptr<Account> open(Amount deposit, Amount overdraft = {}) {
        return fixture.new_account(fixture.new_customer().id, "EUR", deposit, overdraft);
    }

    Fixture fixture = Fixture::seeded();
    application::accounts::Service& accounts = fixture.bank.accounts;
};

TEST_F(AccountServiceTest, OpeningRefusesUnknownCustomersAndCurrencies) {
    EXPECT_TRUE(accounts.open(Uuid::random(), "CUR", "EUR").has_error("customer.notFound"));
    EXPECT_TRUE(accounts.open(fixture.new_customer().id, "CUR", "XYZ").has_error("currency.unsupported"));
}

TEST_F(AccountServiceTest, HighRiskCustomersGetNoOverdraft) {
    const domain::Customer customer =
        fixture.new_customer({.country = "PT", .segment = domain::Segment::business, .monthly_income = Amount{0}});
    EXPECT_EQ(customer.risk, domain::RiskRating::high);
    EXPECT_TRUE(accounts.open(customer.id, "CUR", "EUR", Amount{500'00}).has_error("overdraft.notAllowed"));
}

TEST_F(AccountServiceTest, ACustomerHoldsAtMostTenOpenAccounts) {
    const Uuid customer_id = fixture.new_customer().id;
    for (int i = 0; i < 10; i++) {
        ASSERT_TRUE(accounts.open(customer_id, "CUR", "EUR"));
    }

    EXPECT_TRUE(accounts.open(customer_id, "CUR", "EUR").has_error("account.tooMany"));
}

TEST_F(AccountServiceTest, DepositAndWithdrawMoveTheBalance) {
    const auto account = open(Amount{1'000'00});
    EXPECT_EQ(*accounts.withdraw(account->id(), Amount{250'00}, "rent"), Amount{750'00});
    EXPECT_EQ(account->balance(), Amount{750'00});
}

class NoAmountServiceTest : public AccountServiceTest, public ::testing::WithParamInterface<Amount> {};

TEST_P(NoAmountServiceTest, IsRefused) {
    const auto account = open(Amount{0});
    EXPECT_TRUE(accounts.deposit(account->id(), GetParam(), "x").has_error("amount.positive"));
    EXPECT_TRUE(accounts.withdraw(account->id(), GetParam(), "x").has_error("amount.positive"));
}

INSTANTIATE_TEST_SUITE_P(Accounts, NoAmountServiceTest, ::testing::Values(Amount{0}, Amount{-5'00}));

TEST_F(AccountServiceTest, WithdrawalsRespectTheDailyLimit) {
    const auto account = open(Amount{9'000'00});
    EXPECT_TRUE(accounts.withdraw(account->id(), Amount{3'000'00}, "a"));
    EXPECT_TRUE(accounts.withdraw(account->id(), Amount{2'000'00}, "b"));
    EXPECT_TRUE(accounts.withdraw(account->id(), Amount{1}, "c").has_error("limit.daily"));
}

TEST_F(AccountServiceTest, WithdrawalsCannotExceedBalanceAndOverdraft) {
    const auto account = open(Amount{100'00}, Amount{50'00});
    EXPECT_TRUE(accounts.withdraw(account->id(), Amount{150'01}, "x").has_error("funds.insufficient"));
    EXPECT_EQ(*accounts.withdraw(account->id(), Amount{150'00}, "x"), Amount{-50'00});
}

TEST_F(AccountServiceTest, FrozenAccountsTakeNoBookings) {
    const auto account = open(Amount{100'00});
    account->freeze();
    EXPECT_TRUE(accounts.deposit(account->id(), Amount{1'00}, "x").has_error("account.notOpen"));
    EXPECT_TRUE(accounts.withdraw(account->id(), Amount{1'00}, "x").has_error("account.notOpen"));
    account->unfreeze();
    EXPECT_TRUE(accounts.deposit(account->id(), Amount{1'00}, "x"));
}

TEST_F(AccountServiceTest, OnlyEmptyAccountsClose) {
    const auto account = open(Amount{10'00});
    EXPECT_TRUE(accounts.close(account->id()).has_error("account.notEmpty"));
    EXPECT_TRUE(accounts.withdraw(account->id(), Amount{10'00}, "x"));
    EXPECT_EQ(*accounts.close(account->id()), domain::AccountStatus::closed);
    EXPECT_EQ(account->status(), domain::AccountStatus::closed);
    EXPECT_TRUE(accounts.close(Uuid::random()).has_error("account.notFound"));
}

TEST_F(AccountServiceTest, SummariesListOpenAccountsByProductThenBalance) {
    const Uuid customer_id = fixture.new_customer().id;
    const auto a = *accounts.open(customer_id, "SAV", "EUR");
    const auto b = *accounts.open(customer_id, "CUR", "EUR");
    const auto c = *accounts.open(customer_id, "CUR", "EUR");
    EXPECT_TRUE(accounts.deposit(c->id(), Amount{50'00}, "x"));
    EXPECT_TRUE(accounts.close(a->id()));

    const auto summaries = accounts.summaries(customer_id);
    ASSERT_EQ(summaries.size(), 2);
    EXPECT_EQ(summaries[0].id, c->id());
    EXPECT_EQ(summaries[1].id, b->id());
}

}  // namespace
}  // namespace bank::testing
