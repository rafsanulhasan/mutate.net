#ifndef APPLICATION_REWARDS_SERVICE_H
#define APPLICATION_REWARDS_SERVICE_H

#include "application/product.h"

// Prices, opens and services the Rewards product, on which the bank pays interest.

#define REWARDS_CODE "REW7"

// The largest amount of a contract, and its terms in months.
#define REWARDS_MAX_AMOUNT WHOLE(100000)
#define REWARDS_MIN_TERM 0
#define REWARDS_MAX_TERM 0

// Lists every rule the request breaks.
void rewards_validate(const ProductRequest *request, Errors *errors);

// Writes out a contract as it stands today.
ContractView rewards_to_view(const ProductContract *contract, Date today);

// Writes out contracts, the largest first; the caller frees the views.
ContractView *rewards_to_views(const ProductContract *contracts, size_t count, Date today);

// Works out an offer, without booking anything.
Status rewards_quote(const ProductService *service, const ProductRequest *request, Quote *quote, Errors *errors);

// Quotes, then books the contract on a new account and tells the customer.
Status rewards_open(const ProductService *service, const ProductRequest *request, ProductContract *contract, Errors *errors);

// Adds up the active contracts.
Amount rewards_portfolio(const ProductService *service);

// Counts the contracts by tier.
TierMix rewards_tier_mix(const ProductService *service);

// Books the interest and fees of a month on every active contract with an open account.
Status rewards_apply_month_end(const ProductService *service, Date month_end, MonthEndResult *result);

#endif
