#ifndef APPLICATION_CAR_LOAN_SERVICE_H
#define APPLICATION_CAR_LOAN_SERVICE_H

#include "application/product.h"

// Prices, opens and services the Car Loan product, a loan that is paid off monthly.

#define CAR_LOAN_CODE "CAR7"

// The largest amount of a contract, and its terms in months.
#define CAR_LOAN_MAX_AMOUNT WHOLE(120000)
#define CAR_LOAN_MIN_TERM 12
#define CAR_LOAN_MAX_TERM 84

// Lists every rule the request breaks.
void car_loan_validate(const ProductRequest *request, Errors *errors);

// Writes out a contract as it stands today.
ContractView car_loan_to_view(const ProductContract *contract, Date today);

// Writes out contracts, the largest first; the caller frees the views.
ContractView *car_loan_to_views(const ProductContract *contracts, size_t count, Date today);

// Works out an offer, without booking anything.
Status car_loan_quote(const ProductService *service, const ProductRequest *request, Quote *quote, Errors *errors);

// Quotes, then books the contract on a new account and tells the customer.
Status car_loan_open(const ProductService *service, const ProductRequest *request, ProductContract *contract, Errors *errors);

// Adds up the active contracts.
Amount car_loan_portfolio(const ProductService *service);

// Counts the contracts by tier.
TierMix car_loan_tier_mix(const ProductService *service);

// Books the instalment and interest of a month on every active contract with an open account.
Status car_loan_apply_month_end(const ProductService *service, Date month_end, MonthEndResult *result);

#endif
