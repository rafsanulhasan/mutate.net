#ifndef DOMAIN_PRODUCTS_TERM_DEPOSIT_POLICY_H
#define DOMAIN_PRODUCTS_TERM_DEPOSIT_POLICY_H

#include "domain/customer.h"

// Who may hold a Term Deposit product, and on which terms.

// The ages at which a customer may hold the product.
#define TERM_DEPOSIT_MIN_AGE 18
#define TERM_DEPOSIT_MAX_AGE 99

// Whether the customer may hold the product.
bool term_deposit_is_eligible(const Customer *customer, Date today);

// The tier the customer gets for an amount.
ProductTier term_deposit_tier_for(const Customer *customer, Amount amount);

// The advantage in rate of a tier.
Rate term_deposit_tier_discount(ProductTier tier);

// Whether someone has to look at the request.
bool term_deposit_needs_manual_review(const Customer *customer, Amount amount);

#endif
