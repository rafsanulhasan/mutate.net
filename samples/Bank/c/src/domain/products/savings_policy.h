#ifndef DOMAIN_PRODUCTS_SAVINGS_POLICY_H
#define DOMAIN_PRODUCTS_SAVINGS_POLICY_H

#include "domain/customer.h"

// Who may hold a Savings product, and on which terms.

// The ages at which a customer may hold the product.
#define SAVINGS_MIN_AGE 18
#define SAVINGS_MAX_AGE 120

// Whether the customer may hold the product.
bool savings_is_eligible(const Customer *customer, Date today);

// The tier the customer gets for an amount.
ProductTier savings_tier_for(const Customer *customer, Amount amount);

// The advantage in rate of a tier.
Rate savings_tier_discount(ProductTier tier);

// Whether someone has to look at the request.
bool savings_needs_manual_review(const Customer *customer, Amount amount);

#endif
