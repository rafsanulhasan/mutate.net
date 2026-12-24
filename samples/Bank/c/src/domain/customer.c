#include "domain/customer.h"

#include <stdio.h>

const char *tier_name(ProductTier tier)
{
    static const char *const names[] = {"Bronze", "Silver", "Gold"};
    return names[tier];
}

int customer_age_on(const Customer *customer, Date today)
{
    int age = date_parts(today).year - date_parts(customer->date_of_birth).year;
    if (customer->date_of_birth > date_add_years(today, -age)) {
        age--;
    }

    return age;
}

bool customer_is_adult_on(const Customer *customer, Date today)
{
    return customer_age_on(customer, today) >= 18;
}

void customer_display_name(const Customer *customer, char *target, size_t size)
{
    const char *label = customer->segment == SEGMENT_BUSINESS ? " (business)" : "";
    snprintf(target, size, "%s%s", customer->name, label);
}
