#include "bank/domain/account.hpp"

#include <gmock/gmock.h>

namespace bank::domain {
namespace {

using ::testing::HasSubstr;
using ::testing::TestWithParam;
using ::testing::ThrowsMessage;
using ::testing::Values;

Account new_account(Amount overdraft = {}) {
    return {Uuid::random(), Uuid::random(), "CUR", "EUR", make_date(2026, 1, 1), overdraft};
}

TEST(AccountTest, CreditsAndDebits) {
    Account account = new_account(Amount{100'00});
    account.credit(Amount{50'00});
    account.debit(Amount{120'00});
    EXPECT_EQ(account.balance(), Amount{-70'00});
    EXPECT_EQ(account.available(), Amount{30'00});

    try {
        account.debit(Amount{30'01});
        FAIL() << "the debit was allowed";
    } catch (const InsufficientFunds& error) {
        EXPECT_EQ(error.available(), Amount{30'00});
    }
}

class NoAmountTest : public TestWithParam<Amount> {};

TEST_P(NoAmountTest, IsRefused) {
    Account account = new_account();
    EXPECT_THAT([&] { account.credit(GetParam()); }, ThrowsMessage<AccountError>("a credit must be positive"));
    EXPECT_THAT([&] { account.debit(GetParam()); }, ThrowsMessage<AccountError>("a debit must be positive"));
}

INSTANTIATE_TEST_SUITE_P(Account, NoAmountTest, Values(Amount{0}, Amount{-1'00}));

TEST(AccountTest, FreezesAndCloses) {
    Account account = new_account();
    account.freeze();
    EXPECT_THROW(account.credit(Amount{1'00}), AccountNotOpen);
    account.unfreeze();
    account.credit(Amount{1'00});
    EXPECT_THAT([&] { account.close(); }, ThrowsMessage<AccountError>(HasSubstr("still holds 1.00")));
    account.debit(Amount{1'00});
    account.close();
    EXPECT_EQ(account.status(), AccountStatus::closed);
    EXPECT_THROW(account.freeze(), AccountNotOpen);
}

TEST(AccountTest, ChangesItsOverdraft) {
    Account account = new_account(Amount{100'00});
    account.debit(Amount{80'00});
    EXPECT_THAT([&] { account.change_overdraft(Amount{50'00}); }, ThrowsMessage<AccountError>("the balance is below the new limit"));
    EXPECT_THAT([&] { account.change_overdraft(Amount{-1'00}); },
                ThrowsMessage<AccountError>("an overdraft limit cannot be negative"));
    account.change_overdraft(Amount{80'00});
    EXPECT_EQ(account.available(), Amount{0});
}

TEST(LedgerEntryTest, KnowsItsSign) {
    LedgerEntry entry{Uuid::random(), Uuid::random(), Amount{5'00}, "EUR", EntryKind::interest, Moment{}, "i"};
    EXPECT_EQ(entry.signed_amount(), Amount{5'00});
    entry.kind = EntryKind::fee;
    EXPECT_EQ(entry.signed_amount(), Amount{-5'00});
}

}  // namespace
}  // namespace bank::domain
