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
    return {customer_id, amount, 60, "EUR", ""};
}

TEST(MortgageServiceTest, AQuoteForAnEligibleCustomerSucceeds) {
    Fixture fixture = Fixture::seeded();
    const auto quote = fixture.bank.mortgage.quote(request(fixture.new_customer().id));
    ASSERT_TRUE(quote);
    EXPECT_EQ(quote->amount, Amount{2'000'00});
    EXPECT_EQ(quote->tier, ProductTier::bronze);
    EXPECT_FALSE(quote->manual_review);
    EXPECT_EQ(quote->rate, Rate{39'000});
    EXPECT_GE(quote->monthly_amount, Amount{36'72});
    EXPECT_LE(quote->monthly_amount, Amount{36'76});
}

TEST(MortgageServiceTest, AQuoteForAnUnknownCustomerFails) {
    const Fixture fixture = Fixture::seeded();
    EXPECT_TRUE(fixture.bank.mortgage.quote(request(Uuid::random())).has_error("customer.notFound"));
}

TEST(MortgageServiceTest, AQuoteForACustomerOutsideTheMarketsIsRefused) {
    Fixture fixture = Fixture::seeded();
    const domain::Customer customer = fixture.new_customer({.country = "PT"});
    EXPECT_TRUE(fixture.bank.mortgage.quote(request(customer.id)).has_error("customer.notEligible"));
}

TEST(MortgageServiceTest, AnInvalidRequestIsRefusedBeforeTheCustomerIsLookedUp) {
    const Fixture fixture = Fixture::seeded();
    const auto quote = fixture.bank.mortgage.quote(request(Uuid::random(), Amount{0}));
    EXPECT_TRUE(quote.has_error("amount.positive"));
    EXPECT_FALSE(quote.has_error("customer.notFound"));
}

TEST(MortgageServiceTest, OpeningBooksTheContractAndNotifies) {
    Fixture fixture = Fixture::seeded();
    const domain::Customer customer = fixture.new_customer();
    const auto contract = fixture.bank.mortgage.open(request(customer.id));
    ASSERT_TRUE(contract);
    EXPECT_EQ(contract->product, "MOR8");
    EXPECT_EQ(contract->starts_on, domain::make_date(2026, 6, 15));

    const auto account = fixture.bank.account_repository.get(contract->account_id);
    ASSERT_NE(account, nullptr);
    EXPECT_EQ(account->balance(), Amount{-2'000'00});
    EXPECT_TRUE(fixture.was_notified(customer.id, "MOR8.opened"));
    EXPECT_EQ(fixture.bank.contracts.at("MOR8").by_customer(customer.id).size(), 1);
}

TEST(MortgageServiceTest, MonthEndBooksInterestAndFeesForOpenContracts) {
    Fixture fixture = Fixture::slow();
    ASSERT_TRUE(fixture.bank.mortgage.open(request(fixture.new_customer().id)));
    const MonthEndResult result = fixture.bank.mortgage.apply_month_end(domain::make_date(2026, 6, 30));
    EXPECT_EQ(result.contracts, 1);
    EXPECT_GE(result.credited, Amount{36'72});
    EXPECT_LE(result.credited, Amount{36'76});
    EXPECT_GT(result.charged, Amount{0});
}

}  // namespace
}  // namespace bank::testing
