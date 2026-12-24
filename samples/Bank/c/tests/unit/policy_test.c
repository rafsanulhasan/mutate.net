#include "domain/products/car_loan_policy.h"
#include "domain/products/checking_policy.h"
#include "domain/products/compliance_policy.h"
#include "domain/products/credit_card_policy.h"
#include "domain/products/foreign_exchange_policy.h"
#include "domain/products/fraud_policy.h"
#include "domain/products/mortgage_policy.h"
#include "domain/products/payments_policy.h"
#include "domain/products/personal_loan_policy.h"
#include "domain/products/rewards_policy.h"
#include "domain/products/savings_policy.h"
#include "domain/products/term_deposit_policy.h"

#include <stdio.h>

#include "check.h"

typedef struct {
    int birth_year;
    const char *country;
    RiskRating risk;
    bool want;
} Eligibility;

typedef struct {
    Segment segment;
    Amount amount;
    ProductTier want;
} TierCase;

static Customer person(int birth_year, const char *country, RiskRating risk, Segment segment)
{
    Customer customer = {
        .id = id_new(),
        .name = "P",
        .date_of_birth = date_new(birth_year, 1, 1),
        .risk = risk,
        .segment = segment,
        .monthly_income = WHOLE(3000),
    };
    snprintf(customer.country, sizeof customer.country, "%s", country);
    return customer;
}

static void check_eligibility(bool (*is_eligible)(const Customer *, Date), const Eligibility *cases, size_t count)
{
    for (size_t i = 0; i < count; i++) {
        Customer customer = person(cases[i].birth_year, cases[i].country, cases[i].risk, SEGMENT_RETAIL);
        CHECK_INT(is_eligible(&customer, date_new(2026, 6, 15)), cases[i].want);
    }
}

static void check_tiers(ProductTier (*tier_for)(const Customer *, Amount), const TierCase *cases, size_t count)
{
    for (size_t i = 0; i < count; i++) {
        Customer customer = person(1980, "NL", RISK_LOW, cases[i].segment);
        CHECK_INT(tier_for(&customer, cases[i].amount), cases[i].want);
    }
}

TEST(savings_eligibility)
{
    static const Eligibility cases[] = {
        {1980, "NL", RISK_LOW, true},
        {1980, "PT", RISK_LOW, false},
        {1980, "NL", RISK_PROHIBITED, false},
        {2009, "NL", RISK_LOW, false},
    };
    check_eligibility(savings_is_eligible, cases, COUNT_OF(cases));
}

TEST(savings_tiers)
{
    static const TierCase cases[] = {
        {SEGMENT_PREMIER, WHOLE(10000), TIER_GOLD},
        {SEGMENT_BUSINESS, WHOLE(10000), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(2500), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(2499), TIER_BRONZE},
    };
    check_tiers(savings_tier_for, cases, COUNT_OF(cases));
}

TEST(checking_eligibility)
{
    static const Eligibility cases[] = {
        {1980, "NL", RISK_LOW, true},
        {1980, "PT", RISK_LOW, false},
        {1980, "NL", RISK_PROHIBITED, false},
        {2011, "NL", RISK_LOW, false},
    };
    check_eligibility(checking_is_eligible, cases, COUNT_OF(cases));
}

TEST(checking_tiers)
{
    static const TierCase cases[] = {
        {SEGMENT_PREMIER, WHOLE(20000), TIER_GOLD},
        {SEGMENT_BUSINESS, WHOLE(20000), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(5000), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(4999), TIER_BRONZE},
    };
    check_tiers(checking_tier_for, cases, COUNT_OF(cases));
}

TEST(term_deposit_eligibility)
{
    static const Eligibility cases[] = {
        {1980, "NL", RISK_LOW, true},
        {1980, "PT", RISK_LOW, false},
        {1980, "NL", RISK_PROHIBITED, false},
        {2009, "NL", RISK_LOW, false},
    };
    check_eligibility(term_deposit_is_eligible, cases, COUNT_OF(cases));
}

TEST(term_deposit_tiers)
{
    static const TierCase cases[] = {
        {SEGMENT_PREMIER, WHOLE(30000), TIER_GOLD},
        {SEGMENT_BUSINESS, WHOLE(30000), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(7500), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(7499), TIER_BRONZE},
    };
    check_tiers(term_deposit_tier_for, cases, COUNT_OF(cases));
}

TEST(rewards_eligibility)
{
    static const Eligibility cases[] = {
        {1980, "NL", RISK_LOW, true},
        {1980, "PT", RISK_LOW, false},
        {1980, "NL", RISK_PROHIBITED, false},
        {2009, "NL", RISK_LOW, false},
    };
    check_eligibility(rewards_is_eligible, cases, COUNT_OF(cases));
}

TEST(rewards_tiers)
{
    static const TierCase cases[] = {
        {SEGMENT_PREMIER, WHOLE(40000), TIER_GOLD},
        {SEGMENT_BUSINESS, WHOLE(40000), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(10000), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(9999), TIER_BRONZE},
    };
    check_tiers(rewards_tier_for, cases, COUNT_OF(cases));
}

TEST(mortgage_eligibility)
{
    static const Eligibility cases[] = {
        {1980, "NL", RISK_LOW, true},
        {1980, "PT", RISK_LOW, false},
        {1980, "NL", RISK_PROHIBITED, false},
        {2006, "NL", RISK_LOW, false},
    };
    check_eligibility(mortgage_is_eligible, cases, COUNT_OF(cases));
}

