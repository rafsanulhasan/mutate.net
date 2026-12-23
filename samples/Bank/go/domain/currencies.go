package domain

import (
	"maps"
	"slices"
)

// DefaultCurrency is the currency of the bank's home market.
const DefaultCurrency = "EUR"

const defaultPlaces = 2

// currencyPlaces holds the currencies the bank holds accounts in, with their decimal places.
var currencyPlaces = map[string]int{
	"EUR": 2,
	"USD": 2,
	"GBP": 2,
	"CHF": 2,
	"JPY": 0,
	"SEK": 2,
}

// IsSupportedCurrency reports whether the bank holds accounts in a currency.
func IsSupportedCurrency(code string) bool {
	_, ok := currencyPlaces[code]
	return ok
}

// DecimalPlaces is the number of decimals amounts in a currency are rounded to.
func DecimalPlaces(code string) int {
	if places, ok := currencyPlaces[code]; ok {
		return places
	}

	return defaultPlaces
}

// Currencies lists the supported currencies.
func Currencies() []string {
	return slices.Sorted(maps.Keys(currencyPlaces))
}

// RoundToCurrency divides a number of cents by divisor and rounds half to even, to the places of the currency.
func RoundToCurrency(cents, divisor int64, currency string) Amount {
	unit := powerOfTen(2 - DecimalPlaces(currency))
	return Amount(DivRound(cents, divisor*unit) * unit)
}
