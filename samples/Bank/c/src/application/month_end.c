#include "application/month_end.h"

#include <stdlib.h>
#include <string.h>

#include "support/memory.h"
#include "support/sort.h"

static int compare_participants(const void *left, const void *right)
{
    return strcmp(((const MonthEndParticipant *)left)->product, ((const MonthEndParticipant *)right)->product);
}

static Status process(const MonthEndParticipant *participants, size_t count, Date month_end, MonthEndReport *report)
{
    for (size_t i = 0; i < count; i++) {
        Status status = participants[i].apply(participants[i].service, month_end, &report->products[i]);
        if (status != BANK_OK) {
            return status;
        }

        report->count++;
    }

    return BANK_OK;
}

Status month_end_run(const MonthEndProcessor *processor, Date month_end, MonthEndReport *report)
{
    if (date_parts(month_end + 1).day != 1) {
        return BANK_NOT_LAST_DAY;
    }

    Moment started = clock_now(processor->clock);
    MonthEndParticipant *ordered = allocate(processor->count, sizeof *ordered);
    memcpy(ordered, processor->participants, processor->count * sizeof *ordered);
    stable_sort(ordered, processor->count, sizeof *ordered, compare_participants);

    *report = (MonthEndReport){.month_end = month_end, .products = allocate(processor->count, sizeof *report->products)};
    Status status = process(ordered, processor->count, month_end, report);
    free(ordered);
    if (status != BANK_OK) {
        month_end_report_free(report);
        return status;
    }

    report->milliseconds = clock_now(processor->clock) - started;
    return BANK_OK;
}

void month_end_report_free(MonthEndReport *report)
{
    free(report->products);
    *report = (MonthEndReport){0};
}

Amount month_end_total_credited(const MonthEndReport *report)
{
    Amount total = 0;
    for (size_t i = 0; i < report->count; i++) {
        total += report->products[i].credited;
    }

    return total;
}

Amount month_end_total_charged(const MonthEndReport *report)
{
    Amount total = 0;
    for (size_t i = 0; i < report->count; i++) {
        total += report->products[i].charged;
    }

    return total;
}

int month_end_contracts(const MonthEndReport *report)
{
    int total = 0;
    for (size_t i = 0; i < report->count; i++) {
        total += report->products[i].contracts;
    }

    return total;
}

const MonthEndResult *month_end_largest(const MonthEndReport *report)
{
    const MonthEndResult *largest = NULL;
    for (size_t i = 0; i < report->count; i++) {
        const MonthEndResult *product = &report->products[i];
        if (largest == NULL || amount_absolute(month_end_net(product)) > amount_absolute(month_end_net(largest))) {
            largest = product;
        }
    }

    return largest;
}

Date month_end_last_day(int year, int month)
{
    return date_add_months(date_new(year, month, 1), 1) - 1;
}
