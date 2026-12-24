#include "application/reporting.h"

#include <stdlib.h>

#include "bank_fixture.h"
#include "check.h"

TEST(reporting_shows_exposure_per_product_and_risk)
{
    Bank *bank = end_to_end_bank();
    Customer customer = customer_with_every_product(bank);

    ExposureList exposure = reporting_exposure(&bank->reporting_service);
    CHECK_INT(exposure.count, 12);
    for (size_t i = 0; i < exposure.count; i++) {
        CHECK(exposure.items[i].amount > 0);
        CHECK(exposure.items[i].contracts > 0);
    }

    free(exposure.items);
    CHECK(reporting_exposure_by_risk(&bank->reporting_service).amount[RISK_LOW] > 0);

    CustomerExposureList top;
    REQUIRE(reporting_top_customers(&bank->reporting_service, 3, &top) == BANK_OK);
    REQUIRE(top.count == 3);
    CHECK(top.items[0].amount >= top.items[1].amount);
    free(top.items);

    REQUIRE(reporting_top_customers(&bank->reporting_service, 1000, &top) == BANK_OK);
    bool found = false;
    for (size_t i = 0; i < top.count; i++) {
        found = found || id_equals(top.items[i].customer_id, customer.id);
    }

    CHECK(found);
    free(top.items);
    bank_free(bank);
}
