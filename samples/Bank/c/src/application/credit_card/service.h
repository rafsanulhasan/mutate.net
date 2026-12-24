#ifndef APPLICATION_CREDIT_CARD_SERVICE_H
#define APPLICATION_CREDIT_CARD_SERVICE_H

#include "application/product.h"

// Prices, opens and services the Credit Card product, a loan that is paid off monthly.

#define CREDIT_CARD_CODE "CRE10"

// The largest amount of a contract, and its terms in months.
#define CREDIT_CARD_MAX_AMOUNT WHOLE(25000)
#define CREDIT_CARD_MIN_TERM 1
#define CREDIT_CARD_MAX_TERM 36

// Lists every rule the request breaks.
void credit_card_validate(const ProductRequest *request, Errors *errors);

// Writes out a contract as it stands today.
ContractView credit_card_to_view(const ProductContract *contract, Date today);

// Writes out contracts, the largest first; the caller frees the views.
ContractView *credit_card_to_views(const ProductContract *contracts, size_t count, Date today);

// Works out an offer, without booking anything.
Status credit_card_quote(const ProductService *service, const ProductRequest *request, Quote *quote, Errors *errors);

// Quotes, then books the contract on a new account and tells the customer.
Status credit_card_open(const ProductService *service, const ProductRequest *request, ProductContract *contract, Errors *errors);

// Adds up the active contracts.
Amount credit_card_portfolio(const ProductService *service);

// Counts the contracts by tier.
TierMix credit_card_tier_mix(const ProductService *service);

// Books the instalment and interest of a month on every active contract with an open account.
Status credit_card_apply_month_end(const ProductService *service, Date month_end, MonthEndResult *result);

#endif
