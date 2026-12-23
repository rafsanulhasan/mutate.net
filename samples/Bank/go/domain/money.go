package domain

import "fmt"

// Precise is an amount in ten-thousandths, as a SQL money column holds it: enough for an amount not yet rounded to
// its currency. 2_3450 is 2.345.
type Precise int64

const precisePlaces = 4

// Money is an amount in one currency.
type Money struct {
	Amount   Precise
	Currency string
}

// CurrencyMismatchError is returned when amounts in different currencies are combined.
type CurrencyMismatchError struct {
	Left, Right string
}

func (e *CurrencyMismatchError) Error() string {
	return fmt.Sprintf("cannot combine %s and %s", e.Left, e.Right)
}

// ZeroMoney is nothing, in a currency.
func ZeroMoney(currency string) Money {
	return Money{0, currency}
}

// IsZero reports whether the amount is nothing.
func (m Money) IsZero() bool { return m.Amount == 0 }

// IsNegative reports whether the amount is below zero.
func (m Money) IsNegative() bool { return m.Amount < 0 }

// Add adds money in the same currency.
func (m Money) Add(other Money) (Money, error) {
	if err := m.ensureSameCurrency(other); err != nil {
		return Money{}, err
	}

	return Money{m.Amount + other.Amount, m.Currency}, nil
}

// Subtract takes off money in the same currency.
func (m Money) Subtract(other Money) (Money, error) {
	if err := m.ensureSameCurrency(other); err != nil {
		return Money{}, err
	}

	return Money{m.Amount - other.Amount, m.Currency}, nil
}

// MoreThan reports whether m > other.
func (m Money) MoreThan(other Money) (bool, error) {
	if err := m.ensureSameCurrency(other); err != nil {
		return false, err
	}

	return m.Amount > other.Amount, nil
}

// LessThan reports whether m < other.
func (m Money) LessThan(other Money) (bool, error) {
	if err := m.ensureSameCurrency(other); err != nil {
		return false, err
	}

	return m.Amount < other.Amount, nil
}

// AtLeast reports whether m >= other.
func (m Money) AtLeast(other Money) (bool, error) {
	less, err := m.LessThan(other)
	return err == nil && !less, err
}

// AtMost reports whether m <= other.
func (m Money) AtMost(other Money) (bool, error) {
	more, err := m.MoreThan(other)
	return err == nil && !more, err
}

// Multiply multiplies by a rate, to the nearest ten-thousandth.
func (m Money) Multiply(factor Rate) Money {
	return Money{Precise(DivRound(int64(m.Amount)*int64(factor), RateScale)), m.Currency}
}

// Round rounds half to even, to the places of the currency.
func (m Money) Round() Money {
	unit := powerOfTen(precisePlaces - DecimalPlaces(m.Currency))
	return Money{Precise(DivRound(int64(m.Amount), unit) * unit), m.Currency}
}

// Negate turns the sign around.
func (m Money) Negate() Money {
	return Money{-m.Amount, m.Currency}
}

// Abs is the money without its sign.
func (m Money) Abs() Money {
	if m.Amount < 0 {
		return m.Negate()
	}

	return m
}

// String writes "1,234.50 EUR".
func (m Money) String() string {
	places := DecimalPlaces(m.Currency)
	shown := divRoundAway(int64(m.Amount), powerOfTen(precisePlaces-places))
	return groupThousands(formatFixed(shown, places)) + " " + m.Currency
}

func (m Money) ensureSameCurrency(other Money) error {
	if m.Currency != other.Currency {
		return &CurrencyMismatchError{m.Currency, other.Currency}
	}

	return nil
}
