#include "application/product.h"

Date contract_ends_on(const ProductContract *contract)
{
    if (contract->term_months == 0) {
        return MAX_DATE;
    }

    return date_add_months(contract->starts_on, contract->term_months);
}

bool contract_is_active_on(const ProductContract *contract, Date day)
{
    return day >= contract->starts_on && day < contract_ends_on(contract);
}

Amount month_end_net(const MonthEndResult *result)
{
    return result->credited - result->charged;
}
