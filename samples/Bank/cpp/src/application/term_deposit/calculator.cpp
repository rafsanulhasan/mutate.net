#include "bank/application/term_deposit/calculator.hpp"

#include <algorithm>

namespace bank::application::term_deposit {

using domain::Amount;
using domain::Rate;

Rate Calculator::annual_rate(Amount balance, int tenure_months) {
    Rate rate = base_rate;
    if (balance >= Amount{100'000'00}) {
        rate += Rate{5'000};  // 0.50 %
    } else if (balance >= Amount{10'000'00}) {
        rate += Rate{2'500};  // 0.25 %
    }

    if (tenure_months > 24) {
        rate += Rate{2'500};  // 0.25 %
    }

    return std::min(rate, rate_cap);
}

Amount Calculator::monthly_interest(Amount balance, int tenure_months) {
    if (balance <= Amount{0}) {
        return Amount{0};
    }

    const Rate rate = annual_rate(balance, tenure_months);
    return Amount{domain::div_round(balance.units * rate.units, 12 * domain::rate_scale)};
}

Amount Calculator::fee(Amount balance, int transactions) {
    Amount fee;
    if (balance < minimum_balance) {
        fee = monthly_fee;
    }

    const int extra = std::max(0, transactions - free_transactions);
    fee += per_transaction_fee * extra;
    return std::min(fee, fee_cap);
}

Amount Calculator::project(Amount balance, int months, int tenure_months) {
    Amount projected = balance;
    for (int month = 0; month < months; month++) {
        projected += monthly_interest(projected, tenure_months + month) - fee(projected, 0);
    }

    return projected;
}

std::vector<Amount> Calculator::interest_schedule(Amount balance, int months, int tenure_months) {
    std::vector<Amount> schedule;
    for (int month = 0; month < months; month++) {
        schedule.push_back(monthly_interest(balance, tenure_months + month));
    }

    return schedule;
}

}  // namespace bank::application::term_deposit
