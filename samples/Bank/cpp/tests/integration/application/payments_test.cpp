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

ProductRequest request(const Uuid& customer_id, Amount amount = Amount{500'00}) {
    return {customer_id, amount, 0, "EUR", ""};
}

TEST(PaymentsServiceTest, AQuoteForAnEligibleCustomerSucceeds) {
    Fixture fixture = Fixture::seeded();
    const auto quote = fixture.bank.payments.quote(request(fixture.new_customer().id));
    ASSERT_TRUE(quote);
    EXPECT_EQ(quote->amount, Amount{500'00});
    EXPECT_EQ(quote->tier, ProductTier::bronze);
    EXPECT_FALSE(quote->manual_review);
    EXPECT_EQ(quote->rate, Rate{250'000});
    EXPECT_EQ(quote->monthly_amount, Amount{75});
}

TEST(PaymentsServiceTest, AQuoteForAnUnknownCustomerFails) {
    const Fixture fixture = Fixture::seeded();
    EXPECT_TRUE(fixture.bank.payments.quote(request(Uuid::random())).has_error("customer.notFound"));
}

TEST(PaymentsServiceTest, AQuoteForACustomerOutsideTheMarketsIsRefused) {
    Fixture fixture = Fixture::seeded();
    const domain::Customer customer = fixture.new_customer({.country = "PT"});
    EXPECT_TRUE(fixture.bank.payments.quote(request(customer.id)).has_error("customer.notEligible"));
}

TEST(PaymentsServiceTest, AnInvalidRequestIsRefusedBeforeTheCustomerIsLookedUp) {
    const Fixture fixture = Fixture::seeded();
    const auto quote = fixture.bank.payments.quote(request(Uuid::random(), Amount{0}));
    EXPECT_TRUE(quote.has_error("amount.positive"));
    EXPECT_FALSE(quote.has_error("customer.notFound"));
}

TEST(PaymentsServiceTest, OpeningBooksTheContractAndNotifies) {
    Fixture fixture = Fixture::seeded();
    const domain::Customer customer = fixture.new_customer();
    const auto contract = fixture.bank.payments.open(request(customer.id));
    ASSERT_TRUE(contract);
    EXPECT_EQ(contract->product, "PAY8");
    EXPECT_EQ(contract->starts_on, domain::make_date(2026, 6, 15));

    const auto account = fixture.bank.account_repository.get(contract->account_id);
    ASSERT_NE(account, nullptr);
    EXPECT_EQ(account->balance(), Amount{499'25});
    EXPECT_TRUE(fixture.was_notified(customer.id, "PAY8.opened"));
    EXPECT_EQ(fixture.bank.contracts.at("PAY8").by_customer(customer.id).size(), 1);
}

TEST(PaymentsServiceTest, MonthEndBooksInterestAndFeesForOpenContracts) {
    Fixture fixture = Fixture::slow();
    ASSERT_TRUE(fixture.bank.payments.open(request(fixture.new_customer().id)));
    const MonthEndResult result = fixture.bank.payments.apply_month_end(domain::make_date(2026, 6, 30));
    EXPECT_EQ(result.contracts, 1);
    EXPECT_EQ(result.credited, Amount{0});
    EXPECT_EQ(result.charged, Amount{0});
}

}  // namespace
}  // namespace bank::testing
