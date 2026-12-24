#include "domain/products/term_deposit_policy.h"

#include <string.h>

static const char *const countries[] = {"NL", "BE"};

static bool is_served(const char *country)
{
    for (size_t i = 0; i < sizeof countries / sizeof countries[0]; i++) {
        if (strcmp(countries[i], country) == 0) {
            return true;
        }
    }

    return false;
}

bool term_deposit_is_eligible(const Customer *customer, Date today)
{
    int age = customer_age_on(customer, today);
    if (age < TERM_DEPOSIT_MIN_AGE || age > TERM_DEPOSIT_MAX_AGE) {
        return false;
    }

    if (customer->risk == RISK_PROHIBITED) {
        return false;
    }

    return is_served(customer->country);
}

ProductTier term_deposit_tier_for(const Customer *customer, Amount amount)
{
    switch (customer->segment) {
    case SEGMENT_PREMIER:
        if (amount >= WHOLE(30000)) {
            return TIER_GOLD;
        }

        return TIER_SILVER;
    case SEGMENT_BUSINESS:
        if (amount >= WHOLE(60000)) {
            return TIER_GOLD;
        }

        return TIER_SILVER;
    default:
        if (amount >= WHOLE(7500)) {
            return TIER_SILVER;
        }

        return TIER_BRONZE;
    }
}

Rate term_deposit_tier_discount(ProductTier tier)
{
    switch (tier) {
    case TIER_GOLD:
        return 10000; // 1.00 %
    case TIER_SILVER:
        return 5000; // 0.50 %
    default:
        return 0;
    }
}

bool term_deposit_needs_manual_review(const Customer *customer, Amount amount)
{
    return customer->risk == RISK_HIGH || (customer->risk == RISK_MEDIUM && amount > WHOLE(90000));
}
