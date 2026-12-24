#include "application/month_end.h"

#include <string.h>

#include "bank_fixture.h"
#include "check.h"

TEST(month_end_processes_every_product)
{
    Bank *bank = end_to_end_bank();
    customer_with_every_product(bank);
    MonthEndReport report;
    REQUIRE(month_end_run(&bank->month_end, month_end_last_day(2026, 6), &report) == BANK_OK);
    CHECK_INT(report.count, 12);
    CHECK(month_end_contracts(&report) >= 12);
    CHECK(month_end_total_credited(&report) > 0);
    CHECK(month_end_total_charged(&report) > 0);
    CHECK(month_end_largest(&report) != NULL);
    for (size_t i = 1; i < report.count; i++) {
        CHECK(strcmp(report.products[i - 1].product, report.products[i].product) <= 0);
    }

    month_end_report_free(&report);
    bank_free(bank);
}

TEST(month_end_is_refused_mid_month)
{
    Bank *bank = end_to_end_bank();
    MonthEndReport report;
    CHECK_INT(month_end_run(&bank->month_end, date_new(2026, 6, 15), &report), BANK_NOT_LAST_DAY);
    bank_free(bank);
}

TEST(month_end_knows_the_last_day_of_a_month)
{
    CHECK_INT(month_end_last_day(2026, 2), date_new(2026, 2, 28));
    CHECK_INT(month_end_last_day(2028, 2), date_new(2028, 2, 29));
    CHECK_INT(month_end_last_day(2026, 12), date_new(2026, 12, 31));
}
