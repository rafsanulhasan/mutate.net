#include "application/reporting.h"

#include <stdlib.h>
#include <string.h>

#include "application/product.h"
#include "support/memory.h"
#include "support/sort.h"

static int compare_lines(const void *left, const void *right)
{
    return strcmp(((const ExposureLine *)left)->product, ((const ExposureLine *)right)->product);
}

static ExposureLine expose(const ContractRepository *store, Date today)
{
    ExposureLine line = {.product = contract_repository_product(store)};
    ContractList contracts = contract_repository_all(store);
    int64_t weighted = 0;
    for (size_t i = 0; i < contracts.count; i++) {
        const ProductContract *contract = &contracts.items[i];
        if (contract_is_active_on(contract, today)) {
            line.contracts++;
            line.amount += contract->amount;
            weighted += contract->rate * contract->amount;
        }
    }

    free(contracts.items);
    if (line.amount != 0) {
        line.average_rate = div_round(weighted, line.amount * 100) * 100;
    }

    return line;
}

ExposureList reporting_exposure(const ReportingService *service)
{
    Date today = clock_today(service->clock);
    ExposureList lines = {.items = allocate(service->store_count, sizeof *lines.items)};
    for (size_t i = 0; i < service->store_count; i++) {
        ExposureLine line = expose(service->stores[i], today);
        if (line.contracts == 0) {
            continue;
        }

        lines.items[lines.count++] = line;
    }

    stable_sort(lines.items, lines.count, sizeof *lines.items, compare_lines);
    return lines;
}

static RiskRating risk_of(const CustomerList *customers, Id customer_id)
{
    for (size_t i = 0; i < customers->count; i++) {
        if (id_equals(customers->items[i].id, customer_id)) {
            return customers->items[i].risk;
        }
    }

    return RISK_HIGH;
}

RiskExposure reporting_exposure_by_risk(const ReportingService *service)
{
    CustomerList customers = customer_repository_all(service->customers);
    RiskExposure totals = {0};
    for (size_t i = 0; i < service->store_count; i++) {
        ContractList contracts = contract_repository_all(service->stores[i]);
        for (size_t j = 0; j < contracts.count; j++) {
            totals.amount[risk_of(&customers, contracts.items[j].customer_id)] += contracts.items[j].amount;
        }

        free(contracts.items);
    }

    free(customers.items);
    return totals;
}

static int compare_exposures(const void *left, const void *right)
{
    const CustomerExposure *a = left;
    const CustomerExposure *b = right;
    int amounts = compare_numbers(b->amount, a->amount);
    return amounts != 0 ? amounts : id_compare(a->customer_id, b->customer_id);
}

// The amount of a customer in the list, which gets a line for a new customer.
static Amount *amount_of(CustomerExposureList *list, size_t *capacity, Id customer_id)
{
    for (size_t i = 0; i < list->count; i++) {
        if (id_equals(list->items[i].customer_id, customer_id)) {
            return &list->items[i].amount;
        }
    }

    list->items = grow(list->items, list->count, capacity, sizeof *list->items);
    list->items[list->count] = (CustomerExposure){customer_id, 0};
    return &list->items[list->count++].amount;
}

Status reporting_top_customers(const ReportingService *service, int count, CustomerExposureList *top)
{
    if (count <= 0) {
        return BANK_COUNT_NOT_POSITIVE;
    }

    *top = (CustomerExposureList){0};
    size_t capacity = 0;
    for (size_t i = 0; i < service->store_count; i++) {
        ContractList contracts = contract_repository_all(service->stores[i]);
        for (size_t j = 0; j < contracts.count; j++) {
            *amount_of(top, &capacity, contracts.items[j].customer_id) += contracts.items[j].amount;
        }

        free(contracts.items);
    }

    stable_sort(top->items, top->count, sizeof *top->items, compare_exposures);
    top->count = (size_t)smallest_of(count, (int64_t)top->count);
    return BANK_OK;
}
