package domain_test

import (
	"errors"
	"testing"

	"example.com/bank/domain"
)

func eur(amount domain.Precise) domain.Money {
	return domain.Money{Amount: amount, Currency: "EUR"}
}

func wantTrue(t *testing.T, what string, got bool, err error) {
	t.Helper()
	if err != nil || !got {
		t.Errorf("%s: got %t, %v, want true", what, got, err)
	}
}

func TestAdding(t *testing.T) {
	tests := []struct {
		name      string
		a, b, sum domain.Precise
	}{
		{"cents", 10_2500, 4_7500, 15_0000},
		{"to zero", -3_0000, 3_0000, 0},
		{"tenths", 1000, 2000, 3000},
	}
	for _, tt := range tests {
		t.Run(tt.name, func(t *testing.T) {
			if got, err := eur(tt.a).Add(eur(tt.b)); err != nil || got != eur(tt.sum) {
				t.Errorf("got %v, %v, want %v", got, err, eur(tt.sum))
			}
		})
	}
}

func TestCurrenciesDoNotMix(t *testing.T) {
	usd := domain.Money{Amount: 1_0000, Currency: "USD"}
	var mismatch *domain.CurrencyMismatchError
	if _, err := eur(1_0000).Add(usd); !errors.As(err, &mismatch) {
		t.Errorf("adding: got %v, want a currency mismatch", err)
	}

	if _, err := eur(1_0000).MoreThan(usd); !errors.As(err, &mismatch) {
		t.Errorf("comparing: got %v, want a currency mismatch", err)
	}
}

func TestComparisons(t *testing.T) {
	one, two := eur(1_0000), eur(2_0000)
	got, err := two.MoreThan(one)
	wantTrue(t, "2 > 1", got, err)
	got, err = one.LessThan(two)
	wantTrue(t, "1 < 2", got, err)
	got, err = one.AtMost(eur(1_0000))
	wantTrue(t, "1 <= 1", got, err)
	got, err = two.AtLeast(one)
	wantTrue(t, "2 >= 1", got, err)
	got, err = one.AtLeast(two)
	wantTrue(t, "not 1 >= 2", !got, err)

	difference, err := one.Subtract(two)
	if err != nil || difference != eur(-1_0000) {
		t.Errorf("1 - 2 = %v, %v, want -1", difference, err)
	}

	if !difference.IsNegative() || difference.Abs() != one {
		t.Errorf("%v: got negative %t and absolute %v, want true and 1", difference, difference.IsNegative(), difference.Abs())
	}
}

func TestRoundingFollowsTheCurrency(t *testing.T) {
	tests := []struct {
		amount   domain.Precise
		currency string
		want     domain.Precise
	}{
		{2_3450, "EUR", 2_3400},
		{2_3550, "EUR", 2_3600},
		{123_5000, "JPY", 124_0000},
	}
	for _, tt := range tests {
		money := domain.Money{Amount: tt.amount, Currency: tt.currency}
		t.Run(money.String(), func(t *testing.T) {
			if got := money.Round().Amount; got != tt.want {
				t.Errorf("got %d, want %d", got, tt.want)
			}
		})
	}
}

func TestText(t *testing.T) {
	if got := eur(1234_5000).String(); got != "1,234.50 EUR" {
		t.Errorf("got %q, want 1,234.50 EUR", got)
	}
}

func TestCurrencyTable(t *testing.T) {
	if !domain.IsSupportedCurrency("CHF") || domain.IsSupportedCurrency("XYZ") {
		t.Error("want CHF supported and XYZ not")
	}

	if got := domain.DecimalPlaces("JPY"); got != 0 {
		t.Errorf("JPY has %d places, want 0", got)
	}

	if got := domain.DecimalPlaces("XYZ"); got != 2 {
		t.Errorf("XYZ has %d places, want 2", got)
	}

	if got := domain.Currencies(); len(got) != 6 {
		t.Errorf("got %q, want 6 currencies", got)
	}
}
