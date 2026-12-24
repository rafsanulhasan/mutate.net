#ifndef DOMAIN_PRODUCTS_CREDIT_CARD_POLICY_H
#define DOMAIN_PRODUCTS_CREDIT_CARD_POLICY_H

#include "domain/customer.h"

// Who may hold a Credit Card product, and on which terms.

// The ages at which a customer may hold the product.
#define CREDIT_CARD_MIN_AGE 18
#define CREDIT_CARD_MAX_AGE 120

// Whether the customer may hold the product.
bool credit_card_is_eligible(const Customer *customer, Date today);

// The tier the customer gets for an amount.
ProductTier credit_card_tier_for(const Customer *customer, Amount amount);

// The advantage in rate of a tier.
Rate credit_card_tier_discount(ProductTier tier);

// Whether someone has to look at the request.
bool credit_card_needs_manual_review(const Customer *customer, Amount amount);

#endif
