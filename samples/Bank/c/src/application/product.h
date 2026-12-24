#ifndef APPLICATION_PRODUCT_H
#define APPLICATION_PRODUCT_H

#include "application/ports.h"

// What the services of the twelve products share.

// A request for a product. The purpose may be NULL.
typedef struct {
    Id customer_id;
    Amount amount;
    int term_months;
    const char *currency;
    const char *purpose;
} ProductRequest;

// An offer to a customer.
typedef struct {
    Id customer_id;
    Amount amount;
    int term_months;
    Rate rate;
    Amount monthly_amount;
    ProductTier tier;
    bool manual_review;
} Quote;

// A contract as text, for a screen or a letter.
typedef struct {
    ShortText reference;
    ShortText amount;
    ShortText rate;
    ShortText tier;
    ShortText term;
    const char *status;
} ContractView;

// The number of contracts in each tier.
typedef struct {
    int count[TIER_COUNT];
} TierMix;

// The stores a product's service works with. It owns none of them; contracts is the product's own.
typedef struct {
    CustomerRepository *customers;
    AccountRepository *accounts;
    Ledger *ledger;
    ContractRepository *contracts;
    NotificationSender *notifications;
    const Clock *clock;
} ProductService;

// The signals a scoring product weighs.
typedef struct {
    Amount amount;
    bool country_mismatch;
    bool new_device;
    int recent_attempts;
    int account_age_days;
} RiskSignals;

// The outcome of scoring.
typedef enum {
    DECISION_APPROVE,
    DECISION_REVIEW,
    DECISION_BLOCK,
    DECISION_COUNT,
} Decision;

// The number of times each decision was made.
typedef struct {
    int count[DECISION_COUNT];
} DecisionCounts;

// What month-end processing booked for one product.
typedef struct {
    const char *product;
    int contracts;
    Amount credited;
    Amount charged;
} MonthEndResult;

// A product that takes part in month-end processing.
typedef struct {
    const char *product;
    const ProductService *service;
    Status (*apply)(const ProductService *service, Date month_end, MonthEndResult *result);
} MonthEndParticipant;

// The first day after the term; a contract without a term does not end.
Date contract_ends_on(const ProductContract *contract);

// Whether a day is within the term.
bool contract_is_active_on(const ProductContract *contract, Date day);

// What the customers gained.
Amount month_end_net(const MonthEndResult *result);

#endif
