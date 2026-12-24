#include "bank/application/term_deposit/validator.hpp"

#include <gmock/gmock.h>

#include <string>
#include <vector>

namespace bank::application::term_deposit {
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

TEST(TermDepositValidatorTest, ACompleteRequestIsValid) {
    const ProductRequest request{Uuid::random(), Amount{2'000'00}, 12, "EUR", ""};
    EXPECT_THAT(codes(request), IsEmpty());
}

struct BrokenRuleCase {
    Amount amount;
    int term;
    std::string currency;
    std::string code;
};

class TermDepositBrokenRuleTest : public TestWithParam<BrokenRuleCase> {};

TEST_P(TermDepositBrokenRuleTest, IsReportedByCode) {
    const auto& [amount, term, currency, code] = GetParam();
    EXPECT_THAT(codes({Uuid::random(), amount, term, currency, ""}), ElementsAre(code));
}

INSTANTIATE_TEST_SUITE_P(Validator, TermDepositBrokenRuleTest,
                         Values(BrokenRuleCase{Amount{0}, 12, "EUR", "amount.positive"},
                                BrokenRuleCase{Amount{2'000'001'00}, 12, "EUR", "amount.max"},
                                BrokenRuleCase{Amount{100'00}, 121, "EUR", "term.range"},
                                BrokenRuleCase{Amount{100'00}, 12, "XYZ", "currency.unsupported"}));

TEST(TermDepositValidatorTest, MissingCustomerAndLongPurposeAreBothReported) {
    const ProductRequest request{Uuid{}, Amount{2'000'00}, 12, "EUR", std::string(201, 'x')};
    EXPECT_THAT(codes(request), ElementsAre("customer.required", "purpose.length"));
}

}  // namespace
}  // namespace bank::application::term_deposit
