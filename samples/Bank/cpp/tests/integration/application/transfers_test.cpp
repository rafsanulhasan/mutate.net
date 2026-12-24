#include <gmock/gmock.h>

#include <memory>
#include <string>

#include "fixture.hpp"

namespace bank::testing {
namespace {

using application::transfers::Request;
using domain::Account;
using domain::Amount;
using domain::Uuid;
using ::testing::Values;
using ::testing::WithParamInterface;

class TransferTest : public ::testing::Test {
protected:
    /// Opens two accounts of one customer, the first one funded.
    void open(const std::string& from_currency, const std::string& to_currency, Amount balance, const CustomerOptions& options = {}) {
        const Uuid customer_id = fixture.new_customer(options).id;
        from = fixture.new_account(customer_id, from_currency, balance);
        to = fixture.new_account(customer_id, to_currency);
    }

    /// A transfer between the two accounts.
    Request request(Amount amount, const std::string& reference, bool instant = false) const {
        return {from->id(), to->id(), amount, reference, instant};
    }

    Fixture fixture = Fixture::seeded();
    application::transfers::Service& transfers = fixture.bank.transfers;
    std::shared_ptr<Account> from;
    std::shared_ptr<Account> to;
};

TEST_F(TransferTest, MovesTheAmount) {
    open("EUR", "EUR", Amount{1'000'00});
    const auto receipt = transfers.transfer(request(Amount{300'00}, "rent"));
    ASSERT_TRUE(receipt);
    EXPECT_EQ(from->balance(), Amount{700'00});
    EXPECT_EQ(to->balance(), Amount{300'00});
    EXPECT_EQ(receipt->fee, Amount{0});
    EXPECT_EQ(receipt->rate, domain::Rate{domain::rate_scale});
}

TEST_F(TransferTest, CostsAFeeWhenInstant) {
    open("EUR", "EUR", Amount{1'000'00});
    const auto receipt = transfers.transfer(request(Amount{100'00}, "now", true));
    ASSERT_TRUE(receipt);
    EXPECT_EQ(receipt->fee, Amount{50});
    EXPECT_EQ(from->balance(), Amount{899'50});
}

struct CurrencyCase {
    std::string from;
    std::string to;
    Amount amount;
    Amount credited;
    Amount fee;
};

class CrossCurrencyTest : public TransferTest, public WithParamInterface<CurrencyCase> {};

TEST_P(CrossCurrencyTest, ConvertsAndCharges) {
    const CurrencyCase& c = GetParam();
    open(c.from, c.to, Amount{5'000'00});
    const auto receipt = transfers.transfer(request(c.amount, "fx"));
    ASSERT_TRUE(receipt);
    EXPECT_EQ(to->balance(), c.credited);
    EXPECT_EQ(receipt->fee, c.fee);
}

INSTANTIATE_TEST_SUITE_P(Transfers, CrossCurrencyTest,
                         Values(CurrencyCase{"EUR", "USD", Amount{1'000'00}, Amount{1'086'96}, Amount{2'50}},
                                CurrencyCase{"GBP", "EUR", Amount{200'00}, Amount{234'00}, Amount{2'00}},
                                CurrencyCase{"EUR", "JPY", Amount{100'00}, Amount{16'393'00}, Amount{2'00}}));

class NoReferenceTest : public TransferTest, public WithParamInterface<std::string> {};

TEST_P(NoReferenceTest, IsRefused) {
    open("EUR", "EUR", Amount{0});
    EXPECT_TRUE(transfers.transfer(request(Amount{1'00}, GetParam())).has_error("reference.invalid"));
}

INSTANTIATE_TEST_SUITE_P(Transfers, NoReferenceTest, Values("", "   "));

TEST_F(TransferTest, RefusesTheSameAccountUnknownAccountsAndInsufficientFunds) {
    open("EUR", "EUR", Amount{50'00});
    EXPECT_TRUE(transfers.transfer({from->id(), from->id(), Amount{1'00}, "x"}).has_error("transfer.sameAccount"));
    EXPECT_TRUE(transfers.transfer({from->id(), Uuid::random(), Amount{1'00}, "x"}).has_error("account.notFound"));
    EXPECT_TRUE(transfers.transfer(request(Amount{50'01}, "x")).has_error("funds.insufficient"));
    EXPECT_TRUE(transfers.transfer(request(Amount{0}, "x")).has_error("amount.positive"));
}

TEST_F(TransferTest, RefusesAnAmountThatConvertsToNothing) {
    open("JPY", "EUR", Amount{100'00});
    EXPECT_TRUE(transfers.transfer(request(Amount{50}, "fx")).has_error("amount.tooSmall"));
    EXPECT_EQ(from->balance(), Amount{100'00});
}

TEST_F(TransferTest, LargeOnesOfHighRiskCustomersNeedReview) {
    open("EUR", "EUR", Amount{20'000'00}, {.country = "PT", .monthly_income = Amount{0}});
    EXPECT_TRUE(transfers.transfer(request(Amount{15'000'00}, "big")).has_error("transfer.review"));
    EXPECT_TRUE(transfers.transfer(request(Amount{14'999'00}, "big")));
}

TEST_F(TransferTest, ABatchRunsInstantTransfersFirstAndSmallestFirst) {
    open("EUR", "EUR", Amount{100'00});
    const auto outcomes = transfers.batch({
        request(Amount{60'00}, "a"),
        request(Amount{30'00}, "b", true),
        request(Amount{50'00}, "c"),
    });
    ASSERT_EQ(outcomes.size(), 3);
    EXPECT_TRUE(outcomes[0]);
    EXPECT_TRUE(outcomes[1]);
    EXPECT_FALSE(outcomes[2]);
    EXPECT_EQ(from->balance(), Amount{19'50});
}

}  // namespace
}  // namespace bank::testing
