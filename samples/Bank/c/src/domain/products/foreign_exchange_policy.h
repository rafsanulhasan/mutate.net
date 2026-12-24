#ifndef DOMAIN_PRODUCTS_FOREIGN_EXCHANGE_POLICY_H
#define DOMAIN_PRODUCTS_FOREIGN_EXCHANGE_POLICY_H

#include "domain/customer.h"

// Who may hold a Foreign Exchange product, and on which terms.

// The ages at which a customer may hold the product.
#define FOREIGN_EXCHANGE_MIN_AGE 18
#define FOREIGN_EXCHANGE_MAX_AGE 120

// Whether the customer may hold the product.
bool foreign_exchange_is_eligible(const Customer *customer, Date today);

// The tier the customer gets for an amount.
ProductTier foreign_exchange_tier_for(const Customer *customer, Amount amount);

// The advantage in rate of a tier.
Rate foreign_exchange_tier_discount(ProductTier tier);

// Whether someone has to look at the request.
bool foreign_exchange_needs_manual_review(const Customer *customer, Amount amount);

#endif
