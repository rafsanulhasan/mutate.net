#ifndef APPLICATION_TERM_DEPOSIT_SERVICE_H
#define APPLICATION_TERM_DEPOSIT_SERVICE_H

#include "application/product.h"

// Prices, opens and services the Term Deposit product, on which the bank pays interest.

#define TERM_DEPOSIT_CODE "TER11"

// The largest amount of a contract, and its terms in months.
#define TERM_DEPOSIT_MAX_AMOUNT WHOLE(2000000)
#define TERM_DEPOSIT_MIN_TERM 3
#define TERM_DEPOSIT_MAX_TERM 120

// Lists every rule the request breaks.
void term_deposit_validate(const ProductRequest *request, Errors *errors);

// Writes out a contract as it stands today.
ContractView term_deposit_to_view(const ProductContract *contract, Date today);

// Writes out contracts, the largest first; the caller frees the views.
ContractView *term_deposit_to_views(const ProductContract *contracts, size_t count, Date today);

// Works out an offer, without booking anything.
Status term_deposit_quote(const ProductService *service, const ProductRequest *request, Quote *quote, Errors *errors);

// Quotes, then books the contract on a new account and tells the customer.
Status term_deposit_open(const ProductService *service, const ProductRequest *request, ProductContract *contract, Errors *errors);

// Adds up the active contracts.
Amount term_deposit_portfolio(const ProductService *service);

// Counts the contracts by tier.
TierMix term_deposit_tier_mix(const ProductService *service);

// Books the interest and fees of a month on every active contract with an open account.
Status term_deposit_apply_month_end(const ProductService *service, Date month_end, MonthEndResult *result);

#endif
