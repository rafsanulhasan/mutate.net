#ifndef DOMAIN_PRODUCTS_PERSONAL_LOAN_POLICY_H
#define DOMAIN_PRODUCTS_PERSONAL_LOAN_POLICY_H

#include "domain/customer.h"

// Who may hold a Personal Loan product, and on which terms.

// The ages at which a customer may hold the product.
#define PERSONAL_LOAN_MIN_AGE 18
#define PERSONAL_LOAN_MAX_AGE 80

// Whether the customer may hold the product.
bool personal_loan_is_eligible(const Customer *customer, Date today);

// The tier the customer gets for an amount.
ProductTier personal_loan_tier_for(const Customer *customer, Amount amount);

// The advantage in rate of a tier.
Rate personal_loan_tier_discount(ProductTier tier);

// Whether someone has to look at the request.
bool personal_loan_needs_manual_review(const Customer *customer, Amount amount);

#endif
