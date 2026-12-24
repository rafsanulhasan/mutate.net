#ifndef DOMAIN_PRODUCTS_MORTGAGE_POLICY_H
#define DOMAIN_PRODUCTS_MORTGAGE_POLICY_H

#include "domain/customer.h"

// Who may hold a Mortgage product, and on which terms.

// The ages at which a customer may hold the product.
#define MORTGAGE_MIN_AGE 21
#define MORTGAGE_MAX_AGE 75

// Whether the customer may hold the product.
bool mortgage_is_eligible(const Customer *customer, Date today);

// The tier the customer gets for an amount.
ProductTier mortgage_tier_for(const Customer *customer, Amount amount);

// The advantage in rate of a tier.
Rate mortgage_tier_discount(ProductTier tier);

// Whether someone has to look at the request.
bool mortgage_needs_manual_review(const Customer *customer, Amount amount);

#endif