TEST(mortgage_tiers)
{
    static const TierCase cases[] = {
        {SEGMENT_PREMIER, WHOLE(10000), TIER_GOLD},
        {SEGMENT_BUSINESS, WHOLE(10000), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(2500), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(2499), TIER_BRONZE},
    };
    check_tiers(mortgage_tier_for, cases, COUNT_OF(cases));
}

TEST(personal_loan_eligibility)
{
    static const Eligibility cases[] = {
        {1980, "NL", RISK_LOW, true},
        {1980, "PT", RISK_LOW, false},
        {1980, "NL", RISK_PROHIBITED, false},
        {2009, "NL", RISK_LOW, false},
    };
    check_eligibility(personal_loan_is_eligible, cases, COUNT_OF(cases));
}

TEST(personal_loan_tiers)
{
    static const TierCase cases[] = {
        {SEGMENT_PREMIER, WHOLE(20000), TIER_GOLD},
        {SEGMENT_BUSINESS, WHOLE(20000), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(5000), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(4999), TIER_BRONZE},
    };
    check_tiers(personal_loan_tier_for, cases, COUNT_OF(cases));
}

TEST(car_loan_eligibility)
{
    static const Eligibility cases[] = {
        {1980, "NL", RISK_LOW, true},
        {1980, "PT", RISK_LOW, false},
        {1980, "NL", RISK_PROHIBITED, false},
        {2009, "NL", RISK_LOW, false},
    };
    check_eligibility(car_loan_is_eligible, cases, COUNT_OF(cases));
}

TEST(car_loan_tiers)
{
    static const TierCase cases[] = {
        {SEGMENT_PREMIER, WHOLE(30000), TIER_GOLD},
        {SEGMENT_BUSINESS, WHOLE(30000), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(7500), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(7499), TIER_BRONZE},
    };
    check_tiers(car_loan_tier_for, cases, COUNT_OF(cases));
}

TEST(credit_card_eligibility)
{
    static const Eligibility cases[] = {
        {1980, "NL", RISK_LOW, true},
        {1980, "PT", RISK_LOW, false},
        {1980, "NL", RISK_PROHIBITED, false},
        {2009, "NL", RISK_LOW, false},
    };
    check_eligibility(credit_card_is_eligible, cases, COUNT_OF(cases));
}

TEST(credit_card_tiers)
{
    static const TierCase cases[] = {
        {SEGMENT_PREMIER, WHOLE(40000), TIER_GOLD},
        {SEGMENT_BUSINESS, WHOLE(40000), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(10000), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(9999), TIER_BRONZE},
    };
    check_tiers(credit_card_tier_for, cases, COUNT_OF(cases));
}

TEST(payments_eligibility)
{
    static const Eligibility cases[] = {
        {1980, "NL", RISK_LOW, true},
        {1980, "PT", RISK_LOW, false},
        {1980, "NL", RISK_PROHIBITED, false},
        {2011, "NL", RISK_LOW, false},
    };
    check_eligibility(payments_is_eligible, cases, COUNT_OF(cases));
}

TEST(payments_tiers)
{
    static const TierCase cases[] = {
        {SEGMENT_PREMIER, WHOLE(10000), TIER_GOLD},
        {SEGMENT_BUSINESS, WHOLE(10000), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(2500), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(2499), TIER_BRONZE},
    };
    check_tiers(payments_tier_for, cases, COUNT_OF(cases));
}

TEST(fraud_eligibility)
{
    static const Eligibility cases[] = {
        {1980, "NL", RISK_LOW, true},
        {1980, "PT", RISK_LOW, false},
        {1980, "NL", RISK_PROHIBITED, false},
    };
    check_eligibility(fraud_is_eligible, cases, COUNT_OF(cases));
}

TEST(fraud_tiers)
{
    static const TierCase cases[] = {
        {SEGMENT_PREMIER, WHOLE(20000), TIER_GOLD},
        {SEGMENT_BUSINESS, WHOLE(20000), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(5000), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(4999), TIER_BRONZE},
    };
    check_tiers(fraud_tier_for, cases, COUNT_OF(cases));
}

TEST(foreign_exchange_eligibility)
{
    static const Eligibility cases[] = {
        {1980, "NL", RISK_LOW, true},
        {1980, "PT", RISK_LOW, false},
        {1980, "NL", RISK_PROHIBITED, false},
        {2009, "NL", RISK_LOW, false},
    };
    check_eligibility(foreign_exchange_is_eligible, cases, COUNT_OF(cases));
}

TEST(foreign_exchange_tiers)
{
    static const TierCase cases[] = {
        {SEGMENT_PREMIER, WHOLE(30000), TIER_GOLD},
        {SEGMENT_BUSINESS, WHOLE(30000), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(7500), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(7499), TIER_BRONZE},
    };
    check_tiers(foreign_exchange_tier_for, cases, COUNT_OF(cases));
}

TEST(compliance_eligibility)
{
    static const Eligibility cases[] = {
        {1980, "NL", RISK_LOW, true},
        {1980, "PT", RISK_LOW, false},
        {1980, "NL", RISK_PROHIBITED, false},
    };
    check_eligibility(compliance_is_eligible, cases, COUNT_OF(cases));
}

TEST(compliance_tiers)
{
    static const TierCase cases[] = {
        {SEGMENT_PREMIER, WHOLE(40000), TIER_GOLD},
        {SEGMENT_BUSINESS, WHOLE(40000), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(10000), TIER_SILVER},
        {SEGMENT_RETAIL, WHOLE(9999), TIER_BRONZE},
    };
    check_tiers(compliance_tier_for, cases, COUNT_OF(cases));
}
