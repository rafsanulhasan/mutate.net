#ifndef DOMAIN_PRODUCTS_CAR_LOAN_POLICY_H
#define DOMAIN_PRODUCTS_CAR_LOAN_POLICY_H

#include "domain/customer.h"

// Who may hold a Car Loan product, and on which terms.

// The ages at which a customer may hold the product.
#define CAR_LOAN_MIN_AGE 18
#define CAR_LOAN_MAX_AGE 80

// Whether the customer may hold the product.
bool car_loan_is_eligible(const Customer *customer, Date today);

// The tier the customer gets for an amount.
ProductTier car_loan_tier_for(const Customer *customer, Amount amount);

// The advantage in rate of a tier.
Rate car_loan_tier_discount(ProductTier tier);

// Whether someone has to look at the request.
bool car_loan_needs_manual_review(const Customer *customer, Amount amount);

#endif
