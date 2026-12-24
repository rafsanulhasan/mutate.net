#ifndef APPLICATION_MORTGAGE_SERVICE_H
#define APPLICATION_MORTGAGE_SERVICE_H

#include "application/product.h"

// Prices, opens and services the Mortgage product, a loan that is paid off monthly.

#define MORTGAGE_CODE "MOR8"

// The largest amount of a contract, and its terms in months.
#define MORTGAGE_MAX_AMOUNT WHOLE(1500000)
#define MORTGAGE_MIN_TERM 60
#define MORTGAGE_MAX_TERM 360

// Lists every rule the request breaks.
void mortgage_validate(const ProductRequest *request, Errors *errors);

// Writes out a contract as it stands today.
ContractView mortgage_to_view(const ProductContract *contract, Date today);

// Writes out contracts, the largest first; the caller frees the views.
ContractView *mortgage_to_views(const ProductContract *contracts, size_t count, Date today);

// Works out an offer, without booking anything.
Status mortgage_quote(const ProductService *service, const ProductRequest *request, Quote *quote, Errors *errors);

// Quotes, then books the contract on a new account and tells the customer.
Status mortgage_open(const ProductService *service, const ProductRequest *request, ProductContract *contract, Errors *errors);

// Adds up the active contracts.
Amount mortgage_portfolio(const ProductService *service);

// Counts the contracts by tier.
TierMix mortgage_tier_mix(const ProductService *service);

// Books the instalment and interest of a month on every active contract with an open account.
Status mortgage_apply_month_end(const ProductService *service, Date month_end, MonthEndResult *result);

#endif
