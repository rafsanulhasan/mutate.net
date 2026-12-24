#ifndef APPLICATION_PAYMENTS_SERVICE_H
#define APPLICATION_PAYMENTS_SERVICE_H

#include "application/product.h"

// Scores, opens and services the Payments product.

#define PAYMENTS_CODE "PAY8"

// The largest amount of a contract, and its terms in months.
#define PAYMENTS_MAX_AMOUNT WHOLE(500000)
#define PAYMENTS_MIN_TERM 0
#define PAYMENTS_MAX_TERM 0

// Lists every rule the request breaks.
void payments_validate(const ProductRequest *request, Errors *errors);

// Writes out a contract as it stands today.
ContractView payments_to_view(const ProductContract *contract, Date today);

// Writes out contracts, the largest first; the caller frees the views.
ContractView *payments_to_views(const ProductContract *contracts, size_t count, Date today);

// Works out an offer, without booking anything.
Status payments_quote(const ProductService *service, const ProductRequest *request, Quote *quote, Errors *errors);

// Quotes, then books the contract on a new account and tells the customer.
Status payments_open(const ProductService *service, const ProductRequest *request, ProductContract *contract, Errors *errors);

// Adds up the active contracts.
Amount payments_portfolio(const ProductService *service);

// Counts the contracts by tier.
TierMix payments_tier_mix(const ProductService *service);

// Charges the volume of a month on every active contract with an open account.
Status payments_apply_month_end(const ProductService *service, Date month_end, MonthEndResult *result);

#endif
