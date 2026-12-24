#include "product_desk.h"

#include <stddef.h>
#include <string.h>

#include "application/car_loan/service.h"
#include "application/checking/service.h"
#include "application/compliance/service.h"
#include "application/credit_card/service.h"
#include "application/foreign_exchange/service.h"
#include "application/fraud/service.h"
#include "application/mortgage/service.h"
#include "application/payments/service.h"
#include "application/personal_loan/service.h"
#include "application/rewards/service.h"
#include "application/savings/service.h"
#include "application/term_deposit/service.h"
#include "check.h"

#define DESK(code, product, term) \
    {code, offsetof(Bank, product), term, product##_open, product##_portfolio, product##_tier_mix, product##_to_views, product##_apply_month_end}

const ProductDesk product_desks[BANK_PRODUCTS] = {
    DESK(SAVINGS_CODE, savings, 0),
    DESK(CHECKING_CODE, checking, 0),
    DESK(TERM_DEPOSIT_CODE, term_deposit, 36),
    DESK(REWARDS_CODE, rewards, 0),
    DESK(MORTGAGE_CODE, mortgage, 66),
    DESK(PERSONAL_LOAN_CODE, personal_loan, 36),
    DESK(CAR_LOAN_CODE, car_loan, 36),
    DESK(CREDIT_CARD_CODE, credit_card, 36),
    DESK(PAYMENTS_CODE, payments, 0),
    DESK(FRAUD_CODE, fraud, 0),
    DESK(FOREIGN_EXCHANGE_CODE, foreign_exchange, 0),
    DESK(COMPLIANCE_CODE, compliance, 0),
};

const ProductDesk *desk_for(const char *code)
{
    size_t i = 0;
    while (i < BANK_PRODUCTS && strcmp(product_desks[i].code, code) != 0) {
        i++;
    }

    REQUIRE(i < BANK_PRODUCTS);
    return &product_desks[i];
}

const ProductService *service_of(const ProductDesk *desk, const Bank *bank)
{
    return (const ProductService *)((const char *)bank + desk->service_offset);
}
