#include "bank/domain/money.hpp"

#include <format>

#include "bank/domain/currencies.hpp"

namespace bank::domain {
namespace {

constexpr int precise_places = 4;

/// The number of ten-thousandths in the smallest unit of a currency.
std::int64_t unit_of(const std::string& currency) {
    return power_of_ten(precise_places - decimal_places(currency));
}

void ensure_same_currency(const Money& left, const Money& right) {
    if (left.currency != right.currency) {
        throw CurrencyMismatch(left.currency, right.currency);
    }
}

}  // namespace

CurrencyMismatch::CurrencyMismatch(const std::string& left, const std::string& right)
    : std::logic_error(std::format("cannot combine {} and {}", left, right)) {}

Money operator+(const Money& left, const Money& right) {
    ensure_same_currency(left, right);
    return {left.amount + right.amount, left.currency};
}

Money operator-(const Money& left, const Money& right) {
    ensure_same_currency(left, right);
    return {left.amount - right.amount, left.currency};
}

Money operator-(const Money& money) {
    return {-money.amount, money.currency};
}

bool operator<(const Money& left, const Money& right) {
    ensure_same_currency(left, right);
    return left.amount < right.amount;
}

Money Money::multiply(Rate factor) const {
    return {Precise{div_round(amount.units * factor.units, rate_scale)}, currency};
}

Money Money::round() const {
    const std::int64_t unit = unit_of(currency);
    return {Precise{div_round(amount.units, unit) * unit}, currency};
}

std::string Money::to_string() const {
    const std::int64_t shown = div_round_away(amount.units, unit_of(currency));
    return std::format("{} {}", group_thousands(format_fixed(shown, decimal_places(currency))), currency);
}

}  // namespace bank::domain
