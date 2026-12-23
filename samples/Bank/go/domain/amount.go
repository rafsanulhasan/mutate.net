package domain

import (
	"fmt"
	"strings"
)

// Amount is money in cents, whatever the currency: 1_234_50 is 1,234.50.
type Amount int64

// Rate is a fraction in millionths, for interest, fees and exchange: 39_000 is 3.90 %.
type Rate int64

// RateScale is a rate of 1, or 100 %.
const RateScale = 1_000_000

// DivRound divides by a positive number and rounds half to even.
func DivRound(dividend, divisor int64) int64 {
	quotient, rest := dividend/divisor, dividend%divisor
	if rest < 0 {
		quotient--
		rest += divisor
	}

	if 2*rest > divisor || (2*rest == divisor && quotient%2 != 0) {
		quotient++
	}

	return quotient
}

// Abs is the amount without its sign.
func (a Amount) Abs() Amount {
	if a < 0 {
		return -a
	}

	return a
}

// String writes 1234.50.
func (a Amount) String() string {
	return formatFixed(int64(a), 2)
}

// Grouped writes 1,234.50.
func (a Amount) Grouped() string {
	return groupThousands(a.String())
}

// Percent writes 39_000 as "3.90 %", rounded half away from zero.
func (r Rate) Percent() string {
	return formatFixed(divRoundAway(int64(r), RateScale/100_00), 2) + " %"
}

// divRoundAway divides by a positive number and rounds half away from zero, as amounts are shown.
func divRoundAway(dividend, divisor int64) int64 {
	if dividend < 0 {
		return -divRoundAway(-dividend, divisor)
	}

	return (dividend + divisor/2) / divisor
}

// formatFixed writes a whole number of units of 10^-places.
func formatFixed(value int64, places int) string {
	sign := ""
	if value < 0 {
		sign = "-"
		value = -value
	}

	if places == 0 {
		return fmt.Sprintf("%s%d", sign, value)
	}

	unit := powerOfTen(places)
	return fmt.Sprintf("%s%d.%0*d", sign, value/unit, places, value%unit)
}

func groupThousands(number string) string {
	digits, sign := number, ""
	if rest, negative := strings.CutPrefix(number, "-"); negative {
		digits, sign = rest, "-"
	}

	whole, fraction, hasFraction := strings.Cut(digits, ".")
	for i := len(whole) - 3; i > 0; i -= 3 {
		whole = whole[:i] + "," + whole[i:]
	}

	if hasFraction {
		return sign + whole + "." + fraction
	}

	return sign + whole
}

func powerOfTen(exponent int) int64 {
	power := int64(1)
	for range exponent {
		power *= 10
	}

	return power
}
