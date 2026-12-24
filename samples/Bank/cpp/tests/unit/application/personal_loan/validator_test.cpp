#include "bank/application/personal_loan/validator.hpp"

#include <gmock/gmock.h>

#include <string>
#include <vector>

namespace bank::application::personal_loan {
namespace {

using domain::Amount;
using domain::Uuid;
using ::testing::ElementsAre;
using ::testing::IsEmpty;
using ::testing::TestWithParam;
using ::testing::Values;

std::vector<std::string> codes(const ProductRequest& request) {
    std::vector<std::string> result;
    for (const domain::Error& error : Validator().validate(request)) {
        result.push_back(error.code);
    }

    return result;
}

TEST(PersonalLoanValidatorTest, ACompleteRequestIsValid) {
    const ProductRequest request{Uuid::random(), Amount{2'000'00}, 36, "EUR", ""};
    EXPECT_THAT(codes(request), IsEmpty());
}

struct BrokenRuleCase {
    Amount amount;
    int term;
    std::string currency;
    std::string code;
};

class PersonalLoanBrokenRuleTest : public TestWithParam<BrokenRuleCase> {};

TEST_P(PersonalLoanBrokenRuleTest, IsReportedByCode) {
    const auto& [amount, term, currency, code] = GetParam();
    EXPECT_THAT(codes({Uuid::random(), amount, term, currency, ""}), ElementsAre(code));
}

INSTANTIATE_TEST_SUITE_P(Validator, PersonalLoanBrokenRuleTest,
                         Values(BrokenRuleCase{Amount{0}, 36, "EUR", "amount.positive"},
                                BrokenRuleCase{Amount{75'001'00}, 36, "EUR", "amount.max"},
                                BrokenRuleCase{Amount{100'00}, 97, "EUR", "term.range"},
                                BrokenRuleCase{Amount{100'00}, 36, "XYZ", "currency.unsupported"}));

TEST(PersonalLoanValidatorTest, MissingCustomerAndLongPurposeAreBothReported) {
    const ProductRequest request{Uuid{}, Amount{2'000'00}, 36, "EUR", std::string(201, 'x')};
    EXPECT_THAT(codes(request), ElementsAre("customer.required", "purpose.length"));
}

}  // namespace
}  // namespace bank::application::personal_loan
