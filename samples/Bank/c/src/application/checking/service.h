#ifndef APPLICATION_CHECKING_SERVICE_H
#define APPLICATION_CHECKING_SERVICE_H

#include "application/product.h"

// Prices, opens and services the Checking product, on which the bank pays interest.

#define CHECKING_CODE "CHE8"

// The largest amount of a contract, and its terms in months.
#define CHECKING_MAX_AMOUNT WHOLE(250000)
#define CHECKING_MIN_TERM 0
#define CHECKING_MAX_TERM 0

// Lists every rule the request breaks.
void checking_validate(const ProductRequest *request, Errors *errors);

// Writes out a contract as it stands today.
ContractView checking_to_view(const ProductContract *contract, Date today);

// Writes out contracts, the largest first; the caller frees the views.
ContractView *checking_to_views(const ProductContract *contracts, size_t count, Date today);

// Works out an offer, without booking anything.
Status checking_quote(const ProductService *service, const ProductRequest *request, Quote *quote, Errors *errors);

// Quotes, then books the contract on a new account and tells the customer.
Status checking_open(const ProductService *service, const ProductRequest *request, ProductContract *contract, Errors *errors);

// Adds up the active contracts.
Amount checking_portfolio(const ProductService *service);

// Counts the contracts by tier.
TierMix checking_tier_mix(const ProductService *service);

// Books the interest and fees of a month on every active contract with an open account.
Status checking_apply_month_end(const ProductService *service, Date month_end, MonthEndResult *result);

#endif
