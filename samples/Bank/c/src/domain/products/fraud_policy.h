#ifndef DOMAIN_PRODUCTS_FRAUD_POLICY_H
#define DOMAIN_PRODUCTS_FRAUD_POLICY_H

#include "domain/customer.h"

// Who may hold a Fraud product, and on which terms.

// The ages at which a customer may hold the product.
#define FRAUD_MIN_AGE 0
#define FRAUD_MAX_AGE 150

// Whether the customer may hold the product.
bool fraud_is_eligible(const Customer *customer, Date today);

// The tier the customer gets for an amount.
ProductTier fraud_tier_for(const Customer *customer, Amount amount);

// The advantage in rate of a tier.
Rate fraud_tier_discount(ProductTier tier);

// Whether someone has to look at the request.
bool fraud_needs_manual_review(const Customer *customer, Amount amount);

#endif
