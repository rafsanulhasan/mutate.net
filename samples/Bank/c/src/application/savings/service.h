#ifndef APPLICATION_SAVINGS_SERVICE_H
#define APPLICATION_SAVINGS_SERVICE_H

#include "application/product.h"

// Prices, opens and services the Savings product, on which the bank pays interest.

#define SAVINGS_CODE "SAV7"

// The largest amount of a contract, and its terms in months.
#define SAVINGS_MAX_AMOUNT WHOLE(1000000)
#define SAVINGS_MIN_TERM 0
#define SAVINGS_MAX_TERM 0

// Lists every rule the request breaks.
void savings_validate(const ProductRequest *request, Errors *errors);

// Writes out a contract as it stands today.
ContractView savings_to_view(const ProductContract *contract, Date today);

// Writes out contracts, the largest first; the caller frees the views.
ContractView *savings_to_views(const ProductContract *contracts, size_t count, Date today);

// Works out an offer, without booking anything.
Status savings_quote(const ProductService *service, const ProductRequest *request, Quote *quote, Errors *errors);

// Quotes, then books the contract on a new account and tells the customer.
Status savings_open(const ProductService *service, const ProductRequest *request, ProductContract *contract, Errors *errors);

// Adds up the active contracts.
Amount savings_portfolio(const ProductService *service);

// Counts the contracts by tier.
TierMix savings_tier_mix(const ProductService *service);

// Books the interest and fees of a month on every active contract with an open account.
Status savings_apply_month_end(const ProductService *service, Date month_end, MonthEndResult *result);

#endif
