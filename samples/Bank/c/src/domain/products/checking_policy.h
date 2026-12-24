#ifndef DOMAIN_PRODUCTS_CHECKING_POLICY_H
#define DOMAIN_PRODUCTS_CHECKING_POLICY_H

#include "domain/customer.h"

// Who may hold a Checking product, and on which terms.

// The ages at which a customer may hold the product.
#define CHECKING_MIN_AGE 16
#define CHECKING_MAX_AGE 120

// Whether the customer may hold the product.
bool checking_is_eligible(const Customer *customer, Date today);

// The tier the customer gets for an amount.
ProductTier checking_tier_for(const Customer *customer, Amount amount);

// The advantage in rate of a tier.
Rate checking_tier_discount(ProductTier tier);

// Whether someone has to look at the request.
bool checking_needs_manual_review(const Customer *customer, Amount amount);

#endif
