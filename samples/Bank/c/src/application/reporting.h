#ifndef APPLICATION_REPORTING_H
#define APPLICATION_REPORTING_H

#include "application/ports.h"

// Works out portfolio figures across products, for management reports. It owns none of its stores, nor the array.
typedef struct {
    ContractRepository *const *stores;
    size_t store_count;
    CustomerRepository *customers;
    const Clock *clock;
} ReportingService;

// The active contracts of one product.
typedef struct {
    const char *product;
    int contracts;
    Amount amount;
    Rate average_rate;
} ExposureLine;

typedef struct {
    ExposureLine *items;
    size_t count;
} ExposureList;

// What the customers of each risk rating hold in contracts.
typedef struct {
    Amount amount[RISK_COUNT];
} RiskExposure;

// What one customer holds in contracts.
typedef struct {
    Id customer_id;
    Amount amount;
} CustomerExposure;

typedef struct {
    CustomerExposure *items;
    size_t count;
} CustomerExposureList;

// Adds up the active contracts by product, with their average rate to 4 decimals. The caller frees the items.
ExposureList reporting_exposure(const ReportingService *service);

// Adds up the contracts by the rating of their customer; an unknown customer counts as high risk.
RiskExposure reporting_exposure_by_risk(const ReportingService *service);

// Lists the customers with the largest contracts, the largest first. The caller frees the items.
Status reporting_top_customers(const ReportingService *service, int count, CustomerExposureList *top);

#endif
