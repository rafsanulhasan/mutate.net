#include "bank/application/mortgage/validator.hpp"

#include <gmock/gmock.h>

#include <string>
#include <vector>

namespace bank::application::mortgage {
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

TEST(MortgageValidatorTest, ACompleteRequestIsValid) {
    const ProductRequest request{Uuid::random(), Amount{2'000'00}, 60, "EUR", ""};
    EXPECT_THAT(codes(request), IsEmpty());
}

struct BrokenRuleCase {
    Amount amount;
    int term;
    std::string currency;
    std::string code;
};

class MortgageBrokenRuleTest : public TestWithParam<BrokenRuleCase> {};

TEST_P(MortgageBrokenRuleTest, IsReportedByCode) {
    const auto& [amount, term, currency, code] = GetParam();
    EXPECT_THAT(codes({Uuid::random(), amount, term, currency, ""}), ElementsAre(code));
}

INSTANTIATE_TEST_SUITE_P(Validator, MortgageBrokenRuleTest,
                         Values(BrokenRuleCase{Amount{0}, 60, "EUR", "amount.positive"},
                                BrokenRuleCase{Amount{1'500'001'00}, 60, "EUR", "amount.max"},
                                BrokenRuleCase{Amount{100'00}, 361, "EUR", "term.range"},
                                BrokenRuleCase{Amount{100'00}, 60, "XYZ", "currency.unsupported"}));

TEST(MortgageValidatorTest, MissingCustomerAndLongPurposeAreBothReported) {
    const ProductRequest request{Uuid{}, Amount{2'000'00}, 60, "EUR", std::string(201, 'x')};
    EXPECT_THAT(codes(request), ElementsAre("customer.required", "purpose.length"));
}

}  // namespace
}  // namespace bank::application::mortgage
