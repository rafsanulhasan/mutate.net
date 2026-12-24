#ifndef DOMAIN_PRODUCTS_PAYMENTS_POLICY_H
#define DOMAIN_PRODUCTS_PAYMENTS_POLICY_H

#include "domain/customer.h"

// Who may hold a Payments product, and on which terms.

// The ages at which a customer may hold the product.
#define PAYMENTS_MIN_AGE 16
#define PAYMENTS_MAX_AGE 120

// Whether the customer may hold the product.
bool payments_is_eligible(const Customer *customer, Date today);

// The tier the customer gets for an amount.
ProductTier payments_tier_for(const Customer *customer, Amount amount);

// The advantage in rate of a tier.
Rate payments_tier_discount(ProductTier tier);

// Whether someone has to look at the request.
bool payments_needs_manual_review(const Customer *customer, Amount amount);

#endif
