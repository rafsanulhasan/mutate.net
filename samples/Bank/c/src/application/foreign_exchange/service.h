#ifndef APPLICATION_FOREIGN_EXCHANGE_SERVICE_H
#define APPLICATION_FOREIGN_EXCHANGE_SERVICE_H

#include "application/product.h"

// Scores, opens and services the Foreign Exchange product.

#define FOREIGN_EXCHANGE_CODE "FOR15"

// The largest amount of a contract, and its terms in months.
#define FOREIGN_EXCHANGE_MAX_AMOUNT WHOLE(1000000)
#define FOREIGN_EXCHANGE_MIN_TERM 0
#define FOREIGN_EXCHANGE_MAX_TERM 0

// Lists every rule the request breaks.
void foreign_exchange_validate(const ProductRequest *request, Errors *errors);

// Writes out a contract as it stands today.
ContractView foreign_exchange_to_view(const ProductContract *contract, Date today);

// Writes out contracts, the largest first; the caller frees the views.
ContractView *foreign_exchange_to_views(const ProductContract *contracts, size_t count, Date today);

// Works out an offer, without booking anything.
Status foreign_exchange_quote(const ProductService *service, const ProductRequest *request, Quote *quote, Errors *errors);

// Quotes, then books the contract on a new account and tells the customer.
Status foreign_exchange_open(const ProductService *service, const ProductRequest *request, ProductContract *contract, Errors *errors);

// Adds up the active contracts.
Amount foreign_exchange_portfolio(const ProductService *service);

// Counts the contracts by tier.
TierMix foreign_exchange_tier_mix(const ProductService *service);

// Charges the volume of a month on every active contract with an open account.
Status foreign_exchange_apply_month_end(const ProductService *service, Date month_end, MonthEndResult *result);

#endif
