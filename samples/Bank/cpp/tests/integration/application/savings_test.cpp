#include <gmock/gmock.h>

#include "fixture.hpp"

namespace bank::testing {
namespace {

using application::MonthEndResult;
using application::ProductRequest;
using domain::Amount;
using domain::ProductTier;
using domain::Rate;
using domain::Uuid;

ProductRequest request(const Uuid& customer_id, Amount amount = Amount{2'000'00}) {
    return {customer_id, amount, 0, "EUR", ""};
}

TEST(SavingsServiceTest, AQuoteForAnEligibleCustomerSucceeds) {
    Fixture fixture = Fixture::seeded();
    const auto quote = fixture.bank.savings.quote(request(fixture.new_customer().id));
    ASSERT_TRUE(quote);
    EXPECT_EQ(quote->amount, Amount{2'000'00});
    EXPECT_EQ(quote->tier, ProductTier::bronze);
    EXPECT_FALSE(quote->manual_review);
    EXPECT_EQ(quote->rate, Rate{15'000});
    EXPECT_EQ(quote->monthly_amount, Amount{2'50});
}

TEST(SavingsServiceTest, AQuoteForAnUnknownCustomerFails) {
    const Fixture fixture = Fixture::seeded();
    EXPECT_TRUE(fixture.bank.savings.quote(request(Uuid::random())).has_error("customer.notFound"));
}

TEST(SavingsServiceTest, AQuoteForACustomerOutsideTheMarketsIsRefused) {
    Fixture fixture = Fixture::seeded();
    const domain::Customer customer = fixture.new_customer({.country = "PT"});
    EXPECT_TRUE(fixture.bank.savings.quote(request(customer.id)).has_error("customer.notEligible"));
}

TEST(SavingsServiceTest, AnInvalidRequestIsRefusedBeforeTheCustomerIsLookedUp) {
    const Fixture fixture = Fixture::seeded();
    const auto quote = fixture.bank.savings.quote(request(Uuid::random(), Amount{0}));
    EXPECT_TRUE(quote.has_error("amount.positive"));
    EXPECT_FALSE(quote.has_error("customer.notFound"));
}

TEST(SavingsServiceTest, OpeningBooksTheContractAndNotifies) {
    Fixture fixture = Fixture::seeded();
    const domain::Customer customer = fixture.new_customer();
    const auto contract = fixture.bank.savings.open(request(customer.id));
    ASSERT_TRUE(contract);
    EXPECT_EQ(contract->product, "SAV7");
    EXPECT_EQ(contract->starts_on, domain::make_date(2026, 6, 15));

    const auto account = fixture.bank.account_repository.get(contract->account_id);
    ASSERT_NE(account, nullptr);
    EXPECT_EQ(account->balance(), Amount{2'000'00});
    EXPECT_TRUE(fixture.was_notified(customer.id, "SAV7.opened"));
    EXPECT_EQ(fixture.bank.contracts.at("SAV7").by_customer(customer.id).size(), 1);
}

TEST(SavingsServiceTest, MonthEndBooksInterestAndFeesForOpenContracts) {
    Fixture fixture = Fixture::slow();
    ASSERT_TRUE(fixture.bank.savings.open(request(fixture.new_customer().id)));
    const MonthEndResult result = fixture.bank.savings.apply_month_end(domain::make_date(2026, 6, 30));
    EXPECT_EQ(result.contracts, 1);
    EXPECT_EQ(result.credited, Amount{2'50});
    EXPECT_EQ(result.charged, Amount{0});
}

struct FeeCase {
    Amount withdrawn;
    Amount booked;
};

class SavingsFeeTest : public ::testing::TestWithParam<FeeCase> {};

TEST_P(SavingsFeeTest, TakesNoMoreThanIsAvailable) {
    const auto& [withdrawn, booked] = GetParam();
    Fixture fixture = Fixture::slow();
    const auto contract = fixture.bank.savings.open(request(fixture.new_customer().id));
    ASSERT_TRUE(contract);
    ASSERT_TRUE(fixture.bank.accounts.withdraw(contract->account_id, withdrawn, "cash"));
    const MonthEndResult result = fixture.bank.savings.apply_month_end(domain::make_date(2026, 6, 30));

    EXPECT_EQ(fixture.bank.account_repository.get(contract->account_id)->balance(), Amount{0});
    EXPECT_EQ(fixture.booked_on(contract->account_id), Amount{0});
    EXPECT_EQ(result.charged, booked);
}

INSTANTIATE_TEST_SUITE_P(Service, SavingsFeeTest,
                         ::testing::Values(FeeCase{Amount{1'999'00}, Amount{1'00}}, FeeCase{Amount{2'000'00}, Amount{0}}));

}  // namespace
}  // namespace bank::testing
