#include "bank/application/foreign_exchange/mapper.hpp"

#include <gmock/gmock.h>

#include <chrono>
#include <string>
#include <vector>

#include "bank/application/foreign_exchange/product.hpp"

namespace bank::application::foreign_exchange {
namespace {

using domain::Amount;
using domain::Date;
using domain::Uuid;
using ::testing::TestWithParam;
using ::testing::Values;

const Date today = domain::make_date(2026, 6, 15);

ProductContract contract(int term, Date start, Amount amount = Amount{1'234'50}) {
    return {
        .id = Uuid{{0x01, 0x23, 0x45, 0x67, 0x89, 0xab, 0xcd, 0xef, 0x01, 0x23, 0x45, 0x67, 0x89, 0xab, 0xcd, 0xef}},
        .customer_id = Uuid::random(),
        .account_id = Uuid::random(),
        .product = std::string(product_code),
        .amount = amount,
        .term_months = term,
        .rate = domain::Rate{42'500},
        .tier = domain::ProductTier::silver,
        .starts_on = start,
    };
}

struct TermCase {
    int term;
    std::string expected;
};

class ForeignExchangeTermTest : public TestWithParam<TermCase> {};

TEST_P(ForeignExchangeTermTest, IsWrittenOut) {
    const auto& [term, expected] = GetParam();
    EXPECT_EQ(to_view(contract(term, today), today).term, expected);
}

INSTANTIATE_TEST_SUITE_P(Mapper, ForeignExchangeTermTest, Values(TermCase{0, "open-ended"}, TermCase{30, "2 years 6 months"}));

TEST(ForeignExchangeMapperTest, AViewShowsReferenceAmountAndStatus) {
    const View view = to_view(contract(12, domain::add_months(today, -13)), today);
    EXPECT_EQ(view.reference, "FOR15-01234567");
    EXPECT_EQ(view.amount, "1,234.50");
    EXPECT_EQ(view.tier, "silver");
    EXPECT_EQ(view.status, "ended");
    EXPECT_EQ(to_view(contract(12, today + std::chrono::days{1}), today).status, "pending");

    const std::vector<View> views = to_views({contract(0, today), contract(0, today, Amount{2'000'00})}, today);
    ASSERT_EQ(views.size(), 2);
    EXPECT_EQ(views[0].amount, "2,000.00");
    EXPECT_EQ(views[1].amount, "1,234.50");
}

}  // namespace
}  // namespace bank::application::foreign_exchange
