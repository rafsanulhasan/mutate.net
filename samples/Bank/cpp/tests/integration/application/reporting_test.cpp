#include <gmock/gmock.h>

#include "fixture.hpp"

namespace bank::testing {
namespace {

using application::reporting::CustomerExposure;
using domain::Amount;
using ::testing::Contains;
using ::testing::Field;

TEST(ReportingTest, ShowsExposurePerProductAndRisk) {
    Fixture fixture = Fixture::end_to_end();
    const domain::Customer customer = fixture.customer_with_every_product();

    const auto exposure = fixture.bank.reporting.exposure();
    EXPECT_EQ(exposure.size(), 12);
    for (const auto& line : exposure) {
        EXPECT_GT(line.amount, Amount{0}) << line.product;
        EXPECT_GT(line.contracts, 0) << line.product;
    }

    EXPECT_GT(fixture.bank.reporting.exposure_by_risk().at(domain::RiskRating::low), Amount{0});

    const auto top = fixture.bank.reporting.top_customers(3);
    ASSERT_EQ(top.size(), 3);
    EXPECT_GE(top[0].amount, top[1].amount);
    EXPECT_THAT(fixture.bank.reporting.top_customers(1000), Contains(Field(&CustomerExposure::customer_id, customer.id)));
}

}  // namespace
}  // namespace bank::testing
