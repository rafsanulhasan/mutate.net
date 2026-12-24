#pragma once

#include <compare>
#include <cstdint>
#include <string>
#include <string_view>

namespace bank::domain {

/// A whole number of some unit. The tag keeps amounts and rates apart, so that they do not add up by mistake.
template <class Tag>
struct Quantity {
    std::int64_t units = 0;

    friend constexpr auto operator<=>(Quantity, Quantity) = default;

    friend constexpr Quantity operator+(Quantity left, Quantity right) { return {left.units + right.units}; }
    friend constexpr Quantity operator-(Quantity left, Quantity right) { return {left.units - right.units}; }
    friend constexpr Quantity operator-(Quantity value) { return {-value.units}; }
    friend constexpr Quantity operator*(Quantity value, std::int64_t times) { return {value.units * times}; }

    constexpr Quantity& operator+=(Quantity other) { return *this = *this + other; }
    constexpr Quantity& operator-=(Quantity other) { return *this = *this - other; }

    constexpr Quantity abs() const { return units < 0 ? -*this : *this; }
};

/// Money in cents, whatever the currency: Amount{1'234'50} is 1,234.50.
using Amount = Quantity<struct AmountTag>;

/// A fraction in millionths, for interest, fees and exchange: Rate{39'000} is 3.90 %.
using Rate = Quantity<struct RateTag>;

/// A rate of 1, or 100 %.
inline constexpr std::int64_t rate_scale = 1'000'000;

/// Divides by a positive number and rounds half to even.
constexpr std::int64_t div_round(std::int64_t dividend, std::int64_t divisor) {
    std::int64_t quotient = dividend / divisor;
    std::int64_t rest = dividend % divisor;
    if (rest < 0) {
        quotient--;
        rest += divisor;
    }

    if (2 * rest > divisor || (2 * rest == divisor && quotient % 2 != 0)) {
        quotient++;
    }

    return quotient;
}

/// Divides by a positive number and rounds half away from zero, as amounts are shown.
constexpr std::int64_t div_round_away(std::int64_t dividend, std::int64_t divisor) {
    if (dividend < 0) {
        return -div_round_away(-dividend, divisor);
    }

    return (dividend + divisor / 2) / divisor;
}

constexpr std::int64_t power_of_ten(int exponent) {
    std::int64_t power = 1;
    for (int i = 0; i < exponent; i++) {
        power *= 10;
    }

    return power;
}

/// Writes a whole number of units of 10^-places.
std::string format_fixed(std::int64_t value, int places);

/// Writes 1234.50 as 1,234.50.
std::string group_thousands(std::string_view number);

/// Writes 1234.50.
std::string to_string(Amount amount);

/// Writes 1,234.50.
std::string to_grouped(Amount amount);

/// Writes Rate{39'000} as "3.90 %", rounded half away from zero.
std::string to_percent(Rate rate);

}  // namespace bank::domain
