#include <gmock/gmock.h>

#include <string>

#include "fixture.hpp"

namespace bank::testing {
namespace {

using application::customers::initial_risk;
using application::customers::RegisterCustomer;
using domain::Amount;
using domain::Customer;
using domain::RiskRating;
using domain::Segment;
using ::testing::TestWithParam;
using ::testing::Values;

RegisterCustomer registration(const std::string& name, const std::string& country, int birth_year) {
    return {name, domain::make_date(birth_year, 1, 1), country, Segment::retail, Amount{1'000'00}};
}

struct RiskCase {
    std::string country;
    Segment segment;
    Amount income;
    RiskRating expected;
};

class InitialRiskTest : public TestWithParam<RiskCase> {};

TEST_P(InitialRiskTest, AddsUpPoints) {
    const auto& [country, segment, income, expected] = GetParam();
    EXPECT_EQ(initial_risk({"A", domain::make_date(1980, 1, 1), country, segment, income}), expected);
}

INSTANTIATE_TEST_SUITE_P(Customers, InitialRiskTest,
                         Values(RiskCase{"NL", Segment::retail, Amount{4'000'00}, RiskRating::low},
                                RiskCase{"NL", Segment::business, Amount{4'000'00}, RiskRating::medium},
                                RiskCase{"PT", Segment::retail, Amount{4'000'00}, RiskRating::medium},
                                RiskCase{"PT", Segment::business, Amount{0}, RiskRating::high},
                                RiskCase{"DE", Segment::retail, Amount{60'000'00}, RiskRating::medium},
                                RiskCase{"LU", Segment::premier, Amount{0}, RiskRating::medium}));

struct InvalidCase {
    std::string name;
    std::string country;
    std::string code;
};

class InvalidRegistrationTest : public TestWithParam<InvalidCase> {};

TEST_P(InvalidRegistrationTest, IsRefused) {
    const auto& [name, country, code] = GetParam();
    Fixture fixture = Fixture::seeded();
    EXPECT_TRUE(fixture.bank.customers.register_customer(registration(name, country, 1990)).has_error(code));
}

INSTANTIATE_TEST_SUITE_P(Customers, InvalidRegistrationTest,
                         Values(InvalidCase{"", "NL", "name.required"}, InvalidCase{"Ann", "nl", "country.format"},
                                InvalidCase{"Ann", "XX", "country.sanctioned"}));

TEST(CustomerServiceTest, ABirthDateInTheFutureIsRefused) {
    Fixture fixture = Fixture::seeded();
    EXPECT_TRUE(fixture.bank.customers.register_customer(registration("Ann", "NL", 2027)).has_error("dob.future"));
}

TEST(CustomerServiceTest, RegistrationTrimsTheNameAndStoresTheCustomer) {
    Fixture fixture = Fixture::seeded();
    const auto customer = fixture.bank.customers.register_customer(registration("  Ann Smit ", "NL", 1990));
    ASSERT_TRUE(customer);
    EXPECT_EQ(customer->name, "Ann Smit");
    EXPECT_TRUE(fixture.bank.customer_repository.get(customer->id).has_value());
}

TEST(CustomerServiceTest, RiskReviewRaisesTheRatingOfDeeplyOverdrawnCustomers) {
    Fixture fixture = Fixture::seeded();
    const Customer customer = fixture.new_customer({.monthly_income = Amount{100'00}});
    const auto account = fixture.new_account(customer.id, "EUR", Amount{0}, Amount{1'000'00});
    ASSERT_TRUE(fixture.bank.accounts.withdraw(account->id(), Amount{400'00}, "x"));
    EXPECT_EQ(fixture.bank.customers.review_risk(customer.id)->risk, RiskRating::medium);
}

TEST(CustomerServiceTest, RiskReviewLowersMediumCustomersInGoodStanding) {
    Fixture fixture = Fixture::seeded();
    const Customer customer = fixture.new_customer({.segment = Segment::business});
    EXPECT_EQ(customer.risk, RiskRating::medium);
    ASSERT_TRUE(fixture.bank.accounts.open(customer.id, "CUR", "EUR"));
    ASSERT_TRUE(fixture.bank.accounts.open(customer.id, "SAV", "EUR"));
    EXPECT_EQ(fixture.bank.customers.review_risk(customer.id)->risk, RiskRating::low);
    EXPECT_TRUE(fixture.bank.customers.review_risk(domain::Uuid::random()).has_error("customer.notFound"));
}

}  // namespace
}  // namespace bank::testing
