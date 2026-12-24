#ifndef APPLICATION_MONTH_END_H
#define APPLICATION_MONTH_END_H

#include "application/product.h"

// Runs month-end processing over every product, one after the other. It does not own the array.
typedef struct {
    const MonthEndParticipant *participants;
    size_t count;
    const Clock *clock;
} MonthEndProcessor;

// The outcome of month-end processing, by product. Free it with month_end_report_free.
typedef struct {
    Date month_end;
    MonthEndResult *products;
    size_t count;
    int64_t milliseconds;
} MonthEndReport;

// Processes every product, in the order of the product codes.
Status month_end_run(const MonthEndProcessor *processor, Date month_end, MonthEndReport *report);

void month_end_report_free(MonthEndReport *report);

// Adds up what was credited.
Amount month_end_total_credited(const MonthEndReport *report);

// Adds up what was charged.
Amount month_end_total_charged(const MonthEndReport *report);

// Counts the contracts processed.
int month_end_contracts(const MonthEndReport *report);

// The product with the largest net amount, whatever its sign; NULL without products.
const MonthEndResult *month_end_largest(const MonthEndReport *report);

// The last day of a month.
Date month_end_last_day(int year, int month);

#endif
