#ifndef DOMAIN_PRODUCTS_COMPLIANCE_POLICY_H
#define DOMAIN_PRODUCTS_COMPLIANCE_POLICY_H

#include "domain/customer.h"

// Who may hold a Compliance product, and on which terms.

// The ages at which a customer may hold the product.
#define COMPLIANCE_MIN_AGE 0
#define COMPLIANCE_MAX_AGE 150

// Whether the customer may hold the product.
bool compliance_is_eligible(const Customer *customer, Date today);

// The tier the customer gets for an amount.
ProductTier compliance_tier_for(const Customer *customer, Amount amount);

// The advantage in rate of a tier.
Rate compliance_tier_discount(ProductTier tier);

// Whether someone has to look at the request.
bool compliance_needs_manual_review(const Customer *customer, Amount amount);

#endif
