#ifndef PRODUCT_DESK_H
#define PRODUCT_DESK_H

#include "bank.h"

// One product through its public functions, so that a journey can be told once and run for all twelve.
typedef struct {
    const char *code;
    size_t service_offset;
    // The term the journeys ask for, in months.
    int term;
    Status (*open)(const ProductService *service, const ProductRequest *request, ProductContract *contract, Errors *errors);
    Amount (*portfolio)(const ProductService *service);
    TierMix (*tier_mix)(const ProductService *service);
    ContractView *(*to_views)(const ProductContract *contracts, size_t count, Date today);
    Status (*apply_month_end)(const ProductService *service, Date month_end, MonthEndResult *result);
} ProductDesk;

extern const ProductDesk product_desks[BANK_PRODUCTS];

// The desk of a product code, which must exist.
const ProductDesk *desk_for(const char *code);

// The service of the product in a bank.
const ProductService *service_of(const ProductDesk *desk, const Bank *bank);

#endif
