#include "bank/domain/customer.hpp"

#include <gtest/gtest.h>

#include <cstdint>
#include <string>

#include "bank/domain/iban.hpp"
#include "bank/domain/result.hpp"

namespace bank::domain {
namespace {

using ::testing::TestWithParam;
using ::testing::Values;

struct AgeCase {
    Date born;
    int age;
};

class AgeTest : public TestWithParam<AgeCase> {};

TEST_P(AgeTest, CountsFullYears) {
    const auto& [born, age] = GetParam();
    const Date today = make_date(2026, 6, 15);
    const Customer customer{.id = Uuid::random(), .name = "A", .date_of_birth = born, .country = "NL"};
    EXPECT_EQ(customer.age_on(today), age);
    EXPECT_EQ(customer.is_adult_on(today), age >= 18);
}

INSTANTIATE_TEST_SUITE_P(Customer, AgeTest,
                         Values(AgeCase{make_date(2000, 6, 15), 26}, AgeCase{make_date(2000, 6, 16), 25},
                                AgeCase{make_date(2008, 6, 15), 18}, AgeCase{make_date(2008, 6, 16), 17}));

TEST(CustomerTest, BusinessesAreLabelled) {
    const Customer customer{.name = "Acme", .date_of_birth = make_date(2000, 1, 1), .country = "NL", .segment = Segment::business};
    EXPECT_EQ(customer.display_name(), "Acme (business)");
}

struct IbanCase {
    std::string country;
    std::string bank;
    std::int64_t number;
};

class IbanTest : public TestWithParam<IbanCase> {};

TEST_P(IbanTest, IsValidUntilADigitIsWrong) {
    const auto& [country, bank, number] = GetParam();
    std::string iban = make_iban(country, bank, number);
    EXPECT_TRUE(iban.starts_with(country)) << iban;
    EXPECT_TRUE(is_valid_iban(iban)) << iban;

    iban.back() = iban.ends_with('0') ? '1' : '0';
    EXPECT_FALSE(is_valid_iban(iban)) << iban;
}

INSTANTIATE_TEST_SUITE_P(Iban, IbanTest, Values(IbanCase{"NL", "ABNA", 417164300}, IbanCase{"DE", "DEUT", 123456789}));

class InvalidIbanTest : public TestWithParam<std::string> {};

TEST_P(InvalidIbanTest, IsRefused) {
    EXPECT_FALSE(is_valid_iban(GetParam()));
}

INSTANTIATE_TEST_SUITE_P(Iban, InvalidIbanTest, Values("", "NL12", "NL91 ABNA 0417 1643 0!"));

TEST(ResultTest, CarriesErrors) {
    const auto twice = [](int value) { return value * 2; };
    const Result<int> failed = Result<int>(Error::not_found("thing")).map(twice);
    EXPECT_FALSE(failed);
    EXPECT_TRUE(failed.has_error("thing.notFound"));

    const Result<int> passed = Result<int>(21).map(twice);
    EXPECT_FALSE(passed.has_error("thing.notFound"));
    EXPECT_EQ(*passed, 42);
}

}  // namespace
}  // namespace bank::domain
