#include "bank/application/credit_card/validator.hpp"

#include <gmock/gmock.h>

#include <string>
#include <vector>

namespace bank::application::credit_card {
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

TEST(CreditCardValidatorTest, ACompleteRequestIsValid) {
    const ProductRequest request{Uuid::random(), Amount{2'000'00}, 36, "EUR", ""};
    EXPECT_THAT(codes(request), IsEmpty());
}

struct BrokenRuleCase {
    Amount amount;
    int term;
    std::string currency;
    std::string code;
};

class CreditCardBrokenRuleTest : public TestWithParam<BrokenRuleCase> {};

TEST_P(CreditCardBrokenRuleTest, IsReportedByCode) {
    const auto& [amount, term, currency, code] = GetParam();
    EXPECT_THAT(codes({Uuid::random(), amount, term, currency, ""}), ElementsAre(code));
}

INSTANTIATE_TEST_SUITE_P(Validator, CreditCardBrokenRuleTest,
                         Values(BrokenRuleCase{Amount{0}, 36, "EUR", "amount.positive"},
                                BrokenRuleCase{Amount{25'001'00}, 36, "EUR", "amount.max"},
                                BrokenRuleCase{Amount{100'00}, 37, "EUR", "term.range"},
                                BrokenRuleCase{Amount{100'00}, 36, "XYZ", "currency.unsupported"}));

TEST(CreditCardValidatorTest, MissingCustomerAndLongPurposeAreBothReported) {
    const ProductRequest request{Uuid{}, Amount{2'000'00}, 36, "EUR", std::string(201, 'x')};
    EXPECT_THAT(codes(request), ElementsAre("customer.required", "purpose.length"));
}

}  // namespace
}  // namespace bank::application::credit_card
