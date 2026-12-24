#include "bank.h"

#include <stdlib.h>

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
#include "support/memory.h"

typedef Status (*ApplyMonthEnd)(const ProductService *service, Date month_end, MonthEndResult *result);

// Gives a product its service, its contract store and its place in month-end processing.
static void add_product(Bank *bank, Options options, size_t index, const char *code, ProductService *service, ApplyMonthEnd apply)
{
    bank->contracts[index] = contract_repository_new(code, options);
    bank->participants[index] = (MonthEndParticipant){code, service, apply};
    *service = (ProductService){
        .customers = bank->customers,
        .accounts = bank->accounts,
        .ledger = bank->ledger,
        .contracts = bank->contracts[index],
        .notifications = &bank->notifications,
        .clock = &bank->clock,
    };
}

Bank *bank_new(Options options)
{
    Bank *bank = allocate(1, sizeof *bank);
    const Clock *clock = &bank->clock;
    bank->clock.fixed_now = options.fixed_now;
    bank->customers = customer_repository_new(options);
    bank->accounts = account_repository_new(options);
    bank->ledger = ledger_new(options);

    bank->account_service = (AccountService){bank->customers, bank->accounts, bank->ledger, clock};
    bank->transfer_service = (TransferService){bank->accounts, bank->customers, bank->ledger, clock};
    bank->statement_service = (StatementService){bank->accounts, bank->ledger};
    bank->customer_service = (CustomerService){bank->customers, bank->accounts, clock};
    bank->reporting_service = (ReportingService){bank->contracts, BANK_PRODUCTS, bank->customers, clock};
    bank->month_end = (MonthEndProcessor){bank->participants, BANK_PRODUCTS, clock};

    add_product(bank, options, 0, SAVINGS_CODE, &bank->savings, savings_apply_month_end);
    add_product(bank, options, 1, CHECKING_CODE, &bank->checking, checking_apply_month_end);
    add_product(bank, options, 2, TERM_DEPOSIT_CODE, &bank->term_deposit, term_deposit_apply_month_end);
    add_product(bank, options, 3, REWARDS_CODE, &bank->rewards, rewards_apply_month_end);
    add_product(bank, options, 4, MORTGAGE_CODE, &bank->mortgage, mortgage_apply_month_end);
    add_product(bank, options, 5, PERSONAL_LOAN_CODE, &bank->personal_loan, personal_loan_apply_month_end);
    add_product(bank, options, 6, CAR_LOAN_CODE, &bank->car_loan, car_loan_apply_month_end);
    add_product(bank, options, 7, CREDIT_CARD_CODE, &bank->credit_card, credit_card_apply_month_end);
    add_product(bank, options, 8, PAYMENTS_CODE, &bank->payments, payments_apply_month_end);
    add_product(bank, options, 9, FRAUD_CODE, &bank->fraud, fraud_apply_month_end);
    add_product(bank, options, 10, FOREIGN_EXCHANGE_CODE, &bank->foreign_exchange, foreign_exchange_apply_month_end);
    add_product(bank, options, 11, COMPLIANCE_CODE, &bank->compliance, compliance_apply_month_end);
    return bank;
}

void bank_free(Bank *bank)
{
    for (size_t i = 0; i < BANK_PRODUCTS; i++) {
        contract_repository_free(bank->contracts[i]);
    }

    notification_sender_free(&bank->notifications);
    ledger_free(bank->ledger);
    account_repository_free(bank->accounts);
    customer_repository_free(bank->customers);
    free(bank);
}
