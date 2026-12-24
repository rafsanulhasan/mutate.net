#include "bank/application/personal_loan/calculator.hpp"

#include <algorithm>
#include <cmath>

namespace bank::application::personal_loan {

using domain::Amount;
using domain::Rate;
using domain::rate_scale;
using domain::RiskRating;

Rate Calculator::apr(RiskRating risk, int months) {
    Rate apr = base_apr;
    switch (risk) {
        case RiskRating::low:
            break;
        case RiskRating::medium:
            apr += Rate{15'000};  // 1.50 %
            break;
        case RiskRating::high:
            apr += Rate{40'000};  // 4.00 %
            break;
        default:
            apr += Rate{80'000};  // 8.00 %
    }

    if (months > long_term_months) {
        apr += Rate{5'000};  // 0.50 %
    }

    return std::min(std::max(apr, min_apr), max_apr);
}

Amount Calculator::monthly_payment(Amount principal, int months, Rate annual_rate) {
    if (principal <= Amount{0} || months <= 0) {
        return Amount{0};
    }

    if (annual_rate == Rate{0}) {
        return Amount{domain::div_round(principal.units, months)};
    }

    // The annuity factor is no exact number of anything, so it is the one figure in floating point.
    const double r = static_cast<double>(annual_rate.units) / rate_scale / 12;
    double factor = 1;
    for (int i = 0; i < months; i++) {
        factor *= 1 + r;
    }

    // Rounds half to even.
    return Amount{std::llrint(static_cast<double>(principal.units) * r * factor / (factor - 1))};
}

Amount Calculator::total_interest(Amount principal, int months, Rate annual_rate) {
    return monthly_payment(principal, months, annual_rate) * months - principal;
}

bool Calculator::is_affordable(Amount payment, Amount monthly_income) {
    // This is payment / income <= max_debt_ratio, multiplied out to be exact.
    return monthly_income > Amount{0} && payment.units * rate_scale <= monthly_income.units * max_debt_ratio.units;
}

std::vector<AmortizationLine> Calculator::schedule(Amount principal, int months, Rate annual_rate) {
    std::vector<AmortizationLine> lines;
    const Amount payment = monthly_payment(principal, months, annual_rate);
    Amount remaining = principal;
    for (int month = 1; month <= months; month++) {
        const Amount interest{domain::div_round(remaining.units * annual_rate.units, 12 * rate_scale)};
        const Amount part = month == months ? remaining : payment - interest;
        remaining -= part;
        lines.push_back({month, part + interest, interest, part, remaining});
    }

    return lines;
}

}  // namespace bank::application::personal_loan
