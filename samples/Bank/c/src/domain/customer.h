#ifndef DOMAIN_CUSTOMER_H
#define DOMAIN_CUSTOMER_H

#include <stdbool.h>

#include "domain/amount.h"
#include "domain/date.h"
#include "support/id.h"

// How closely a customer is watched, from low to high.
typedef enum {
    RISK_LOW,
    RISK_MEDIUM,
    RISK_HIGH,
    RISK_PROHIBITED,
    RISK_COUNT,
} RiskRating;

// The part of the market a customer belongs to.
typedef enum {
    SEGMENT_RETAIL,
    SEGMENT_PREMIER,
    SEGMENT_BUSINESS,
} Segment;

// The terms a customer gets on a product.
typedef enum {
    TIER_BRONZE,
    TIER_SILVER,
    TIER_GOLD,
    TIER_COUNT,
} ProductTier;

const char *tier_name(ProductTier tier);

// Room for 100 characters of up to 4 bytes.
#define NAME_SIZE 401
#define COUNTRY_SIZE 3

typedef struct {
    Id id;
    char name[NAME_SIZE];
    Date date_of_birth;
    char country[COUNTRY_SIZE];
    RiskRating risk;
    Segment segment;
    Amount monthly_income;
} Customer;

// Counts full years.
int customer_age_on(const Customer *customer, Date today);

// Whether the customer is 18 or older.
bool customer_is_adult_on(const Customer *customer, Date today);

// Writes the name, with a label for businesses. Size is that of the target.
void customer_display_name(const Customer *customer, char *target, size_t size);

#endif
