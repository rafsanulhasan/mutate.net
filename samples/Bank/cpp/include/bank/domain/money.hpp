#pragma once

#include <stdexcept>
#include <string>
#include <utility>

#include "bank/domain/amount.hpp"

namespace bank::domain {

/// An amount in ten-thousandths: enough for an amount not yet rounded to its currency. Precise{2'3450} is 2.345.
using Precise = Quantity<struct PreciseTag>;

/// Thrown when amounts in different currencies are combined.
class CurrencyMismatch : public std::logic_error {
public:
    CurrencyMismatch(const std::string& left, const std::string& right);
};

/// An amount in one currency.
struct Money {
    Precise amount;
    std::string currency;

    static Money zero(std::string currency) { return {Precise{0}, std::move(currency)}; }

    bool is_zero() const { return amount == Precise{0}; }
    bool is_negative() const { return amount < Precise{0}; }

    /// Multiplies by a rate, to the nearest ten-thousandth.
    Money multiply(Rate factor) const;

    /// Rounds half to even, to the places of the currency.
    Money round() const;

    Money abs() const { return {amount.abs(), currency}; }

    /// Writes "1,234.50 EUR".
    std::string to_string() const;

    /// Without an order between currencies, equality is all that works for any two.
    friend bool operator==(const Money&, const Money&) = default;
};

Money operator+(const Money& left, const Money& right);
Money operator-(const Money& left, const Money& right);
Money operator-(const Money& money);

bool operator<(const Money& left, const Money& right);
inline bool operator>(const Money& left, const Money& right) { return right < left; }
inline bool operator<=(const Money& left, const Money& right) { return !(right < left); }
inline bool operator>=(const Money& left, const Money& right) { return !(left < right); }

}  // namespace bank::domain
