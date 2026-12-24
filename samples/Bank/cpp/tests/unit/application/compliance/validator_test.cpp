#include "bank/application/compliance/validator.hpp"

#include <gmock/gmock.h>

#include <string>
#include <vector>

namespace bank::application::compliance {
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

TEST(ComplianceValidatorTest, ACompleteRequestIsValid) {
    const ProductRequest request{Uuid::random(), Amount{500'00}, 0, "EUR", ""};
    EXPECT_THAT(codes(request), IsEmpty());
}

struct BrokenRuleCase {
    Amount amount;
    int term;
    std::string currency;
    std::string code;
};

class ComplianceBrokenRuleTest : public TestWithParam<BrokenRuleCase> {};

TEST_P(ComplianceBrokenRuleTest, IsReportedByCode) {
    const auto& [amount, term, currency, code] = GetParam();
    EXPECT_THAT(codes({Uuid::random(), amount, term, currency, ""}), ElementsAre(code));
}

INSTANTIATE_TEST_SUITE_P(Validator, ComplianceBrokenRuleTest,
                         Values(BrokenRuleCase{Amount{0}, 0, "EUR", "amount.positive"},
                                BrokenRuleCase{Amount{10'000'001'00}, 0, "EUR", "amount.max"},
                                BrokenRuleCase{Amount{100'00}, 1, "EUR", "term.range"},
                                BrokenRuleCase{Amount{100'00}, 0, "XYZ", "currency.unsupported"}));

TEST(ComplianceValidatorTest, MissingCustomerAndLongPurposeAreBothReported) {
    const ProductRequest request{Uuid{}, Amount{500'00}, 0, "EUR", std::string(201, 'x')};
    EXPECT_THAT(codes(request), ElementsAre("customer.required", "purpose.length"));
}

}  // namespace
}  // namespace bank::application::compliance
